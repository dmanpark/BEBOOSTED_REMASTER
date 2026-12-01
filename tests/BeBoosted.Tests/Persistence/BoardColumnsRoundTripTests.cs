using BeBoosted.Domain.Projects;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// The pin and the custom title survive a write and a read through the real resource
/// repository, and the project search sees a card by its custom title.
/// </summary>
public sealed class BoardColumnsRoundTripTests : IDisposable
{
    private readonly ResourceGroupFixture _f = new();

    [Fact]
    public void PinAndCustomTitle_RoundTripThroughAddAndUpdate()
    {
        var resource = Resource.CreateLink(_f.File.Id, "Site", "https://example.com", _f.Now);
        resource.Pin(_f.Now.AddMinutes(1));
        resource.SetCustomTitle("Our supplier", _f.Now.AddMinutes(2));
        _f.Resources.Add(resource);

        var added = _f.Resources.GetById(resource.Id)!;
        Assert.Equal(_f.Now.AddMinutes(1), added.PinnedAt);
        Assert.Equal("Our supplier", added.CustomTitle);

        added.Unpin(_f.Now.AddMinutes(3));
        added.SetCustomTitle(null, _f.Now.AddMinutes(3));
        _f.Resources.Update(added);
        var cleared = _f.Resources.GetById(resource.Id)!;
        Assert.Null(cleared.PinnedAt);
        Assert.Null(cleared.CustomTitle);

        cleared.Pin(_f.Now.AddMinutes(4));
        cleared.SetCustomTitle("Renamed", _f.Now.AddMinutes(4));
        _f.Resources.Update(cleared);
        var updated = Assert.Single(_f.Resources.GetForFile(_f.File.Id));
        Assert.Equal(_f.Now.AddMinutes(4), updated.PinnedAt);
        Assert.Equal("Renamed", updated.CustomTitle);
    }

    [Fact]
    public void SearchInProject_FindsACardByItsCustomTitleOnly()
    {
        var resource = Resource.CreateLink(_f.File.Id, "Site", "https://example.com", _f.Now);
        resource.SetCustomTitle("Balsa supplier", _f.Now);
        _f.Resources.Add(resource);

        var found = Assert.Single(_f.Resources.SearchInProject(_f.Project.Id, "balsa"));

        Assert.Equal(resource.Id, found.Id);
        Assert.Equal("Balsa supplier", found.CustomTitle);
        Assert.Empty(_f.Resources.SearchInProject(_f.Project.Id, "nothing like it"));
    }

    public void Dispose() => _f.Dispose();
}
