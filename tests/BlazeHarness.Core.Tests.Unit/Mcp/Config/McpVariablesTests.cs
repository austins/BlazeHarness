using BlazeHarness.Core.Mcp.Config;

namespace BlazeHarness.Core.Tests.Unit.Mcp.Config;

internal sealed class McpVariablesTests
{
    private static readonly Dictionary<string, string> Environment = new() { ["HOME"] = "/home/a", ["EMPTY"] = string.Empty, ["TOKEN"] = "t0k" };

    [Test]
    [Arguments("plain", "plain")]
    [Arguments("${HOME}/x", "/home/a/x")]
    [Arguments("a${HOME}b${TOKEN}c", "a/home/ab" + "t0k" + "c")]
    [Arguments("${MISSING:-fallback}", "fallback")]
    [Arguments("${EMPTY:-fallback}", "fallback")]
    [Arguments("${HOME:-fallback}", "/home/a")]
    [Arguments("${MISSING:-}", "")]
    [Arguments("${EMPTY}", "")]
    [Arguments("${MISSING:-a:-b}", "a:-b")]
    public async Task TryExpand_ReplacesReferences(string text, string expected)
    {
        // Act
        var ok = McpVariables.TryExpand(text, Lookup, out var result, out var missing);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(result).IsEqualTo(expected);
        await Assert.That(missing).IsNull();
    }

    [Test]
    [Arguments("${")]
    [Arguments("${}")]
    [Arguments("${1A}")]
    [Arguments("${a b}")]
    [Arguments("$HOME")]
    [Arguments("${HOME")]
    [Arguments("$")]
    public async Task TryExpand_NotAReference_IsLeftAsItIs(string text)
    {
        // Act
        var ok = McpVariables.TryExpand(text, Lookup, out var result, out _);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(result).IsEqualTo(text);
    }

    [Test]
    public async Task TryExpand_UnsetWithoutDefault_NamesTheVariable()
    {
        // Act
        var ok = McpVariables.TryExpand("x ${HOME} ${NOPE} ${ALSO}", Lookup, out _, out var missing);

        // Assert
        await Assert.That(ok).IsFalse();
        await Assert.That(missing).IsEqualTo("NOPE");
    }

    [Test]
    public async Task TryExpand_TheValueOfAVariable_IsNotExpandedAgain()
    {
        // Act
        var ok = McpVariables.TryExpand("${A}", name => name == "A" ? "${B}" : "boom", out var result, out _);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(result).IsEqualTo("${B}");
    }

    private static string? Lookup(string name)
    {
        return Environment.GetValueOrDefault(name);
    }
}
