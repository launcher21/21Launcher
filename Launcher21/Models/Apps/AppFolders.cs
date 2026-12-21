using System.Text.Json;
using System.Text.Json.Serialization;

namespace Launcher21.Models.Apps;

public sealed class AppFolder
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<string> Packages { get; set; } = [];
    /// <summary>Package whose list position the folder tile takes (the app the folder was created on).</summary>
    public string? Anchor { get; set; }
    /// <summary>A favorite folder is shown as a folder in the favorites; otherwise only its favorite apps are shown there.</summary>
    public bool Favorite { get; set; }
    [JsonIgnore]
    public string Key => AppFolders.Prefix + Id;
}

public static class AppFolders
{
    public const string Prefix = "folder:";
    private static readonly object Sync = new();
    private static readonly SimpleStorage Storage = new("AppFolders");
    public static event EventHandler? Changed;

    public static bool IsFolder(string? key) => key?.StartsWith(Prefix, StringComparison.Ordinal) == true;

    public static List<AppFolder> Load()
    {
        lock (Sync)
        {
            string json = Storage.Get("Folders", string.Empty);
            var folders = string.IsNullOrEmpty(json) ? [] :
                JsonSerializer.Deserialize<List<AppFolder>>(json) ?? throw new InvalidDataException("Invalid folders.");
            Validate(folders);
            return folders;
        }
    }

    public static List<string> MatchingPackages(AppFolder folder, IEnumerable<string> matchingPackages)
    {
        var matching = matchingPackages.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return folder.Packages.Where(matching.Contains).ToList();
    }

    public static List<int> MergeSortOrder(IEnumerable<int> currentOrder, IEnumerable<int> visibleOrder)
    {
        var current = currentOrder.ToList();
        var visible = visibleOrder.ToList();
        var visibleSet = visible.ToHashSet();
        if (visibleSet.Count != visible.Count || visibleSet.Except(current).Any())
            throw new InvalidOperationException("Invalid visible app order.");
        var replacements = new Queue<int>(visible);
        return current.Select(id => visibleSet.Contains(id) ? replacements.Dequeue() : id).ToList();
    }

    private static void Validate(List<AppFolder> folders)
    {
        if (folders.Any(f => f is null || f.Id <= 0 || f.Id == int.MaxValue ||
            string.IsNullOrWhiteSpace(f.Name) || f.Packages is null || f.Packages.Count < 2 ||
            f.Packages.Any(string.IsNullOrWhiteSpace)) ||
            folders.Select(f => f.Id).Distinct().Count() != folders.Count ||
            folders.SelectMany(f => f.Packages).Distinct(StringComparer.OrdinalIgnoreCase).Count() != folders.Sum(f => f.Packages.Count))
            throw new InvalidDataException("Invalid folders.");
    }

    private static void Save(List<AppFolder> folders)
    {
        Validate(folders);
        if (!Storage.Put("Folders", JsonSerializer.Serialize(folders)))
            throw new IOException("Could not save app folders.");
    }

    public static void Create(string name, string first, string second)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second) ||
            string.Equals(first, second, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Invalid folder.");
        lock (Sync)
        {
            var folders = Load();
            if (folders.Any(f => f.Packages.Contains(first, StringComparer.OrdinalIgnoreCase) ||
                f.Packages.Contains(second, StringComparer.OrdinalIgnoreCase)))
                throw new InvalidOperationException("App already belongs to a folder.");
            int id;
            do { id = System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, int.MaxValue); }
            while (folders.Any(f => f.Id == id));
            folders.Add(new AppFolder { Id = id, Name = name.Trim(), Packages = [first, second], Anchor = first });
            Save(folders);
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Add(string key, string package)
    {
        lock (Sync)
        {
            var folders = Load();
            var folder = folders.FirstOrDefault(f => f.Key == key) ?? throw new InvalidOperationException("Folder not found.");
            if (folders.Any(f => f.Packages.Contains(package, StringComparer.OrdinalIgnoreCase)))
                throw new InvalidOperationException("App already belongs to a folder.");
            folder.Packages.Add(package);
            Save(folders);
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Remove(string key, string package) => Remove(key, [package]);

    /// <summary>Removes the apps in one step; a folder left with fewer than two apps is dissolved.</summary>
    public static void Remove(string key, IEnumerable<string> packages)
    {
        var remove = packages.ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (Sync)
        {
            var folders = Load();
            var folder = folders.FirstOrDefault(f => f.Key == key) ?? throw new InvalidOperationException("Folder not found.");
            if (remove.Count == 0 || folder.Packages.RemoveAll(remove.Contains) == 0)
                throw new InvalidOperationException("App not found in folder.");
            if (folder.Anchor is null || remove.Contains(folder.Anchor)) folder.Anchor = folder.Packages.FirstOrDefault();
            if (folder.Packages.Count < 2) folders.Remove(folder);
            Save(folders);
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Reorders the visible members; hidden members keep their slots. Raises no Changed event
    /// because the open folder list already shows the new order.</summary>
    public static void SetOrder(string key, IEnumerable<string> packages)
    {
        lock (Sync)
        {
            var folders = Load();
            var folder = folders.FirstOrDefault(f => f.Key == key) ?? throw new InvalidOperationException("Folder not found.");
            var order = packages.ToList();
            var visible = order.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (visible.Count != order.Count || order.Any(package => !folder.Packages.Contains(package, StringComparer.OrdinalIgnoreCase)))
                throw new ArgumentException("Invalid folder order.", nameof(packages));
            int index = 0;
            for (int i = 0; i < folder.Packages.Count; i++)
                if (visible.Contains(folder.Packages[i]))
                    folder.Packages[i] = order[index++];
            Save(folders);
        }
    }

    public static void Rename(string key, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Folder name is required.", nameof(name));
        lock (Sync)
        {
            var folders = Load();
            var folder = folders.FirstOrDefault(f => f.Key == key) ?? throw new InvalidOperationException("Folder not found.");
            folder.Name = name.Trim();
            Save(folders);
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void SetFavorite(string key, bool favorite)
    {
        lock (Sync)
        {
            var folders = Load();
            var folder = folders.FirstOrDefault(f => f.Key == key) ?? throw new InvalidOperationException("Folder not found.");
            if (folder.Favorite == favorite) return;
            folder.Favorite = favorite;
            Save(folders);
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Dissolve(string key)
    {
        lock (Sync)
        {
            var folders = Load();
            if (folders.RemoveAll(f => f.Key == key) != 1) throw new InvalidOperationException("Folder not found.");
            Save(folders);
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }
}
