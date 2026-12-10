using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Application.Projects;

public interface IProjectRepository
{
    void Add(Project project);

    void Update(Project project);

    void Delete(ProjectId id);

    Project? GetById(ProjectId id);

    IReadOnlyList<Project> GetAll();
}

/// <summary>Areas: the named groups projects sit in. Deleting one leaves its projects, which become "No area".</summary>
public interface IAreaRepository
{
    void Add(Area area);

    void Update(Area area);

    /// <summary>
    /// Writes each area's sort order and modified time in one unit: all of them, or, when
    /// one no longer exists, none.
    /// </summary>
    void SaveOrder(IReadOnlyList<Area> areas);

    /// <summary>Removes the area row only; the database clears its projects' area with ON DELETE SET NULL.</summary>
    void Delete(AreaId id);

    Area? GetById(AreaId id);

    /// <summary>Every area in display order.</summary>
    IReadOnlyList<Area> GetAll();
}

/// <summary>Sections inside a project. Deleting one deletes its items, by the database's ON DELETE CASCADE.</summary>
public interface IProjectSectionRepository
{
    void Add(ProjectSection section);

    void Update(ProjectSection section);

    /// <summary>
    /// Writes each section's sort order and modified time in one unit: all of them, or, when
    /// one no longer exists, none.
    /// </summary>
    void SaveOrder(IReadOnlyList<ProjectSection> sections);

    void Delete(ProjectSectionId id);

    ProjectSection? GetById(ProjectSectionId id);

    /// <summary>A project's sections in display order.</summary>
    IReadOnlyList<ProjectSection> GetForProject(ProjectId projectId);

    /// <summary>
    /// Deletes the <c>item_attachments</c> rows that tie any of <paramref name="resourceIds"/> to
    /// an item in one of <paramref name="projectId"/>'s sections, and returns how many distinct
    /// cards lost one. Here, on the sections repository, because it is the one a project
    /// mutation's unit already binds: a move detaches its cards in the same unit that moves them.
    /// </summary>
    int DetachCards(ProjectId projectId, IReadOnlyCollection<ResourceId> resourceIds);
}

/// <summary>
/// Items inside a section. Deleting one clears it from the tasks linked to it
/// (ON DELETE SET NULL) and changes nothing else about them.
/// </summary>
public interface ISectionItemRepository
{
    void Add(SectionItem item);

    void Update(SectionItem item);

    /// <summary>
    /// Writes each item's sort order and modified time in one unit: all of them, or, when
    /// one no longer exists, none.
    /// </summary>
    void SaveOrder(IReadOnlyList<SectionItem> items);

    void Delete(SectionItemId id);

    SectionItem? GetById(SectionItemId id);

    /// <summary>A section's items in display order.</summary>
    IReadOnlyList<SectionItem> GetForSection(ProjectSectionId sectionId);
}

/// <summary>Dated entries in a Log section. They go with their section, by ON DELETE CASCADE.</summary>
public interface ILogEntryRepository
{
    void Add(LogEntry entry);

    void Update(LogEntry entry);

    void Delete(LogEntryId id);

    LogEntry? GetById(LogEntryId id);

    /// <summary>A section's entries, newest first.</summary>
    IReadOnlyList<LogEntry> GetForSection(ProjectSectionId sectionId);
}

/// <summary>
/// The cards attached to items. A row goes with its item or its card, by ON DELETE CASCADE;
/// attaching never changes the card.
/// </summary>
public interface IItemAttachmentRepository
{
    void Add(ItemAttachment attachment);

    void Remove(SectionItemId itemId, ResourceId resourceId);

    /// <summary>An item's attachments in display order.</summary>
    IReadOnlyList<ItemAttachment> GetForItem(SectionItemId itemId);
}

public interface IProjectFileRepository
{
    void Add(ProjectFile file);

    void Update(ProjectFile file);

    void Delete(ProjectFileId id);

    ProjectFile? GetById(ProjectFileId id);

    IReadOnlyList<ProjectFile> GetForProject(ProjectId projectId);
}

/// <summary>
/// The one level of containers inside a File. Deliberately the same surface
/// <see cref="IProjectFileRepository"/> exposes: a group is a row of its own, so rename,
/// delete, and ordering work the way the rest of the model already works.
/// </summary>
public interface IResourceGroupRepository
{
    void Add(ResourceGroup group);

    void Update(ResourceGroup group);

    /// <summary>
    /// Removes the group row only. Its resources survive and become loose — the database
    /// clears their membership with ON DELETE SET NULL. Destructive deletion of the
    /// members is a separate, explicit act.
    /// </summary>
    void Delete(ResourceGroupId id);

    ResourceGroup? GetById(ResourceGroupId id);

    IReadOnlyList<ResourceGroup> GetForFile(ProjectFileId fileId);
}

public interface IResourceRepository
{
    void Add(Resource resource);

    void Update(Resource resource);

    void Delete(ResourceId id);

    Resource? GetById(ResourceId id);

    IReadOnlyList<Resource> GetForFile(ProjectFileId fileId);

    int CountForFile(ProjectFileId fileId);

    /// <summary>Stores/updates the searchable text extracted by the indexer.</summary>
    void SetIndexText(ResourceId id, string text);

    /// <summary>Case-insensitive text search across every resource in the project.</summary>
    IReadOnlyList<Resource> SearchInProject(ProjectId projectId, string query);
}
