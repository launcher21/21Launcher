using System.Text.Json;
using System.Text.Json.Serialization;

namespace Launcher21.Models.Apps;

public sealed class AppGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<string> Packages { get; set; } = [];
    [JsonIgnore]
    public string Key => AppGroups.Prefix + Id;
}

public static class AppGroups
{
    public const string Prefix = "custom:";
    public const string ManageKey = "manage-groups";
    private const string StorageKey = "Groups";
    private static readonly object Sync = new();
    private static readonly SimpleStorage Storage = new("AppGroups");
    public static event EventHandler? Changed;

    public static bool IsGroup(string key) => key.StartsWith(Prefix, StringComparison.Ordinal);

    public static List<AppGroup> Load()
    {
        lock (Sync)
        {
            var json = Storage.Get(StorageKey, string.Empty);
            var groups = string.IsNullOrEmpty(json) ? [] :
                JsonSerializer.Deserialize<List<AppGroup>>(json) ?? throw new InvalidDataException("Invalid app groups data.");
            Validate(groups);
            return groups;
        }
    }

    public static void Save(List<AppGroup> groups)
    {
        lock (Sync)
        {
            Validate(groups);
            if (!Storage.Put(StorageKey, JsonSerializer.Serialize(groups)))
                throw new IOException("Could not save app groups.");
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    private static void Validate(List<AppGroup> groups)
    {
        if (groups.Any(g => g is null || g.Id < 1000 || g.Id == int.MaxValue ||
            string.IsNullOrWhiteSpace(g.Name) || g.Packages is null ||
            g.Packages.Any(string.IsNullOrWhiteSpace) ||
            g.Packages.Distinct(StringComparer.OrdinalIgnoreCase).Count() != g.Packages.Count) ||
            groups.Select(g => g.Id).Distinct().Count() != groups.Count ||
            groups.Select(g => g.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != groups.Count)
            throw new InvalidDataException("Invalid app groups data.");
    }

    public static void AddApps(string key, IEnumerable<string> packages)
    {
        lock (Sync)
        {
            var groups = Load();
            var group = groups.FirstOrDefault(g => g.Key == key)
                ?? throw new InvalidOperationException("App group not found.");
            foreach (var package in packages)
                if (!group.Packages.Contains(package, StringComparer.OrdinalIgnoreCase))
                    group.Packages.Add(package);
            Save(groups);
        }
    }

    public static void SetOrder(string key, IEnumerable<string> packages)
    {
        lock (Sync)
        {
            var groups = Load();
            var group = groups.FirstOrDefault(g => g.Key == key)
                ?? throw new InvalidOperationException("App group not found.");
            var order = packages.ToList();
            var visible = order.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (visible.Count != order.Count || order.Any(package =>
                !group.Packages.Contains(package, StringComparer.OrdinalIgnoreCase)))
                throw new ArgumentException("Invalid app group order.", nameof(packages));
            int index = 0;
            for (int i = 0; i < group.Packages.Count; i++)
                if (visible.Contains(group.Packages[i]))
                    group.Packages[i] = order[index++];
            Save(groups);
        }
    }
}
