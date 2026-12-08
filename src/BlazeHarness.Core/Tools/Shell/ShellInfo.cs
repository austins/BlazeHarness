namespace BlazeHarness.Core.Tools.Shell;

/// <summary>
/// The shell the <c>shell</c> tool runs commands in.
/// </summary>
/// <param name="Name">The name used in the tool description and the system prompt, such as <c>bash</c> or <c>pwsh</c>.</param>
/// <param name="Executable">The path or file name of the program to start.</param>
/// <param name="IsPowerShell">True when the shell is PowerShell, which takes different arguments than a POSIX shell.</param>
public sealed record ShellInfo(string Name, string Executable, bool IsPowerShell)
{
    private static readonly string[] PosixFallbacks = ["/bin/bash", "/usr/bin/bash", "/bin/sh"];

    /// <summary>
    /// Pick the shell for an operating system.
    /// </summary>
    /// <remarks>
    /// Windows prefers <c>pwsh</c>, then <c>powershell.exe</c>. It skips a <c>pwsh</c> under a <c>WindowsApps</c> folder, the
    /// Microsoft Store (MSIX) package and its execution alias, because the Windows sandbox can't reliably start a packaged app.
    /// Linux and macOS prefer the user's <c>SHELL</c> when it is bash, zsh or sh, then bash, then sh.
    /// </remarks>
    /// <param name="isWindows">True to pick a Windows shell.</param>
    /// <param name="shellVariable">The value of the <c>SHELL</c> environment variable, when there is one.</param>
    /// <param name="pathVariable">The value of the <c>PATH</c> environment variable, when there is one.</param>
    /// <returns>The shell, or null when none could be found.</returns>
    public static ShellInfo? Detect(bool isWindows, string? shellVariable, string? pathVariable)
    {
        if (isWindows)
        {
            if (FindAllOnPath("pwsh.exe", pathVariable).FirstOrDefault(path => !IsPackaged(path)) is { } pwsh)
            {
                return new ShellInfo("pwsh", pwsh, IsPowerShell: true);
            }

            return FindOnPath("powershell.exe", pathVariable) is { } legacy
                ? new ShellInfo("powershell", legacy, IsPowerShell: true)
                : null;
        }

        if (!string.IsNullOrWhiteSpace(shellVariable) && File.Exists(shellVariable))
        {
            var name = Path.GetFileName(shellVariable);
            if (name is "bash" or "zsh" or "sh")
            {
                return new ShellInfo(name, shellVariable, IsPowerShell: false);
            }
        }

        var fallback = PosixFallbacks.FirstOrDefault(File.Exists);
        return fallback is null ? null : new ShellInfo(Path.GetFileName(fallback), fallback, IsPowerShell: false);
    }

    /// <summary>
    /// Pick the shell for the current machine.
    /// </summary>
    /// <returns>The shell, or null when none could be found.</returns>
    public static ShellInfo? DetectCurrent()
    {
        return Detect(
            OperatingSystem.IsWindows(),
            Environment.GetEnvironmentVariable("SHELL"),
            Environment.GetEnvironmentVariable("PATH"));
    }

    /// <summary>
    /// Find an executable in the folders of a <c>PATH</c> value.
    /// </summary>
    /// <param name="fileName">The executable's file name, such as <c>git</c>.</param>
    /// <param name="pathVariable">The <c>PATH</c> value.</param>
    /// <returns>The full path of the first match, or null.</returns>
    public static string? FindOnPath(string fileName, string? pathVariable)
    {
        return FindAllOnPath(fileName, pathVariable).FirstOrDefault();
    }

    /// <summary>
    /// Get the arguments that make the shell run one command and exit.
    /// </summary>
    /// <param name="command">The command text.</param>
    /// <returns>The arguments, in order.</returns>
    public IReadOnlyList<string> ArgumentsFor(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return IsPowerShell ? ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", command] : ["-c", command];
    }

    private static IEnumerable<string> FindAllOnPath(string fileName, string? pathVariable)
    {
        return (pathVariable ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathFullyQualified)
            .Select(directory => Path.Combine(directory, fileName))
            .Where(File.Exists);
    }

    /// <summary>
    /// Tell whether a program is a Microsoft Store (MSIX) app or its execution alias.
    /// </summary>
    /// <remarks>Both live under a <c>WindowsApps</c> folder; MXC recognizes packaged apps the same way.</remarks>
    /// <param name="path">The program's full path.</param>
    /// <returns>True when a folder in the path is named <c>WindowsApps</c>.</returns>
    private static bool IsPackaged(string path)
    {
        return Path.GetDirectoryName(path)?
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
            .Contains("WindowsApps", StringComparer.OrdinalIgnoreCase) == true;
    }
}
