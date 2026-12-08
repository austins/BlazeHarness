using BlazeHarness.Core.Sandbox;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Core.Tools.Shell;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Sandbox;

public sealed class SandboxPolicyTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-policy-");
    private readonly string _work;
    private readonly string _scratch;
    private readonly string _toolBin;

    public SandboxPolicyTests()
    {
        _work = Path.Combine(_temp.Root, "work");
        _scratch = Path.Combine(_temp.Root, "scratch");
        _toolBin = Path.Combine(_temp.Root, "tools", "bin");
        Directory.CreateDirectory(_work);
        Directory.CreateDirectory(_scratch);
        Directory.CreateDirectory(_toolBin);
    }

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Fact]
    public void Create_Writable_GivesTheWorkingFolderAndScratchWriteAccess()
    {
        // Act
        var policy = Create(ShellMode.Writable);

        // Assert
        policy.ReadWrite.Should().HaveCount(2).And.Contain(Canonical(_scratch)).And.Contain(Canonical(_work));
        policy.ReadOnly.Should().NotContain(Canonical(_work));
    }

    [Fact]
    public void Create_ReadOnly_OnlyLetsTheCommandReadTheWorkingFolder()
    {
        // Act
        var policy = Create(ShellMode.ReadOnly);

        // Assert
        policy.ReadWrite.Should().ContainSingle().Which.Should().Be(Canonical(_scratch));
        policy.ReadOnly.Should().Contain(Canonical(_work));
    }

    [Fact]
    public void Create_FoldersOnThePath_AreReadOnly()
    {
        // Act
        var policy = Create(ShellMode.Writable, host: new Dictionary<string, string> { ["PATH"] = _toolBin });

        // Assert
        policy.ReadOnly.Should().Contain(Canonical(_toolBin));
    }

    [Fact]
    public void Create_RelativeFolderOnThePath_IsNotMounted()
    {
        // Arrange
        const string Relative = ".";

        // Act
        var policy = Create(ShellMode.Writable, host: new Dictionary<string, string> { ["PATH"] = Relative });

        // Assert
        policy.ReadOnly.Should().NotContain(Canonical(Environment.CurrentDirectory));
    }

    [Fact]
    public void Create_HomeFolderOrItsParentOnThePath_IsNotMounted()
    {
        // Arrange
        var home = Directory.CreateDirectory(Path.Combine(_temp.Root, "users", "me")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(home, ".local", "bin")).FullName;
        var path = string.Join(Path.PathSeparator, home, Path.GetDirectoryName(home), bin);

        // Act
        var policy = Create(ShellMode.Writable, host: new Dictionary<string, string> { ["PATH"] = path, ["HOME"] = home });

        // Assert
        policy.ReadOnly.Should().Contain(Canonical(bin)).And.NotContain(Canonical(home)).And.NotContain(Canonical(Path.GetDirectoryName(home)!));
    }

    [Fact]
    public void Create_ApprovedReadFolders_AreReadOnly()
    {
        // Arrange
        var approved = Directory.CreateDirectory(Path.Combine(_temp.Root, "approved")).FullName;

        // Act
        var policy = Create(ShellMode.Writable, readFolders: [approved, Path.Combine(_temp.Root, "missing")]);

        // Assert
        policy.ReadOnly.Should().Contain(Canonical(approved)).And.NotContain(Path.Combine(_temp.Root, "missing"));
        policy.ReadWrite.Should().NotContain(Canonical(approved));
    }

    [Fact]
    public void Create_ProtectedFolderInsideAnApprovedReadFolder_IsDenied()
    {
        // Arrange
        var approved = Directory.CreateDirectory(Path.Combine(_temp.Root, "approved")).FullName;
        var keys = Directory.CreateDirectory(Path.Combine(approved, ".keys")).FullName;

        // Act
        var policy = Create(ShellMode.Writable, protectedFolders: [keys], readFolders: [approved]);

        // Assert
        policy.Denied.Should().ContainSingle().Which.Should().Be(Canonical(keys));
    }

    [Fact]
    public void Create_Environment_KeepsOnlyListedVariablesAndRedirectsHome()
    {
        // Arrange
        var host = new Dictionary<string, string>
        {
            ["PATH"] = _toolBin,
            ["LANG"] = "en_US.UTF-8",
            ["PROVIDER_API_KEY"] = "key-secret",
            ["SERVICE_TOKEN"] = "token-secret",
            ["HOME"] = "/home/someone",
        };

        // Act
        var policy = Create(ShellMode.Writable, host: host, command: "echo hi");

        // Assert
        policy.Environment.Should().NotContainKey("PROVIDER_API_KEY").And.NotContainKey("SERVICE_TOKEN");
        policy.Environment["PATH"].Should().Be(_toolBin);
        policy.Environment["LANG"].Should().Be("en_US.UTF-8");
        policy.Environment["HOME"].Should().Be(Path.Combine(Canonical(_scratch), "home"));
        policy.Environment["TMPDIR"].Should().Be(Path.Combine(Canonical(_scratch), "tmp"));
        policy.Environment[SandboxPolicy.CommandVariable].Should().Be("echo hi");
    }

    [Fact]
    public void Create_WindowsEnvironment_KeepsSystemVariablesAndRedirectsProfile()
    {
        // Arrange
        var host = new Dictionary<string, string> { ["SystemRoot"] = @"C:\Windows", ["USERPROFILE"] = @"C:\Users\someone", ["AWS_SECRET_ACCESS_KEY"] = "x" };

        // Act
        var policy = Create(ShellMode.Writable, SandboxPlatform.Windows, host);

        // Assert
        policy.Environment["SystemRoot"].Should().Be(@"C:\Windows");
        policy.Environment["USERPROFILE"].Should().Be(Path.Combine(Canonical(_scratch), "home"));
        policy.Environment.Should().NotContainKey("AWS_SECRET_ACCESS_KEY");
    }

    [Fact]
    public void Create_ProtectedFolderInsideTheWorkingFolder_IsDenied()
    {
        // Arrange
        var inside = Directory.CreateDirectory(Path.Combine(_work, ".keys")).FullName;
        var elsewhere = Directory.CreateDirectory(Path.Combine(_temp.Root, "other-keys")).FullName;

        // Act
        var policy = Create(ShellMode.Writable, protectedFolders: [inside, elsewhere, Path.Combine(_work, "missing")]);

        // Assert
        policy.Denied.Should().ContainSingle().Which.Should().Be(Canonical(inside));
    }

    [Fact]
    public void Create_ProtectedFileInsideTheWorkingFolder_IsDenied()
    {
        // Arrange
        var file = Path.Combine(_work, ".netrc");
        File.WriteAllText(file, "machine x");

        // Act
        var policy = Create(ShellMode.Writable, protectedFolders: [file]);

        // Assert
        policy.Denied.Should().ContainSingle().Which.Should().Be(Canonical(file));
    }

    [Fact]
    public void Create_RefusedFiles_AreDeniedWhenTheyAreInsideAFolderTheCommandReaches()
    {
        // Arrange
        var inside = Path.Combine(_work, ".env");
        File.WriteAllText(inside, "x");
        var outside = Path.Combine(_temp.Root, "other.env");
        File.WriteAllText(outside, "x");

        // Act
        var policy = Create(ShellMode.Writable, refused: [inside, outside, Path.Combine(_work, "missing.env")]);

        // Assert
        policy.Denied.Should().ContainSingle().Which.Should().Be(Canonical(inside));
    }

    [Theory(Skip = SymlinkSupport.Reason, SkipUnless = nameof(SymlinkSupport.CanCreate), SkipType = typeof(SymlinkSupport))]
    [InlineData(false)]
    [InlineData(true)]
    public void Create_DeniedFileThroughALink_IsDenied(bool refused)
    {
        // Arrange
        var file = Path.Combine(_work, ".env");
        File.WriteAllText(file, "x");
        var alias = Path.Combine(_temp.Root, "alias");
        Directory.CreateSymbolicLink(alias, _work);
        var aliasedFile = Path.Combine(alias, ".env");

        // Act
        var policy = refused
            ? Create(ShellMode.Writable, refused: [aliasedFile])
            : Create(ShellMode.Writable, protectedFolders: [aliasedFile]);

        // Assert
        policy.Denied.Should().ContainSingle().Which.Should().Be(Canonical(file));
    }

    [Fact]
    public void Create_PosixCommandLine_QuotesTheShellPathAndReadsTheCommandFromTheEnvironment()
    {
        // Act
        var policy = Create(ShellMode.Writable, shell: new ShellInfo("bash", "/opt/it's/bash", IsPowerShell: false));

        // Assert
        policy.CommandLine.Should().Be("'/opt/it'\\''s/bash' -c 'eval \"$BLAZEHARNESS_COMMAND\"'");
    }

    [Fact]
    public void Create_WindowsCommandLine_RunsPowerShellOnTheCommandFromTheEnvironment()
    {
        // Act
        var policy = Create(ShellMode.Writable, SandboxPlatform.Windows, shell: new ShellInfo("pwsh", @"C:\Program Files\PowerShell\7\pwsh.exe", IsPowerShell: true));

        // Assert
        policy.CommandLine.Should().Be("\"C:\\Program Files\\PowerShell\\7\\pwsh.exe\" -NoLogo -NoProfile -NonInteractive -Command Invoke-Expression $env:BLAZEHARNESS_COMMAND");
    }

    private static string Canonical(string path)
    {
        return RootedPath.CanonicalRoot(path);
    }

    private SandboxPolicy Create(
        ShellMode mode,
        SandboxPlatform platform = SandboxPlatform.Linux,
        IReadOnlyDictionary<string, string>? host = null,
        IEnumerable<string>? protectedFolders = null,
        string command = "true",
        ShellInfo? shell = null,
        IReadOnlyList<string>? readFolders = null,
        IReadOnlyList<string>? refused = null)
    {
        var launch = new ShellLaunch(shell ?? new ShellInfo("sh", "/bin/sh", IsPowerShell: false), command, _work, mode, _scratch, TimeSpan.FromSeconds(10), readFolders, refused);
        return SandboxPolicy.Create(launch, platform, host ?? new Dictionary<string, string>(), protectedFolders ?? []);
    }
}
