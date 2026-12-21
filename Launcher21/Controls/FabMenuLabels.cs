using Android.Graphics;
using Android.Views;
using Android.Widget;
using System.Runtime.CompilerServices;

namespace Launcher21.Controls;

/// <summary>
/// Shows small text labels left of FAB menu items and fades them out after a delay.
/// Labels are created on demand in the FAB's parent and positioned absolutely.
/// </summary>
internal static class FabMenuLabels
{
    private const int FadeDelayMs = 3000;
    private const int FadeDurationMs = 1000;
    private const int AnimationMs = 150;

    // Weak per-FAB association: a strong static map would root every old view tree via label.Parent
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<View, TextView> Labels = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<View, StrongBox<int>> FadeTokens = new();

    private static int NextToken(View parent) => ++FadeTokens.GetOrCreateValue(parent).Value;

    /// <summary>Shows the label for <paramref name="fab"/> at the FAB's target translation.</summary>
    public static void Show(View? fab, string? text, float targetTranslationY, bool animate = true)
        => Show(fab, text, targetTranslationY, animate, 0);

    private static void Show(View? fab, string? text, float targetTranslationY, bool animate, int attempt)
    {
        try
        {
            if (fab?.Parent is not ViewGroup parent || string.IsNullOrEmpty(text) || fab.Context == null) return;

            // FAB was never laid out yet (first open after being Gone): wait for the layout pass
            if (!fab.IsLaidOut || fab.Width == 0)
            {
                if (attempt < 5) fab.Post(() => { if (fab.Visibility == ViewStates.Visible) Show(fab, text, targetTranslationY, animate, attempt + 1); });
                return;
            }

            var label = GetOrCreate(fab, parent);
            if (label == null) return;

            label.Text = text;
            label.Measure(View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified),
                View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
            float margin = Dp(fab, 8);
            float x = fab.Left - label.MeasuredWidth - margin;
            float yStart = fab.Top + fab.TranslationY + (fab.Height - label.MeasuredHeight) / 2f;
            float yEnd = fab.Top + targetTranslationY + (fab.Height - label.MeasuredHeight) / 2f;

            label.Animate()?.Cancel();
            label.Visibility = ViewStates.Visible;
            label.BringToFront();
            label.SetX(x);
            if (animate)
            {
                label.SetY(yStart);
                label.Alpha = 0f;
                label.Animate()?.Y(yEnd)?.Alpha(1f)?.SetDuration(AnimationMs)?.Start();
            }
            else
            {
                label.SetY(yEnd);
                label.Alpha = 1f;
            }
            ScheduleFade(parent);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>Hides the label for <paramref name="fab"/>.</summary>
    public static void Hide(View? fab, bool animate = true)
    {
        try
        {
            if (fab == null || !Labels.TryGetValue(fab, out var label) || label.Handle == IntPtr.Zero) return;
            if (fab.Parent is ViewGroup parent) NextToken(parent);
            label.Animate()?.Cancel();
            if (animate && label.Visibility == ViewStates.Visible)
            {
                float y = fab.Top + (fab.Height - label.Height) / 2f;
                label.Animate()?.Y(y)?.Alpha(0f)?.SetDuration(AnimationMs)
                    ?.WithEndAction(new Java.Lang.Runnable(() => { if (label.Alpha == 0f) label.Visibility = ViewStates.Gone; }))?.Start();
            }
            else
            {
                label.Visibility = ViewStates.Gone;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static TextView? GetOrCreate(View fab, ViewGroup parent)
    {
        if (Labels.TryGetValue(fab, out var existing) && existing.Handle != IntPtr.Zero && existing.Parent == parent)
            return existing;

        var ctx = fab.Context!;
        var label = new TextView(ctx)
        {
            Tag = "nostyle",
            Visibility = ViewStates.Gone,
            Elevation = Dp(fab, 6),
        };
        int padH = (int)Dp(fab, 8), padV = (int)Dp(fab, 3);
        label.SetPadding(padH, padV, padH, padV);
        label.SetBackgroundColor(Color.Argb(0xCC, 0x20, 0x20, 0x20));
        label.SetTextColor(Color.White);
        label.SetTextSize(Android.Util.ComplexUnitType.Sp, 13);
        label.SetSingleLine(true);
        parent.AddView(label, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        Labels.AddOrUpdate(fab, label);
        return label;
    }

    private static void ScheduleFade(ViewGroup parent)
    {
        var box = FadeTokens.GetOrCreateValue(parent);
        int token = ++box.Value;
        parent.PostDelayed(() =>
        {
            try
            {
                if (parent.Handle == IntPtr.Zero || box.Value != token) return;
                for (int i = 0; i < parent.ChildCount; i++)
                {
                    if (parent.GetChildAt(i) is not TextView label || !IsLabel(label) || label.Visibility != ViewStates.Visible) continue;
                    var target = label;
                    label.Animate()?.Alpha(0f)?.SetDuration(FadeDurationMs)
                        ?.WithEndAction(new Java.Lang.Runnable(() =>
                        {
                            if (box.Value == token) target.Visibility = ViewStates.Gone;
                        }))?.Start();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }, FadeDelayMs);
    }

    private static bool IsLabel(TextView tv)
    {
        foreach (var entry in Labels)
            if (entry.Value == tv) return true;
        return false;
    }

    private static float Dp(View v, float dp) => dp * (v.Resources?.DisplayMetrics?.Density ?? 1f);
}
