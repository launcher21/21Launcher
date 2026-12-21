using Android.Content;
using Android.Views;

namespace Launcher21;

/// <summary>
/// Replacement for Spinner dropdowns: a value TextView plus a "..." ImageButton that opens a SimpleSelectionBox.
/// </summary>
public sealed class SelectionField
{
    private readonly Context _context;
    private readonly TextView? _valueView;
    private readonly string _header;
    private string[] _items;

    public int SelectedIndex { get; private set; }

    public event EventHandler<int>? SelectionChanged;

    public SelectionField(Context context, TextView? valueView, ImageButton? button, string header, string[] items, int selectedIndex)
    {
        _context = context;
        _valueView = valueView;
        _header = header;
        _items = items;
        SetSelection(selectedIndex);
        if (button is not null) button.Click += (_, _) => Open();
        if (valueView is not null) valueView.Click += (_, _) => Open();
    }

    public static SelectionField Bind(Context context, View root, int valueViewId, int buttonId, string header, string[] items, int selectedIndex, Action<int> onSelected)
    {
        var field = new SelectionField(context, root.FindViewById<TextView>(valueViewId), root.FindViewById<ImageButton>(buttonId), header, items, selectedIndex);
        field.SelectionChanged += (_, i) => onSelected(i);
        return field;
    }

    public static SelectionField Bind(Context context, Android.App.Dialog dialog, int valueViewId, int buttonId, string header, string[] items, int selectedIndex, Action<int> onSelected)
    {
        var field = new SelectionField(context, dialog.FindViewById<TextView>(valueViewId), dialog.FindViewById<ImageButton>(buttonId), header, items, selectedIndex);
        field.SelectionChanged += (_, i) => onSelected(i);
        return field;
    }

    public void SetItems(string[] items, int selectedIndex)
    {
        _items = items;
        SetSelection(selectedIndex);
    }

    public void SetSelection(int index)
    {
        SelectedIndex = _items.Length == 0 ? -1 : Math.Clamp(index, 0, _items.Length - 1);
        if (_valueView is not null)
            _valueView.Text = SelectedIndex >= 0 ? _items[SelectedIndex] : string.Empty;
    }

    private void Open()
    {
        try
        {
            var list = _items.Select((t, i) => new SimpleSelectionBoxItem(i, t, i.ToString(), i == SelectedIndex)).ToList();
            var box = new SimpleSelectionBox(_context, _header, list, AppLayout.AppModeValue.dark, smallItems: true);
            box.ItemSelected += (_, item) =>
            {
                if (item.ID == SelectedIndex) return;
                SetSelection(item.ID);
                SelectionChanged?.Invoke(this, item.ID);
            };
        }
        catch (Exception exSwallowed) { AppLog.Swallowed(exSwallowed); }
    }
}
