namespace BlazeHarness.Core.Git;

/// <summary>
/// Runs the git program.
/// </summary>
internal interface IGitRunner
{
    /// <summary>
    /// Run git with some arguments.
    /// </summary>
    /// <param name="workingDirectory">The folder to run in.</param>
    /// <param name="arguments">The arguments after <c>git</c>.</param>
    /// <param name="cancellationToken">A token that stops the run.</param>
    /// <param name="timeout">How long git may take, or null for the default of 20 seconds.</param>
    /// <param name="maxOutputBytes">How many bytes of output to keep, or null for the default of 4 MiB.</param>
    /// <returns>The result; <see cref="GitResult.Unavailable"/> when git is missing or took too long.</returns>
    public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken, TimeSpan? timeout = null, int? maxOutputBytes = null);
}
