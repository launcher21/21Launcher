namespace Launcher21.Models.Apps;

/// <summary>Folder actions offered by the FAB menu of an opened app folder.</summary>
public sealed class AppFolderActions(Activity activity)
{
    private readonly Activity _activity = activity;

    public Task RenameAsync(AppFolder folder) => RunAsync(async () =>
    {
        string? name = await new Dialogs(_activity).InputBox(_activity.GetString(Resource.String.AppFolderRename),
            _activity.GetString(Resource.String.AppFolderRename), folder.Name,
            _activity.GetString(Resource.String.Save), _activity.GetString(Resource.String.Cancel));
        if (!string.IsNullOrWhiteSpace(name)) AppFolders.Rename(folder.Key, name);
    });

    public Task RemoveAppAsync(AppFolder folder) => RunAsync(async () =>
    {
        var apps = DataPoolApps.GetApps()
            .Where(app => folder.Packages.Contains(app.PackageName, StringComparer.OrdinalIgnoreCase))
            .OrderBy(app => folder.Packages.FindIndex(p => string.Equals(p, app.PackageName, StringComparison.OrdinalIgnoreCase)))
            .Select(app => new SimpleSelectionBoxItem(app.ID, app.Label, app.PackageName, image: DataPoolApps.GetAppIcon(app.PackageName)))
            .ToList();
        string? package = await ChooseAsync(_activity.GetString(Resource.String.AppFolderRemoveApp), apps);
        if (package is not null) AppFolders.Remove(folder.Key, package);
    });

    public Task DissolveAsync(AppFolder folder) => RunAsync(async () =>
    {
        string label = _activity.GetString(Resource.String.AppFolderDissolve);
        string? result = await new Dialogs(_activity).QuestionBox(label,
            string.Format(_activity.GetString(Resource.String.AppFolderDissolveConfirm), folder.Name),
            label, _activity.GetString(Resource.String.Cancel));
        if (result == label) AppFolders.Dissolve(folder.Key);
    });

    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            AppLog.Swallowed(ex);
            await new Dialogs(_activity).MessageBox(_activity.GetString(Resource.String.AppFolderDefault),
                _activity.GetString(Resource.String.AppFolderError), _activity.GetString(Resource.String.OK));
        }
    }

    private Task<string?> ChooseAsync(string title, List<SimpleSelectionBoxItem> items)
    {
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new SimpleSelectionBox(_activity, title, items, AppLayout.AppModeCurrent, true, noImageTint: true);
        dialog.ItemSelected += (_, item) => result.TrySetResult(item.Key);
        dialog.Cancelled += (_, _) => result.TrySetResult(null);
        return result.Task;
    }
}
