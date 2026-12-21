using System.Runtime.CompilerServices;
using Android.Views;
using Android.Widget;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.Snackbar;

namespace Launcher21;

/// <summary>
/// Shows the current tab caption briefly when swiping while the tab captions are hidden.
/// </summary>
public static class TabHint
{
    private static readonly ConditionalWeakTable<ViewPager2, ViewPagerPageChangeCallBack> _callbacks = new();

    public static void Attach(ViewPager2 viewPager, List<TabLayoutItem> tabItems)
    {
        if (_callbacks.TryGetValue(viewPager, out var previous))
        {
            viewPager.UnregisterOnPageChangeCallback(previous);
            _callbacks.Remove(viewPager);
        }

        if (!TabSettings.ShouldShowHint(tabItems.Count)) return;

        var titles = tabItems.Select(t => t.Title).ToList();
        var callback = new ViewPagerPageChangeCallBack(titles.Count);
        callback.PageSelected += (_, position) =>
        {
            if (position >= 0 && position < titles.Count && viewPager.IsShown)
                Show(viewPager, titles[position]);
        };
        viewPager.RegisterOnPageChangeCallback(callback);
        _callbacks.Add(viewPager, callback);
    }

    private static void Show(View anchor, string label)
    {
        if (string.IsNullOrEmpty(label)) return;

        try
        {
            var snackbar = Snackbar.Make(anchor, label, Snackbar.LengthIndefinite);
            snackbar.SetDuration(1000);
            snackbar.SetBackgroundTint(AppLayout.AppStyle!.ColorBackground);
            snackbar.SetTextColor(AppLayout.AppStyle!.ColorText);

            var gravity = GravityFlags.Top | GravityFlags.CenterHorizontal;
            int topOffset = GetTopOffset(anchor);
            snackbar.View.LayoutParameters = snackbar.View.LayoutParameters switch
            {
                CoordinatorLayout.LayoutParams => new CoordinatorLayout.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { Gravity = (int)gravity, TopMargin = topOffset },
                FrameLayout.LayoutParams => new FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { Gravity = gravity, TopMargin = topOffset },
                var p => p
            };

            snackbar.Show();
        }
        catch (Exception)
        {
        }
    }

    // Snackbar attaches to the nearest CoordinatorLayout or the content root; offset to the pager's top edge.
    private static int GetTopOffset(View anchor)
    {
        View? container = null;
        var parent = anchor.Parent;
        while (parent is View v)
        {
            if (v is CoordinatorLayout || v.Id == Android.Resource.Id.Content)
            {
                container = v;
                break;
            }
            parent = v.Parent;
        }
        if (container is null) return 0;

        var anchorLoc = new int[2];
        var containerLoc = new int[2];
        anchor.GetLocationInWindow(anchorLoc);
        container.GetLocationInWindow(containerLoc);
        return Math.Max(0, anchorLoc[1] - containerLoc[1]);
    }
}
