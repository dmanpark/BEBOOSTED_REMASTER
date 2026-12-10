using Avalonia.Input;

namespace BeBoosted.Desktop.Controls;

/// <summary>
/// Drag-and-drop payloads for reordering on the project page: a section in the rail, and an item
/// in a Tracker. Each has a format of its own, so the rail never takes an item and the Tracker
/// never takes a section, and neither is mistaken for a task or a deadline.
/// </summary>
public static class SectionDragData
{
    public static readonly DataFormat<string> SectionFormat =
        DataFormat.CreateStringApplicationFormat("beboosted-section");

    public static readonly DataFormat<string> ItemFormat =
        DataFormat.CreateStringApplicationFormat("beboosted-section-item");

    public static string Serialize(Guid id) => id.ToString("D");

    public static bool TryParse(string? text, out Guid id) => Guid.TryParseExact(text, "D", out id);
}
