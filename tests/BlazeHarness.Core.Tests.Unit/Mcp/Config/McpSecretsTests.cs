#pragma warning disable S5332 // The URLs are sample data passed to the code under test; nothing connects to them.
using BlazeHarness.Core.Mcp;
using McpSecrets = BlazeHarness.Core.Mcp.Config.McpSecrets;

namespace BlazeHarness.Core.Tests.Unit.Mcp.Config;

internal sealed class McpSecretsTests
{
    [Test]
    [Arguments("GITHUB_TOKEN", "ghp_abcdef", true)]
    [Arguments("API_KEY", "abc123", true)]
    [Arguments("DB_PASSWORD", "hunter2", true)]
    [Arguments("SOMETHING", "sk-abc123", true)]
    [Arguments("GITHUB_TOKEN", "${GITHUB_TOKEN}", false)]
    [Arguments("GITHUB_TOKEN", "", false)]
    [Arguments("LOG_LEVEL", "debug", false)]
    [Arguments("HOME_DIR", "/home/me", false)]
    public async Task LiteralsIn_EnvValue_IsFlaggedOnlyWhenItLooksLikeASecret(string name, string value, bool flagged)
    {
        // Arrange
        var server = Stdio(new Dictionary<string, string> { [name] = value });

        // Act
        var found = McpSecrets.LiteralsIn(server);

        // Assert
        await Assert.That(found).Count().IsEqualTo(flagged ? 1 : 0);
        await Assert.That(found).All(label => label == "env " + name);
    }

    [Test]
    public async Task LiteralsIn_Headers_AreChecked()
    {
        // Arrange
        var server = Remote("https://x.test/mcp", new Dictionary<string, string> { ["Authorization"] = "Bearer abc", ["Accept"] = "text/event-stream", ["X-Api-Key"] = "${KEY}" });

        // Act
        var found = McpSecrets.LiteralsIn(server);

        // Assert
        await Assert.That(found).IsEquivalentTo(["header Authorization"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("https://x.test/mcp?token=abc", true)]
    [Arguments("https://x.test/mcp?a=1&api_key=abc", true)]
    [Arguments("https://x.test/mcp?token=${TOKEN}", false)]
    [Arguments("https://x.test/mcp?page=2", false)]
#pragma warning disable CA1054 // InlineData requires string constants, including unexpanded ${TOKEN} templates.
    public async Task LiteralsIn_Url_IsFlaggedWhenItCarriesASecretInTheQuery(string url, bool flagged)
#pragma warning restore CA1054
    {
        // Act
        var found = McpSecrets.LiteralsIn(Remote(url, new Dictionary<string, string>()));

        // Assert
        await Assert.That(found).Count().IsEqualTo(flagged ? 1 : 0);
    }

    [Test]
    [Arguments("http://example.test/mcp", "header Authorization (sent over plain http)")]
    [Arguments("https://example.test/mcp", "header Authorization")]
    [Arguments("http://localhost:3000/mcp", "header Authorization")]
#pragma warning disable CA1054 // InlineData requires string constants.
    public async Task LiteralsIn_SecretHeader_IsNotedWhenItGoesOverPlainHttpToAnotherMachine(string url, string expected)
#pragma warning restore CA1054
    {
        // Arrange
        var server = Remote(url, new Dictionary<string, string> { ["Authorization"] = "Bearer abc" });

        // Act
        var found = McpSecrets.LiteralsIn(server);

        // Assert
        await Assert.That(found).IsEquivalentTo(new[] { expected }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task LiteralsIn_NeverIncludesTheValue()
    {
        // Act
        var found = McpSecrets.LiteralsIn(Stdio(new Dictionary<string, string> { ["API_KEY"] = "topsecret" }));

        // Assert
        await Assert.That(found.Any(label => label.Contains("topsecret", StringComparison.Ordinal))).IsFalse();
    }

    private static McpServerConfig Stdio(Dictionary<string, string> env)
    {
        return new McpServerConfig("s", McpTransport.Stdio, "x", [], env, null, null, new Dictionary<string, string>(), false);
    }

    private static McpServerConfig Remote(string url, Dictionary<string, string> headers)
    {
        return new McpServerConfig("s", McpTransport.Http, null, [], new Dictionary<string, string>(), null, url, headers, false);
    }
}
