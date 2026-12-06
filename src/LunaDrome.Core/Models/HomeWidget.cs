namespace LunaDrome.Core.Models;

/// <summary>One widget on the Home board (Preferences.HomeWidgets, in board order).</summary>
public class HomeWidget
{
    /// <summary>This placement (a widget type can be on the board more than once).</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>The widget's kind, a key of the app's widget catalog ("greeting", "clock", ...).</summary>
    public string Type { get; set; } = "";

    /// <summary>Half width: sits beside the next half-width widget (full width on phones).</summary>
    public bool Half { get; set; }

    /// <summary>Per-widget choices, e.g. the pinned playlist's id or the note's text.</summary>
    public Dictionary<string, string> Settings { get; set; } = new();
}
