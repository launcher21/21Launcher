using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace Launcher21.Helpers
{
    /// <summary>
    /// Creates -/+ buttons for fine adjustment of a SeekBar. A tap changes the value by one step,
    /// holding the button repeats the step. <paramref name="commit"/> is called after each step with the new value.
    /// </summary>
    internal static class SeekBarStepper
    {
        private const int RepeatDelayMs = 400;
        private const int RepeatIntervalMs = 120;
        private const int CommitDelayMs = 400;
        private const string StepperTag = "nostyle";

        /// <summary>Pass as step to use about 5% of the SeekBar range (at least 1).</summary>
        public const int FivePercent = 0;

        private static int ResolveStep(SeekBar seekBar, int step) =>
            step > 0 ? step : Math.Max(1, (int)Math.Round((seekBar.Max - seekBar.Min) * 0.05));

        public static ImageView CreateButton(Context context, SeekBar seekBar, bool increase, int step, Action<int> commit, int sizePx)
        {
            var btn = new ImageView(context) { Tag = StepperTag };
            btn.SetImageResource(increase ? Resource.Drawable.FABPlus : Resource.Drawable.FABMinus);
            btn.SetColorFilter(PopupStyle.Text);
            int pad = sizePx / 6;
            btn.SetPadding(pad, pad, pad, pad);
            btn.Clickable = true;
            btn.ContentDescription = increase ? "+" : "-";

            var handler = new Android.OS.Handler(Android.OS.Looper.MainLooper!);
            var commitHandler = new Android.OS.Handler(Android.OS.Looper.MainLooper!);
            bool Step()
            {
                int delta = ResolveStep(seekBar, step);
                int next = Math.Clamp(seekBar.Progress + (increase ? delta : -delta), seekBar.Min, seekBar.Max);
                if (next == seekBar.Progress) return false;
                seekBar.Progress = next;
                // Send only after a short pause so repeated steps do not flood the device
                commitHandler.RemoveCallbacksAndMessages(null);
                commitHandler.PostDelayed(() =>
                {
                    try { commit(seekBar.Progress); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }, CommitDelayMs);
                return true;
            }
            void Repeat()
            {
                if (Step()) handler.PostDelayed(Repeat, RepeatIntervalMs);
            }

            btn.Touch += (_, args) =>
            {
                switch (args.Event?.Action)
                {
                    case MotionEventActions.Down:
                        btn.Parent?.RequestDisallowInterceptTouchEvent(true);
                        btn.Alpha = 0.5f;
                        Step();
                        handler.PostDelayed(Repeat, RepeatDelayMs);
                        break;
                    case MotionEventActions.Up:
                    case MotionEventActions.Cancel:
                        btn.Parent?.RequestDisallowInterceptTouchEvent(false);
                        btn.Alpha = 1f;
                        handler.RemoveCallbacksAndMessages(null);
                        break;
                }
                args.Handled = true;
            };
            return btn;
        }

        /// <summary>
        /// Adds -/+ buttons at the start/end of a horizontal SeekBar inside a FrameLayout container.
        /// </summary>
        public static void AttachHorizontal(FrameLayout container, SeekBar seekBar, int step, Action<int> commit)
        {
            var context = container.Context;
            if (context is null || container.GetTag(Resource.Id.seekBarDevicesControllerBrightness) is not null) return;
            container.SetTag(Resource.Id.seekBarDevicesControllerBrightness, new Java.Lang.Boolean(true));
            int size = AppLayout.DpToPixel(32);

            var minus = CreateButton(context, seekBar, false, step, commit, size);
            minus.LayoutParameters = new FrameLayout.LayoutParams(size, size, GravityFlags.Start | GravityFlags.CenterVertical);
            var plus = CreateButton(context, seekBar, true, step, commit, size);
            foreach (var b in new[] { minus, plus })
            {
                b.ClearColorFilter();
                b.Tag = "ColorForeground";
                AppLayout.SetViewColor(b);
            }
            plus.LayoutParameters = new FrameLayout.LayoutParams(size, size, GravityFlags.End | GravityFlags.CenterVertical);
            container.AddView(minus);
            container.AddView(plus);

            int gap = AppLayout.DpToPixel(8);
            if (seekBar.LayoutParameters is ViewGroup.MarginLayoutParams lp)
            {
                lp.LeftMargin = size + gap;
                lp.RightMargin = size + gap;
                seekBar.LayoutParameters = lp;
            }

            // SeekBar's default horizontal padding (~16dp) only needs to leave room for half the thumb
            int thumbHalf = seekBar.ThumbOffset == 0 ? 0 : (seekBar.Thumb?.IntrinsicWidth ?? AppLayout.DpToPixel(16)) / 2;
            seekBar.SetPadding(thumbHalf, seekBar.PaddingTop, thumbHalf, seekBar.PaddingBottom);
        }
    }
}
