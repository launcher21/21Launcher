using Android.Content;
using Android.Content.Res;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.InputMethods;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.Core.View;
using Launcher21.Models.Devices;
using static Launcher21.AppDimension;
using Orientation = Android.Widget.Orientation;

namespace Launcher21;

/// <summary>
/// Lets dialogs that must not close on an outside tap be minimized instead: the dialog and everything below it is
/// hidden (input is kept) and a chip on the launcher brings it back. That way keys or passwords can be copied from
/// another app while the dialog stays open.
/// </summary>
internal static class DialogMinimizer
{
    private const string ChipHostTag = "DialogMinimizerChips";

    private sealed class OpenDialog(Android.App.Dialog dialog)
    {
        private readonly Java.Lang.Ref.WeakReference _reference = new(dialog);
        public PopUpDialogSize Size;
        public int ScreenWidth;
        public int ScreenHeight;

        public Android.App.Dialog? Dialog => _reference.Get() as Android.App.Dialog;
    }

    private sealed class MinimizedGroup(Activity activity, string title, List<OpenDialog> dialogs)
    {
        public Activity Activity { get; } = activity;
        public string Title { get; } = title;
        public List<OpenDialog> Dialogs { get; } = dialogs;
        public bool PollingWasPaused { get; init; }
        public bool PopUpWasShowing { get; init; }
    }

    private static readonly List<OpenDialog> _openDialogs = [];
    private static readonly List<MinimizedGroup> _groups = [];

    /// <summary>Called for every popup, so dialogs below the minimized one can be hidden along with it.</summary>
    public static void Register(Android.App.Dialog dialog, PopUpDialogSize size)
    {
        try
        {
            _openDialogs.RemoveAll(o => o.Dialog is not { } d || d.Handle == IntPtr.Zero);
            var entry = _openDialogs.Find(o => dialog.Equals(o.Dialog));
            if (entry is null)
            {
                entry = new OpenDialog(dialog);
                _openDialogs.Add(entry);
            }
            entry.Size = size;
            entry.ScreenWidth = AppLayout.AppSize?.Width ?? 0;
            entry.ScreenHeight = AppLayout.AppSize?.Height ?? 0;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Makes a dialog minimizable by an outside tap and by a button added to its header. <paramref name="header"/> is
    /// the ConstraintLayout containing the title, or the title TextView itself when it is a direct child of a LinearLayout.
    /// </summary>
    public static void Attach(Android.App.Dialog dialog, View? header)
    {
        try
        {
            if (dialog.Window is not { } window || GetActivity(dialog.Context) is null) return;

            dialog.SetCanceledOnTouchOutside(false);
            var title = header as TextView ?? FindTitle(header);
            void MinimizeDialog() => Minimize(dialog, title?.Text);

            window.DecorView.SetOnTouchListener(new OutsideTapListener(MinimizeDialog));
            dialog.DismissEvent += (_, _) => OnDismissed(dialog);
            if (title is not null)
                AddHeaderButton(title, MinimizeDialog);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>DialogFragments show their dialog again whenever the activity returns to the foreground.</summary>
    public static void OnActivityResumed(Activity activity)
    {
        try
        {
            foreach (var group in _groups.Where(g => g.Activity == activity))
                HideAll(group.Dialogs);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public static void OnActivityDestroyed(Activity activity)
    {
        try
        {
            _groups.RemoveAll(g => g.Activity == activity);
            _openDialogs.RemoveAll(o => o.Dialog is not { } d || GetActivity(d.Context) == activity);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void Minimize(Android.App.Dialog dialog, string? title)
    {
        try
        {
            if (!IsVisible(dialog) || GetActivity(dialog.Context) is not { IsFinishing: false, IsDestroyed: false } activity) return;

            var dialogs = _openDialogs
                .Where(o => o.Dialog is { } d && IsVisible(d) && GetActivity(d.Context) == activity)
                .ToList();
            if (dialogs.Count == 0) return;

            var decor = dialog.Window?.DecorView;
            if (decor?.WindowToken is { } token && activity.GetSystemService(Context.InputMethodService) is InputMethodManager keyboard)
                keyboard.HideSoftInputFromWindow(token, HideSoftInputFlags.None);

            var group = new MinimizedGroup(activity, title ?? string.Empty, dialogs)
            {
                PollingWasPaused = DataPoolDevices.IsPollingPaused,
                PopUpWasShowing = AppLayout.PopUpShowing
            };
            HideAll(dialogs);
            _groups.Add(group);

            // The launcher is usable again, so its regular updates must not stay blocked by the hidden dialogs
            if (group.PollingWasPaused) DataPoolDevices.ResumePolling();
            AppLayout.PopUpShowing = false;

            RefreshChips(activity);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void Restore(MinimizedGroup group, bool pausePolling)
    {
        try
        {
            if (!_groups.Remove(group)) return;
            RefreshChips(group.Activity);
            if (group.Activity.IsFinishing || group.Activity.IsDestroyed) return;

            bool anyShown = false;
            foreach (var entry in group.Dialogs)
            {
                // Show() would bring a dismissed dialog back
                if (entry.Dialog is not { } dialog || !dialog.IsOpen()) continue;
                FitToScreen(entry, dialog);
                dialog.Show();
                anyShown = true;
            }
            if (!anyShown) return;

            if (pausePolling && group.PollingWasPaused) DataPoolDevices.PausePolling();
            if (group.PopUpWasShowing) AppLayout.PopUpShowing = true;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void OnDismissed(Android.App.Dialog dialog)
    {
        try
        {
            _openDialogs.RemoveAll(o => dialog.Equals(o.Dialog));

            // Finished on its own while minimized (e.g. search with results): continue with the dialogs below.
            // Polling was already released by the dismissed dialog.
            if (_groups.Find(g => g.Dialogs.Exists(o => dialog.Equals(o.Dialog))) is { } group)
                Restore(group, pausePolling: false);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void HideAll(List<OpenDialog> dialogs)
    {
        for (int i = dialogs.Count - 1; i >= 0; i--)
        {
            if (dialogs[i].Dialog is { IsShowing: true } dialog)
                dialog.Hide();
        }
    }

    private static void FitToScreen(OpenDialog entry, Android.App.Dialog dialog)
    {
        if (AppLayout.AppSize is not { } screen || (screen.Width == entry.ScreenWidth && screen.Height == entry.ScreenHeight)) return;

        entry.ScreenWidth = screen.Width;
        entry.ScreenHeight = screen.Height;
        if (entry.Size == PopUpDialogSize.NoSize) return;
        var size = screen.PopUpWindowGetSize(entry.Size);
        dialog.Window?.SetLayout(size.Width, size.Height);
    }

    /// <summary>True while the dialog has not been dismissed. Unlike IsShowing, this includes minimized dialogs.</summary>
    public static bool IsOpen(this Android.App.Dialog dialog) =>
        dialog.IsShowing || dialog.Window?.DecorView.IsAttachedToWindow == true;

    private static bool IsVisible(Android.App.Dialog dialog) =>
        dialog.IsShowing && dialog.Window?.DecorView.Visibility == ViewStates.Visible;

    private static Activity? GetActivity(Context? context)
    {
        while (context is not null)
        {
            if (context is Activity activity) return activity;
            context = (context as ContextWrapper)?.BaseContext;
        }
        return null;
    }

    #region Header button

    private static TextView? FindTitle(View? header)
    {
        if (header is not ViewGroup group) return null;
        for (int i = 0; i < group.ChildCount; i++)
        {
            if (group.GetChildAt(i) is TextView title) return title;
        }
        return null;
    }

    private static void AddHeaderButton(TextView title, Action minimize)
    {
        var context = title.Context!;
        int padding = AppLayout.DpToPixel(10);
        var button = new ImageButton(context)
        {
            Id = View.GenerateViewId(),
            Tag = "ColorForeground",
            ContentDescription = context.GetString(Resource.String.DialogMinimize)
        };
        button.SetImageResource(Resource.Drawable.FABMinus);
        button.SetBackgroundColor(Android.Graphics.Color.Transparent);
        button.SetPadding(padding, padding, padding, padding);
        if (AppLayout.AppStyle is not null)
            button.ImageTintList = ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
        button.Click += (_, _) => minimize();

        if (title.Parent is ConstraintLayout header && title.LayoutParameters is ConstraintLayout.LayoutParams titleParams)
        {
            // Takes the place between the title and whatever followed it (delete button or edge)
            header.AddView(button, new ConstraintLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            {
                TopToTop = ConstraintLayout.LayoutParams.ParentId,
                BottomToBottom = ConstraintLayout.LayoutParams.ParentId,
                EndToStart = titleParams.EndToStart,
                EndToEnd = titleParams.EndToEnd
            });
            titleParams.EndToEnd = ConstraintLayout.LayoutParams.Unset;
            titleParams.EndToStart = button.Id;
            title.LayoutParameters = titleParams;
        }
        else if (title.Parent is LinearLayout { Orientation: Orientation.Vertical } parent)
        {
            int index = parent.IndexOfChild(title);
            var row = new LinearLayout(context) { Orientation = Orientation.Horizontal, Background = title.Background };
            row.SetGravity(GravityFlags.CenterVertical);
            title.Background = null;
            parent.RemoveView(title);
            row.AddView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            row.AddView(button, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            parent.AddView(row, index, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
    }

    private sealed class OutsideTapListener(Action onOutsideTap) : Java.Lang.Object, View.IOnTouchListener
    {
        private bool _startedOutside;

        public bool OnTouch(View? v, MotionEvent? e)
        {
            if (v is null || e is null) return false;
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    _startedOutside = IsOutside(v, e);
                    return _startedOutside;
                case MotionEventActions.Up when _startedOutside:
                    _startedOutside = false;
                    if (IsOutside(v, e)) v.Post(onOutsideTap);
                    return true;
                case MotionEventActions.Cancel:
                    _startedOutside = false;
                    return false;
                default:
                    return _startedOutside;
            }
        }

        private static bool IsOutside(View view, MotionEvent e)
        {
            int slop = ViewConfiguration.Get(view.Context!)?.ScaledWindowTouchSlop ?? 0;
            return e.GetX() < -slop || e.GetY() < -slop || e.GetX() > view.Width + slop || e.GetY() > view.Height + slop;
        }
    }

    #endregion

    #region Chips

    /// <summary>Rebuilds the chips of all minimized dialogs with the colors of the current layout.</summary>
    public static void RefreshChips(Activity activity)
    {
        try
        {
            if (activity.FindViewById<FrameLayout>(Android.Resource.Id.Content) is not { } content) return;

            var host = content.FindViewWithTag(ChipHostTag) as LinearLayout;
            var groups = _groups.Where(g => g.Activity == activity).ToList();
            if (groups.Count == 0)
            {
                if (host is not null)
                {
                    host.RemoveGlobalLayout(OnHostLayout);
                    content.RemoveView(host);
                }
                return;
            }

            if (host is null)
            {
                host = new LinearLayout(activity) { Orientation = Orientation.Vertical, Tag = ChipHostTag };
                host.SetClipChildren(false);
                host.SetClipToPadding(false);
                content.AddView(host, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent,
                    GravityFlags.Bottom | GravityFlags.Left));
                host.AddGlobalLayout(OnHostLayout);
            }

            host.RemoveAllViews();
            foreach (var group in groups)
                host.AddView(CreateChip(group, content.Width));
            PositionHost(host);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static View CreateChip(MinimizedGroup group, int availableWidth)
    {
        var context = group.Activity;
        var style = AppLayout.AppStyle;
        var foreground = style?.ColorText ?? Android.Graphics.Color.White;
        int gap = AppLayout.DpToPixel(8);

        var background = new GradientDrawable();
        background.SetCornerRadius(AppLayout.DpToPixel(24));
        background.SetColor(style?.ColorAccentAlternativ ?? Android.Graphics.Color.DarkGray);
        background.SetStroke(AppLayout.DpToPixel(1), foreground);

        var chip = new LinearLayout(context)
        {
            Orientation = Orientation.Horizontal,
            Background = background,
            Elevation = AppLayout.DpToPixel(6),
            Clickable = true,
            Focusable = true,
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = gap
            }
        };
        chip.SetGravity(GravityFlags.CenterVertical);
        chip.SetMinimumHeight(AppLayout.DpToPixel(48));
        chip.SetPadding(gap * 2, gap, gap * 2, gap);

        var icon = new ImageView(context) { ImageTintList = ColorStateList.ValueOf(foreground) };
        icon.SetImageResource(Resource.Drawable.FABWindow);
        chip.AddView(icon, new LinearLayout.LayoutParams(AppLayout.DpToPixel(22), AppLayout.DpToPixel(22)) { RightMargin = gap });

        var text = new TextView(context)
        {
            Text = context.GetString(Resource.String.DialogResume, new Java.Lang.String(group.Title)),
            Tag = "nostyle",
            TextSize = 15,
            Ellipsize = Android.Text.TextUtils.TruncateAt.End
        };
        text.SetMaxLines(2);
        if (availableWidth > 0) text.SetMaxWidth(availableWidth * 7 / 10);
        text.SetTextColor(foreground);
        if (style?.FontTypeFace is { } font) text.Typeface = font;
        chip.AddView(text);

        chip.Click += (_, _) => Restore(group, pausePolling: true);
        return chip;
    }

    private static void OnHostLayout(object? sender, EventArgs e)
    {
        if (sender is View host) PositionHost(host);
    }

    /// <summary>Keeps the chips above the bottom navigation, or above the system bars when it is not visible.</summary>
    private static void PositionHost(View host)
    {
        if (host.Parent is not View { Height: > 0 } content || host.LayoutParameters is not FrameLayout.LayoutParams layout) return;

        var visibility = AppLayout.VideoShowingFullScreen ? ViewStates.Gone : ViewStates.Visible;
        if (host.Visibility != visibility) host.Visibility = visibility;

        int gap = AppLayout.DpToPixel(10);
        int[] contentPosition = new int[2];
        content.GetLocationInWindow(contentPosition);

        int left = 0, bottom = 0;
        if (content.RootView?.FindViewById(Resource.Id.linearLayoutBottomNavigation) is { IsShown: true, Height: > 0 } navigation)
        {
            int[] navigationPosition = new int[2];
            navigation.GetLocationInWindow(navigationPosition);
            left = Math.Max(0, navigationPosition[0] - contentPosition[0]);
            bottom = Math.Max(0, contentPosition[1] + content.Height - navigationPosition[1]);
        }
        else if (ViewCompat.GetRootWindowInsets(content)?.GetInsets(WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.DisplayCutout()) is { } insets)
        {
            left = Math.Max(0, insets.Left - contentPosition[0]);
            bottom = Math.Max(0, insets.Bottom - ((content.RootView?.Height ?? 0) - contentPosition[1] - content.Height));
        }

        if (layout.LeftMargin == left + gap && layout.BottomMargin == bottom + gap) return;
        layout.LeftMargin = left + gap;
        layout.BottomMargin = bottom + gap;
        host.LayoutParameters = layout;
    }

    #endregion
}
