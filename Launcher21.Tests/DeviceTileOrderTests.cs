using Launcher21.Models.Devices;

namespace Launcher21.Tests;

public class DeviceTileOrderTests
{
    // Tiles are written as "section:id"; an empty section means "no group"
    private static string Apply(string items, string visible, string? sectionOrder = null) =>
        string.Join(" ", DeviceTileOrder.Apply(items.Split(' '), x => x, x => x.Split(':')[0],
            visible.Split(' ', StringSplitOptions.RemoveEmptyEntries), sectionOrder?.Split(' ')));

    [Fact]
    public void FlatListFollowsVisibleOrder() =>
        Assert.Equal(":c :a :b", Apply(":a :b :c", ":c :a :b"));

    [Fact]
    public void InvisibleTilesKeepTheirPlace() =>
        Assert.Equal(":c :x :a :y :b", Apply(":a :x :b :y :c", ":c :a :b"));

    [Fact]
    public void MovingFirstTileDoesNotChangeGroupOrder() =>
        Assert.Equal("A:2 A:1 B:1 B:2", Apply("A:1 B:1 A:2 B:2", "A:2 A:1 B:1 B:2", "A B"));

    [Fact]
    public void GroupHeadersDefineGroupOrder() =>
        Assert.Equal(":n B:1 B:2 A:1 A:2", Apply("A:1 :n A:2 B:1 B:2", ":n", "B A"));

    [Fact]
    public void MovedHeaderOfExpandedGroupKeepsTileOrder() =>
        Assert.Equal("B:1 B:2 A:1 A:2", Apply("A:1 A:2 B:1 B:2", "A:1 A:2 B:1 B:2", "B A"));

    [Fact]
    public void SectionsWithoutOrderKeepTheirSlots() =>
        Assert.Equal("L:2 S:1 L:1 S:2", Apply("L:1 S:1 L:2 S:2", "L:2 L:1 S:1 S:2"));

    [Fact]
    public void UnknownVisibleTilesAreIgnored() =>
        Assert.Equal(":b :a", Apply(":a :b", ":gone :b :a"));
}
