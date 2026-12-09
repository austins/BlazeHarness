using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Skills;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatSkillsTests
{
    private static readonly SkillSet OneSkill = new([new SkillInfo("report", "Write reports.", "/skills/report", SkillSource.App)]);

    [Test]
    public async Task SendAsync_SkillsAndTools_ListsThemInThePromptAndOffersTheLoadTool()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client, tools: true);
        sut.Skills = OneSkill;

        // Act
        await sut.SendAsync("hi", TestTargets.Create());

        // Assert
        await Assert.That(client.Requests[0][0].Text).Contains("- report: Write reports.");
        await Assert.That(client.Options[0]!.Tools!.Select(t => t.Name)).Contains("load_skill");
    }

    [Test]
    public async Task SendAsync_SkillsWithoutTools_AreLeftOut()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client, tools: false);
        sut.Skills = OneSkill;

        // Act
        await sut.SendAsync("hi", TestTargets.Create());

        // Assert
        await Assert.That(client.Requests[0].Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User }, CollectionOrdering.Matching);
        await Assert.That(client.Options[0]!.Tools ?? []).IsEmpty();
    }

    [Test]
    public async Task SendAsync_EmptySkillSet_AddsNeitherPromptNorTool()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client, tools: true);
        sut.Skills = new SkillSet([]);

        // Act
        await sut.SendAsync("hi", TestTargets.Create());

        // Assert
        await Assert.That(client.Requests[0].Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User }, CollectionOrdering.Matching);
        await Assert.That(client.Options[0]!.Tools ?? []).IsEmpty();
    }

    [Test]
    public async Task SendAsync_SameSkillsTwice_SendsTheSamePromptBothTimes()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]).Enqueue([ScriptedChatClient.Text("again")]);
        using var sut = Create(client, tools: true);
        sut.Skills = OneSkill;

        // Act
        await sut.SendAsync("one", TestTargets.Create());
        await sut.SendAsync("two", TestTargets.Create());

        // Assert
        await Assert.That(client.Requests[1][0].Text).IsEqualTo(client.Requests[0][0].Text);
    }

    [Test]
    public async Task SendAsync_OnlyHiddenSkills_OffersTheLoadToolButNeverListsThem()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client, tools: true);
        sut.Skills = new SkillSet([new SkillInfo("secret", "Hidden.", "/skills/secret", SkillSource.App, ModelInvocable: false)]);

        // Act
        await sut.SendAsync("/secret go", TestTargets.Create());

        // Assert
        await Assert.That(client.Requests[0][0].Text).Contains("/skill-name");
        await Assert.That(client.Requests[0][0].Text).DoesNotContain("- secret");
        await Assert.That(client.Options[0]!.Tools!.Select(t => t.Name)).Contains("load_skill");
    }

    [Test]
    public async Task SendAsync_MessageNamesASkill_StartsTheReplyWithItsLoadCall()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client, tools: true);
        sut.Skills = new SkillSet([new SkillInfo("report", "Reports.", "/skills/report", SkillSource.App)]);

        // Act
        await sut.SendAsync("hello, use /report for this", TestTargets.Create());

        // Assert
        var sent = client.Requests.Single();
        await Assert.That(sent[^3].Text).IsEqualTo("hello, use /report for this");
        var callContent = await Assert.That(sent[^2].Contents).HasSingleItem();
        await Assert.That(callContent).IsTypeOf<FunctionCallContent>();
        var call = (FunctionCallContent)callContent;
        await Assert.That(call.Name).IsEqualTo("load_skill");
        await Assert.That(call.Arguments!["name"]).IsEqualTo("report");
        var resultContent = await Assert.That(sent[^1].Contents).HasSingleItem();
        await Assert.That(resultContent).IsTypeOf<FunctionResultContent>();
        await Assert.That(((FunctionResultContent)resultContent).CallId).IsEqualTo(call.CallId);
        await Assert.That(sut.Entries.Where(e => e.Role == ChatRole.Assistant).SelectMany(e => e.ToolCalls).Where(c => c.Name == "load_skill")).HasSingleItem();
    }

    [Test]
    public async Task SendAsync_MessageWithoutASkillName_MakesNoLoadCall()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client, tools: true);
        sut.Skills = new SkillSet([new SkillInfo("report", "Reports.", "/skills/report", SkillSource.App)]);

        // Act
        await sut.SendAsync("write a report", TestTargets.Create());

        // Assert
        await Assert.That(client.Requests.Single()[^1].Text).IsEqualTo("write a report");
    }

    private static Chat Create(ScriptedChatClient client, bool tools)
    {
        return new Chat((_, _) => Task.FromResult<IChatClient>(client), TimeProvider.System)
        {
            Tools = tools ? new ToolSet([], new ToolContext(Path.GetTempPath()), TimeProvider.System) : null,
        };
    }
}
