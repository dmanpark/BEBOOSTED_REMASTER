using BeBoosted.Domain;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One row of the task editor's Item picker: <c>None</c>, a heading (a section's title,
/// <c>DONE</c> or <c>DROPPED</c>) that cannot be chosen, or an item. Done and Dropped items are
/// dimmed. A Done item also names its section, since the sections mix under <c>DONE</c>.
/// </summary>
public sealed class ItemOptionViewModel
{
    private ItemOptionViewModel(SectionItemId? id, string text, bool isHeading, bool isDimmed, string? sectionName)
    {
        SectionName = sectionName;
        Id = id;
        Text = text;
        IsHeading = isHeading;
        IsDimmed = isDimmed;
    }

    /// <summary>The item, or null for <c>None</c> and for a heading.</summary>
    public SectionItemId? Id { get; }

    public string Text { get; }

    public bool IsHeading { get; }

    public bool IsSelectable => !IsHeading;

    public bool IsDimmed { get; }

    /// <summary>The item's section, shown after its title on a Done row; null elsewhere.</summary>
    public string? SectionName { get; }

    public bool HasSectionName => SectionName is not null;

    internal static ItemOptionViewModel NoItem() => new(null, "None", isHeading: false, isDimmed: false, null);

    internal static ItemOptionViewModel Heading(string text) => new(null, text, isHeading: true, isDimmed: false, null);

    internal static ItemOptionViewModel ForItem(SectionItemId id, string title, bool dimmed, string? sectionName = null)
        => new(id, title, isHeading: false, dimmed, sectionName);
}
