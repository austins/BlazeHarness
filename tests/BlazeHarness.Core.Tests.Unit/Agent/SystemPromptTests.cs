using BlazeHarness.Core.Agent;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class SystemPromptTests
{
    [Test]
    public async Task Build_SameInputs_IsDeterministic()
    {
        // Act
        var first = SystemPrompt.Build("Linux", "bash", "/work");
        var second = SystemPrompt.Build("Linux", "bash", "/work");

        // Assert
        await Assert.That(first).IsEqualTo(second);
    }

    [Test]
    public async Task Build_Default_NamesOsShellAndDirectory()
    {
        // Act
        var prompt = SystemPrompt.Build("Windows", "pwsh", @"C:\proj");

        // Assert
        await Assert.That(prompt)
            .Contains("Windows")
            .And.Contains("pwsh")
            .And.Contains(@"C:\proj");
    }

    [Test]
    public async Task Build_NoShell_LeavesOutTheShellLine()
    {
        // Act
        var prompt = SystemPrompt.Build("Linux", shell: null, "/work");

        // Assert
        await Assert.That(prompt).DoesNotContain("shell tool");
        await Assert.That(prompt).Contains("/work");
    }

    [Test]
    public async Task Build_Default_AsksForVerificationOnlyWhenTheProjectHasACheck()
    {
        // Act
        var prompt = SystemPrompt.Build("Linux", "bash", "/work");

        // Assert
        await Assert.That(prompt).Contains("if the project has an obvious way to");
        await Assert.That(prompt).Contains("say you could not verify");
    }

    [Test]
    public async Task Build_Default_HasNoVolatileContent()
    {
        // Act
        var prompt = SystemPrompt.Build("Linux", "bash", "/work");

        // Assert
        await Assert.That(prompt).DoesNotContain(DateTime.UtcNow.Year.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Test]
    public async Task Build_Default_TreatsAnAnswerToAQuestionAsTheUsersOwn()
    {
        // Act
        var prompt = SystemPrompt.Build("Linux", "bash", "/work");

        // Assert
        await Assert.That(prompt).Contains("The answer to an ask_user question is the exception: it is the user's own reply.");
        await Assert.That(prompt).Contains("stop and ask the user with ask_user");
    }
}
