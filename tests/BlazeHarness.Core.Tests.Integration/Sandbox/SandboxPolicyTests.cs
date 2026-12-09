using BlazeHarness.Core.Sandbox;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Core.Tools.Shell;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Sandbox;

internal sealed class SandboxPolicyTests : IDisposable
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

    [Test]
    public async Task Create_Writable_GivesTheWorkingFolderAndScratchWriteAccess()
    {
        // Act
        var policy = Create(ShellMode.Writable);

        // Assert
        await Assert.That(policy.ReadWrite).Count().IsEqualTo(2).And.Contains(Canonical(_scratch)).And.Contains(Canonical(_work));
        await Assert.That(policy.ReadOnly).DoesNotContain(Canonical(_work));
    }

    [Test]
    public async Task Create_ReadOnly_OnlyLetsTheCommandReadTheWorkingFolder()
    {
        // Act
        var policy = Create(ShellMode.ReadOnly);

        // Assert
        await Assert.That(policy.ReadWrite).HasSingleItem();
        await Assert.That(policy.ReadWrite.Single()).IsEqualTo(Canonical(_scratch));
        await Assert.That(policy.ReadOnly).Contains(Canonical(_work));
    }

    [Test]
    public async Task Create_FoldersOnThePath_AreReadOnly()
    {
        // Act
        var policy = Create(ShellMode.Writable, host: new Dictionary<string, string> { ["PATH"] = _toolBin });

        // Assert
        await Assert.That(policy.ReadOnly).Contains(Canonical(_toolBin));
    }

    [Test]
    public async Task Create_RelativeFolderOnThePath_IsNotMounted()
    {
        // Arrange
        const string Relative = ".";

        // Act
        var policy = Create(ShellMode.Writable, host: new Dictionary<string, string> { ["PATH"] = Relative });

        // Assert
        await Assert.That(policy.ReadOnly).DoesNotContain(Canonical(Environment.CurrentDirectory));
    }

    [Test]
    public async Task Create_HomeFolderOrItsParentOnThePath_IsNotMounted()
    {
        // Arrange
        var home = Directory.CreateDirectory(Path.Combine(_temp.Root, "users", "me")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(home, ".local", "bin")).FullName;
        var path = string.Join(Path.PathSeparator, home, Path.GetDirectoryName(home), bin);

        // Act
        var policy = Create(ShellMode.Writable, host: new Dictionary<string, string> { ["PATH"] = path, ["HOME"] = home });

        // Assert
        await Assert.That(policy.ReadOnly).Contains(Canonical(bin)).And.DoesNotContain(Canonical(home)).And.DoesNotContain(Canonical(Path.GetDirectoryName(home)!));
    }

    [Test]
    public async Task Create_ApprovedReadFolders_AreReadOnly()
    {
        // Arrange
        var approved = Directory.CreateDirectory(Path.Combine(_temp.Root, "approved")).FullName;

        // Act
        var policy = Create(ShellMode.Writable, readFolders: [approved, Path.Combine(_temp.Root, "missing")]);

        // Assert
        await Assert.That(policy.ReadOnly).Contains(Canonical(approved)).And.DoesNotContain(Path.Combine(_temp.Root, "missing"));
        await Assert.That(policy.ReadWrite).DoesNotContain(Canonical(approved));
    }

    [Test]
    public async Task Create_ProtectedFolderInsideAnApprovedReadFolder_IsDenied()
    {
        // Arrange
        var approved = Directory.CreateDirectory(Path.Combine(_temp.Root, "approved")).FullName;
        var keys = Directory.CreateDirectory(Path.Combine(approved, ".keys")).FullName;

        // Act
        var policy = Create(ShellMode.Writable, protectedFolders: [keys], readFolders: [approved]);

        // Assert
        await Assert.That(policy.Denied).HasSingleItem();
        await Assert.That(policy.Denied.Single()).IsEqualTo(Canonical(keys));
    }

    [Test]
    public async Task Create_Environment_KeepsOnlyListedVariablesAndRedirectsHome()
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
        await Assert.That(policy.Environment).DoesNotContainKey("PROVIDER_API_KEY").And.DoesNotContainKey("SERVICE_TOKEN");
        await Assert.That(policy.Environment["PATH"]).IsEqualTo(_toolBin);
        await Assert.That(policy.Environment["LANG"]).IsEqualTo("en_US.UTF-8");
        await Assert.That(policy.Environment["HOME"]).IsEqualTo(Path.Combine(Canonical(_scratch), "home"));
        await Assert.That(policy.Environment["TMPDIR"]).IsEqualTo(Path.Combine(Canonical(_scratch), "tmp"));
        await Assert.That(policy.Environment[SandboxPolicy.CommandVariable]).IsEqualTo("echo hi");
    }

    [Test]
    public async Task Create_WindowsEnvironment_KeepsSystemVariablesAndRedirectsProfile()
    {
        // Arrange
        var host = new Dictionary<string, string> { ["SystemRoot"] = @"C:\Windows", ["USERPROFILE"] = @"C:\Users\someone", ["AWS_SECRET_ACCESS_KEY"] = "x" };

        // Act
        var policy = Create(ShellMode.Writable, SandboxPlatform.Windows, host);

        // Assert
        await Assert.That(policy.Environment["SystemRoot"]).IsEqualTo(@"C:\Windows");
        await Assert.That(policy.Environment["USERPROFILE"]).IsEqualTo(Path.Combine(Canonical(_scratch), "home"));
        await Assert.That(policy.Environment).DoesNotContainKey("AWS_SECRET_ACCESS_KEY");
    }

    [Test]
    public async Task Create_ProtectedFolderInsideTheWorkingFolder_IsDenied()
    {
        // Arrange
        var inside = Directory.CreateDirectory(Path.Combine(_work, ".keys")).FullName;
        var elsewhere = Directory.CreateDirectory(Path.Combine(_temp.Root, "other-keys")).FullName;

        // Act
        var policy = Create(ShellMode.Writable, protectedFolders: [inside, elsewhere, Path.Combine(_work, "missing")]);

        // Assert
        await Assert.That(policy.Denied).HasSingleItem();
        await Assert.That(policy.Denied.Single()).IsEqualTo(Canonical(inside));
    }

    [Test]
    public async Task Create_ProtectedFileInsideTheWorkingFolder_IsDenied(CancellationToken cancellationToken)
    {
        // Arrange
        var file = Path.Combine(_work, ".netrc");
        await File.WriteAllTextAsync(file, "machine x", cancellationToken);

        // Act
        var policy = Create(ShellMode.Writable, protectedFolders: [file]);

        // Assert
        await Assert.That(policy.Denied).HasSingleItem();
        await Assert.That(policy.Denied.Single()).IsEqualTo(Canonical(file));
    }

    [Test]
    public async Task Create_RefusedFiles_AreDeniedWhenTheyAreInsideAFolderTheCommandReaches(CancellationToken cancellationToken)
    {
        // Arrange
        var inside = Path.Combine(_work, ".env");
        await File.WriteAllTextAsync(inside, "x", cancellationToken);
        var outside = Path.Combine(_temp.Root, "other.env");
        await File.WriteAllTextAsync(outside, "x", cancellationToken);

        // Act
        var policy = Create(ShellMode.Writable, refused: [inside, outside, Path.Combine(_work, "missing.env")]);

        // Assert
        await Assert.That(policy.Denied).HasSingleItem();
        await Assert.That(policy.Denied.Single()).IsEqualTo(Canonical(inside));
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Create_DeniedFileThroughALink_IsDenied(bool refused, CancellationToken cancellationToken)
    {
        // Arrange
        var file = Path.Combine(_work, ".env");
        await File.WriteAllTextAsync(file, "x", cancellationToken);
        var alias = Path.Combine(_temp.Root, "alias");
        Directory.CreateSymbolicLink(alias, _work);
        var aliasedFile = Path.Combine(alias, ".env");

        // Act
        var policy = refused
            ? Create(ShellMode.Writable, refused: [aliasedFile])
            : Create(ShellMode.Writable, protectedFolders: [aliasedFile]);

        // Assert
        await Assert.That(policy.Denied).HasSingleItem();
        await Assert.That(policy.Denied.Single()).IsEqualTo(Canonical(file));
    }

    [Test]
    public async Task Create_PosixCommandLine_QuotesTheShellPathAndReadsTheCommandFromTheEnvironment()
    {
        // Act
        var policy = Create(ShellMode.Writable, shell: new ShellInfo("bash", "/opt/it's/bash", IsPowerShell: false));

        // Assert
        await Assert.That(policy.CommandLine).IsEqualTo("'/opt/it'\\''s/bash' -c 'eval \"$BLAZEHARNESS_COMMAND\"'");
    }

    [Test]
    public async Task Create_WindowsCommandLine_RunsPowerShellOnTheCommandFromTheEnvironment()
    {
        // Act
        var policy = Create(ShellMode.Writable, SandboxPlatform.Windows, shell: new ShellInfo("pwsh", @"C:\Program Files\PowerShell\7\pwsh.exe", IsPowerShell: true));

        // Assert
        await Assert.That(policy.CommandLine).IsEqualTo("\"C:\\Program Files\\PowerShell\\7\\pwsh.exe\" -NoLogo -NoProfile -NonInteractive -Command Invoke-Expression $env:BLAZEHARNESS_COMMAND");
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
