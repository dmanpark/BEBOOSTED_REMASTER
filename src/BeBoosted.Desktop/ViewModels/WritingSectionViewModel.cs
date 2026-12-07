using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A Writing section in the project page's center (spec "Sections", Writing view; frame D3): the
/// section's title, a mono <c>WRITING · EDITED NOV 28</c> line, and the section's Note in the
/// existing note reading surface, margin questions (F1) included. The reader is the Note's own
/// File's <see cref="FileDetailViewModel"/>, selected at the Note, so the reading, the pinned
/// passage, the questions and their cards are that surface's and nothing here rebuilds them.
/// When the Note was deleted elsewhere (its id cleared by the database) the section shows one
/// plain line instead. Edit / Done (E3) swaps the reader for a plain editor of the Note's text,
/// saved through <see cref="ProjectService.UpdateNote"/> only when it changed.
/// </summary>
public sealed partial class WritingSectionViewModel : GuardedViewModelBase
{
    /// <summary>The line a Writing section shows once its Note has been deleted.</summary>
    public const string NoteGoneText = "This section's note was deleted.";

    private readonly Func<ResourceId, Resource?> _findNote;
    private readonly Func<ResourceId, FileDetailViewModel?> _openReader;
    private readonly IClock _clock;
    private readonly ProjectService _projects;
    private readonly Action _announce;

    internal WritingSectionViewModel(
        ProjectSection section,
        Func<ResourceId, Resource?> findNote,
        Func<ResourceId, FileDetailViewModel?> openReader,
        ProjectService projects,
        Action announce,
        IClock clock,
        INoticeSink notices)
        : base(notices)
    {
        _findNote = findNote;
        _openReader = openReader;
        _projects = projects;
        _announce = announce;
        _clock = clock;
        Section = section;
        Read(rebuild: true);
    }

    public ProjectSection Section { get; private set; }

    public ProjectSectionId SectionId => Section.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleName))]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>The mono kind label.</summary>
    public string KindLabel => "WRITING";

    /// <summary>The Note's reading surface, or null while there is no Note to read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    [NotifyPropertyChangedFor(nameof(IsNoteGone))]
    [NotifyPropertyChangedFor(nameof(HasPlainLine))]
    [NotifyPropertyChangedFor(nameof(PlainLineText))]
    [NotifyPropertyChangedFor(nameof(IsReading))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial FileDetailViewModel? Reader { get; private set; }

    /// <summary>The last read of the section's Note failed; nothing is known about whether it still exists.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNoteGone))]
    [NotifyPropertyChangedFor(nameof(PlainLineText))]
    public partial bool IsReadFailed { get; private set; }

    public bool HasNote => Reader is not null;

    /// <summary>The Note was deleted: only when it was read and found gone, never after a failed read.</summary>
    public bool IsNoteGone => Reader is null && !IsReadFailed;

    /// <summary>A plain line stands in for the reader whenever there is no reader to show.</summary>
    public bool HasPlainLine => Reader is null;

    /// <summary>
    /// The plain line: the house read-failure sentence when the Note could not be read, otherwise
    /// <see cref="NoteGoneText"/>.
    /// </summary>
    public string PlainLineText => IsReadFailed ? TrackerSectionViewModel.ReadFailedText : NoteGoneText;

    /// <summary>The mono line under the title: <c>WRITING · EDITED NOV 28</c>, or <c>WRITING</c> alone without a Note.</summary>
    [ObservableProperty]
    public partial string MetaText { get; private set; } = "WRITING";

    // ---- editing (E3) ----------------------------------------------------------------------

    /// <summary>
    /// How often the view's timer asks for a save while there are unsaved changes. Not on every
    /// pause: each save re-indexes the Note and flags what was derived from it for review.
    /// </summary>
    public static readonly TimeSpan AutosaveInterval = TimeSpan.FromSeconds(30);

    /// <summary>The text as last read or saved: the editor is dirty while its text differs from this.</summary>
    private string _savedText = string.Empty;

    /// <summary>Editing mode: the plain editor stands in for the reader, its selection and Ask about this.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReading))]
    [NotifyPropertyChangedFor(nameof(ToggleText))]
    [NotifyPropertyChangedFor(nameof(ToggleName))]
    public partial bool IsEditing { get; private set; }

    /// <summary>The editor's text. A reload while editing leaves it as it is.</summary>
    [ObservableProperty]
    public partial string EditText { get; set; } = string.Empty;

    /// <summary>Reading mode: the reader shows (whenever there is a Note and it is not being edited).</summary>
    public bool IsReading => HasNote && !IsEditing;

    /// <summary>The Edit / Done toggle shows only while there is a Note to edit.</summary>
    public bool CanEdit => HasNote;

    /// <summary>The toggle's words (spec Copy table, "Writing edit toggle").</summary>
    public string ToggleText => IsEditing ? "Done" : "Edit";

    /// <summary>The toggle's accessible name: <c>Edit Story</c>, or <c>Done editing Story</c>.</summary>
    public string ToggleName => IsEditing ? $"Done editing {Title}" : $"Edit {Title}";

    /// <summary>Whether the editor holds text not yet saved.</summary>
    public bool IsDirty => IsEditing && !string.Equals(EditText, _savedText, StringComparison.Ordinal);

    /// <summary>Edit opens the editor on the Note's text; Done saves it (when changed) and goes back to reading.</summary>
    [RelayCommand]
    private void ToggleEditing()
    {
        if (IsEditing)
        {
            FinishEditing();
        }
        else
        {
            BeginEditing();
        }
    }

    private void BeginEditing()
    {
        if (!CanEdit || Section.NoteResourceId is not { } id)
        {
            return;
        }

        Resource? note = null;
        if (!TryRead(() => note = _findNote(id), TrackerSectionViewModel.ReadFailedText) || note is null)
        {
            return;
        }

        _savedText = note.Content ?? string.Empty;
        EditText = _savedText;
        IsEditing = true;
    }

    /// <summary>
    /// Done, or Escape in the editor: saves what was typed when it changed, then goes back to
    /// reading. A save that reports an error stays in editing mode with the text as typed (as the
    /// item panel stays open, C4b). Returns false when the save failed.
    /// </summary>
    public bool FinishEditing()
    {
        if (!IsEditing)
        {
            return true;
        }

        if (!SaveIfDirty())
        {
            return false;
        }

        IsEditing = false;
        _leaveFailed = false;
        return true;
    }

    /// <summary>
    /// A leave (the rail, another project, Back) was refused because its save failed, and nothing
    /// has been saved, finished or typed since (F3). Cleared by a successful save, Done and any edit.
    /// </summary>
    private bool _leaveFailed;

    partial void OnEditTextChanged(string value) => _leaveFailed = false;

    /// <summary>
    /// A leave's save (F3). Returns true when the page can be left. On a failed save,
    /// <paramref name="askToLeave"/> is true when an earlier leave had already failed with nothing
    /// saved, finished or typed since: the page then asks before discarding the edits.
    /// </summary>
    internal bool SaveToLeave(out bool askToLeave)
    {
        askToLeave = false;
        if (SaveIfDirty())
        {
            return true;
        }

        askToLeave = _leaveFailed;
        _leaveFailed = true;
        return false;
    }

    /// <summary>
    /// The leave prompt's Leave (F3): the unsaved text is dropped, with no write, and the section
    /// goes back to reading the stored Note.
    /// </summary>
    internal void DiscardEdits()
    {
        EditText = _savedText;
        IsEditing = false;
        _leaveFailed = false;
    }

    /// <summary>
    /// Saves the editor's text through <see cref="ProjectService.UpdateNote"/> when it differs from
    /// what was last saved, with one reload and one announcement; otherwise does nothing. Editing
    /// mode and the editor's text stay as they are (the editor losing focus, leaving the section or
    /// the page). Returns false when the save failed; the notice says why.
    /// </summary>
    public bool SaveIfDirty()
    {
        if (!IsDirty || Section.NoteResourceId is not { } id)
        {
            return true;
        }

        var text = EditText;
        return TryMutate(
            () =>
            {
                _projects.UpdateNote(id, text);
                _savedText = text;
                _leaveFailed = false;
            },
            refresh: _announce);
    }

    /// <summary>The view's timer, every <see cref="AutosaveInterval"/>: at most one save per dirty period.</summary>
    public void SaveOnTick() => SaveIfDirty();

    /// <summary>The page's refresh: the same Note keeps its reader (and a pinned passage); another, or none, replaces it.</summary>
    internal void Reload(ProjectSection section)
    {
        var rebuild = section.NoteResourceId != Section.NoteResourceId;
        Section = section;
        Read(rebuild);
    }

    /// <summary>
    /// Reads the Note, reporting a failure with the house read-failure sentence. A failed read
    /// keeps a reader already showing; with none, the plain line says the section couldn't be
    /// read rather than that its Note was deleted.
    /// </summary>
    private void Read(bool rebuild)
        => IsReadFailed = !TryRead(() => Load(rebuild), TrackerSectionViewModel.ReadFailedText);

    private void Load(bool rebuild)
    {
        Title = Section.Title;
        var note = Section.NoteResourceId is { } id ? _findNote(id) : null;
        if (note is null)
        {
            // A Note gone while it was being edited: nothing is left to edit, and the plain line says why.
            IsEditing = false;
            Reader = null;
            MetaText = KindLabel;
            return;
        }

        // A Note moved to another File (the Board's Move to…) is read from its new File.
        if (rebuild || Reader is null || Reader.File.Id != note.FileId)
        {
            Reader = _openReader(note.Id);
            if (Reader is null)
            {
                IsEditing = false;
            }
        }
        else
        {
            Reader.Refresh();
        }

        var edited = DateOnly.FromDateTime(note.ModifiedAt.LocalDateTime);
        MetaText = $"{KindLabel} · EDITED {ProjectsViewModel.FormatTargetDate(edited, _clock.Today)}";
    }
}
