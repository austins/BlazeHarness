using System.Text.Json;

namespace BlazeHarness.Core.Tools;

/// <summary>
/// Implemented by a tool whose read-only status or path arguments depend on the call's arguments.
/// </summary>
internal interface ICallPermissions
{
    /// <summary>
    /// Tell whether a particular call does not change files, even when other calls of the tool do.
    /// </summary>
    /// <param name="arguments">The call arguments.</param>
    /// <returns>True when this call only reads.</returns>
    public bool IsReadOnlyCall(JsonElement arguments);

    /// <summary>
    /// Get the names of the path arguments this call uses, when some calls of the tool do not touch the filesystem.
    /// </summary>
    /// <param name="arguments">The call arguments.</param>
    /// <returns>The path argument names to check for this call.</returns>
    public IReadOnlyList<string> GetCallPathArguments(JsonElement arguments);
}
