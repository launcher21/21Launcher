using System.Text.Json;

namespace Launcher21.Models.Apps;

public sealed class CustomAppCategory
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Key => $"user-category:{-Id}";
}

public static class CustomAppCategories
{
    public const string NewKey = "new-category";
    private static readonly SimpleStorage Storage = new("AppCategories");
    private static readonly object Sync = new();
    public static event EventHandler? Changed;

    public static List<CustomAppCategory> Load()
    {
        lock (Sync)
        {
            var json = Storage.Get("Categories", string.Empty);
            var categories = string.IsNullOrEmpty(json) ? [] :
                JsonSerializer.Deserialize<List<CustomAppCategory>>(json) ?? throw new InvalidDataException("Invalid app categories.");
            if (categories.Any(c => c is null || c.Id >= -1 || string.IsNullOrWhiteSpace(c.Name)) ||
                categories.Select(c => c.Id).Distinct().Count() != categories.Count ||
                categories.Select(c => c.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != categories.Count)
                throw new InvalidDataException("Invalid app categories.");
            return categories;
        }
    }

    public static CustomAppCategory Add(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Category name is required.", nameof(name));
        CustomAppCategory category;
        lock (Sync)
        {
            var categories = Load();
            name = name.Trim();
            if (categories.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Category already exists.", nameof(name));
            int id = categories.Count == 0 ? -2 : checked(categories.Min(c => c.Id) - 1);
            category = new CustomAppCategory { Id = id, Name = name };
            categories.Add(category);
            if (!Storage.Put("Categories", JsonSerializer.Serialize(categories)))
                throw new IOException("Could not save app categories.");
        }
        Changed?.Invoke(null, EventArgs.Empty);
        return category;
    }
}
