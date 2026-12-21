using Launcher21.Models.Apps;

namespace Launcher21
{
    public sealed class SimpleStorage(string group)
    {
        private static readonly Dictionary<string, string> Values = [];
        public static bool FailWrites { get; set; }
        public static void Reset() { Values.Clear(); FailWrites = false; }
        public string Get(string key, string defaultValue) => Values.GetValueOrDefault(group + key, defaultValue);
        public bool Put(string key, string value)
        {
            if (FailWrites) return false;
            Values[group + key] = value;
            return true;
        }
    }
}

namespace Launcher21.Tests
{
    [Collection("AppStorage")]
    public sealed class AppGroupsTests
    {
        public AppGroupsTests() => SimpleStorage.Reset();

        [Fact]
        public void GroupsPersistAndAppsCanBelongToMultipleGroups()
        {
            AppGroups.Save([new AppGroup { Id = 1000, Name = "Arbeit" }, new AppGroup { Id = 1001, Name = "Reise" }]);
            AppGroups.AddApps("custom:1000", ["com.example.app", "COM.EXAMPLE.APP"]);
            AppGroups.AddApps("custom:1001", ["com.example.app"]);

            var groups = AppGroups.Load();
            Assert.Equal(new[] { "com.example.app" }, groups[0].Packages);
            Assert.Equal(new[] { "com.example.app" }, groups[1].Packages);
            Assert.Equal("Arbeit", groups[0].Name);
        }

        [Fact]
        public void ReorderingVisibleSubsetPreservesHiddenMembers()
        {
            AppGroups.Save([new AppGroup { Id = 1000, Name = "Test", Packages = ["a", "hidden", "b", "c"] }]);
            AppGroups.SetOrder("custom:1000", ["c", "a", "b"]);
            Assert.Equal(new[] { "c", "hidden", "a", "b" }, AppGroups.Load()[0].Packages);
        }

        [Fact]
        public void InvalidOrderingDoesNotOverwriteSavedGroup()
        {
            AppGroups.Save([new AppGroup { Id = 1000, Name = "Test", Packages = ["a", "b"] }]);
            Assert.Throws<ArgumentException>(() => AppGroups.SetOrder("custom:1000", ["a", "missing"]));
            Assert.Equal(new[] { "a", "b" }, AppGroups.Load()[0].Packages);
            Assert.Throws<InvalidOperationException>(() => AppGroups.AddApps("custom:9999", ["a"]));
        }

        [Fact]
        public void InvalidGroupsAndFailedWritesAreReported()
        {
            Assert.Throws<InvalidDataException>(() => AppGroups.Save([
                new AppGroup { Id = 1000, Name = " Test " }, new AppGroup { Id = 1001, Name = "test" }]));
            SimpleStorage.FailWrites = true;
            Assert.Throws<IOException>(() => AppGroups.Save([new AppGroup { Id = 1000, Name = "Test" }]));
        }

        [Fact]
        public void SuccessfulChangesNotifyOtherConsumersButFailedWritesDoNot()
        {
            int notifications = 0;
            EventHandler handler = (_, _) => notifications++;
            AppGroups.Changed += handler;
            try
            {
                AppGroups.Save([new AppGroup { Id = 1000, Name = "Test" }]);
                AppGroups.AddApps("custom:1000", ["app"]);
                SimpleStorage.FailWrites = true;
                Assert.Throws<IOException>(() => AppGroups.Save([]));
                Assert.Equal(2, notifications);
                Assert.Single(AppGroups.Load());
            }
            finally { AppGroups.Changed -= handler; }
        }
    }
}
