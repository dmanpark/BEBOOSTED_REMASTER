using System.Collections.ObjectModel;
using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A Log section in the project page's center (spec "Sections", Log view; frame D2): a mono
/// summary line under the header, <c>LATEST 28 kg · BEST 31 kg</c>, then an Add entry row
/// prefilled with today's date, then the entries newest first, each with its date in mono, the
/// title, the result in mono and the note on a second line. The summary is the latest and the
/// best result only (owner decision "Log summary"): no trend, delta or streak. A row's menu edits
/// the entry in place (one row at a time) or deletes it after asking. Every write goes
/// through the guard and announces once; the page's refresh comes back through <see cref="Reload"/>.
/// </summary>
public sealed partial class LogSectionViewModel : GuardedViewModelBase
{
    private readonly SectionService _sections;
    private readonly IClock _clock;
    private readonly Action _announce;
    private readonly Action<ConfirmationPrompt, Action> _ask;

    /// <summary>The entry whose row is in edit mode; it outlives the reloads its own saves cause.</summary>
    private LogEntryId? _editingId;

    /// <summary>
    /// True while the edited row's own field save runs: its reload puts the fields back from the
    /// store (a refused value goes back to the stored one). Any other reload keeps what was typed.
    /// </summary>
    private bool _savingEditField;

    internal LogSectionViewModel(
        ProjectSection section,
        SectionService sections,
        IClock clock,
        INoticeSink notices,
        Action announce,
        Action<ConfirmationPrompt, Action> ask)
        : base(notices)
    {
        _sections = sections;
        _clock = clock;
        _announce = announce;
        _ask = ask;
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
        var placeholder = ResultPlaceholder;
        var rows = entries
            .Select(entry => new LogEntryRowViewModel(this, entry, unit, placeholder, today))
            .ToList();
        SummaryText = SummaryTextFor(LogSummary.For(entries, Section.HigherIsBetter), unit);

        // The row in edit mode stays in edit mode; an entry that has gone takes its edit mode with
        // it. Its own field saves put the stored values back; any other refresh (a write from
        // outside the Log) keeps what was typed and not yet saved, as the Writing editor keeps its draft.
        var typing = _savingEditField ? null : EditingRow;
        EditingRow = rows.FirstOrDefault(row => row.Id == _editingId);
        _editingId = EditingRow?.Id;
        if (EditingRow is { } editing)
        {
            editing.BeginEditing();
            if (typing is not null)
            {
                editing.KeepTyped(typing);
                EditKept?.Invoke(editing);
            }
        }

        // One Reset per reload, not a Remove and an Add per entry.
        Entries.Clear();
        foreach (var row in rows)
        {
            Entries.Add(row);
        }
    }

    // ---- editing and deleting an entry (F4) ----------------------------------------------------

    /// <summary>The confirmation card's button for deleting an entry.</summary>
    public const string DeleteEntryConfirmLabel = "Delete";

    /// <summary>The spec Copy table's "Delete a Log entry" sentence.</summary>
    public static string DeleteEntryText(string title) => $"Delete '{title}'? Nothing else is deleted.";

    /// <summary>The row in edit mode, or null while every row shows its entry.</summary>
    public LogEntryRowViewModel? EditingRow { get; private set; }

    /// <summary>Raised when the menu's Edit has put a row in edit mode: the view puts focus in its title.</summary>
    public event Action<LogEntryRowViewModel>? EditBegun;

    /// <summary>
    /// Raised when a refresh from outside the Log has rebuilt the row in edit mode with what was
    /// typed, before the rebuilt rows replace the old ones: the view puts focus back in the field
    /// that had it.
    /// </summary>
    public event Action<LogEntryRowViewModel>? EditKept;

    /// <summary>
    /// The row menu's Delete: asks on the page's confirmation card, and confirming deletes only
    /// that entry. LATEST and BEST come back with the reload. Keep writes nothing.
    /// </summary>
    internal void RequestDelete(LogEntryRowViewModel row)
    {
        var id = row.Id;
        _ask(
            new ConfirmationPrompt(DeleteEntryText(row.Title), DeleteEntryConfirmLabel, IsTaskDeletion: false),
            () => TryMutate(() => _sections.DeleteLogEntry(id), refresh: _announce));
    }

    /// <summary>
    /// The row menu's Edit: turns the row into its fields. Only one row edits at a time, so the
    /// row already editing commits first; when that commit is refused it stays in edit mode and
    /// the notice says why.
    /// </summary>
    internal void BeginEdit(LogEntryRowViewModel row)
    {
        var id = row.Id;
        if (EditingRow is { } current && (current.Id == id || !CommitPending()))
        {
            return;
        }

        if (EditingRow is { } stillEditing)
        {
            stillEditing.IsEditing = false;
        }

        // A commit just made reloaded the rows: the one asked for is found again by its entry.
        EditingRow = Entries.FirstOrDefault(entry => entry.Id == id);
        _editingId = EditingRow?.Id;
        if (EditingRow is { } editing)
        {
            editing.BeginEditing();
            EditBegun?.Invoke(editing);
        }
    }

    /// <summary>
    /// Escape in the row: commits what was typed, as clicking away would, and returns the row to
    /// display. A refused commit keeps the row in edit mode; the notice says why.
    /// </summary>
    public bool FinishEdit()
    {
        if (!CommitPending())
        {
            return false;
        }

        if (EditingRow is { } row)
        {
            row.IsEditing = false;
        }

        EditingRow = null;
        _editingId = null;
        return true;
    }

    /// <summary>
    /// Commits the title, the result and the note, each as clicking away would (one reload and one
    /// announcement per change, none when nothing changed). A save reloads the rows with the
    /// stored values, so what was typed in the other fields is held and set again before each
    /// commit. Returns false when a commit was refused.
    /// </summary>
    public bool CommitPending()
    {
        if (EditingRow is not { } row)
        {
            return true;
        }

        var result = row.EditResult;
        var note = row.EditNote;
        var titleSaved = CommitEditTitle();
        if (EditingRow is { } afterTitle)
        {
            afterTitle.EditResult = result;
            afterTitle.EditNote = note;
        }

        var resultSaved = CommitEditResult();
        if (EditingRow is { } afterResult)
        {
            afterResult.EditNote = note;
        }

        var noteSaved = CommitEditNote();
        return titleSaved && resultSaved && noteSaved;
    }

    /// <summary>Saves the edited title when it changed. A blank one is refused and put back from the store.</summary>
    public bool CommitEditTitle()
    {
        if (EditingRow is not { } row || row.EditTitle.Trim() == row.Entry.Title)
        {
            return true;
        }

        var entry = row.Entry;
        var title = row.EditTitle;
        return SaveEditField(() => _sections.UpdateLogEntry(entry.Id, entry.LoggedOn, title, entry.Result, entry.Note));
    }

    /// <summary>
    /// Saves the edited result when the number changed; empty clears it. Text that isn't a number
    /// is refused (<c>Enter a number.</c>) and put back from the store.
    /// </summary>
    public bool CommitEditResult()
    {
        if (EditingRow is not { } row)
        {
            return true;
        }

        var entry = row.Entry;
        var text = row.EditResult.Trim();
        double? result = null;
        var parsed = true;
        if (text.Length > 0)
        {
            parsed = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value);
            result = value;
        }

        if (parsed && result == entry.Result)
        {
            row.EditResult = LogEntryRowViewModel.EditResultFor(entry.Result);
            return true;
        }

        return SaveEditField(() =>
        {
            if (!parsed)
            {
                throw new DomainException(ItemPanelViewModel.NotANumberText);
            }

            _sections.UpdateLogEntry(entry.Id, entry.LoggedOn, entry.Title, result, entry.Note);
        });
    }

    /// <summary>Saves the edited note when it changed; blank clears it.</summary>
    public bool CommitEditNote()
    {
        if (EditingRow is not { } row)
        {
            return true;
        }

        var entry = row.Entry;
        var note = row.EditNote.Trim();
        if (note == (entry.Note ?? string.Empty))
        {
            return true;
        }

        return SaveEditField(() => _sections.UpdateLogEntry(
            entry.Id, entry.LoggedOn, entry.Title, entry.Result, note.Length == 0 ? null : note));
    }

    /// <summary>
    /// The date picked in the edited row's picker, saved at once when it changed. What was typed
    /// in the other fields and not yet committed stays in them.
    /// </summary>
    public bool SetEditDate(DateOnly date)
    {
        if (EditingRow is not { } row || date == row.Entry.LoggedOn)
        {
            return true;
        }

        var entry = row.Entry;
        var (title, result, note) = (row.EditTitle, row.EditResult, row.EditNote);
        var saved = SaveEditField(() => _sections.UpdateLogEntry(entry.Id, date, entry.Title, entry.Result, entry.Note));
        if (EditingRow is { } reloaded)
        {
            reloaded.EditTitle = title;
            reloaded.EditResult = result;
            reloaded.EditNote = note;
        }

        return saved;
    }

    /// <summary>
    /// One of the edited row's own saves, through the guard with one reload and one announcement.
    /// Its reload puts the stored values back in the fields (see <see cref="Load"/>).
    /// </summary>
    private bool SaveEditField(Action save)
    {
        _savingEditField = true;
        try
        {
            return TryMutate(save, refresh: _announce);
        }
        finally
        {
            _savingEditField = false;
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

/// <summary>One entry of a Log, as its row shows it, and its fields while the row is in edit mode.</summary>
public sealed partial class LogEntryRowViewModel(
    LogSectionViewModel owner, LogEntry entry, string? unit, string resultPlaceholder, DateOnly today) : ViewModelBase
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

    /// <summary>Whether the row shows its fields (<c>Entry date</c>, <c>Entry title</c>, <c>Result</c>, <c>Entry note</c>).</summary>
    [ObservableProperty]
    public partial bool IsEditing { get; internal set; }

    [ObservableProperty]
    public partial string EditTitle { get; set; } = string.Empty;

    /// <summary>The result as typed, shown round-trip so a commit of the shown text changes nothing.</summary>
    [ObservableProperty]
    public partial string EditResult { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditNote { get; set; } = string.Empty;

    /// <summary>The edited row's date in mono; a picked date saves at once, so it is the stored one.</summary>
    public string EditDateText => DateText;

    public string EditDateName => $"Entry date {EditDateText}";

    /// <summary>The date picker opens on the entry's date.</summary>
    public DateTimeOffset PickerDate => new(Entry.LoggedOn.ToDateTime(TimeOnly.MinValue));

    /// <summary>The edited result's placeholder, as the Add row's: the unit, else the label, else <c>Result</c>.</summary>
    public string ResultPlaceholder => resultPlaceholder;

    public string EditName => $"Edit entry {Title}";

    public string DeleteName => $"Delete entry {Title}";

    public static string EditResultFor(double? result)
        => result is { } value ? value.ToString("R", CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>Puts the row in edit mode with the stored values in its fields.</summary>
    internal void BeginEditing()
    {
        EditTitle = Entry.Title;
        EditResult = EditResultFor(Entry.Result);
        EditNote = Entry.Note ?? string.Empty;
        IsEditing = true;
    }

    /// <summary>
    /// After <see cref="BeginEditing"/> on a rebuilt row: each field typed in on <paramref name="before"/>
    /// and not yet saved keeps what was typed; a field left as it was takes the value now stored.
    /// </summary>
    internal void KeepTyped(LogEntryRowViewModel before)
    {
        if (!string.Equals(before.EditTitle, before.Entry.Title, StringComparison.Ordinal))
        {
            EditTitle = before.EditTitle;
        }

        if (!string.Equals(before.EditResult, EditResultFor(before.Entry.Result), StringComparison.Ordinal))
        {
            EditResult = before.EditResult;
        }

        if (!string.Equals(before.EditNote, before.Entry.Note ?? string.Empty, StringComparison.Ordinal))
        {
            EditNote = before.EditNote;
        }
    }

    [RelayCommand]
    private void Edit() => owner.BeginEdit(this);

    [RelayCommand]
    private void RequestDelete() => owner.RequestDelete(this);
}
