using BlazeHarness.Core.Mcp;
using BlazeHarness.Core.Mcp.Config;
using BlazeHarness.Core.Secrets;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using McpConfigFile = BlazeHarness.Core.Mcp.Config.McpConfigFile;

namespace BlazeHarness.Core.Tests.Integration.Mcp.Config;

internal sealed class McpServerEditorTests : IAsyncDisposable
{
    private readonly TempFolder _temp = new("bh-mcped-");
    private readonly McpConfigFile _file;
    private readonly FileSecretStore _secrets;
    private readonly McpManager _manager;
    private readonly McpServerEditor _sut;

    public McpServerEditorTests()
    {
        Directory.CreateDirectory(_temp.Root);
        _file = new McpConfigFile(Path.Combine(_temp.Root, "mcp.json"), NullLogger<McpConfigFile>.Instance, TimeProvider.System, watch: false);
        _secrets = new FileSecretStore(Path.Combine(_temp.Root, "secrets.json"));
        _manager = new McpManager(_file, IMcpConnector.Mock().Object, NullLogger<McpManager>.Instance, TimeProvider.System, secrets: _secrets);
        _sut = new McpServerEditor(_file, _secrets, _manager);
    }

    public async ValueTask DisposeAsync()
    {
        await _manager.DisposeAsync();
        _file.Dispose();
        _secrets.Dispose();
        _temp.Dispose();
    }

    [Test]
    public async Task SaveAsync_NewLocalServer_WritesItToTheFile(CancellationToken cancellationToken)
    {
        // Arrange
        var draft = LocalDraft("files");
        draft.ArgsText = "-y\n  pkg  \n\n--flag";
        draft.Env.Add(new McpDraftEntry { Name = "MODE", Value = "fast" });

        // Act
        var problems = await _sut.SaveAsync(draft, cancellationToken);

        // Assert
        await Assert.That(problems).IsEmpty();
        var server = await Assert.That(_file.Parsed.Servers).HasSingleItem();
        await Assert.That(server.Command).IsEqualTo("npx");
        string[] expected = ["-y", "pkg", "--flag"];
        await Assert.That(server.Args).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(server.Env["MODE"]).IsEqualTo("fast");
    }

    [Test]
    public async Task SaveAsync_SecretEntry_GoesToTheStoreAndTheFileHoldsAReference(CancellationToken cancellationToken)
    {
        // Arrange
        var draft = LocalDraft("files");
        draft.Env.Add(new McpDraftEntry { Name = "TOKEN", Value = "s3cret", Secret = true });

        // Act
        var problems = await _sut.SaveAsync(draft, cancellationToken);

        // Assert
        await Assert.That(problems).IsEmpty();
        await Assert.That(_file.Text).Contains("${MCP_FILES_TOKEN}");
        await Assert.That(_file.Text).DoesNotContain("s3cret");
        await Assert.That(await _secrets.GetAsync("mcp:MCP_FILES_TOKEN", cancellationToken)).IsEqualTo("s3cret");
    }

    [Test]
    public async Task OpenAsync_SavedSecret_IsMarkedStoredWithoutItsValue(CancellationToken cancellationToken)
    {
        // Arrange
        var draft = LocalDraft("files");
        draft.Env.Add(new McpDraftEntry { Name = "TOKEN", Value = "s3cret", Secret = true });
        await _sut.SaveAsync(draft, cancellationToken);

        // Act
        var opened = await _sut.OpenAsync(_file.Parsed.Servers.Single(), cancellationToken);

        // Assert
        var entry = await Assert.That(opened.Env).HasSingleItem();
        await Assert.That(entry.Secret).IsTrue();
        await Assert.That(entry.HasStoredSecret).IsTrue();
        await Assert.That(entry.Value).IsEmpty();
    }

    [Test]
    public async Task SaveAsync_EditWithoutRetypingASecret_KeepsTheStoredValue(CancellationToken cancellationToken)
    {
        // Arrange
        var draft = LocalDraft("files");
        draft.Env.Add(new McpDraftEntry { Name = "TOKEN", Value = "s3cret", Secret = true });
        await _sut.SaveAsync(draft, cancellationToken);
        var edit = await _sut.OpenAsync(_file.Parsed.Servers.Single(), cancellationToken);
        edit.Command = "other";

        // Act
        var problems = await _sut.SaveAsync(edit, cancellationToken);

        // Assert
        await Assert.That(problems).IsEmpty();
        await Assert.That(_file.Parsed.Servers.Single().Command).IsEqualTo("other");
        await Assert.That(await _secrets.GetAsync("mcp:MCP_FILES_TOKEN", cancellationToken)).IsEqualTo("s3cret");
    }

    [Test]
    public async Task SaveAsync_SecretEntryTurnedIntoAPlainOne_DeletesTheStoredSecret(CancellationToken cancellationToken)
    {
        // Arrange
        var draft = LocalDraft("files");
        draft.Env.Add(new McpDraftEntry { Name = "TOKEN", Value = "s3cret", Secret = true });
        await _sut.SaveAsync(draft, cancellationToken);
        var edit = await _sut.OpenAsync(_file.Parsed.Servers.Single(), cancellationToken);
        edit.Env[0].Secret = false;
        edit.Env[0].Value = "plain";

        // Act
        await _sut.SaveAsync(edit, cancellationToken);

        // Assert
        await Assert.That(await _secrets.GetAsync("mcp:MCP_FILES_TOKEN", cancellationToken)).IsNull();
        await Assert.That(_file.Parsed.Servers.Single().Env["TOKEN"]).IsEqualTo("plain");
    }

    [Test]
    public async Task SaveAsync_RemoteServer_WritesTheUrlAndHeaders(CancellationToken cancellationToken)
    {
        // Arrange
        var draft = new McpServerDraft { IsNew = true, Name = "web", Transport = McpTransport.Http, Url = "https://x.test/mcp" };
        draft.Headers.Add(new McpDraftEntry { Name = "Authorization", Value = "Bearer abc", Secret = true });

        // Act
        var problems = await _sut.SaveAsync(draft, cancellationToken);

        // Assert
        await Assert.That(problems).IsEmpty();
        var server = _file.Parsed.Servers.Single();
        await Assert.That(server.Url).IsEqualTo("https://x.test/mcp");
        await Assert.That(server.Headers["Authorization"]).IsEqualTo("${MCP_WEB_AUTHORIZATION}");
        await Assert.That(await _secrets.GetAsync("mcp:MCP_WEB_AUTHORIZATION", cancellationToken)).IsEqualTo("Bearer abc");
    }

    [Test]
    public async Task SaveAsync_NewServerWithAnExistingName_ReportsAProblemAndKeepsTheOne(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.SaveAsync(LocalDraft("files"), cancellationToken);
        var duplicate = LocalDraft("files");
        duplicate.Command = "other";

        // Act
        var problems = await _sut.SaveAsync(duplicate, cancellationToken);

        // Assert
        var problem = await Assert.That(problems).HasSingleItem();
        await Assert.That(problem).Contains("already");
        await Assert.That(_file.Parsed.Servers.Single().Command).IsEqualTo("npx");
    }

    [Test]
    public async Task SaveAsync_NewServerNameTakenWhileReadingSecrets_KeepsTheSavedServersSecret(CancellationToken cancellationToken)
    {
        // Arrange
        using var store = ISecretStore.Mock();
        store.GetAsync("mcp:MCP_OLD_TOKEN", Any<CancellationToken>()).Returns(async (string _, CancellationToken _) =>
        {
            var first = LocalDraft("files");
            first.Env.Add(new McpDraftEntry { Name = "TOKEN", Value = "original", Secret = true });
            await _sut.SaveAsync(first, cancellationToken);
            return (string?)"copied";
        });
        var racing = new McpServerEditor(_file, store.Object, _manager);
        var second = LocalDraft("files");
        second.Env.Add(new McpDraftEntry { Name = "TOKEN", Secret = true, StoredVariable = "MCP_OLD_TOKEN" });

        // Act
        var problems = await racing.SaveAsync(second, cancellationToken);

        // Assert
        var problem = await Assert.That(problems).HasSingleItem();
        await Assert.That(problem).Contains("already");
        store.SetAsync(Any<string>(), Any<string>(), Any<CancellationToken>()).WasNeverCalled();
        await Assert.That(await _secrets.GetAsync("mcp:MCP_FILES_TOKEN", cancellationToken)).IsEqualTo("original");
    }

    [Test]
    [Arguments("", "npx")]
    [Arguments("files", "")]
    public async Task SaveAsync_MissingNameOrCommand_ReportsAProblem(string name, string command, CancellationToken cancellationToken)
    {
        // Arrange
        var draft = LocalDraft(name);
        draft.Command = command;

        // Act
        var problems = await _sut.SaveAsync(draft, cancellationToken);

        // Assert
        await Assert.That(problems).IsNotEmpty();
        await Assert.That(_file.Parsed.Servers).IsEmpty();
    }

    [Test]
    public async Task SaveAsync_SecretWithoutAValue_ReportsAProblem(CancellationToken cancellationToken)
    {
        // Arrange
        var draft = LocalDraft("files");
        draft.Env.Add(new McpDraftEntry { Name = "TOKEN", Secret = true });

        // Act
        var problems = await _sut.SaveAsync(draft, cancellationToken);

        // Assert
        await Assert.That(problems).IsNotEmpty();
        await Assert.That(_file.Parsed.Servers).IsEmpty();
    }

    [Test]
    public async Task SaveAsync_TwoEntriesThatShareAVariable_ReportsAProblem(CancellationToken cancellationToken)
    {
        // Arrange
        var draft = LocalDraft("files");
        draft.Env.Add(new McpDraftEntry { Name = "A-B", Value = "1", Secret = true });
        draft.Env.Add(new McpDraftEntry { Name = "A_B", Value = "2", Secret = true });

        // Act
        var problems = await _sut.SaveAsync(draft, cancellationToken);

        // Assert
        await Assert.That(problems).IsNotEmpty();
        await Assert.That(_file.Parsed.Servers).IsEmpty();
    }

    [Test]
    public async Task RemoveAsync_Server_TakesItOutAndDeletesItsSecrets(CancellationToken cancellationToken)
    {
        // Arrange
        var draft = LocalDraft("files");
        draft.Env.Add(new McpDraftEntry { Name = "TOKEN", Value = "s3cret", Secret = true });
        await _sut.SaveAsync(draft, cancellationToken);

        // Act
        var removed = await _sut.RemoveAsync("files", cancellationToken);

        // Assert
        await Assert.That(removed).IsTrue();
        await Assert.That(_file.Parsed.Servers).IsEmpty();
        await Assert.That(await _secrets.GetAsync("mcp:MCP_FILES_TOKEN", cancellationToken)).IsNull();
    }

    [Test]
    public async Task RemoveAsync_UnknownServer_ReturnsFalse(CancellationToken cancellationToken)
    {
        // Act
        var removed = await _sut.RemoveAsync("nope", cancellationToken);

        // Assert
        await Assert.That(removed).IsFalse();
    }

    private static McpServerDraft LocalDraft(string name)
    {
        return new() { IsNew = true, Name = name, Transport = McpTransport.Stdio, Command = "npx" };
    }
}
