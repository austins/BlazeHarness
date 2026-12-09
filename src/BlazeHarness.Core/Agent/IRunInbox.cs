namespace BlazeHarness.Core.Agent;

/// <summary>
/// Hands the agent loop messages the user wrote while the reply was running.
/// </summary>
internal interface IRunInbox
{
    /// <summary>
    /// Raised when a <see cref="QueueMode.Steer"/> message is queued, so a running foreground shell command can move to the background.
    /// </summary>
    public event Action? SteerQueued;

    /// <summary>
    /// Gets a value indicating whether a <see cref="QueueMode.Steer"/> message is waiting.
    /// </summary>
    public bool HasPendingSteer => false;

    /// <summary>
    /// Take what is waiting, so it is not offered again.
    /// </summary>
    /// <param name="replyEnded">True when the model has finished its reply, which takes every message; false between two steps, which takes only <see cref="QueueMode.Steer"/> messages.</param>
    /// <returns>The messages taken merged into one, or null when there are none.</returns>
    public InboxMessage? TakeMessages(bool replyEnded);
}
