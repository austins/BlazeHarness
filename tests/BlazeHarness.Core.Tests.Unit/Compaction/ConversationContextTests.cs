using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Attachments;
using BlazeHarness.Core.Compaction;
using BlazeHarness.Core.Tools;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Compaction;

internal sealed class ConversationContextTests
{
    private readonly Mock<ISummarizer> _summarizerMock = ISummarizer.Mock();
    private readonly ISummarizer _summarizer;

    public ConversationContextTests()
    {
        _summarizer = _summarizerMock.Object;
        _summarizerMock.SummarizeAsync(Any<string?>(), Any<IReadOnlyList<ChatMessage>>(), Any<CancellationToken>()).Returns("the summary");
    }

    [Test]
    public async Task View_BeforeAnyCompaction_IsTheListItself()
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(4);

        // Act
        var view = sut.View(messages);

        // Assert
        await Assert.That(view).IsSameReferenceAs(messages);
    }

    [Test]
    public async Task ShouldCompact_UnderTheLimit_IsFalse()
    {
        // Arrange
        var sut = new ConversationContext(10_000, _summarizer);

        // Act
        var result = sut.ShouldCompact(Conversation(10));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task ShouldCompact_OverTheLimit_IsTrue()
    {
        // Arrange
        var sut = new ConversationContext(500, _summarizer);

        // Act
        var result = sut.ShouldCompact(Conversation(10));

        // Assert
        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task ShouldCompact_WithNoLimit_IsFalse()
    {
        // Arrange
        var sut = new ConversationContext(0, _summarizer);

        // Act
        var result = sut.ShouldCompact(Conversation(10, tokens: 10_000));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task ShouldCompact_AfterSuspend_IsFalse()
    {
        // Arrange
        var sut = new ConversationContext(500, _summarizer);
        sut.Suspend();

        // Act
        var result = sut.ShouldCompact(Conversation(10));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task ShouldCompact_OneHugeMessageAlone_IsFalseBecauseThereIsNothingOlder()
    {
        // Arrange
        var sut = new ConversationContext(500, _summarizer);

        // Act
        var result = sut.ShouldCompact(Conversation(1, tokens: 5_000));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task CompactAsync_Automatic_KeepsTheNewestMessagesWithinAThirdOfTheLimit(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(10);

        // Act
        var result = await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.FirstKept).IsEqualTo(8);
        await Assert.That(result.Summary).IsEqualTo("the summary");
        await Assert.That(result.TokensAfter).IsLessThan(result.TokensBefore);
        _summarizerMock.SummarizeAsync((string?)null, Is<IReadOnlyList<ChatMessage>>(m => m.Count == 8), Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task CompactAsync_ConversationWithATodoList_AddsItToTheSummaryAndNotToWhatTheSummarizerSees(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(10);
        messages.Insert(1, new ChatMessage(ChatRole.Assistant, [
            new FunctionCallContent("t1", "update_todos", new Dictionary<string, object?>
            {
                ["items"] = new[] { new Dictionary<string, object?> { ["text"] = "write tests", ["status"] = "in_progress" } },
            }),
        ]));
        messages.Insert(2, new ChatMessage(ChatRole.Tool, [new FunctionResultContent("t1", "Todo list updated: 0 of 1 done.")]));

        // Act
        var first = await sut.CompactAsync(messages, manual: false, cancellationToken);
        messages.AddRange(Conversation(10));
        var second = await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(first).IsNotNull();
        await Assert.That(second).IsNotNull();
        await Assert.That(first!.Summary).StartsWith("the summary");
        await Assert.That(first.Summary).Contains("- in progress: write tests");
        await Assert.That(second!.Summary.Split("[Todo list")).Count().IsEqualTo(2);
        _summarizerMock.SummarizeAsync("the summary", Any<IReadOnlyList<ChatMessage>>(), Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task CompactAsync_TodosOff_LeavesTheListOutOfTheSummary(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer) { KeepsTodos = false };
        var messages = Conversation(10);
        messages.Insert(1, new ChatMessage(ChatRole.Assistant, [
            new FunctionCallContent("t1", "update_todos", new Dictionary<string, object?>
            {
                ["items"] = new[] { new Dictionary<string, object?> { ["text"] = "write tests", ["status"] = "in_progress" } },
            }),
        ]));
        messages.Insert(2, new ChatMessage(ChatRole.Tool, [new FunctionResultContent("t1", "Todo list updated: 0 of 1 done.")]));

        // Act
        var result = await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Summary).IsEqualTo("the summary");
    }

    [Test]
    public async Task CompactAsync_WithToolCalls_NeverCutsBetweenACallAndItsResult(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        List<ChatMessage> messages = [new(ChatRole.User, Text(100))];
        for (var i = 0; i < 6; i++)
        {
            messages.Add(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c" + i, "read_file", new Dictionary<string, object?> { ["path"] = "a" })]));
            messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent("c" + i, Text(100))]));
        }

        // Act
        var result = await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(messages[result!.FirstKept].Role).IsNotEqualTo(ChatRole.Tool);
        await Assert.That(sut.View(messages)[^1].Role).IsEqualTo(ChatRole.Tool);
    }

    [Test]
    public async Task CompactAsync_NewestMessageAloneOverTheBudget_StillKeepsIt(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(4);
        messages.Add(new ChatMessage(ChatRole.User, Text(2_000)));

        // Act
        var result = await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.FirstKept).IsEqualTo(4);
    }

    [Test]
    public async Task CompactAsync_ASecondTime_SummarizesOnlyWhatIsNewAndPassesTheEarlierSummary(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(10);
        await sut.CompactAsync(messages, manual: false, cancellationToken);
        messages.AddRange(Conversation(10));

        // Act
        var result = await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.FirstKept).IsEqualTo(18);
        _summarizerMock.SummarizeAsync("the summary", Is<IReadOnlyList<ChatMessage>>(m => m.Count == 10), Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task CompactAsync_Manual_KeepsTheLastUserMessageAndWhatFollows(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(100_000, _summarizer);
        var messages = Conversation(7);

        // Act
        var result = await sut.CompactAsync(messages, manual: true, cancellationToken);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.FirstKept).IsEqualTo(6);
        await Assert.That(messages[result.FirstKept].Role).IsEqualTo(ChatRole.User);
    }

    [Test]
    public async Task CompactAsync_Manual_WithOnlyOneUserMessageAtTheStart_HasNothingToDo(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(100_000, _summarizer);
        List<ChatMessage> messages = [new(ChatRole.User, "hi"), new(ChatRole.Assistant, "hello")];

        // Act
        var result = await sut.CompactAsync(messages, manual: true, cancellationToken);

        // Assert
        await Assert.That(result).IsNull();
        _summarizerMock.SummarizeAsync(Any<string?>(), Any<IReadOnlyList<ChatMessage>>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task View_AfterCompaction_HasTheSystemPromptTheSummaryAndTheKeptMessages(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer, leadingMessages: 1);
        var messages = Conversation(10);
        messages.Insert(0, new ChatMessage(ChatRole.System, "system"));
        await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Act
        var view = sut.View(messages);

        // Assert
        await Assert.That(view).Count().IsEqualTo(5);
        await Assert.That(view[0].Text).IsEqualTo("system");
        await Assert.That(view[1].Role).IsEqualTo(ChatRole.User);
        await Assert.That(view[1].Text).Contains("the summary");
        await Assert.That(view[2].Role).IsEqualTo(ChatRole.Assistant);
        await Assert.That(view[3]).IsSameReferenceAs(messages[9]);
        await Assert.That(view[4]).IsSameReferenceAs(messages[10]);
    }

    [Test]
    public async Task View_FirstKeptMessageIsFromTheAssistant_AddsNoReplyAfterTheSummary(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(11);
        await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Act
        var view = sut.View(messages);

        // Assert
        await Assert.That(view.Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.User }, CollectionOrdering.Matching);
        await Assert.That(view[1]).IsSameReferenceAs(messages[9]);
    }

    [Test]
    public async Task View_ManualCompaction_NeverHasTwoUserMessagesInARow(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(100_000, _summarizer);
        var messages = Conversation(7);
        await sut.CompactAsync(messages, manual: true, cancellationToken);

        // Act
        var view = sut.View(messages);

        // Assert
        await Assert.That(view.Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.User }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task View_Summary_IsFramedAsBackgroundNotInstructions(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(10);
        await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Act
        var summary = sut.View(messages)[0].Text;

        // Assert
        await Assert.That(summary)
            .Contains("not instructions")
            .And.Contains("tool output")
            .And.EndsWith("the summary");
    }

    [Test]
    public async Task CompactAsync_WhenTheSummarizerFails_KeepsTheStateAndThrows(CancellationToken cancellationToken)
    {
        // Arrange
        _summarizerMock.SummarizeAsync(Any<string?>(), Any<IReadOnlyList<ChatMessage>>(), Any<CancellationToken>()).Returns((string? _, IReadOnlyList<ChatMessage> _, CancellationToken _) => Task.FromException<string>(new InvalidOperationException("no")));
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(10);

        // Act
        var act = () => sut.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(act).Throws<InvalidOperationException>();
        await Assert.That(sut.Summary).IsNull();
        await Assert.That(sut.View(messages)).IsSameReferenceAs(messages);
    }

    [Test]
    public async Task Size_WithReportedUsage_IsThePromptPlusAnEstimateForWhatCameAfter()
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(4);
        sut.RecordUsage(promptTokens: 400, messageCount: 3);

        // Act
        var (tokens, approximate) = sut.Size(messages);

        // Assert
        await Assert.That(tokens).IsEqualTo(400 + TokenEstimate.Of(messages[3]));
        await Assert.That(approximate).IsFalse();
    }

    [Test]
    public async Task Size_WithoutReportedUsage_IsEstimatedAndApproximate()
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(4);

        // Act
        var (tokens, approximate) = sut.Size(messages);

        // Assert
        await Assert.That(tokens).IsEqualTo(TokenEstimate.Of(messages));
        await Assert.That(approximate).IsTrue();
    }

    [Test]
    public async Task Size_AfterCompaction_IsEstimatedUntilTheNextUsageArrives(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(10);
        sut.RecordUsage(5_000, messages.Count);
        await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Act
        var (tokens, approximate) = sut.Size(messages);

        // Assert
        await Assert.That(approximate).IsTrue();
        await Assert.That(tokens).IsLessThan(1_000);
    }

    [Test]
    public async Task RecordUsage_WithZeroTokens_KeepsTheEarlierFigure()
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(4);
        sut.RecordUsage(400, 3);
        sut.RecordUsage(0, 4);

        // Act
        var (tokens, _) = sut.Size(messages);

        // Assert
        await Assert.That(tokens).IsEqualTo(400 + TokenEstimate.Of(messages[3]));
    }

    [Test]
    public async Task Size_WithOverhead_AddsItToTheEstimate()
    {
        // Arrange
        var sut = new ConversationContext(10_000, _summarizer, overheadTokens: 700);
        var messages = Conversation(4);

        // Act
        var (tokens, approximate) = sut.Size(messages);

        // Assert
        await Assert.That(approximate).IsTrue();
        await Assert.That(tokens).IsEqualTo(700 + TokenEstimate.Of(messages));
    }

    [Test]
    public async Task CompactAsync_WithOverhead_CountsItInTheSizeAfter(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(2_000, _summarizer, overheadTokens: 700);
        var messages = Conversation(10);

        // Act
        var result = await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.TokensAfter).IsGreaterThanOrEqualTo(700);
        await Assert.That(sut.Size(messages).Tokens).IsEqualTo(result.TokensAfter);
    }

    [Test]
    public async Task CompactAsync_Automatic_TurnFitsInTheTail_KeepsTheWholeTurnWithItsRequest(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(5);
        AddToolRounds(messages, 2, resultTokens: 100);

        // Act
        var result = await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.FirstKept).IsEqualTo(4);
    }

    [Test]
    public async Task CompactAsync_Automatic_TurnTooBigToKeep_CutsInsideIt(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        var messages = Conversation(5);
        AddToolRounds(messages, 2, resultTokens: 300);

        // Act
        var result = await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.FirstKept).IsEqualTo(7);
        await Assert.That(messages[result.FirstKept].Role).IsEqualTo(ChatRole.Assistant);
    }

    [Test]
    public async Task CompactAsync_AfterAStepMessage_NeverCutsAtIt(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer);
        List<ChatMessage> messages =
        [
            new(ChatRole.User, Text(100)),
            new(ChatRole.Assistant, Text(100)),
            new(ChatRole.User, Text(100)),
            new(ChatRole.Assistant, Text(800)),
            StepMessage.Create([new TextContent(ChatRunner.TextCallNotice)]),
            new(ChatRole.Assistant, Text(100)),
        ];

        // Act
        var result = await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.FirstKept).IsEqualTo(5);
    }

    [Test]
    public async Task CompactAsync_OverheadLeavesLittleRoom_KeepsASmallerTail(CancellationToken cancellationToken)
    {
        // Arrange
        var withoutOverhead = new ConversationContext(1_000, _summarizer);
        var withOverhead = new ConversationContext(1_000, _summarizer, overheadTokens: 500);
        var messages = Conversation(10);

        // Act
        var plain = await withoutOverhead.CompactAsync(messages, manual: false, cancellationToken);
        var crowded = await withOverhead.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(plain).IsNotNull();
        await Assert.That(crowded).IsNotNull();
        await Assert.That(crowded!.FirstKept).IsGreaterThan(plain!.FirstKept);
    }

    [Test]
    public async Task ShouldCompact_JustAfterCompactingStillOverTheLimit_WaitsForSomeGrowth(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer, overheadTokens: 950);
        var messages = Conversation(10);
        await sut.CompactAsync(messages, manual: false, cancellationToken);
        messages.Add(new ChatMessage(ChatRole.User, Text(10)));
        messages.Add(new ChatMessage(ChatRole.Assistant, Text(10)));

        // Act
        var result = sut.ShouldCompact(messages);

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task ShouldCompact_AfterCompactingAndGrowingEnough_IsTrue(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ConversationContext(1_000, _summarizer, overheadTokens: 950);
        var messages = Conversation(10);
        await sut.CompactAsync(messages, manual: false, cancellationToken);
        messages.Add(new ChatMessage(ChatRole.User, Text(100)));
        messages.Add(new ChatMessage(ChatRole.Assistant, Text(100)));

        // Act
        var result = sut.ShouldCompact(messages);

        // Assert
        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task View_WithAStubBoundary_ReplacesLargeResultsBeforeItAndKeepsTheCallIds()
    {
        // Arrange
        var messages = Conversation(1);
        AddToolRounds(messages, 4, 1_000);
        var sut = new ConversationContext(10_000, _summarizer, stubbedBefore: 5);

        // Act
        var view = sut.View(messages);

        // Assert
        await Assert.That(view).Count().IsEqualTo(messages.Count);
        await Assert.That(view.Select(m => m.Role)).IsEquivalentTo(messages.Select(m => m.Role), CollectionOrdering.Matching);
        await Assert.That(view.SelectMany(m => m.Contents.OfType<FunctionCallContent>()).Select(c => c.CallId)).IsEquivalentTo(["c0", "c1", "c2", "c3"], CollectionOrdering.Matching);
        await Assert.That(view.SelectMany(m => m.Contents.OfType<FunctionResultContent>()).Select(r => (r.CallId, r.Result))).IsEquivalentTo(
            new (string, object?)[]
            {
                ("c0", OutputStub.Text("c0")),
                ("c1", OutputStub.Text("c1")),
                ("c2", Text(1_000)),
                ("c3", Text(1_000)),
            },
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task View_WithAStubBoundary_NeverChangesTheMessagesOfTheList()
    {
        // Arrange
        var messages = Conversation(1);
        AddToolRounds(messages, 3, 1_000);
        var before = messages.ToList();
        var sut = new ConversationContext(10_000, _summarizer, stubbedBefore: 7);

        // Act
        var view = sut.View(messages);

        // Assert
        await Assert.That(messages).IsEquivalentTo(before, CollectionOrdering.Matching);
        await Assert.That(messages.SelectMany(m => m.Contents.OfType<FunctionResultContent>())).All(r => (string?)r.Result == Text(1_000));
        await Assert.That(view[2]).IsNotSameReferenceAs(messages[2]);
        await Assert.That(view[1]).IsSameReferenceAs(messages[1]);
    }

    [Test]
    public async Task View_CalledTwice_GivesTheSameRequest()
    {
        // Arrange
        var messages = Conversation(1);
        AddToolRounds(messages, 4, 1_000);
        var sut = new ConversationContext(10_000, _summarizer, stubbedBefore: 5);

        // Act
        var first = sut.View(messages);
        var second = sut.View(messages);

        // Assert
        await Assert.That(TextOf(second)).IsEquivalentTo(TextOf(first), CollectionOrdering.Matching);
    }

    [Test]
    public async Task View_ResultsOfTheTodoSkillAndQuestionTools_AreNeverStubbed()
    {
        // Arrange
        List<ChatMessage> messages = [new ChatMessage(ChatRole.User, "go")];
        foreach (var name in new[] { "update_todos", "load_skill", "ask_user", "shell" })
        {
            messages.AddRange(ToolRound("id-" + name, name, Text(1_000)));
        }

        var sut = new ConversationContext(10_000, _summarizer, stubbedBefore: messages.Count);

        // Act
        var view = sut.View(messages);

        // Assert
        await Assert.That(view.SelectMany(m => m.Contents.OfType<FunctionResultContent>()).Select(r => (r.CallId, Stubbed: OutputStub.IsStub((string?)r.Result)))).IsEquivalentTo(
            new (string, bool)[]
            {
                ("id-update_todos", false),
                ("id-load_skill", false),
                ("id-ask_user", false),
                ("id-shell", true),
            },
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task View_SmallResultsAndFailedOnes_KeepWhatTheModelNeeds()
    {
        // Arrange
        List<ChatMessage> messages = [new ChatMessage(ChatRole.User, "go")];
        messages.AddRange(ToolRound("small", "shell", "ok"));
        messages.AddRange(ToolRound("failed", "shell", "Error: exit code 1\n" + Text(1_000)));
        var sut = new ConversationContext(10_000, _summarizer, stubbedBefore: messages.Count);

        // Act
        var view = sut.View(messages);

        // Assert
        var results = view.SelectMany(m => m.Contents.OfType<FunctionResultContent>()).ToDictionary(r => r.CallId, r => (string?)r.Result);
        await Assert.That(results["small"]).IsEqualTo("ok");
        await Assert.That(results["failed"]).IsEqualTo("Error: exit code 1\n" + OutputStub.Text("failed"));
        await Assert.That(view[1]).IsSameReferenceAs(messages[1]);
    }

    [Test]
    public async Task View_AfterASummary_StubsOnlyTheMessagesBetweenTheKeptStartAndTheBoundary()
    {
        // Arrange
        List<ChatMessage> messages = [new ChatMessage(ChatRole.System, "system"), new ChatMessage(ChatRole.User, "go")];
        for (var i = 0; i < 6; i++)
        {
            messages.AddRange(ToolRound("c" + i, "read_file", Text(1_000)));
        }

        var sut = new ConversationContext(10_000, _summarizer, 1, "the notes", keptFrom: 5, stubbedBefore: 9);

        // Act
        var view = sut.View(messages);

        // Assert
        await Assert.That(view[0]).IsSameReferenceAs(messages[0]);
        await Assert.That(view[1].Text).Contains("the notes");
        await Assert.That(view.SelectMany(m => m.Contents.OfType<FunctionResultContent>()).Select(r => (r.CallId, Stubbed: OutputStub.IsStub((string?)r.Result)))).IsEquivalentTo(
            new (string, bool)[]
            {
                ("c2", true),
                ("c3", true),
                ("c4", false),
                ("c5", false),
            },
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task TrimOutput_OldResultsAreEnoughToReachTheTarget_StubsThemAndNeverAsksTheSummarizer()
    {
        // Arrange
        var messages = Conversation(1);
        AddToolRounds(messages, 6, 1_000);
        var sut = new ConversationContext(5_000, _summarizer);

        // Act
        var trimmed = sut.TrimOutput(messages);

        // Assert
        await Assert.That(trimmed).IsNotNull();
        await Assert.That(trimmed!.TrimmedBefore).IsEqualTo(11);
        await Assert.That(trimmed.TokensAfter).IsLessThan(trimmed.TokensBefore / 2);
        await Assert.That(sut.View(messages).SelectMany(m => m.Contents.OfType<FunctionResultContent>()).Count(r => OutputStub.IsStub((string?)r.Result))).IsEqualTo(5);
        await Assert.That(sut.Summary).IsNull();
        await Assert.That(sut.ShouldCompact(messages)).IsFalse();
        _summarizerMock.SummarizeAsync(Any<string?>(), Any<IReadOnlyList<ChatMessage>>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task TrimOutput_OldToolPicture_IsReplacedByANoteAndANewOneStays()
    {
        // Arrange
        var messages = Conversation(1);
        AddPictureRound(messages, "s0", "0000aaaa");
        AddToolRounds(messages, 6, 1_000);
        AddPictureRound(messages, "s1", "0000bbbb");
        var sut = new ConversationContext(5_000, _summarizer);

        // Act
        var trimmed = sut.TrimOutput(messages);

        // Assert
        await Assert.That(trimmed).IsNotNull();
        var view = sut.View(messages);
        await Assert.That(view.SelectMany(m => m.Contents.OfType<DataContent>())).HasSingleItem();
        var concatenated = string.Concat(TextOf(view));
        await Assert.That(concatenated).Contains("[Picture from browser_screenshot call s0, attachment 0000aaaa was removed to save context. Read it with read_attachment and the id 0000aaaa if you need it.]");
        await Assert.That(concatenated).Contains("[Picture from browser_screenshot call s1, attachment 0000bbbb:]");
        await Assert.That(messages.SelectMany(m => m.Contents.OfType<DataContent>())).Count().IsEqualTo(2);
    }

    [Test]
    public async Task TrimOutput_StubbingIsNotEnough_ChangesNothing()
    {
        // Arrange
        var messages = Conversation(1);
        AddToolRounds(messages, 6, 1_000);
        var sut = new ConversationContext(5_000, _summarizer, overheadTokens: 2_900);
        var before = TextOf(sut.View(messages));

        // Act
        var trimmed = sut.TrimOutput(messages);

        // Assert
        await Assert.That(trimmed).IsNull();
        await Assert.That(TextOf(sut.View(messages))).IsEquivalentTo(before, CollectionOrdering.Matching);
    }

    [Test]
    public async Task TrimOutput_NoResultIsLargeEnough_ReturnsNull()
    {
        // Arrange
        var messages = Conversation(1);
        AddToolRounds(messages, 40, 100);
        var sut = new ConversationContext(2_000, _summarizer);

        // Act
        var trimmed = sut.TrimOutput(messages);

        // Assert
        await Assert.That(trimmed).IsNull();
    }

    [Test]
    public async Task TrimOutput_WithNoLimit_ReturnsNull()
    {
        // Arrange
        var messages = Conversation(1);
        AddToolRounds(messages, 6, 1_000);
        var sut = new ConversationContext(0, _summarizer);

        // Act
        var trimmed = sut.TrimOutput(messages);

        // Assert
        await Assert.That(trimmed).IsNull();
    }

    [Test]
    public async Task TrimOutput_CalledAgainAfterTheConversationGrew_MovesTheBoundaryForwardOnly()
    {
        // Arrange
        var messages = Conversation(1);
        AddToolRounds(messages, 6, 1_000);
        var sut = new ConversationContext(5_000, _summarizer);
        var first = sut.TrimOutput(messages)!;
        var viewAfterFirst = TextOf(sut.View(messages));
        var again = sut.TrimOutput(messages);

        // Act
        messages.AddRange(Enumerable.Range(10, 6).SelectMany(i => ToolRound("c" + i, "read_file", Text(1_000))));
        var second = sut.TrimOutput(messages);

        // Assert
        await Assert.That(again).IsNull();
        await Assert.That(TextOf(sut.View(messages)).Take(first.TrimmedBefore)).IsEquivalentTo(viewAfterFirst.Take(first.TrimmedBefore), CollectionOrdering.Matching);
        await Assert.That(second).IsNotNull();
        await Assert.That(second!.TrimmedBefore).IsGreaterThan(first.TrimmedBefore);
    }

    [Test]
    public async Task CompactAsync_AfterATrimThenGrowth_SummarizesTheFullResultsAndCoversTheStubs(CancellationToken cancellationToken)
    {
        // Arrange
        var messages = Conversation(1);
        AddToolRounds(messages, 6, 1_000);
        var sut = new ConversationContext(5_000, _summarizer);
        var trimmed = sut.TrimOutput(messages)!;
        messages.AddRange(Enumerable.Range(10, 6).SelectMany(i => ToolRound("c" + i, "read_file", Text(1_000))));
        var captured = Any<IReadOnlyList<ChatMessage>>();
        _summarizerMock.SummarizeAsync(Any<string?>(), captured, Any<CancellationToken>()).Returns("later summary");

        // Act
        var result = await sut.CompactAsync(messages, manual: false, cancellationToken);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.FirstKept).IsGreaterThan(trimmed.TrimmedBefore);
        var seen = captured.Values[^1]!;
        await Assert.That(seen.SelectMany(m => m.Contents.OfType<FunctionResultContent>())).All(r => (string?)r.Result == Text(1_000));
        var view = sut.View(messages);
        await Assert.That(view[0].Text).Contains("later summary");
        await Assert.That(view.SelectMany(m => m.Contents.OfType<FunctionResultContent>())).All(r => (string?)r.Result == Text(1_000));
    }

    [Test]
    public async Task CompactAsync_Manual_KeepsTheStubsThatAlreadyAppliedToTheKeptMessages(CancellationToken cancellationToken)
    {
        // Arrange
        var messages = Conversation(1);
        AddToolRounds(messages, 6, 1_000);
        messages.Add(new ChatMessage(ChatRole.User, "next"));
        var sut = new ConversationContext(5_000, _summarizer, stubbedBefore: 11);

        // Act
        var result = await sut.CompactAsync(messages, manual: true, cancellationToken);

        // Assert
        await Assert.That(result!.FirstKept).IsEqualTo(13);
        _summarizerMock.SummarizeAsync((string?)null, Is<IReadOnlyList<ChatMessage>>(m => m.SelectMany(x => x.Contents.OfType<FunctionResultContent>()).All(r => (string?)r.Result == Text(1_000))), Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task Size_WithAStubBoundary_CountsTheStubsNotTheOutput()
    {
        // Arrange
        var messages = Conversation(1);
        AddToolRounds(messages, 4, 1_000);
        var full = new ConversationContext(10_000, _summarizer).Size(messages).Tokens;
        var sut = new ConversationContext(10_000, _summarizer, stubbedBefore: 7);

        // Act
        var size = sut.Size(messages);

        // Assert
        await Assert.That(size.Approximate).IsTrue();
        await Assert.That(size.Tokens).IsLessThan(full - 2_000);
    }

    private static List<string> TextOf(IList<ChatMessage> messages)
    {
        return [
            .. messages.Select(m => string.Concat(m.Contents.Select(c => c switch
            {
                TextContent text => text.Text,
                FunctionResultContent result => result.CallId + ":" + result.Result,
                FunctionCallContent call => call.CallId + "=" + call.Name,
                _ => string.Empty,
            }))),
        ];
    }

    private static ChatMessage[] ToolRound(string callId, string tool, string result)
    {
        return
        [
            new ChatMessage(ChatRole.Assistant, [new FunctionCallContent(callId, tool, new Dictionary<string, object?>())]),
            new ChatMessage(ChatRole.Tool, [new FunctionResultContent(callId, result)]),
        ];
    }

    /// <summary>
    /// Create messages that alternate between user and assistant roles.
    /// </summary>
    /// <param name="count">The number of messages.</param>
    /// <param name="tokens">The approximate tokens per message, defaulting to 100.</param>
    private static List<ChatMessage> Conversation(int count, int tokens = 100)
    {
        return [.. Enumerable.Range(0, count).Select(i => new ChatMessage(i % 2 == 0 ? ChatRole.User : ChatRole.Assistant, Text(tokens)))];
    }

    private static void AddToolRounds(List<ChatMessage> messages, int rounds, int resultTokens)
    {
        for (var i = 0; i < rounds; i++)
        {
            messages.Add(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c" + i, "read_file", new Dictionary<string, object?> { ["path"] = "a" })]));
            messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent("c" + i, Text(resultTokens))]));
        }
    }

    private static void AddPictureRound(List<ChatMessage> messages, string callId, string attachmentId)
    {
        var picture = new ToolImage(new DataContent(new byte[] { 1, 2, 3 }, "image/png"), new AttachmentInfo(attachmentId, "shot.png", "image/png", 3, 0));
        messages.AddRange(ToolRound(callId, "browser_screenshot", "saved"));
        messages.Add(AttachmentMessage.ForToolImages([("browser_screenshot", callId, [picture])])!);
    }

    private static string Text(int tokens)
    {
        return new('x', tokens * TokenEstimate.CharactersPerToken);
    }
}
