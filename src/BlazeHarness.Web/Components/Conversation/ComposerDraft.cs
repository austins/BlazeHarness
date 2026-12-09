namespace BlazeHarness.Web.Components.Conversation;

/// <summary>
/// A draft message and its attached files returned to the composer after a reply stops or a send fails.
/// </summary>
/// <param name="Text">The message text, which may be empty when files are attached.</param>
/// <param name="Files">The attached files belonging to this message.</param>
public sealed record ComposerDraft(string Text, IReadOnlyList<PendingFile> Files);
