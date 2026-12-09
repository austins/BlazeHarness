using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Compaction;
using BlazeHarness.Core.Tools;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Tools;

internal sealed class SearchChatToolTests
{
    private readonly ToolContext _context = new(Path.GetTempPath());
    private readonly List<ChatEntry> _entries = [];
    private readonly List<(string Title, IReadOnlyList<ChatEntry> Entries)> _others = [];
    private readonly SearchChatTool _sut;

    public SearchChatToolTests()
    {
        _sut = new SearchChatTool(() => _entries, _ => Task.FromResult<IReadOnlyList<(string, IReadOnlyList<ChatEntry>)>>(_others));
    }

    [Test]
    public async Task ExecuteAsync_WordsInAMessage_ReturnsNewestFirstWithNumbersAndRefs(CancellationToken cancellationToken)
    {
        // Arrange
        var first = Add(ChatRole.User, "the build fails with CS0246");
        Add(ChatRole.Assistant, "unrelated");
        var third = Add(ChatRole.Assistant, "CS0246 means a type is missing");

        // Act
        var result = await RunAsync("""{"query":"cs0246"}""", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output.Split('\n')).IsEquivalentTo(
            [
                "2 matches, best first.",
                $"#3 assistant [{SearchChatTool.RefOf(third)}]: CS0246 means a type is missing",
                $"#1 user [{SearchChatTool.RefOf(first)}]: the build fails with CS0246",
            ],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_AnyWord_PutsMessagesWithMoreOfTheWordsFirst(CancellationToken cancellationToken)
    {
        // Arrange
        Add(ChatRole.User, "the build fails with CS0246");
        Add(ChatRole.Assistant, "CS0246 means a type is missing");

        // Act
        var result = await RunAsync("""{"query":"build CS0246"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output.Split('\n')[1]).StartsWith("#1 user");
    }

    [Test]
    public async Task ExecuteAsync_AnyWord_PutsTheRarerWordFirst(CancellationToken cancellationToken)
    {
        // Arrange
        Add(ChatRole.User, "zebra");
        Add(ChatRole.User, "file one");
        Add(ChatRole.User, "file two");
        Add(ChatRole.User, "file three");

        // Act
        var result = await RunAsync("""{"query":"file zebra"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output.Split('\n')[1]).StartsWith("#1 user");
    }

    [Test]
    [Arguments("cafe", "Café au lait")]
    [Arguments("config", "the configuration file")]
    [Arguments("entry", "two entries")]
    [Arguments("Files", "one file")]
    public async Task ExecuteAsync_OtherFormsOfAWord_AreFound(string query, string text, CancellationToken cancellationToken)
    {
        // Arrange
        Add(ChatRole.User, text);

        // Act
        var result = await RunAsync($$"""{"query":"{{query}}"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output).StartsWith("1 matches");
        await Assert.That(result.Output).Contains(text);
    }

    [Test]
    public async Task ExecuteAsync_AllWords_ReturnsOnlyMessagesWithEveryWordNewestFirst(CancellationToken cancellationToken)
    {
        // Arrange
        Add(ChatRole.User, "red apple");
        Add(ChatRole.User, "red car");
        Add(ChatRole.User, "the apple is red");

        // Act
        var result = await RunAsync("""{"query":"red apple","match":"all"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output.Split('\n').Select(l => l.Split(' ')[0])).IsEquivalentTo(["2", "#3", "#1"], CollectionOrdering.Matching);
        await Assert.That(result.Output).StartsWith("2 matches, newest first.");
    }

    [Test]
    public async Task ExecuteAsync_OnlyFillerWords_MatchesThemAsWritten(CancellationToken cancellationToken)
    {
        // Arrange
        Add(ChatRole.User, "to be or not to be");

        // Act
        var result = await RunAsync("""{"query":"to"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output).StartsWith("1 matches, newest first.");
    }

    [Test]
    public async Task ExecuteAsync_ToolCallAndOutput_AreSearched(CancellationToken cancellationToken)
    {
        // Arrange
        var entry = new ChatEntry(ChatRole.Assistant);
        entry.AddToolCall(new ToolCallEntry("c1", "shell", """{"command":"dotnet test"}""", "dotnet test") { Output = "Failed: 3 tests" });
        _entries.Add(entry);

        // Act
        var result = await RunAsync("""{"query":"failed tests"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains("#1 shell output [c1]: Failed: 3 tests");
    }

    [Test]
    public async Task ExecuteAsync_ReasoningAndSummaryMarkers_AreNotSearched(CancellationToken cancellationToken)
    {
        // Arrange
        var thinking = new ChatEntry(ChatRole.Assistant, "visible");
        thinking.AppendReasoning("secret plan");
        _entries.Add(thinking);
        _entries.Add(new ChatEntry(ChatRole.Assistant, "secret plan summary") { Compaction = new CompactionInfo("secret plan", 10, 5) });

        // Act
        var result = await RunAsync("""{"query":"secret plan"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output).IsEqualTo("No matches.");
    }

    [Test]
    public async Task ExecuteAsync_OutputThatWasTrimmedFromTheRequest_IsStillFound(CancellationToken cancellationToken)
    {
        // Arrange
        var entry = new ChatEntry(ChatRole.Assistant);
        entry.AddToolCall(new ToolCallEntry("c1", "read_file", """{"path":"a.txt"}""", "a.txt") { Output = "the long file about zebras" });
        _entries.Add(entry);
        _entries.Add(new ChatEntry(ChatRole.Assistant) { Compaction = new CompactionInfo(string.Empty, 900, 300, OutputTrimmed: true) });

        // Act
        var result = await RunAsync("""{"query":"zebras"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains("#1 read_file output [c1]: the long file about zebras");
        await Assert.That(result.Output).StartsWith("1 match");
    }

    [Test]
    public async Task ExecuteAsync_MoreMatchesThanTheLimit_SaysHowManyWereLeftOut(CancellationToken cancellationToken)
    {
        // Arrange
        _entries.AddRange(Enumerable.Range(1, 5).Select(i => new ChatEntry(ChatRole.User, $"note {i}")));

        // Act
        var result = await RunAsync("""{"query":"note","max_results":2}""", cancellationToken);

        // Assert
        await Assert.That(result.Output.Split('\n').Select(l => l.Split(' ')[0])).IsEquivalentTo(["Showing", "#5", "#4"], CollectionOrdering.Matching);
        await Assert.That(result.Output).StartsWith("Showing 2 of 5 matches, best first.");
    }

    [Test]
    public async Task ExecuteAsync_EarlierSearchCalls_AreNotSearched(CancellationToken cancellationToken)
    {
        // Arrange
        var entry = new ChatEntry(ChatRole.Assistant);
        entry.AddToolCall(new ToolCallEntry("c1", "search_chat", """{"query":"needle"}""", "needle") { Output = "#1 user: needle" });
        _entries.Add(entry);

        // Act
        var result = await RunAsync("""{"query":"needle"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output).IsEqualTo("No matches.");
    }

    [Test]
    public async Task ExecuteAsync_ChatScope_IgnoresOtherChats(CancellationToken cancellationToken)
    {
        // Arrange
        _others.Add(("Old", [new ChatEntry(ChatRole.User, "needle")]));

        // Act
        var result = await RunAsync("""{"query":"needle"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output).IsEqualTo("No matches.");
    }

    [Test]
    public async Task ExecuteAsync_FolderScope_AlsoSearchesOtherChatsAndNamesThem(CancellationToken cancellationToken)
    {
        // Arrange
        var here = Add(ChatRole.User, "needle here");
        var old = new ChatEntry(ChatRole.User, "another needle");
        _others.Add(("Old chat", [old]));

        // Act
        var result = await RunAsync("""{"query":"needle","scope":"folder"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output.Split('\n')).IsEquivalentTo(
            [
                "2 matches, best first.",
                $"#1 user [{SearchChatTool.RefOf(here)}]: needle here",
                $"[Old chat] #1 user [{SearchChatTool.RefOf(old)}]: another needle",
            ],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_LongMessage_ReturnsAShortenedSnippet(CancellationToken cancellationToken)
    {
        // Arrange
        _entries.Add(new ChatEntry(ChatRole.User, new string('a', 1000) + " needle " + new string('b', 1000)));

        // Act
        var result = await RunAsync("""{"query":"needle"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains("…");
        await Assert.That(result.Output).Contains("needle");
        await Assert.That(result.Output.Length).IsLessThan(500);
    }

    [Test]
    public async Task ExecuteAsync_MessageRef_ReturnsTheWholeMessage(CancellationToken cancellationToken)
    {
        // Arrange
        var entry = Add(ChatRole.Assistant, "line one\n" + new string('x', 1000) + "\nneedle");

        // Act
        var result = await RunAsync($$"""{"ref":"{{SearchChatTool.RefOf(entry).ToUpperInvariant()}}"}""", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output)
            .StartsWith($"#1 assistant [{SearchChatTool.RefOf(entry)}]")
            .And.Contains(new string('x', 1000))
            .And.Contains("needle");
    }

    [Test]
    public async Task ExecuteAsync_CallRef_ReturnsTheArgumentsAndOutput(CancellationToken cancellationToken)
    {
        // Arrange
        var entry = new ChatEntry(ChatRole.Assistant);
        entry.AddToolCall(new ToolCallEntry("call_7", "shell", """{"command":"make"}""", "make") { Output = "all done" });
        _entries.Add(entry);

        // Act
        var result = await RunAsync("""{"ref":"call_7"}""", cancellationToken);

        // Assert
        await Assert.That(result.Output)
            .Contains("#1 shell call [call_7]")
            .And.Contains("""Arguments: {"command":"make"}""")
            .And.Contains("Output:\nall done");
    }

    [Test]
    public async Task ExecuteAsync_CallIdUsedTwice_SearchGivesQualifiedRefsThatReadTheRightCall(CancellationToken cancellationToken)
    {
        // Arrange
        var older = new ChatEntry(ChatRole.Assistant);
        older.AddToolCall(new ToolCallEntry("call_0", "shell", """{"command":"a"}""", "a") { Output = "needle from the older call" });
        var newer = new ChatEntry(ChatRole.Assistant);
        newer.AddToolCall(new ToolCallEntry("call_0", "shell", """{"command":"b"}""", "b") { Output = "the newer call" });
        _entries.AddRange([older, newer]);
        var olderRef = SearchChatTool.RefOf(older) + "/call_0";

        // Act
        var search = await RunAsync("""{"query":"needle"}""", cancellationToken);
        var read = await RunAsync($$"""{"ref":"{{olderRef}}"}""", cancellationToken);
        var bare = await RunAsync("""{"ref":"call_0"}""", cancellationToken);

        // Assert
        await Assert.That(search.Output).Contains($"[{olderRef}]");
        await Assert.That(read.Output).Contains("needle from the older call");
        await Assert.That(read.Output).DoesNotContain("the newer call");
        await Assert.That(bare.Output).StartsWith($"[2 calls in this chat have the ID call_0; this is the newest. The others: {olderRef}.]");
        await Assert.That(bare.Output).Contains("the newer call");
    }

    [Test]
    public async Task ExecuteAsync_LongOutput_IsReadInPages(CancellationToken cancellationToken)
    {
        // Arrange
        var entry = new ChatEntry(ChatRole.Assistant);
        var lines = Enumerable.Range(1, 2000).Select(i => $"line {i} " + new string('y', 40));
        entry.AddToolCall(new ToolCallEntry("c1", "read_file", """{"path":"a"}""", "a") { Output = string.Join('\n', lines) });
        _entries.Add(entry);

        // Act
        var first = await RunAsync("""{"ref":"c1"}""", cancellationToken);
        var next = int.Parse(System.Text.RegularExpressions.Regex.Match(first.Output, "offset (\\d+) to read the rest", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(10)).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var second = await RunAsync($$"""{"ref":"c1","offset":{{next}}}""", cancellationToken);

        // Assert
        await Assert.That(first.Output.Length).IsLessThanOrEqualTo(ToolSet.MaxOutputCharacters);
        await Assert.That(second.Output)
            .StartsWith($"#1 read_file call [c1], from line {next}")
            .And.Contains($"\nline {next - 3} ")
            .And.DoesNotContain($"\nline {next - 4} ");
    }

    [Test]
    public async Task ExecuteAsync_RefInAnotherChat_NeedsTheFolderScope(CancellationToken cancellationToken)
    {
        // Arrange
        var old = new ChatEntry(ChatRole.User, "old words");
        _others.Add(("Old", [old]));
        var json = $$"""{"ref":"{{SearchChatTool.RefOf(old)}}"}""";

        // Act
        var inChat = await RunAsync(json, cancellationToken);
        var inFolder = await RunAsync(json.Replace("}", ""","scope":"folder"}""", StringComparison.Ordinal), cancellationToken);

        // Assert
        await Assert.That(inChat.IsError).IsTrue();
        await Assert.That(inChat.Output).Contains("scope 'folder'");
        await Assert.That(inFolder.Output).StartsWith("[Old] #1 user");
        await Assert.That(inFolder.Output).Contains("old words");
    }

    [Test]
    public async Task ExecuteAsync_OffsetPastTheEnd_IsAnError(CancellationToken cancellationToken)
    {
        // Arrange
        var entry = Add(ChatRole.User, "one line");

        // Act
        var result = await RunAsync($$"""{"ref":"{{SearchChatTool.RefOf(entry)}}","offset":5}""", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
    }

    [Test]
    [Arguments("""{"query":"  "}""")]
    [Arguments("""{}""")]
    [Arguments("""{"query":"x","scope":"everything"}""")]
    [Arguments("""{"query":"x","match":"some"}""")]
    public async Task ExecuteAsync_BadArguments_IsAnError(string json, CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(json, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
    }

    private ChatEntry Add(ChatRole role, string text)
    {
        var entry = new ChatEntry(role, text);
        _entries.Add(entry);
        return entry;
    }

    private Task<ToolResult> RunAsync(string json, CancellationToken cancellationToken)
    {
        return _sut.ExecuteAsync(ToolArguments.Parse(json), _context, cancellationToken);
    }
}
