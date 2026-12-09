using BlazeHarness.Core.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

/// <summary>A run inbox that hands out the messages a test scripts, one per call, and then nothing.</summary>
internal sealed class FakeRunInbox : IRunInbox
{
    private readonly Queue<string?> _answers;

    public FakeRunInbox(params string?[] answers)
    {
        _answers = new Queue<string?>(answers);
    }

    public event Action? SteerQueued
    {
        add => _ = value;
        remove => _ = value;
    }

    /// <summary>Gets how many times the runner asked for messages.</summary>
    public int Calls => Asked.Count;

    /// <summary>Gets, for each time the runner asked, whether the model had finished its reply.</summary>
    public List<bool> Asked { get; } = [];

    public InboxMessage? TakeMessages(bool replyEnded)
    {
        Asked.Add(replyEnded);
        return _answers.TryDequeue(out var answer) && !string.IsNullOrEmpty(answer)
            ? new InboxMessage(answer, [], new ChatMessage(ChatRole.User, answer))
            : null;
    }
}
