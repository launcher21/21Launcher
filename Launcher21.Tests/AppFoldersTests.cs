using Launcher21.Models.Apps;

namespace Launcher21.Tests;

[Collection("AppStorage")]
public sealed class AppFoldersTests
{
    public AppFoldersTests() => SimpleStorage.Reset();

    [Fact]
    public void CreateAndAddPersistExclusiveMembership()
    {
        AppFolders.Create("Ordner", "a", "b");
        var folder = Assert.Single(AppFolders.Load());
        AppFolders.Add(folder.Key, "c");
        Assert.Equal(new[] { "a", "b", "c" }, Assert.Single(AppFolders.Load()).Packages);
        Assert.Throws<InvalidOperationException>(() => AppFolders.Create("Andere", "A", "d"));
        Assert.Throws<InvalidOperationException>(() => AppFolders.Add(folder.Key, "B"));
        Assert.Equal(3, Assert.Single(AppFolders.Load()).Packages.Count);
    }

    [Fact]
    public void RemovingPenultimateMemberDissolvesFolder()
    {
        AppFolders.Create("Ordner", "a", "b");
        var key = Assert.Single(AppFolders.Load()).Key;
        AppFolders.Add(key, "c");
        AppFolders.Remove(key, "c");
        Assert.Equal(new[] { "a", "b" }, Assert.Single(AppFolders.Load()).Packages);
        AppFolders.Remove(key, "a");
        Assert.Empty(AppFolders.Load());
    }

    [Fact]
    public void RenameAndDissolvePersist()
    {
        AppFolders.Create("Alt", "a", "b");
        var key = Assert.Single(AppFolders.Load()).Key;
        AppFolders.Rename(key, "  Neu  ");
        Assert.Equal("Neu", Assert.Single(AppFolders.Load()).Name);
        AppFolders.Dissolve(key);
        Assert.Empty(AppFolders.Load());
    }

    [Fact]
    public void FavoriteFlagPersistsAndNotifiesOnlyOnChange()
    {
        AppFolders.Create("Ordner", "a", "b");
        var key = Assert.Single(AppFolders.Load()).Key;
        Assert.False(Assert.Single(AppFolders.Load()).Favorite);
        int calls = 0;
        EventHandler handler = (_, _) => calls++;
        AppFolders.Changed += handler;
        try
        {
            AppFolders.SetFavorite(key, true);
            AppFolders.SetFavorite(key, true);
            Assert.True(Assert.Single(AppFolders.Load()).Favorite);
            Assert.Equal(1, calls);
            AppFolders.SetFavorite(key, false);
            Assert.False(Assert.Single(AppFolders.Load()).Favorite);
            Assert.Throws<InvalidOperationException>(() => AppFolders.SetFavorite("folder:0", true));
        }
        finally { AppFolders.Changed -= handler; }
    }

    [Fact]
    public void FavoriteFlagSurvivesAddRemoveAndRename()
    {
        AppFolders.Create("Ordner", "a", "b");
        var key = Assert.Single(AppFolders.Load()).Key;
        AppFolders.SetFavorite(key, true);
        AppFolders.Add(key, "c");
        AppFolders.Remove(key, "c");
        AppFolders.Rename(key, "Neu");
        Assert.True(Assert.Single(AppFolders.Load()).Favorite);
    }

    [Fact]
    public void FailedFavoriteSaveKeepsFlagAndRaisesNoEvent()
    {
        AppFolders.Create("Ordner", "a", "b");
        var key = Assert.Single(AppFolders.Load()).Key;
        int calls = 0;
        EventHandler handler = (_, _) => calls++;
        AppFolders.Changed += handler;
        try
        {
            SimpleStorage.FailWrites = true;
            Assert.Throws<IOException>(() => AppFolders.SetFavorite(key, true));
            Assert.False(Assert.Single(AppFolders.Load()).Favorite);
            Assert.Equal(0, calls);
        }
        finally { AppFolders.Changed -= handler; }
    }

    [Fact]
    public void FilteredFolderContainsOnlyMatchingAppsInFolderOrder()
    {
        var folder = new AppFolder { Id = 1, Name = "Test", Packages = ["a", "b", "c"] };
        Assert.Equal(new[] { "a", "c" }, AppFolders.MatchingPackages(folder, ["C", "a", "other"]));
        Assert.Empty(AppFolders.MatchingPackages(folder, ["other"]));
    }

    [Fact]
    public void SortingFilteredAppsKeepsHiddenAppsInTheirSlots()
    {
        Assert.Equal(new[] { 4, 2, 3, 1, 5 },
            AppFolders.MergeSortOrder([1, 2, 3, 4, 5], [4, 3, 1]));
        Assert.Throws<InvalidOperationException>(() => AppFolders.MergeSortOrder([1, 2], [1, 3]));
        Assert.Throws<InvalidOperationException>(() => AppFolders.MergeSortOrder([1, 2], [1, 1]));
    }

    [Fact]
    public void FailedSaveDoesNotChangeContentsOrNotify()
    {
        AppFolders.Create("Ordner", "a", "b");
        var key = Assert.Single(AppFolders.Load()).Key;
        int calls = 0;
        EventHandler handler = (_, _) => calls++;
        AppFolders.Changed += handler;
        try
        {
            SimpleStorage.FailWrites = true;
            Assert.Throws<IOException>(() => AppFolders.Add(key, "c"));
            Assert.Equal(new[] { "a", "b" }, Assert.Single(AppFolders.Load()).Packages);
            Assert.Equal(0, calls);
        }
        finally { AppFolders.Changed -= handler; }
    }
}
