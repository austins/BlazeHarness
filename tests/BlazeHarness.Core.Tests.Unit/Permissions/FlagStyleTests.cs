using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Sandbox;

namespace BlazeHarness.Core.Tests.Unit.Permissions;

internal sealed class FlagStyleTests
{
    [Test]
    [Arguments("rm -rf build", true)]
    [Arguments("rm -fr build", true)]
    [Arguments("rm -r build", true)]
    [Arguments("rm --recursive build", true)]
    [Arguments("rm --rec build", true)]
    [Arguments("rm --recursive=yes build", true)]
    [Arguments("rm build", false)]
    [Arguments("rm --verbose build", false)]
    [Arguments("rm -v build", false)]
    public async Task Find_PosixFlags_MatchShortClustersAndLongOptions(string command, bool flagged)
    {
        // Arrange
        var sut = Load("""{ "programs": ["rm"], "flags": ["-r", "--recursive"] }""");

        // Act
        var match = sut.Find(command);

        // Assert
        await Assert.That(match is not null).IsEqualTo(flagged);
    }

    [Test]
    [Arguments("rd /s folder", true)]
    [Arguments("RD /S folder", true)]
    [Arguments("rd /s/q folder", true)]
    [Arguments("rd /q folder", false)]
    [Arguments("rd -s folder", false)]
    [Arguments("rd folder", false)]
    public async Task Find_WindowsFlags_AreSlashSeparated(string command, bool flagged)
    {
        // Arrange
        var sut = Load("""{ "programs": ["rd"], "flags": ["/s"], "flagStyle": "windows" }""");

        // Act
        var match = sut.Find(command);

        // Assert
        await Assert.That(match is not null).IsEqualTo(flagged);
    }

    [Test]
    [Arguments("remove-item x -Recurse", true)]
    [Arguments("remove-item x -recurse", true)]
    [Arguments("remove-item x -Rec", true)]
    [Arguments("remove-item x -Recurse:$true", true)]
    [Arguments("remove-item x --Recurse", false)]
    [Arguments("remove-item x -R", true)]
    [Arguments("remove-item x -Path y", false)]
    [Arguments("remove-item x", false)]
    public async Task Find_PowerShellFlags_MatchTheNameOrAnyStartOfIt(string command, bool flagged)
    {
        // Arrange
        var sut = Load("""{ "programs": ["remove-item"], "flags": ["-Recurse"], "flagStyle": "powershell" }""");

        // Act
        var match = sut.Find(command);

        // Assert
        await Assert.That(match is not null).IsEqualTo(flagged);
    }

    [Test]
    public async Task Find_NoFlagStyleGiven_UsesPosix()
    {
        // Arrange
        var sut = Load("""{ "programs": ["rd"], "flags": ["-s"] }""");

        // Act
        var posix = sut.Find("rd -s x");
        var windows = sut.Find("rd /s x");

        // Assert
        await Assert.That(posix).IsNotNull();
        await Assert.That(windows).IsNull();
    }

    private static ForbiddenCommands Load(string rule)
    {
        return ForbiddenCommands.FromJson($$"""{ "rules": [ {{rule[..^1]}}, "risk": "Risky." } ] }""", SandboxPlatform.Linux);
    }
}
