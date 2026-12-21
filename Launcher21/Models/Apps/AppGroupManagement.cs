using Android.Content;

namespace Launcher21.Models.Apps;

public sealed class AppGroupManagement(Context context)
{
    private readonly Context _context = context;
    private readonly Dialogs _dialogs = new(context);

    private string Text(int id) => _context.GetString(id)!;

    public async Task<bool> ShowAsync()
    {
        bool changed = false;
        while (true)
        {
            var groups = AppGroups.Load();
            var items = new List<SimpleSelectionBoxItem>
            {
                new(0, Text(Resource.String.AppGroupsCreate), "add", image: _context.GetDrawable(Resource.Drawable.FABPlus))
            };
            items.AddRange(groups.Select(group => new SimpleSelectionBoxItem(
                group.Id, group.Name, group.Key, image: _context.GetDrawable(Resource.Drawable.FABGroup))));
            var choice = await ChooseAsync(Text(Resource.String.AppGroupsManage), items);
            if (choice is null) return changed;

            if (choice == "add")
            {
                var name = await AskNameAsync(groups, null);
                if (name is null) continue;
                int id;
                do { id = System.Security.Cryptography.RandomNumberGenerator.GetInt32(1000, int.MaxValue); }
                while (groups.Any(g => g.Id == id));
                groups.Add(new AppGroup { Id = id, Name = name });
                AppGroups.Save(groups);
                changed = true;
                continue;
            }

            var group = groups.FirstOrDefault(g => g.Key == choice);
            if (group is null) continue;
            var actions = new List<SimpleSelectionBoxItem>
            {
                new(1, Text(Resource.String.AppGroupsMembers), "members", image: _context.GetDrawable(Resource.Drawable.FABApps)),
                new(2, Text(Resource.String.AppGroupsRename), "rename", image: _context.GetDrawable(Resource.Drawable.FABEdit)),
                new(3, Text(Resource.String.AppGroupsMoveUp), "up", image: _context.GetDrawable(Resource.Drawable.FABMoveUp)),
                new(4, Text(Resource.String.AppGroupsMoveDown), "down", image: _context.GetDrawable(Resource.Drawable.FABMoveDown)),
                new(5, Text(Resource.String.Delete), "delete", image: _context.GetDrawable(Resource.Drawable.FABDelete))
            };
            var action = await ChooseAsync(group.Name, actions);
            switch (action)
            {
                case "rename":
                    var name = await AskNameAsync(groups, group);
                    if (name is not null && group.Name != name)
                    {
                        group.Name = name;
                        AppGroups.Save(groups);
                        changed = true;
                    }
                    break;
                case "members":
                    var apps = DataPoolApps.GetApps().OrderBy(a => a.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
                    if (apps.Count == 0)
                    {
                        await _dialogs.MessageBox(group.Name, Text(Resource.String.AppGroupsNoApps), Text(Resource.String.OK));
                        break;
                    }
                    var selected = await _dialogs.MultiSelectBox(group.Name, Text(Resource.String.Save),
                        apps.Select(a => a.Label).ToArray(),
                        apps.Select(a => group.Packages.Contains(a.PackageName, StringComparer.OrdinalIgnoreCase)).ToArray(),
                        apps.Select(a => a.PackageName).ToArray());
                    if (selected is not null)
                    {
                        var available = apps.Select(a => a.PackageName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        var chosen = apps.Where((_, i) => selected[i]).Select(a => a.PackageName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        group.Packages.RemoveAll(package => available.Contains(package) && !chosen.Contains(package));
                        foreach (var app in apps.Where((_, i) => selected[i]))
                            if (!group.Packages.Contains(app.PackageName, StringComparer.OrdinalIgnoreCase))
                                group.Packages.Add(app.PackageName);
                        AppGroups.Save(groups);
                        changed = true;
                    }
                    break;
                case "up":
                case "down":
                    int index = groups.IndexOf(group);
                    int target = action == "up" ? index - 1 : index + 1;
                    if (target >= 0 && target < groups.Count)
                    {
                        (groups[index], groups[target]) = (groups[target], groups[index]);
                        AppGroups.Save(groups);
                        changed = true;
                    }
                    break;
                case "delete":
                    var delete = Text(Resource.String.Delete);
                    var answer = await _dialogs.QuestionBox(delete,
                        string.Format(Text(Resource.String.AppGroupsDeleteQuestion), group.Name), delete, Text(Resource.String.Cancel));
                    if (answer == delete)
                    {
                        groups.Remove(group);
                        AppGroups.Save(groups);
                        changed = true;
                    }
                    break;
            }
        }
    }

    private async Task<string?> AskNameAsync(List<AppGroup> groups, AppGroup? current)
    {
        while (true)
        {
            var input = await _dialogs.InputBox(Text(Resource.String.AppGroupsManage), Text(Resource.String.AppGroupsName),
                current?.Name, Text(Resource.String.Save), Text(Resource.String.Cancel));
            if (string.IsNullOrWhiteSpace(input)) return null;
            var name = input.Trim();
            if (!groups.Any(g => g != current && string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase))) return name;
            await _dialogs.MessageBox(Text(Resource.String.AppGroupsManage), Text(Resource.String.AppGroupsDuplicate), Text(Resource.String.OK));
        }
    }

    private Task<string?> ChooseAsync(string title, List<SimpleSelectionBoxItem> items)
    {
        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var box = new SimpleSelectionBox(_context, title, items, AppLayout.AppModeCurrent, true);
        box.ItemSelected += (_, item) => completion.TrySetResult(item.Key);
        box.Cancelled += (_, _) => completion.TrySetResult(null);
        return completion.Task;
    }
}
