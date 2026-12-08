using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Agent;

/// <summary>A tool whose behavior a test supplies, which records how many calls ran at the same time.</summary>
internal sealed class FakeTool : ITool
{
    private readonly Func<ToolArguments, CancellationToken, Task<ToolResult>> _run;
    private int _running;
    private int _maxConcurrent;

    public FakeTool(string name, bool isReadOnly, Func<ToolArguments, CancellationToken, Task<ToolResult>>? run = null, IReadOnlyList<string>? pathArguments = null)
    {
        PathArguments = pathArguments ?? [];
        Name = name;
        IsReadOnly = isReadOnly;
        _run = run ?? ((_, _) => Task.FromResult(ToolResult.Ok($"{name} done")));
    }

    public string Name { get; }

    public string Description => "A fake tool.";

    public string InputSchema => """{"type":"object","properties":{}}""";

    public bool IsReadOnly { get; }

    public IReadOnlyList<string> PathArguments { get; }

    public TimeSpan Timeout => TestTimeouts.Default;

    /// <summary>Gets the most calls that were running at once.</summary>
    public int MaxConcurrent => Volatile.Read(ref _maxConcurrent);

    /// <summary>Gets how many calls started.</summary>
    public int Started { get; private set; }

    public string Summarize(JsonElement arguments)
    {
        return $"fake {Name}";
    }

    public async Task<ToolResult> ExecuteAsync(ToolArguments arguments, ToolContext context, CancellationToken cancellationToken)
    {
        var now = Interlocked.Increment(ref _running);
        var seen = Volatile.Read(ref _maxConcurrent);
        while (now > seen)
        {
            var found = Interlocked.CompareExchange(ref _maxConcurrent, now, seen);
            if (found == seen)
            {
                break;
            }

            seen = found;
        }

        Started++;
        try
        {
            return await _run(arguments, cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }
    }
}
