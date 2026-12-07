using BeBoosted.Application.Abstractions;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A Writing section in the project page's center (spec "Sections", Writing view; frame D3): the
/// section's title, a mono <c>WRITING · EDITED NOV 28</c> line, and the section's Note in the
/// existing note reading surface, margin questions (F1) included. The reader is the Note's own
/// File's <see cref="FileDetailViewModel"/>, selected at the Note, so the reading, the pinned
/// passage, the questions and their cards are that surface's and nothing here rebuilds them.
/// When the Note was deleted elsewhere (its id cleared by the database) the section shows one
/// plain line instead.
/// </summary>
public sealed partial class WritingSectionViewModel : GuardedViewModelBase
{
    /// <summary>The line a Writing section shows once its Note has been deleted.</summary>
    public const string NoteGoneText = "This section's note was deleted.";

    private readonly Func<ResourceId, Resource?> _findNote;
    private readonly Func<ResourceId, FileDetailViewModel?> _openReader;
    private readonly IClock _clock;

    internal WritingSectionViewModel(
        ProjectSection section,
        Func<ResourceId, Resource?> findNote,
        Func<ResourceId, FileDetailViewModel?> openReader,
        IClock clock,
        INoticeSink notices)
        : base(notices)
    {
        _findNote = findNote;
        _openReader = openReader;
        _clock = clock;
        Section = section;
        Read(rebuild: true);
    }

    public ProjectSection Section { get; private set; }

    public ProjectSectionId SectionId => Section.Id;

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>The mono kind label.</summary>
    public string KindLabel => "WRITING";

    /// <summary>The Note's reading surface, or null while there is no Note to read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    [NotifyPropertyChangedFor(nameof(IsNoteGone))]
    [NotifyPropertyChangedFor(nameof(HasPlainLine))]
    [NotifyPropertyChangedFor(nameof(PlainLineText))]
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
            Reader = null;
            MetaText = KindLabel;
            return;
        }

        // A Note moved to another File (the Board's Move to…) is read from its new File.
        if (rebuild || Reader is null || Reader.File.Id != note.FileId)
        {
            Reader = _openReader(note.Id);
        }
        else
        {
            Reader.Refresh();
        }

        var edited = DateOnly.FromDateTime(note.ModifiedAt.LocalDateTime);
        MetaText = $"{KindLabel} · EDITED {ProjectsViewModel.FormatTargetDate(edited, _clock.Today)}";
    }
}
