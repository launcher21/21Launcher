using Android.Transitions;
using Android.Views;

namespace Launcher21;

/// <summary>
/// Sorts the tab sections of a module settings dialog directly via up/down buttons in the
/// section headers and toggles the tab visibility via an eye button.
/// Each section consists of an optional preceding <see cref="Space"/>, the header and the expandable content.
/// </summary>
internal sealed class SettingsSectionOrder
{
    internal sealed record Section(int Id, int Header, int Expandable, int Up, int Down, int Visible, string VisibleKey, bool VisibleDefault = true);

    private readonly Dialog _dialog;
    private readonly SimpleStorage _settings;
    private readonly IReadOnlyList<Section> _sections;
    private readonly string _defaultOrder;
    private readonly Action _changed;

    private readonly List<int> _order = [];
    private readonly Dictionary<int, View[]> _views = [];
    private ViewGroup? _container;
    private int _insertIndex;

    public SettingsSectionOrder(Dialog dialog, SimpleStorage settings, IReadOnlyList<Section> sections,
        string defaultOrder, Action changed)
    {
        _dialog = dialog;
        _settings = settings;
        _sections = sections;
        _defaultOrder = defaultOrder;
        _changed = changed;
    }

    public void Init()
    {
        _order.Clear();
        _views.Clear();
        _insertIndex = int.MaxValue;

        foreach (var section in _sections)
        {
            InitVisibilityButton(section);

            if (_dialog.FindViewById(section.Header) is not { } header ||
                _dialog.FindViewById(section.Expandable) is not { } expandable ||
                header.Parent is not ViewGroup parent)
                continue;

            _container = parent;
            var headerIndex = parent.IndexOfChild(header);
            var spacer = headerIndex > 0 ? parent.GetChildAt(headerIndex - 1) : null;
            View[] views = spacer is Space ? [spacer, header, expandable] : [header, expandable];
            _views[section.Id] = views;
            _insertIndex = Math.Min(_insertIndex, parent.IndexOfChild(views[0]));

            var sectionId = section.Id;
            if (_dialog.FindViewById<ImageButton>(section.Up) is { } upButton)
                upButton.Click += (_, _) => Move(sectionId, -1);
            if (_dialog.FindViewById<ImageButton>(section.Down) is { } downButton)
                downButton.Click += (_, _) => Move(sectionId, 1);
        }

        foreach (var val in _settings.Get("FunctionsOrder", _defaultOrder).Split(','))
        {
            if (int.TryParse(val, out var id) && _views.ContainsKey(id) && !_order.Contains(id))
                _order.Add(id);
        }

        foreach (var id in _views.Keys.Where(id => !_order.Contains(id)))
            _order.Add(id);

        Apply();
    }

    private void InitVisibilityButton(Section section)
    {
        if (_dialog.FindViewById<ImageButton>(section.Visible) is not { } button)
            return;

        UpdateVisibilityButton(button, _settings.Get(section.VisibleKey, section.VisibleDefault));
        button.Click += (_, _) =>
        {
            var visible = !_settings.Get(section.VisibleKey, section.VisibleDefault);
            _settings.Put(section.VisibleKey, visible);
            UpdateVisibilityButton(button, visible);
            _changed();
        };
    }

    private static void UpdateVisibilityButton(ImageButton button, bool visible)
    {
        button.SetImageResource(visible ? Resource.Drawable.devicevisible : Resource.Drawable.devicevisibleoff);
        button.Alpha = visible ? 1f : 0.5f;
    }

    private void Move(int id, int direction)
    {
        var index = _order.IndexOf(id);
        var newIndex = index + direction;
        if (index < 0 || newIndex < 0 || newIndex >= _order.Count) return;

        (_order[index], _order[newIndex]) = (_order[newIndex], _order[index]);

        if (_container is not null)
            TransitionManager.BeginDelayedTransition(_container, new AutoTransition());

        Apply();

        _settings.Put("FunctionsOrder", string.Join(",", _order));
        _changed();
    }

    private void Apply()
    {
        if (_container is null) return;

        foreach (var view in _views.Values.SelectMany(v => v))
            _container.RemoveView(view);

        var insertIndex = Math.Min(_insertIndex, _container.ChildCount);
        foreach (var id in _order)
        {
            foreach (var view in _views[id])
                _container.AddView(view, insertIndex++);
        }

        for (var i = 0; i < _order.Count; i++)
        {
            var section = _sections.First(s => s.Id == _order[i]);
            if (_dialog.FindViewById<ImageButton>(section.Up) is { } upButton)
                upButton.Visibility = i == 0 ? ViewStates.Invisible : ViewStates.Visible;
            if (_dialog.FindViewById<ImageButton>(section.Down) is { } downButton)
                downButton.Visibility = i == _order.Count - 1 ? ViewStates.Invisible : ViewStates.Visible;
        }
    }
}
