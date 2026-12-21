using Launcher21.Models.Apps;

namespace Launcher21.Tests;

[Collection("AppStorage")]
public sealed class CustomAppCategoriesTests
{
    public CustomAppCategoriesTests() => SimpleStorage.Reset();

    [Fact]
    public void AddPersistsTrimmedNameAndStableDistinctKeys()
    {
        var first = CustomAppCategories.Add("  Familie  ");
        var second = CustomAppCategories.Add("Arbeit");
        var saved = CustomAppCategories.Load();
        Assert.Equal("Familie", saved[0].Name);
        Assert.Equal(first.Key, saved[0].Key);
        Assert.NotEqual(first.Key, second.Key);
        Assert.Equal(2, saved.Count);
    }

    [Fact]
    public void DuplicateAndEmptyNamesAreRejected()
    {
        CustomAppCategories.Add("Familie");
        Assert.Throws<ArgumentException>(() => CustomAppCategories.Add(" familie "));
        Assert.Throws<ArgumentException>(() => CustomAppCategories.Add("  "));
        Assert.Single(CustomAppCategories.Load());
    }

    [Fact]
    public void FailedSaveIsReportedWithoutNotification()
    {
        var calls = 0;
        EventHandler handler = (_, _) => calls++;
        CustomAppCategories.Changed += handler;
        try
        {
            SimpleStorage.FailWrites = true;
            Assert.Throws<IOException>(() => CustomAppCategories.Add("Test"));
            Assert.Empty(CustomAppCategories.Load());
            Assert.Equal(0, calls);
        }
        finally { CustomAppCategories.Changed -= handler; }
    }
}
