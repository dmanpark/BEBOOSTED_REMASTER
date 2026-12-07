using System.Collections.ObjectModel;
using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A Log section in the project page's center (spec "Sections", Log view; frame D2): a mono
/// summary line under the header, <c>LATEST 28 kg · BEST 31 kg</c>, then an Add entry row
/// prefilled with today's date, then the entries newest first, each with its date in mono, the
/// title, the result in mono and the note on a second line. The summary is the latest and the
/// best result only (owner decision "Log summary"): no trend, delta or streak. Every write goes
/// through the guard and announces once; the page's refresh comes back through <see cref="Reload"/>.
/// </summary>
public sealed partial class LogSectionViewModel : GuardedViewModelBase
{
    private readonly SectionService _sections;
    private readonly IClock _clock;
    private readonly Action _announce;

    internal LogSectionViewModel(
        ProjectSection section, SectionService sections, IClock clock, INoticeSink notices, Action announce)
        : base(notices)
    {
        _sections = sections;
        _clock = clock;
        _announce = announce;
        Section = section;
        NewEntryDate = clock.Today;
        TryRead(Load, TrackerSectionViewModel.ReadFailedText);
    }

    public ProjectSection Section { get; private set; }

    public ProjectSectionId SectionId => Section.Id;

    public string Title => Section.Title;

    /// <summary>The mono kind label beside the title.</summary>
    public string KindLabel => "LOG";

    /// <summary>The entries, newest first.</summary>
    public ObservableCollection<LogEntryRowViewModel> Entries { get; } = [];

    /// <summary>The summary line in mono; empty when no entry has a result.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSummary))]
    public partial string SummaryText { get; private set; } = string.Empty;

    /// <summary>A Log with no results shows no summary line at all.</summary>
    public bool HasSummary => SummaryText.Length > 0;

    /// <summary>The result field's placeholder: the unit ("kg"), else the label ("Sharpe"), else <c>Result</c>.</summary>
    public string ResultPlaceholder => ResultPlaceholderFor(Section.ResultUnit, Section.NumberLabel);

    /// <summary>The Add entry row's date; today's until another is picked, and today's again after each add.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewEntryDateText))]
    [NotifyPropertyChangedFor(nameof(NewEntryDateName))]
    [NotifyPropertyChangedFor(nameof(PickerDate))]
    public partial DateOnly NewEntryDate { get; private set; }

    /// <summary>The row's date in mono, as the project header writes dates: <c>NOV 30</c>.</summary>
    public string NewEntryDateText => ProjectsViewModel.FormatTargetDate(NewEntryDate, _clock.Today);

    public string NewEntryDateName => $"Entry date {NewEntryDateText}";

    /// <summary>The date picker opens on the row's date.</summary>
    public DateTimeOffset PickerDate => new(NewEntryDate.ToDateTime(TimeOnly.MinValue));

    [ObservableProperty]
    public partial string NewEntryTitle { get; set; } = string.Empty;

    /// <summary>The result as typed; blank stores no result.</summary>
    [ObservableProperty]
    public partial string NewEntryResult { get; set; } = string.Empty;

    /// <summary>The optional note as typed; blank stores no note.</summary>
    [ObservableProperty]
    public partial string NewEntryNote { get; set; } = string.Empty;

    public void SetNewEntryDate(DateOnly date) => NewEntryDate = date;

    /// <summary>
    /// Adds the typed entry on the row's date, with its note (trimmed; blank stores none). A result
    /// that is not a number, or a refused title,
    /// keeps what was typed and writes nothing; the notice says why. A saved entry clears the row
    /// and puts its date back to today.
    /// </summary>
    public bool TryAddEntry()
    {
        var text = NewEntryResult.Trim();
        double? result = null;
        var parsed = true;
        if (text.Length > 0)
        {
            parsed = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value);
            result = value;
        }

        var date = NewEntryDate;
        var title = NewEntryTitle;
        var note = NewEntryNote.Trim() is { Length: > 0 } typedNote ? typedNote : null;
        if (!TryMutate(
                () =>
                {
                    if (!parsed)
                    {
                        throw new DomainException(ItemPanelViewModel.NotANumberText);
                    }

                    _sections.AddLogEntry(Section.Id, date, title, result, note);
                },
                refresh: _announce))
        {
            return false;
        }

        NewEntryTitle = string.Empty;
        NewEntryResult = string.Empty;
        NewEntryNote = string.Empty;
        NewEntryDate = _clock.Today;
        return true;
    }

    /// <summary>Takes the stored section and its entries afresh: the page's one refresh after a write.</summary>
    internal void Reload(ProjectSection section)
    {
        Section = section;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ResultPlaceholder));
        Load();
    }

    private void Load()
    {
        var entries = _sections.GetLogEntries(Section.Id);
        var unit = Section.ResultUnit;
        var today = _clock.Today;
        var rows = entries.Select(entry => new LogEntryRowViewModel(entry, unit, today)).ToList();
        SummaryText = SummaryTextFor(LogSummary.For(entries, Section.HigherIsBetter), unit);

        // One Reset per reload, not a Remove and an Add per entry.
        Entries.Clear();
        foreach (var row in rows)
        {
            Entries.Add(row);
        }
    }

    /// <summary>
    /// <c>LATEST 28 kg · BEST 31 kg</c>: mono labels in capitals, the unit as the owner typed it.
    /// Empty when no entry has a result.
    /// </summary>
    public static string SummaryTextFor(LogSummary summary, string? unit)
        => summary is { Latest: { } latest, Best: { } best }
            ? $"LATEST {ResultTextFor(latest, unit)} · BEST {ResultTextFor(best, unit)}"
            : string.Empty;

    /// <summary>A result in mono without trailing zeros, with the unit after a space; empty for none.</summary>
    public static string ResultTextFor(double? result, string? unit)
    {
        if (result is not { } value)
        {
            return string.Empty;
        }

        var number = value.ToString("0.###", CultureInfo.InvariantCulture);
        return unit is null ? number : $"{number} {unit}";
    }

    public static string ResultPlaceholderFor(string? unit, string? label) => unit ?? label ?? "Result";
}

/// <summary>One entry of a Log, as its row shows it.</summary>
public sealed class LogEntryRowViewModel(LogEntry entry, string? unit, DateOnly today) : ViewModelBase
{
    public LogEntry Entry { get; } = entry;

    public LogEntryId Id => Entry.Id;

    public string Title => Entry.Title;

    /// <summary>The entry's date in mono, as the project header writes dates: <c>NOV 26</c>.</summary>
    public string DateText => ProjectsViewModel.FormatTargetDate(Entry.LoggedOn, today);

    /// <summary>The result in mono with the section's unit, <c>28 kg</c>; empty when the entry has none.</summary>
    public string ResultText => LogSectionViewModel.ResultTextFor(Entry.Result, unit);

    public bool HasResult => Entry.Result is not null;

    public string Note => Entry.Note ?? string.Empty;

    public bool HasNote => Entry.Note is not null;
}
