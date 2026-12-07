using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Application.Projects;

/// <summary>Project, File, and resource use cases.</summary>
public sealed class ProjectService(
    IProjectRepository projects,
    IProjectFileRepository files,
    IResourceRepository resources,
    IResourceStorage storage,
    IProjectMutations mutations,
    IResourceIndexer indexer,
    ITaskRepository tasks,
    ICalendarBlockRepository blocks,
    IOccurrenceCompletionRepository completions,
    IOccurrenceExceptionRepository exceptions,
    IClock clock,
    IResourceGroupRepository groups,
    IAreaRepository areas,
    IProjectSectionRepository sections,
    IProvenanceInvalidator? provenanceInvalidator = null,
    ResourceLayoutReconciler? reconciler = null,
    IAppDataPaths? dataPaths = null)
{
    public Project CreateProject(string name)
    {
        var project = NewProject(name);
        projects.Add(project);
        return project;
    }

    /// <summary>A validated project with its accent and its claimed folder segment, not yet written.</summary>
    private Project NewProject(string name)
    {
        var accent = ProjectPalette.ColorFor(projects.GetAll().Count);
        var project = Project.Create(name, accent, clock.Now);

        var preferred = ResourceLayout.Sanitize(project.Name, project.Id.ToString());
        var claimed = SiblingProjectSegments(exclude: null);
        var reserved = storage.ReserveFolderSegment(string.Empty, preferred, claimed);
        project.RelocateTo(reserved, clock.Now);
        return project;
    }

    /// <summary>Returns the renamed project so callers can refresh from it.</summary>
    public Project RenameProject(ProjectId id, string name)
    {
        var project = Require(id);
        project.Rename(name, clock.Now);

        var preferred = ResourceLayout.Sanitize(project.Name, project.Id.ToString());
        var claimed = SiblingProjectSegments(exclude: id);
        var reserved = storage.ReserveFolderSegment(string.Empty, preferred, claimed, project.FolderSegment);
        project.RelocateTo(reserved, clock.Now);

        projects.Update(project);

        // The rename itself has already succeeded; moving the folder to match is
        // best-effort and never undoes it.
        reconciler?.ReconcileProject(id);
        return project;
    }

    // ---- Areas, and a project's area, status and target date ----

    /// <summary>Every area in the index's order.</summary>
    public IReadOnlyList<Area> GetAreas() => areas.GetAll();

    /// <summary>A new area goes after the last one.</summary>
    public Area CreateArea(string name)
    {
        var area = NewArea(name);
        areas.Add(area);
        return area;
    }

    public Area RenameArea(AreaId id, string name)
    {
        var area = RequireArea(id);
        area.Rename(name, clock.Now);
        areas.Update(area);
        return area;
    }

    /// <summary>Swaps the area with the one before it; the first area stays where it is.</summary>
    public void MoveAreaUp(AreaId id) => ShiftArea(id, -1);

    /// <summary>Swaps the area with the one after it; the last area stays where it is.</summary>
    public void MoveAreaDown(AreaId id) => ShiftArea(id, +1);

    /// <summary>
    /// Renumbers every area by its position after the swap, so the order is dense whatever
    /// it was before, and writes only the areas whose number changed, in one unit.
    /// </summary>
    private void ShiftArea(AreaId id, int offset)
    {
        var ordered = areas.GetAll().ToList();
        var index = ordered.FindIndex(a => a.Id == id);
        if (index < 0)
        {
            throw new DomainException("That area no longer exists.");
        }

        var target = index + offset;
        if (target < 0 || target >= ordered.Count)
        {
            return;
        }

        (ordered[index], ordered[target]) = (ordered[target], ordered[index]);
        var now = clock.Now;
        var changed = new List<Area>();
        for (var position = 0; position < ordered.Count; position++)
        {
            if (ordered[position].SortOrder != position)
            {
                ordered[position].Reorder(position, now);
                changed.Add(ordered[position]);
            }
        }

        areas.SaveOrder(changed);
    }

    /// <summary>
    /// Deletes the area only. Its projects fall to "No area" through the foreign key's
    /// ON DELETE SET NULL; nothing else about them changes.
    /// </summary>
    public void DeleteArea(AreaId id) => areas.Delete(RequireArea(id).Id);

    /// <summary>
    /// A new project filed straight into an area: the project row is written with its area,
    /// inside one unit, so it is never saved without it. With no area it is the plain
    /// <see cref="CreateProject(string)"/>.
    /// </summary>
    public Project CreateProject(string name, AreaId? areaId)
    {
        if (areaId is not { } target)
        {
            return CreateProject(name);
        }

        RequireArea(target);
        var project = NewProject(name);
        project.MoveToArea(areaId, clock.Now);
        mutations.Execute((projectRepo, _, _, _, _, _) => projectRepo.Add(project));
        return project;
    }

    /// <summary>
    /// New project with "New area…": the area and the project in it are written as one unit,
    /// so a failure leaves neither, and a retry cannot make a second area. A blank area name
    /// is refused before anything is written.
    /// </summary>
    public Project CreateProjectInNewArea(string name, string areaName)
    {
        var area = NewArea(areaName);
        var project = NewProject(name);
        project.MoveToArea(area.Id, clock.Now);
        mutations.Execute((projectRepo, _, _, _, _, areaRepo) =>
        {
            areaRepo.Add(area);
            projectRepo.Add(project);
        });
        return project;
    }

    /// <summary>
    /// "New area…" from a project's header: creates the area and moves the project into it as
    /// one unit, so a failed move leaves no area behind.
    /// </summary>
    public Area MoveProjectToNewArea(ProjectId id, string areaName)
    {
        var area = NewArea(areaName);
        var project = Require(id);
        project.MoveToArea(area.Id, clock.Now);
        mutations.Execute((projectRepo, _, _, _, _, areaRepo) =>
        {
            areaRepo.Add(area);
            projectRepo.Update(project);
        });
        return area;
    }

    /// <summary>A validated area placed after the last one, not yet written.</summary>
    private Area NewArea(string name)
    {
        var existing = areas.GetAll();
        var order = existing.Count == 0 ? 0 : existing.Max(a => a.SortOrder) + 1;
        return Area.Create(name, order, clock.Now);
    }

    public void MoveProjectToArea(ProjectId id, AreaId? areaId)
    {
        var project = Require(id);
        if (areaId is { } target)
        {
            RequireArea(target);
        }

        project.MoveToArea(areaId, clock.Now);
        projects.Update(project);
    }

    /// <summary>Changes the status only: a project marked Done keeps its tasks and sessions as they are.</summary>
    public void SetProjectStatus(ProjectId id, ProjectStatus status)
    {
        var project = Require(id);
        project.SetStatus(status, clock.Now);
        projects.Update(project);
    }

    public void SetProjectTargetDate(ProjectId id, DateOnly? targetDate)
    {
        var project = Require(id);
        project.SetTargetDate(targetDate, clock.Now);
        projects.Update(project);
    }

    private Area RequireArea(AreaId id)
        => areas.GetById(id) ?? throw new DomainException("That area no longer exists.");

    /// <summary>Every other Project's claimed segment, so a reservation can never collide with one.</summary>
    private HashSet<string> SiblingProjectSegments(ProjectId? exclude)
        => projects.GetAll()
            .Where(p => p.Id != exclude)
            .Select(p => p.FolderSegment)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Deletes the project and its Files/resources (and stored bytes), and unlinks
    /// its tasks — the tasks and their schedules survive. Files and resources go
    /// through the foreign-key cascade; the task unlink and the root delete share one
    /// transaction, so a failure leaves the project exactly as it was.
    /// </summary>
    public void DeleteProject(ProjectId id)
    {
        var doomedResources = files.GetForProject(id)
            .SelectMany(f => resources.GetForFile(f.Id))
            .ToList();
        var paths = doomedResources.Select(r => r.StoredPath).OfType<string>().ToList();
        var orphaned = tasks.GetAll().Where(t => t.ProjectId == id).ToList();

        mutations.Execute((projectRepo, _, _, taskRepo, _) =>
        {
            // A rollback undoes the row but not this in-memory unlink, which is safe
            // only because `orphaned` was read fresh here and is discarded on throw.
            // Do not hoist it to a caller-held list.
            foreach (var task in orphaned)
            {
                task.AssignToProject(null, clock.Now);
                taskRepo.Update(task);
            }

            projectRepo.Delete(id);
        });

        foreach (var path in paths)
        {
            AfterCommit(() => storage.Delete(path));
        }

        foreach (var resource in doomedResources)
        {
            AfterCommit(() => provenanceInvalidator?.InvalidateForResource(resource.Id));
        }
    }

    public ProjectFile CreateFile(ProjectId projectId, string title, string? description)
    {
        var file = NewFile(Require(projectId), title, description);
        files.Add(file);
        return file;
    }

    /// <summary>A validated File with its claimed folder segment (reserved on disk), not yet written.</summary>
    private ProjectFile NewFile(Project project, string title, string? description)
    {
        var file = ProjectFile.Create(project.Id, title, description, clock.Now);

        var preferred = ResourceLayout.Sanitize(file.Title, file.Id.ToString());
        var claimed = SiblingFileSegments(project.Id, exclude: null);
        var reserved = storage.ReserveFolderSegment(project.FolderSegment, preferred, claimed);
        file.RelocateTo(reserved, clock.Now);
        return file;
    }

    /// <summary>The File a Writing section's Note goes in when the project has no ordinary File.</summary>
    public const string WritingNotesFileTitle = "Notes";

    /// <summary>
    /// A Writing section (D4): the section and its Note, written as one unit. The Note, titled
    /// like the section and empty, goes in the project's first ordinary File (one linked to
    /// neither Drive nor a folder, in the Files' display order); when there is none, a File
    /// called "Notes" is made for it through <see cref="NewFile"/>, its folder segment reserved
    /// as <see cref="CreateFile"/> reserves one, and written in the same unit. A failure leaves
    /// no section, no Note and no new File row (an empty reserved folder may stay on disk, as
    /// it does when <see cref="CreateFile"/> itself fails). The Note is indexed once the unit
    /// commits: the indexer writes through its own connection, which would wait on this unit's
    /// write lock if it ran inside it.
    /// </summary>
    public ProjectSection CreateWritingSection(ProjectId projectId, string title)
    {
        var project = Require(projectId);

        // Validated before anything is reserved or written; its place is read inside the unit.
        var section = ProjectSection.Create(projectId, SectionKind.Writing, title, null, 0, clock.Now);
        ProjectFile? newFile = null;
        var file = files.GetForProject(projectId).FirstOrDefault(f => !f.IsLinked);
        if (file is null)
        {
            newFile = NewFile(project, WritingNotesFileTitle, null);
            file = newFile;
        }

        var note = NewNote(file.Id, section.Title, string.Empty);
        section.SetNoteResource(note.Id, clock.Now);

        mutations.Execute((_, fileRepo, resourceRepo, _, _, _, sectionRepo) =>
        {
            if (newFile is not null)
            {
                fileRepo.Add(newFile);
            }

            resourceRepo.Add(note);
            var existing = sectionRepo.GetForProject(projectId);
            if (existing.Count > 0)
            {
                section.Reorder(existing.Max(s => s.SortOrder) + 1, clock.Now);
            }

            sectionRepo.Add(section);
        });

        AfterCommit(() =>
        {
            indexer.Index(note);
            resources.Update(note);
        });
        return section;
    }

    /// <summary>Creates a File that mirrors a Google Drive folder.</summary>
    public ProjectFile CreateLinkedFile(ProjectId projectId, string title, string driveFolderId)
        => CreateLinkedFile(projectId, title, LinkedSourceKind.Drive, driveFolderId);

    /// <summary>
    /// Creates a File that mirrors a Google Drive folder (<paramref name="root"/> is its folder id)
    /// or a folder on this computer (<paramref name="root"/> is its full path). Its folder segment
    /// is reserved exactly as <see cref="CreateFile"/> does; its contents arrive only through the
    /// sync. A local folder must exist, and may neither lie inside the app's data directory nor
    /// contain it: the app's own files are never mirrored back into it.
    /// </summary>
    public ProjectFile CreateLinkedFile(ProjectId projectId, string title, LinkedSourceKind kind, string root)
    {
        var project = Require(projectId);
        var file = kind switch
        {
            LinkedSourceKind.Drive => ProjectFile.CreateLinked(projectId, title, root, clock.Now),
            LinkedSourceKind.Folder => ProjectFile.CreateFolderLinked(projectId, title, RequireMirrorableFolder(root), clock.Now),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown linked source."),
        };

        var preferred = ResourceLayout.Sanitize(file.Title, file.Id.ToString());
        var claimed = SiblingFileSegments(projectId, exclude: null);
        var reserved = storage.ReserveFolderSegment(project.FolderSegment, preferred, claimed);
        file.RelocateTo(reserved, clock.Now);

        files.Add(file);
        return file;
    }

    /// <summary>
    /// The trimmed root when it names an existing local folder that neither lies inside the
    /// app's data directory nor contains it; otherwise the flyout's sentence for why not. Without
    /// a known data directory nothing can be shown to be outside it, so every folder is refused
    /// as unreadable.
    /// </summary>
    private string RequireMirrorableFolder(string root)
    {
        const string Unreadable = "That folder can't be read.";
        var path = root?.Trim() ?? string.Empty;
        if (!Path.IsPathFullyQualified(path)
            || !Directory.Exists(path)
            || dataPaths is not { } paths)
        {
            throw new DomainException(Unreadable);
        }

        // Compared as full paths, ignoring case, each ending in a separator so a sibling that
        // merely shares a prefix ("BeBoosted2") is neither inside nor around the data.
        var folder = WithTrailingSeparator(Path.GetFullPath(path));
        var data = WithTrailingSeparator(Path.GetFullPath(paths.DataDirectory));
        if (folder.StartsWith(data, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("That folder is part of BeBoosted's own data, so it can't be linked.");
        }

        if (data.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException(
                "That folder contains BeBoosted's own data, so it can't be linked. Pick a folder inside it.");
        }

        return path;

        static string WithTrailingSeparator(string path)
            => Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar;
    }

    public ProjectFile? GetFile(ProjectFileId id) => files.GetById(id);

    /// <summary>Every project, in the order they were made: what a move's project picker reads.</summary>
    public IReadOnlyList<Project> GetProjects() => projects.GetAll();

    /// <summary>A project's Files: what a move's picker offers once a project is chosen.</summary>
    public IReadOnlyList<ProjectFile> GetFiles(ProjectId projectId) => files.GetForProject(projectId);

    /// <summary>
    /// Refuses a content edit on a File that mirrors a Drive folder or a folder on this
    /// computer, in the words of its kind. Runs before any side effect. Only the public content
    /// methods call it: the sync writes through <see cref="IProjectMutations"/> and the
    /// repositories, never through this service.
    /// </summary>
    private void RequireUnlinked(ProjectFileId fileId)
    {
        switch (files.GetById(fileId)?.LinkKind)
        {
            case LinkedSourceKind.Drive:
                throw new DomainException(
                    "This File mirrors a Google Drive folder, so its contents can only change in Drive.");
            case LinkedSourceKind.Folder:
                throw new DomainException(
                    "This File mirrors a folder on this computer, so its contents can only change there.");
        }
    }

    /// <summary>Returns the renamed File so callers can refresh from it.</summary>
    public ProjectFile RenameFile(ProjectFileId id, string title)
    {
        var file = files.GetById(id)
            ?? throw new DomainException("That file no longer exists.");
        var project = Require(file.ProjectId);
        file.Rename(title, clock.Now);

        var preferred = ResourceLayout.Sanitize(file.Title, file.Id.ToString());
        var claimed = SiblingFileSegments(file.ProjectId, exclude: id);
        var reserved = storage.ReserveFolderSegment(project.FolderSegment, preferred, claimed, file.FolderSegment);
        file.RelocateTo(reserved, clock.Now);

        files.Update(file);

        // Same contract as RenameProject: the rename has already succeeded, and moving
        // the folder to match is best-effort that never undoes it.
        //
        // Except when the Project itself was never claimed — a row the backfill skipped.
        // Reconciling walks this Project's OTHER Files, which are still both-empty, and
        // the reconciler's guard lets that shape through by design because it is the pure
        // pre-0012 state. Their folder would resolve to "" and their documents would be
        // moved into the resources root. Unlike RenameProject, which claims a segment
        // before it reconciles, nothing here has made the Project safe to sweep.
        //
        // Deferring converges: this File's documents stay where they are, and once the
        // backfill claims the Project a later reconcile moves them to their real folder in
        // one step.
        if (project.FolderSegment.Length > 0)
        {
            reconciler?.ReconcileProject(file.ProjectId);
        }

        return file;
    }

    /// <summary>
    /// Moves a File, with its groups and documents, into another Project. This is
    /// <see cref="RenameFile"/> with a different parent, and it keeps the reconciler's two
    /// invariants rather than adding a mechanism of its own: the File row names where its
    /// documents should be, and each resource row names where its bytes are.
    ///
    /// Returns how many of the File's documents are still outside its new folder — locked by
    /// another program, or waiting on a reconcile that failed or was deferred. The move has
    /// succeeded either way; they stay openable where they are and move on a later reconcile.
    /// It also returns how many of the File's cards were detached from items in the source
    /// project: an attachment never crosses projects, so the commit deletes those rows.
    /// </summary>
    public FileMoveResult MoveFile(ProjectFileId fileId, ProjectId targetProjectId)
    {
        // 1. Refuse unsafe shapes before writing anything — before the reservation too,
        // since reserving creates a directory.
        var file = files.GetById(fileId)
            ?? throw new DomainException("That file no longer exists.");
        var source = Require(file.ProjectId);
        var target = Require(targetProjectId);
        if (target.Id == source.Id)
        {
            throw new DomainException($"That File is already in {source.Name}.");
        }

        if (target.Status == ProjectStatus.Done)
        {
            throw new DomainException($"{target.Name} is marked Done. Set it to Active or Paused first.");
        }

        // FolderFor returns segments verbatim, so an unclaimed parent would resolve to the
        // resources root and the reconciler would flatten documents into it: the hazard
        // RenameFile and RequireClaimedGroupParent guard. All three must be claimed — the
        // source too, because until the commit its folder is where the bytes are.
        if (source.FolderSegment.Length == 0 || file.FolderSegment.Length == 0
            || target.FolderSegment.Length == 0)
        {
            throw new DomainException(
                "This project's folder isn't set up yet. Restart BeBoosted, then try again.");
        }

        // A Writing section's Note never leaves its project (owner ruling, 2026-12-06): the
        // first such section in display order names the refusal.
        foreach (var section in sections.GetForProject(source.Id))
        {
            if (section.Kind == SectionKind.Writing
                && section.NoteResourceId is { } noteId
                && resources.GetById(noteId) is { } note
                && note.FileId == file.Id)
            {
                throw WritingNoteCannotLeave(note, section);
            }
        }

        // 2. Reserve the File's folder under the target. No owned segment: nothing under the
        // target is this File's yet, so a same-named sibling displaces it to " (2)".
        var preferred = ResourceLayout.Sanitize(file.Title, file.Id.ToString());
        var claimed = SiblingFileSegments(target.Id, exclude: null);
        var reserved = storage.ReserveFolderSegment(target.FolderSegment, preferred, claimed);

        // 3. The commit point. The Project and the segment change together in one row
        // update; group rows don't change, because a group's segment is relative to its
        // File's folder, and tasks are untouched because a task's project is its own. An
        // attachment never crosses projects, so the same unit detaches this File's cards from
        // the source project's items: both commit, or neither does.
        var now = clock.Now;
        var detached = 0;
        mutations.Execute((_, fileRepo, resourceRepo, _, _, _, sectionRepo) =>
        {
            file.MoveTo(target, reserved, now);
            fileRepo.Update(file);
            detached = sectionRepo.DetachCards(
                source.Id, [.. resourceRepo.GetForFile(file.Id).Select(resource => resource.Id)]);
        });

        // 4. Bytes follow, best-effort. Through AfterCommit, as RenameGroup does: the File
        // already belongs to the target, so a throw here could only misreport a move that
        // happened. Whatever doesn't move is recorded where it actually is and converges on
        // a later reconcile or launch. A linked File is skipped by the reconciler: its items
        // hold no bytes.
        AfterCommit(() => reconciler?.ReconcileProject(target.Id));

        // 5. What didn't move, for the notice. No identity changes, so no provenance
        // invalidation: every resource id, and so every citation, still resolves.
        return new FileMoveResult(
            file.IsLinked ? 0 : CountOutsideFolder(file, ResourceLayout.FolderFor(target, file)), detached);
    }

    /// <summary>
    /// Moves cards, one or a batch, into <paramref name="targetFileId"/>, filed in
    /// <paramref name="targetGroupId"/> there or loose when null. The target File may be in this
    /// project or another. This is <see cref="MoveResourceToGroup"/> with a wider target, and it
    /// keeps <see cref="MoveFile"/>'s two invariants one card at a time: each row's File and group
    /// are its commit point and name where its document should be, and its stored path keeps
    /// naming where the bytes are until the reconciler moves them.
    ///
    /// Every card is validated before anything is written, and one refusal refuses the batch.
    /// Returns how many cards moved and how many of their documents are still outside their new
    /// folder; the move has succeeded either way, and those converge on a later reconcile. Also
    /// how many of the cards left their project and were detached from its items in the same unit.
    /// </summary>
    public CardMoveResult MoveResources(
        IReadOnlyCollection<ResourceId> ids, ProjectFileId targetFileId, ResourceGroupId? targetGroupId)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var distinct = ids.Distinct().ToList();
        if (distinct.Count == 0)
        {
            throw new DomainException("Select at least one card to move.");
        }

        // 1. Refuse the whole batch before writing anything. Nothing here touches storage:
        // a card move reserves no folder, because the target File already holds its own.
        var cards = distinct.Select(RequireResource).ToList();
        var targetFile = files.GetById(targetFileId)
            ?? throw new DomainException("That file no longer exists.");
        var target = Require(targetFile.ProjectId);

        // Cards from a linked File belong to their source, which would only put them back.
        // Checked in the order given, so the notice names the first refused card.
        var sourceFiles = new Dictionary<ProjectFileId, ProjectFile?>();
        foreach (var card in cards)
        {
            if (!sourceFiles.TryGetValue(card.FileId, out var sourceFile))
            {
                sourceFile = files.GetById(card.FileId);
                sourceFiles[card.FileId] = sourceFile;
            }

            if (sourceFile?.LinkKind is { } kind)
            {
                var source = kind == LinkedSourceKind.Drive ? "Drive" : "a folder";
                throw new DomainException(
                    $"\"{card.DisplayTitle}\" is synced from {source}, so it can't move. Nothing was moved.");
            }
        }

        RequireUnlinked(targetFileId);

        // A Writing section's Note never leaves its project (owner ruling, 2026-12-06); a move
        // between Files of its own project stays allowed. Checked in the order given, so the
        // notice names the first refused card.
        var writingNotes = new Dictionary<ProjectId, Dictionary<ResourceId, ProjectSection>>();
        foreach (var card in cards)
        {
            if (sourceFiles[card.FileId]?.ProjectId is not { } from || from == target.Id)
            {
                continue;
            }

            if (!writingNotes.TryGetValue(from, out var notes))
            {
                notes = [];
                foreach (var section in sections.GetForProject(from))
                {
                    if (section.Kind == SectionKind.Writing && section.NoteResourceId is { } noteId)
                    {
                        notes.TryAdd(noteId, section);
                    }
                }

                writingNotes[from] = notes;
            }

            if (notes.TryGetValue(card.Id, out var owner))
            {
                throw WritingNoteCannotLeave(card, owner);
            }
        }

        // MoveFile's guard, applied when a card would arrive from another project: the picker
        // offers no Done project under "Another project…". A move between Files of the cards'
        // own project stays allowed whatever its status, as MoveResourceToGroup always has.
        if (target.Status == ProjectStatus.Done
            && sourceFiles.Values.Any(file => file?.ProjectId != target.Id))
        {
            throw new DomainException($"{target.Name} is marked Done. Set it to Active or Paused first.");
        }

        // FolderFor returns segments verbatim, so an unclaimed target would resolve to the
        // resources root, and reconciling it would flatten documents into it: MoveFile's hazard.
        if (target.FolderSegment.Length == 0 || targetFile.FolderSegment.Length == 0)
        {
            throw new DomainException(
                "This project's folder isn't set up yet. Restart BeBoosted, then try again.");
        }

        // MoveResourceToGroup's rule: resources.group_id only requires the group row to exist,
        // so a group from another File would commit and then never resolve in the layout.
        ResourceGroup? group = null;
        if (targetGroupId is { } groupId)
        {
            group = groups.GetById(groupId)
                ?? throw new DomainException("That group no longer exists.");
            if (group.FileId != targetFileId)
            {
                throw new DomainException("That group isn't in the File you're moving to.");
            }
        }

        // 2. The commit point: every row in one unit, so a failure part-way moves no card.
        // A card already where it is asked to go is left unwritten, but still counted and
        // still reconciled below, as MoveResourceToGroup treats a repeat as its recovery path.
        // A card leaving its project is detached from that project's items in the same unit;
        // one moving between Files of its own project keeps its attachments.
        var leaving = new Dictionary<ProjectId, List<ResourceId>>();
        foreach (var card in cards)
        {
            if (sourceFiles[card.FileId]?.ProjectId is { } from && from != target.Id)
            {
                if (!leaving.TryGetValue(from, out var departing))
                {
                    leaving[from] = departing = [];
                }

                departing.Add(card.Id);
            }
        }

        var now = clock.Now;
        var detached = 0;
        mutations.Execute((_, _, resourceRepo, _, _, _, sectionRepo) =>
        {
            foreach (var card in cards.Where(c => c.FileId != targetFileId || c.GroupId != targetGroupId))
            {
                card.MoveToFile(targetFileId, targetGroupId, now);
                resourceRepo.Update(card);
            }

            foreach (var (from, departing) in leaving)
            {
                detached += sectionRepo.DetachCards(from, departing);
            }
        });

        // 3. Bytes follow, best-effort, as in MoveFile: the rows already name the target, so a
        // throw here could only misreport a move that happened. No indexer and no provenance
        // invalidation: ids, bytes and extracted text are unchanged, so every citation resolves.
        AfterCommit(() => reconciler?.ReconcileProject(target.Id));

        // 4. What didn't move, for the notice.
        var folder = ResourceLayout.FolderFor(target, targetFile, group);
        return new CardMoveResult(cards.Count, CountNotIn(cards.Select(c => c.Id), folder), detached);
    }

    /// <summary>The refusal for a move that would take a Writing section's Note to another project.</summary>
    private static DomainException WritingNoteCannotLeave(Resource note, ProjectSection section)
        => new($"'{note.DisplayTitle}' is the note for the '{section.Title}' section, so it can't move to another project.");

    /// <summary>
    /// The cards whose recorded path is not directly in <paramref name="folder"/>. Exact folder,
    /// not a prefix as <see cref="CountOutsideFolder"/> uses: a card taken out of a group into its
    /// own File's loose folder already sits under that folder, inside the group's, and it hasn't
    /// arrived until it is loose. Read after the commit, so a failed read reports nothing waiting.
    /// </summary>
    private int CountNotIn(IEnumerable<ResourceId> ids, string folder)
    {
        try
        {
            return ids.Count(id => resources.GetById(id)?.StoredPath is { } path
                && !string.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>
    /// The File's documents whose recorded path is not under <paramref name="folder"/>. Read
    /// after the commit, so a failed read reports nothing waiting rather than turning a move
    /// that succeeded into an error; the documents are recorded where they are either way.
    /// </summary>
    private int CountOutsideFolder(ProjectFile file, string folder)
    {
        var prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        try
        {
            return resources.GetForFile(file.Id).Count(resource => resource.StoredPath is { } path
                && !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>
    /// Runs one side effect that follows a committed write, and swallows anything it throws.
    /// The write has already landed and nothing here can undo it, so a failure can only do
    /// two things, both worse than the failure itself: skip the side effects after it, and
    /// escape to a caller that will report an operation which fully succeeded as a failure.
    ///
    /// Three kinds of side effect run through here, and the reasoning is the same for each:
    /// <list type="bullet">
    /// <item>Deleting a removed resource's bytes. The row is gone; an orphaned file on disk
    /// is the lesser outcome, and the reconciler already tolerates one.</item>
    /// <item>Invalidating AI provenance, which flags derived items as needing review. Skipping
    /// it would leave them citing sources that no longer exist — which is why it is isolated
    /// from the byte delete above rather than sequenced behind it.</item>
    /// <item>Reconciling after a group rename or a membership move. The row names the new
    /// group or folder either way; the bytes catch up on the next run, and the resource stays
    /// openable at its recorded path meanwhile.</item>
    /// </list>
    ///
    /// Per side effect, deliberately: one path that refuses must not cost the next one.
    ///
    /// This cannot be pushed down into <see cref="IResourceStorage.Delete"/>,
    /// <see cref="IProvenanceInvalidator"/> or <see cref="ResourceLayoutReconciler"/>. The
    /// first two are interfaces, so any implementation may throw, and hardening the ones
    /// shipped today would leave the guarantee resting on every future implementation
    /// remembering. The isolation belongs where the sequencing is.
    ///
    /// Nothing before a commit goes through here — <c>mutations.Execute</c> must still throw
    /// and still roll back, and so must a reservation that fails before its row is written.
    /// </summary>
    private static void AfterCommit(Action sideEffect)
    {
        try
        {
            sideEffect();
        }
        catch (Exception)
        {
            // Deliberately unreported at this layer: the service takes no logger, and the
            // operation this belongs to has already succeeded.
        }
    }

    /// <summary>Every other File's claimed segment within the same Project.</summary>
    private HashSet<string> SiblingFileSegments(ProjectId projectId, ProjectFileId? exclude)
        => files.GetForProject(projectId)
            .Where(f => f.Id != exclude)
            .Select(f => f.FolderSegment)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Deletes a File. Its resource rows go with it through the foreign-key cascade;
    /// the service collects their bytes first and removes those after the commit.
    /// </summary>
    public void DeleteFile(ProjectFileId id)
    {
        var doomed = resources.GetForFile(id);
        var paths = doomed.Select(r => r.StoredPath).OfType<string>().ToList();

        mutations.Execute((_, fileRepo, _, _, _) => fileRepo.Delete(id));

        foreach (var path in paths)
        {
            AfterCommit(() => storage.Delete(path));
        }

        foreach (var resource in doomed)
        {
            AfterCommit(() => provenanceInvalidator?.InvalidateForResource(resource.Id));
        }
    }

    /// <summary>
    /// The Project and File under which a group action may proceed, refusing while either
    /// still holds the empty sentinel. It guards two different hazards, one per caller.
    ///
    /// For <see cref="CreateGroup"/> and <see cref="RenameGroup"/>, which claim a directory:
    /// <c>Path.Combine</c> swallows an empty part, so an unclaimed File would put the group's
    /// directory straight into the Project folder and an unclaimed Project would put it in
    /// the resources root — a folder no part of the layout agrees with, recorded on the row
    /// for good.
    ///
    /// For <see cref="MoveResourceToGroup"/>, which claims nothing, the load-bearing half is
    /// the Project segment, because the move reconciles the whole Project. The reconciler
    /// deliberately lets a both-empty Project/File through as the pre-0012 legacy shape, so
    /// sweeping an unclaimed Project resolves its Files' folders to "" and flattens their
    /// loose documents into the resources root — the same hazard <see cref="RenameFile"/>
    /// defers around, reached here through a sibling File the caller never touched.
    ///
    /// Deliberately group-specific either way. <see cref="ImportFile"/> keeps storing a
    /// document somewhere findable under an unclaimed parent, because refusing an import
    /// outright is a worse answer than a folder the next reconcile tidies. A group's segment
    /// is persisted rather than recomputed, so the same tolerance would be permanent.
    /// </summary>
    private (Project Project, ProjectFile File) RequireClaimedGroupParent(ProjectFileId fileId)
    {
        var file = files.GetById(fileId)
            ?? throw new DomainException("That file no longer exists.");
        var project = Require(file.ProjectId);
        if (project.FolderSegment.Length == 0 || file.FolderSegment.Length == 0)
        {
            throw new DomainException(
                "This File's storage folders are not ready. Reopen the app and try again.");
        }

        return (project, file);
    }

    public IReadOnlyList<ResourceGroup> GetGroups(ProjectFileId fileId)
        => groups.GetForFile(fileId);

    public ResourceGroup CreateGroup(ProjectFileId fileId, string title)
    {
        RequireUnlinked(fileId);
        var (project, file) = RequireClaimedGroupParent(fileId);
        var siblings = groups.GetForFile(fileId);
        var order = siblings.Count == 0 ? 0 : checked(siblings.Max(g => g.SortOrder) + 1);
        var group = ResourceGroup.Create(fileId, title, order, clock.Now);
        var claimed = siblings.Select(g => g.FolderSegment).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Two-argument FolderFor on purpose: this is the group's PARENT folder, and the
        // group's own directory is what the reservation is about to create inside it.
        // FolderFor's group parameter is optional and omitting it silently yields the
        // loose folder, so every call site has to be read deliberately.
        var segment = ClaimGroupFolder(group, () => storage.ReserveFolderSegment(
            ResourceLayout.FolderFor(project, file),
            ResourceLayout.Sanitize(group.Title, group.Id.ToString()), claimed));
        group.RelocateTo(segment, clock.Now);
        groups.Add(group);
        return group;
    }

    /// <summary>
    /// Translates a reservation the disk refused — a file sitting on the group's own
    /// claimed name, a permission problem — into the calm refusal the service's other
    /// paths use, so the surface renders a notice instead of the storage layer's raw
    /// error. The storage contract itself is deliberately untouched: teaching the
    /// owned-segment branch to probe past an occupied name would change it for every
    /// caller, and a stranded file is the reconciler's to heal.
    /// </summary>
    private static string ClaimGroupFolder(ResourceGroup group, Func<string> reserve)
    {
        try
        {
            return reserve();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new DomainException(
                $"'{group.Title}' couldn't claim its folder: {error.Message}");
        }
    }

    public ResourceGroup RenameGroup(ResourceGroupId id, string title)
    {
        var group = groups.GetById(id) ?? throw new DomainException("That group no longer exists.");
        RequireUnlinked(group.FileId);
        var (project, file) = RequireClaimedGroupParent(group.FileId);

        // Read before RelocateTo overwrites it. Reservation creates the directory it
        // returns, so without this the group's OWN folder reads as occupied and a
        // case-only or otherwise sanitization-equivalent rename is displaced to " (2)" —
        // moving every byte in the group to say the same thing a different way.
        var owned = group.FolderSegment;
        group.Rename(title, clock.Now);
        // Only the OTHER groups' segments; this one's is passed as `owned` instead.
        var claimed = groups.GetForFile(file.Id).Where(g => g.Id != id)
            .Select(g => g.FolderSegment).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Two-argument FolderFor again: the parent this group's directory sits in.
        var segment = ClaimGroupFolder(group, () => storage.ReserveFolderSegment(
            ResourceLayout.FolderFor(project, file),
            ResourceLayout.Sanitize(group.Title, group.Id.ToString()), claimed, owned));
        group.RelocateTo(segment, clock.Now);
        groups.Update(group);

        // AfterCommit, deliberately unlike RenameFile/RenameProject, which call the
        // reconciler directly: the row write has already committed, so a throw from the
        // reconcile cannot undo the rename — it can only misreport an operation that fully
        // succeeded. Aligning those two is a follow-up.
        AfterCommit(() => reconciler?.ReconcileProject(project.Id));
        return group;
    }

    public void MoveResourceToGroup(ResourceId id, ResourceGroupId? groupId)
    {
        var resource = resources.GetById(id)
            ?? throw new DomainException("That resource no longer exists.");
        RequireUnlinked(resource.FileId);
        var (project, _) = RequireClaimedGroupParent(resource.FileId);

        // Only the service can see both sides. Resource.MoveToGroup takes a bare id, and
        // resources.group_id requires only that the group row exist — not that it belong to
        // this resource's File — so a cross-File assignment commits happily and is then
        // silent and permanent: the reconciler refuses to resolve a group from another
        // File, so this document is skipped on every run and its bytes never move again.
        if (groupId is { } target)
        {
            var group = groups.GetById(target)
                ?? throw new DomainException("That group no longer exists.");
            if (group.FileId != resource.FileId)
            {
                throw new DomainException("Resources can only move to groups in the same File.");
            }
        }

        // No indexer and no provenance invalidation, deliberately: filing changes neither
        // the bytes, the extracted text, nor the resource's identity, so anything derived
        // from it still cites exactly what it cited before.
        if (resource.GroupId != groupId)
        {
            resource.MoveToGroup(groupId, clock.Now);
            resources.Update(resource);
        }

        // Outside that branch on purpose: re-issuing a move that already landed is the
        // recovery path, not a no-op. The membership row and the bytes commit separately, so
        // a relocation that failed leaves the resource correctly filed at its old path — and
        // the user's response to seeing it in the wrong place is to file it there again.
        // Returning early would answer that with silence until the next app start.
        //
        // The row write, when there was one, is atomic on its own and has already committed.
        // Moving the bytes to match is best-effort from here: a failure leaves the resource
        // filed, at its old and still-openable path, for the next reconcile to converge —
        // reporting a filing that genuinely happened as failed would be the worse answer.
        AfterCommit(() => reconciler?.ReconcileProject(project.Id));
    }

    /// <summary>
    /// Removes the grouping and keeps everything in it: every member becomes loose in the
    /// File, then the group row goes. Nothing is destroyed, so there is no confirmation
    /// and — deliberately — no provenance invalidation: the resources, their bytes and
    /// their indexed text are all exactly what they were, so nothing derived from them has
    /// become stale.
    ///
    /// Membership is cleared explicitly even though <c>resources.group_id</c> is
    /// <c>ON DELETE SET NULL</c> and deleting the group row alone would loosen the members
    /// anyway. Saying it at the call site makes the intent legible and does not rest on the
    /// order the two statements happen to run in. The same <c>SET NULL</c> is why
    /// <see cref="DeleteGroup"/> must delete its member rows itself.
    ///
    /// One transaction for all of it: a failure part-way must not leave some members loose
    /// and others still filed under a group the user was told had gone.
    ///
    /// The group's directory is left on disk, empty, as the phase-1 plan calls for — no
    /// pruning here. Note what that makes routine: <see cref="ResourceLayoutReconciler"/>'s
    /// DirectoryClaims covers only directories a live group ROW claims, so a directory whose
    /// row is gone still ends an adoption probe one slot short. That state was previously
    /// reachable only through a rolled-back create; both removals now produce it on the
    /// happy path.
    /// </summary>
    public void UngroupGroup(ResourceGroupId id)
    {
        var group = groups.GetById(id);
        if (group is null)
        {
            // Already gone — the second click of a double-click, or another window that got
            // there first. Nothing to undo and nothing to report.
            return;
        }

        RequireUnlinked(group.FileId);
        var file = files.GetById(group.FileId);
        var project = file is null ? null : projects.GetById(file.ProjectId);

        mutations.Execute((_, _, resourceRepo, _, groupRepo) =>
        {
            // Read through the transaction-bound repository, not the service's own: these
            // rows are about to be updated inside this unit of work, and reading them from
            // a second connection would block on the write lock this one already holds.
            foreach (var resource in resourceRepo.GetForFile(group.FileId).Where(r => r.GroupId == id))
            {
                resource.MoveToGroup(null, clock.Now);
                resourceRepo.Update(resource);
            }

            groupRepo.Delete(id);
        });

        // Deferred rather than refused when either parent has claimed nothing. Ungroup is a
        // recovery action and must stay available on data in that state — but reconciling
        // there is the hazard RenameFile also defers around.
        //
        // The Project half is the load-bearing one, and the only one RenameFile checks: the
        // reconciler deliberately lets a both-empty Project/File through as the pre-0012
        // legacy shape, so an unclaimed Project resolves its Files' folders to the File
        // segment alone and drags every newly loosened document out into the resources root.
        // The rows are already correct; the bytes stay put and converge once the backfill
        // claims the Project.
        //
        // The File half is belt-and-braces. The reconciler's own half-backfilled guard
        // already skips a File whose segment is empty under a claimed Project, so this
        // cannot be the thing that saves us — it is here to state the precondition the
        // sibling group actions state, not because removing it is known to break anything.
        if (file is { FolderSegment.Length: > 0 } && project is { FolderSegment.Length: > 0 } owner)
        {
            // AfterCommit for the same reason RenameGroup uses it: the rows have landed and
            // a failed reconcile cannot undo them, only misreport an operation that fully
            // succeeded. The members stay openable at their recorded paths meanwhile.
            AfterCommit(() => reconciler?.ReconcileProject(owner.Id));
        }
    }

    /// <summary>
    /// Removes the group and the resources in it, bytes included. The destructive half of
    /// the pair, behind a confirmation at the UI.
    ///
    /// The member rows are deleted here rather than through <see cref="DeleteResource"/>,
    /// which the original design called for: that method opens and commits its own
    /// transaction per call, so a failure part-way through a group would leave some members
    /// destroyed, some alive, and the group row in either state — with no record of which.
    /// Every row goes in one callback instead, so they commit together or not at all.
    ///
    /// Deleting only the group row would be the opposite failure and a quieter one:
    /// <c>resources.group_id</c> is <c>ON DELETE SET NULL</c>, not <c>CASCADE</c>, so it
    /// would preserve every document the user asked to destroy, loose in the File.
    ///
    /// Bytes and provenance follow the commit, one <see cref="AfterCommit"/> each, so a
    /// path that refuses to be deleted costs only itself — the remaining paths and every
    /// invalidation still run.
    ///
    /// This leaves the group's emptied directory behind too; see
    /// <see cref="UngroupGroup"/> for what that means for the reconciler's probe gap.
    /// </summary>
    public void DeleteGroup(ResourceGroupId id)
    {
        var group = groups.GetById(id);
        if (group is null)
        {
            return;
        }

        RequireUnlinked(group.FileId);

        // Filled inside the callback below and read after it. The list outlives the
        // callback, so it still does the job a snapshot has to do: once the commit lands the
        // rows are gone, and neither the ids to invalidate nor the paths to delete can be
        // read back.
        var doomed = new List<Resource>();

        mutations.Execute((_, _, resourceRepo, _, groupRepo) =>
        {
            // Read through the transaction-bound repository, exactly as UngroupGroup does. A
            // member filed into this group between an outside read and this commit would be
            // missing from the list — and then not merely skipped: groupRepo.Delete below
            // SET NULLs it, so it survives loose, with its bytes, and with everything derived
            // from it unflagged, inside a group the user was told had been destroyed.
            doomed = resourceRepo.GetForFile(group.FileId).Where(r => r.GroupId == id).ToList();

            foreach (var resource in doomed)
            {
                resourceRepo.Delete(resource.Id);
            }

            groupRepo.Delete(id);
        });

        // Outside the callback: filesystem work never runs inside a transaction, because a
        // rollback cannot put the bytes back.
        foreach (var path in doomed.Select(r => r.StoredPath).OfType<string>())
        {
            AfterCommit(() => storage.Delete(path));
        }

        // Every member, not only the ones with bytes: an answer citing a deleted note is
        // exactly as stale as one citing deleted bytes.
        foreach (var resource in doomed)
        {
            AfterCommit(() => provenanceInvalidator?.InvalidateForResource(resource.Id));
        }
    }

    public Resource AddLink(ProjectFileId fileId, string title, string url)
    {
        RequireUnlinked(fileId);
        return AddAndIndex(Resource.CreateLink(fileId, title, url, clock.Now));
    }

    public Resource AddNote(ProjectFileId fileId, string title, string content)
        => AddAndIndex(NewNote(fileId, title, content));

    /// <summary>A validated note for an ordinary File, not yet written.</summary>
    private Resource NewNote(ProjectFileId fileId, string title, string content)
    {
        RequireUnlinked(fileId);
        return Resource.CreateNote(fileId, title, content, clock.Now);
    }

    /// <summary>Imports a document or image: bytes are copied into app-controlled storage.</summary>
    public Resource ImportFile(ProjectFileId fileId, ResourceKind kind, string sourcePath, string? title = null)
    {
        var file = files.GetById(fileId)
            ?? throw new DomainException("That file no longer exists.");
        RequireUnlinked(fileId);
        var project = Require(file.ProjectId);
        var originalName = Path.GetFileName(sourcePath);
        if (!SupportedImports.Accepts(kind, originalName))
        {
            // Refused before the bytes move: the picker's filter is advisory — its
            // filename box accepts any typed path — so this is where the type check lives.
            throw new DomainException(SupportedImports.RefusalFor(kind, originalName));
        }

        var id = ResourceId.New();

        // The last place an unclaimed parent still reaches FolderFor. If the startup
        // backfill skipped this Project, its segment is empty and the document lands in
        // the resources root instead of a named folder. That is untidy, not lossy: Store
        // disambiguates on collision, the row records where the bytes actually went, and
        // the reconcile that runs once the Project is claimed relocates it. Guarding here
        // would mean refusing the import outright, which is a worse answer than storing it
        // somewhere findable.
        //
        // The File's group folders go with it, for the same reason the reconciler passes
        // them: an import arrives loose, and a loose document must never be handed a folder
        // name a group has claimed. Store's own disk probe cannot cover this — the group's
        // directory is missing exactly when it matters, straight after a parent rename or
        // while the group is still empty — and an import that took the name would leave the
        // group unable to create its directory ever again. Under the unclaimed parent above
        // there is normally nothing to name — CreateGroup refuses beneath one — so this
        // costs that path a query and changes nothing about it.
        var storedPath = storage.Store(
            ResourceLayout.FolderFor(project, file),
            ResourceLayout.FileNameFor(originalName, id.ToString()),
            sourcePath,
            ResourceLayout.ClaimedFolders(project, file, groups.GetForFile(fileId)));
        var resource = Resource.Rehydrate(
            id, fileId, kind,
            string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(originalName) : title.Trim(),
            null, null, originalName, storedPath, clock.Now, ResourceIndexState.Pending, clock.Now,
            groupId: null, drive: null, pinnedAt: null, customTitle: null); // A newly imported resource arrives loose in the File.
        return AddAndIndex(resource);
    }

    /// <summary>
    /// Retitles a resource. A stored document's on-disk name comes from its original
    /// file name, not its title, so this never moves bytes and needs no reconcile.
    /// </summary>
    public Resource RenameResource(ResourceId id, string title)
    {
        var resource = resources.GetById(id)
            ?? throw new DomainException("That resource no longer exists.");
        RequireUnlinked(resource.FileId);
        resource.Rename(title, clock.Now);
        resources.Update(resource);
        return resource;
    }

    /// <summary>
    /// Removes one resource. The row goes first, inside a transaction; the bytes go
    /// only once that commits. A failure therefore orphans bytes — invisible and
    /// tolerated by the reconciler — rather than leaving a row pointing at a file
    /// that no longer exists.
    /// </summary>
    public void DeleteResource(ResourceId id)
    {
        if (resources.GetById(id) is not { } resource)
        {
            return;
        }

        RequireUnlinked(resource.FileId);
        mutations.Execute((_, _, resourceRepo, _, _) => resourceRepo.Delete(id));

        if (resource.StoredPath is { } storedPath)
        {
            AfterCommit(() => storage.Delete(storedPath));
        }

        // A removed source flags everything derived from it as Needs review. Isolated
        // from the byte delete above so a file that refuses to go cannot leave derived
        // items citing a source that is already gone.
        AfterCommit(() => provenanceInvalidator?.InvalidateForResource(id));
    }

    /// <summary>Edits a note's content: re-indexes it and flags derived items for review.</summary>
    public Resource UpdateNote(ResourceId id, string content)
    {
        var resource = resources.GetById(id)
            ?? throw new DomainException("That resource no longer exists.");
        RequireUnlinked(resource.FileId);
        resource.UpdateNoteContent(content, clock.Now);
        indexer.Index(resource);
        resources.Update(resource);
        provenanceInvalidator?.InvalidateForResource(id);
        return resource;
    }

    /// <summary>
    /// A project's Board. With a non-blank query every match comes back in
    /// <see cref="BoardView.Cards"/> and nothing is pinned-split; the match is
    /// <see cref="IResourceRepository.SearchInProject"/>'s (title, custom title and indexed
    /// text, which for a note includes its content). Otherwise pinned cards come first in pin
    /// order and the rest newest first. <paramref name="fileId"/> narrows either to one File.
    /// </summary>
    public BoardView GetBoard(ProjectId projectId, ProjectFileId? fileId, string? query)
    {
        var projectFiles = files.GetForProject(projectId).ToDictionary(f => f.Id);
        if (fileId is { } only && !projectFiles.ContainsKey(only))
        {
            return new BoardView([], []);
        }

        var term = query?.Trim() ?? string.Empty;
        var searching = term.Length > 0;
        var found = searching
            ? resources.SearchInProject(projectId, term)
            : projectFiles.Keys.SelectMany(resources.GetForFile).ToList();
        var cards = found
            .Where(r => projectFiles.ContainsKey(r.FileId) && (fileId is null || r.FileId == fileId))
            .Select(r => ToCard(r, projectFiles[r.FileId]))
            .ToList();

        var rest = (searching ? cards : cards.Where(c => c.PinnedAt is null))
            .OrderByDescending(c => c.AddedAt)
            .ToList();
        var pinned = searching
            ? []
            : cards.Where(c => c.PinnedAt is not null).OrderBy(c => c.PinnedAt).ThenBy(c => c.AddedAt).ToList();
        return new BoardView(pinned, rest);
    }

    private static BoardCard ToCard(Resource resource, ProjectFile file)
        => new(
            resource.Id, resource.FileId, file.Title, file.LinkKind, resource.Kind, resource.DisplayTitle,
            resource.Kind == ResourceKind.Document ? ExtensionOf(resource.OriginalFileName) : null,
            resource.Url, resource.Kind == ResourceKind.Note ? NotePreview(resource.Content) : null,
            resource.StoredPath, resource.AddedAt, resource.PinnedAt, resource.OriginalFileName,
            resource.ModifiedAt, resource.GroupId);

    private static string? ExtensionOf(string? fileName)
    {
        var extension = Path.GetExtension(fileName ?? string.Empty).TrimStart('.');
        return extension.Length == 0 ? null : extension.ToUpperInvariant();
    }

    /// <summary>The first two non-empty lines of a note, joined by a newline; null when it has none.</summary>
    private static string? NotePreview(string? content)
    {
        var lines = (content ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Length > 0)
            .Take(2)
            .ToList();
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }

    /// <summary>
    /// Pins a card to the top of its Board. Allowed on linked cards: pinning changes neither
    /// the bytes nor the identity, so no reconcile and no provenance invalidation.
    /// </summary>
    public void PinResource(ResourceId id)
    {
        var resource = RequireResource(id);
        resource.Pin(clock.Now);
        resources.Update(resource);
    }

    public void UnpinResource(ResourceId id)
    {
        var resource = RequireResource(id);
        resource.Unpin(clock.Now);
        resources.Update(resource);
    }

    /// <summary>
    /// Renames a card. An ordinary card renames its <see cref="Resource.Title"/>, as
    /// <see cref="RenameResource"/> does. A card in a linked File can't go through that path
    /// (its contents change only at the source), so it sets <see cref="Resource.CustomTitle"/>
    /// instead, which sync never touches; a blank name clears it and the source title returns.
    /// </summary>
    public Resource RenameCard(ResourceId id, string title)
    {
        var resource = RequireResource(id);
        if (files.GetById(resource.FileId)?.LinkKind is null)
        {
            return RenameResource(id, title);
        }

        resource.SetCustomTitle(title, clock.Now);
        resources.Update(resource);
        return resource;
    }

    private Resource RequireResource(ResourceId id)
        => resources.GetById(id) ?? throw new DomainException("That resource no longer exists.");

    public IReadOnlyList<Resource> GetResources(ProjectFileId fileId) => resources.GetForFile(fileId);

    /// <summary>Absolute path of a stored document/image, or null for links/notes.</summary>
    public string? ResolveStoredPath(Resource resource)
        => resource.StoredPath is { } storedPath ? storage.ResolvePath(storedPath) : null;

    /// <summary>Absolute path of a stored relative path, as a Board card carries it.</summary>
    public string ResolveStoredFile(string storedPath) => storage.ResolvePath(storedPath);

    public int CountResources(ProjectFileId fileId) => resources.CountForFile(fileId);

    /// <summary>Open and recently completed tasks for the project view.</summary>
    public (IReadOnlyList<TaskItem> Open, IReadOnlyList<TaskItem> RecentlyCompleted) GetProjectTasks(
        ProjectId projectId, int recentCount = 3)
    {
        var all = tasks.GetAll().Where(t => t.ProjectId == projectId).ToList();
        var open = all.Where(t => !t.IsCompleted).OrderBy(t => t.CreatedAt).ToList();
        var recent = all.Where(t => t.IsCompleted)
            .OrderByDescending(t => t.CompletedAt)
            .Take(recentCount)
            .ToList();
        return (open, recent);
    }

    /// <summary>How many completed rows the scheduled-work area keeps visible.</summary>
    public const int RecentlyCompletedLimit = 5;

    /// <summary>How far a recurring series is expanded around today.</summary>
    private const int RecurringWindowDays = 14;

    /// <summary>
    /// The project's scheduled work, resolved entirely through its tasks' sessions.
    /// One-off sessions are never dropped: incomplete elapsed rows turn Overdue until
    /// resolved; completed occurrences trail the active rows as a restrained
    /// recently-completed set. Repeating sessions expand sparsely around today.
    /// </summary>
    public IReadOnlyList<ProjectScheduledBlock> GetScheduledBlocks(ProjectId projectId)
    {
        var today = clock.Today;
        var nowTime = TimeOnly.FromDateTime(clock.Now.LocalDateTime);
        var rows = new List<ProjectScheduledBlock>();

        foreach (var task in tasks.GetAll().Where(t => t.ProjectId == projectId))
        {
            foreach (var block in blocks.GetForTask(task.Id))
            {
                rows.AddRange(SessionRows(block, task, today, nowTime));
            }
        }

        var active = rows
            .Where(row => row.State != ProjectBlockState.Done)
            .OrderBy(row => row.Date)
            .ThenBy(row => row.StartTime);
        var completed = rows
            .Where(row => row.State == ProjectBlockState.Done)
            .OrderByDescending(row => row.Date)
            .ThenByDescending(row => row.StartTime)
            .Take(RecentlyCompletedLimit);
        return active.Concat(completed).ToList();
    }

    private IEnumerable<ProjectScheduledBlock> SessionRows(
        CalendarBlock block, Domain.Tasks.TaskItem task, DateOnly today, TimeOnly nowTime)
    {
        var title = task.Title;
        if (block.Recurrence is null)
        {
            // Resolved-but-not-done outcomes (Needs more time, Didn't happen) leave the
            // schedule quietly; the task itself returns to the open lists instead.
            if (block.Outcome is BlockOutcome.NeedsMoreTime or BlockOutcome.DidntHappen)
            {
                yield break;
            }

            var state = block.Outcome == BlockOutcome.Done || task.IsCompleted
                ? ProjectBlockState.Done
                : IsUpcoming(block.Date, block.EndTime, today, nowTime)
                    ? ProjectBlockState.Upcoming
                    : ProjectBlockState.Overdue;
            yield return new ProjectScheduledBlock(block, block.Date, title, state);
            yield break;
        }

        // Repeating sessions stay sparse: the next incomplete upcoming occurrence,
        // recently completed occurrences, and at most one Overdue row (see
        // OverdueOccurrence). Occurrences are where they sit now: a skipped one is not
        // listed, a moved one is listed at its shown date and times, and completion is read
        // by the original date.
        var blockExceptions = exceptions.GetForBlock(block.Id);
        var occurrences = OccurrenceExpansion.Expand(
            block, blockExceptions, today.AddDays(-RecurringWindowDays), today.AddDays(RecurringWindowDays));
        var done = new Dictionary<DateOnly, bool>();
        ExpandedOccurrence? nextUpcoming = null;
        foreach (var occurrence in occurrences)
        {
            var isDone = completions.Get(block.Id, occurrence.OriginalDate) is not null;
            done[occurrence.OriginalDate] = isDone;
            if (isDone)
            {
                yield return OccurrenceRow(block, title, occurrence, ProjectBlockState.Done);
            }

            if (!isDone && IsUpcoming(occurrence.Date, occurrence.EndTime, today, nowTime))
            {
                nextUpcoming ??= occurrence;
            }
        }

        if (OverdueOccurrence(block, blockExceptions, occurrences, done, today, nowTime) is { } overdue)
        {
            yield return OccurrenceRow(block, title, overdue, ProjectBlockState.Overdue);
        }

        if (nextUpcoming is { } upcoming)
        {
            yield return OccurrenceRow(block, title, upcoming, ProjectBlockState.Upcoming);
        }
    }

    /// <summary>
    /// A repeating session's one Overdue row, if it has one. It is decided by the most recent
    /// occurrence whose place in the series (its original date at the series' end) has
    /// elapsed, among every occurrence the series has in the window, skipped and moved ones
    /// included. When that occurrence is complete, skipped, or moved to a time still ahead,
    /// there is no row, and the older ones go quietly instead of resurfacing; otherwise the
    /// row is that occurrence, where it sits now. An occurrence moved from a place still ahead
    /// to a time already past decides at the time it sits at, unless a place that elapsed
    /// after it decides instead.
    /// </summary>
    private ExpandedOccurrence? OverdueOccurrence(
        CalendarBlock block,
        IReadOnlyList<OccurrenceException> blockExceptions,
        IReadOnlyList<ExpandedOccurrence> occurrences,
        IReadOnlyDictionary<DateOnly, bool> done,
        DateOnly today,
        TimeOnly now)
    {
        // Every place the series has in the window, and every moved occurrence listed in it.
        var originalDates = occurrences
            .Where(occurrence => occurrence.IsMoved)
            .Select(occurrence => occurrence.OriginalDate)
            .ToHashSet();
        var to = today.AddDays(RecurringWindowDays);
        for (var date = today.AddDays(-RecurringWindowDays); date <= to; date = date.AddDays(1))
        {
            if (block.OccursOn(date))
            {
                originalDates.Add(date);
            }
        }

        DateTime? decidedAt = null;
        var decider = default(ExpandedOccurrence);
        foreach (var originalDate in originalDates)
        {
            var sits = OccurrenceExpansion.At(block, blockExceptions, originalDate);
            DateTime? at = !IsUpcoming(originalDate, block.EndTime, today, now)
                ? originalDate.ToDateTime(block.EndTime)
                : sits.IsMoved && !IsUpcoming(sits.Date, sits.EndTime, today, now)
                    ? sits.Date.ToDateTime(sits.EndTime)
                    : null;
            if (at is { } point
                && (decidedAt is not { } latest
                    || point > latest
                    || (point == latest && originalDate > decider.OriginalDate)))
            {
                decidedAt = point;
                decider = sits;
            }
        }

        if (decidedAt is null)
        {
            return null;
        }

        var skipped = blockExceptions.Any(exception => exception.Kind == OccurrenceExceptionKind.Skip
            && exception.OccurrenceDate == decider.OriginalDate
            && exception.AppliesTo(block));
        if (skipped || IsUpcoming(decider.Date, decider.EndTime, today, now))
        {
            return null;
        }

        var isDone = done.TryGetValue(decider.OriginalDate, out var known)
            ? known
            : completions.Get(block.Id, decider.OriginalDate) is not null;
        return isDone ? null : decider;
    }

    private static ProjectScheduledBlock OccurrenceRow(
        CalendarBlock block, string title, ExpandedOccurrence occurrence, ProjectBlockState state)
        => new(block, occurrence.Date, title, state)
        {
            OriginalDate = occurrence.OriginalDate,
            StartTime = occurrence.StartTime,
            EndTime = occurrence.EndTime,
        };

    private static bool IsUpcoming(DateOnly date, TimeOnly endTime, DateOnly today, TimeOnly now)
        => date > today || (date == today && endTime > now);

    private Resource AddAndIndex(Resource resource)
    {
        resources.Add(resource);
        indexer.Index(resource);
        resources.Update(resource);
        return resource;
    }

    private Project Require(ProjectId id)
        => projects.GetById(id) ?? throw new DomainException("That project no longer exists.");
}
