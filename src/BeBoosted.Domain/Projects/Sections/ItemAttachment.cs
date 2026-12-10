namespace BeBoosted.Domain.Projects.Sections;

/// <summary>A card (resource) attached to a section item, in the order the item shows them.</summary>
public sealed record ItemAttachment(SectionItemId ItemId, ResourceId ResourceId, int SortOrder);
