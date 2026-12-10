using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Infrastructure.Projects;

namespace BeBoosted.Tests.Support;

/// <summary>
/// Items in a project's Tracker, and cards attached to them, written straight through the real
/// repositories on a <see cref="ResourceGroupFixture"/>'s database, so a move's tests can set up
/// attachments without going through the service they are about to exercise.
/// </summary>
public sealed class AttachmentRig(ResourceGroupFixture f)
{
    private readonly SqliteProjectSectionRepository _sections = new(f.Database.Factory);
    private readonly SqliteSectionItemRepository _items = new(f.Database.Factory);
    private readonly SqliteItemAttachmentRepository _attachments = new(f.Database.Factory);

    /// <summary>A new item in a new Tracker of <paramref name="project"/>.</summary>
    public SectionItem Item(Project project, string title)
    {
        var order = _sections.GetForProject(project.Id).Count;
        var section = ProjectSection.Create(project.Id, SectionKind.Tracker, $"Tracker {order + 1}", null, order, f.Now);
        _sections.Add(section);
        var item = SectionItem.Create(section.Id, title, 0, f.Now);
        _items.Add(item);
        return item;
    }

    public void Attach(SectionItem item, Resource card)
        => _attachments.Add(new ItemAttachment(item.Id, card.Id, _attachments.GetForItem(item.Id).Count));

    /// <summary>The cards attached to <paramref name="item"/>, in its order.</summary>
    public List<ResourceId> AttachedTo(SectionItem item)
        => [.. _attachments.GetForItem(item.Id).Select(a => a.ResourceId)];
}
