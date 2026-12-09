using Microsoft.JSInterop;

namespace BlazeHarness.Web.Scripts;

/// <summary>
/// Typed access to the changes panel helpers in <c>ui.js</c>.
/// </summary>
/// <param name="js">The runtime of the circuit the page belongs to.</param>
internal sealed class ChangesScripts(IJSRuntime js) : ScriptInterop(js)
{
    /// <summary>
    /// Scroll the diff back to its top.
    /// </summary>
    /// <returns>A task that completes when the diff has scrolled.</returns>
    public ValueTask ResetScrollAsync()
    {
        return InvokeVoidAsync("bhChanges.resetScroll");
    }

    /// <summary>
    /// Scroll the virtualized file list so the selected row is brought into view, and move focus to it when keyboard navigation requested it.
    /// </summary>
    /// <param name="rowIndex">The zero-based index of the selected row in the flattened row list.</param>
    /// <param name="itemSize">The nominal height of one row in pixels.</param>
    /// <returns>A task that completes when the scroll has run.</returns>
    public ValueTask ScrollToRowAsync(int rowIndex, float itemSize)
    {
        return InvokeVoidAsync("bhChanges.scrollToRow", rowIndex, itemSize);
    }
}
