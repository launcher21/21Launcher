using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Widget;
using Orientation = Android.Widget.Orientation;

namespace Launcher21.Helpers
{
    /// <summary>
    /// Common look of the small popups at tiles: rounded card in the app background color with a thin colored
    /// outline and a shadow; texts and icons use the app text color so the popups fit light and dark styles.
    /// </summary>
    internal static class PopupStyle
    {
        private const int CornerRadiusDp = 12;
        private const int ElevationDp = 6;

        public static Color Text => AppLayout.AppStyle?.ColorText ?? Color.White;
        public static Color Accent => AppLayout.AppStyle?.ColorAccent ?? Color.White;
        public static Color Divider => WithAlpha(Text, 60);

        /// <summary>Checked: accent color, unchecked: text color (check boxes and radio buttons).</summary>
        public static ColorStateList CheckTint() => new(
            [[Android.Resource.Attribute.StateChecked], []],
            [Accent.ToArgb(), Text.ToArgb()]);

        public static Color WithAlpha(Color c, int alpha) => new(c.R, c.G, c.B, (byte)Math.Clamp(alpha, 0, 255));

        public static GradientDrawable Background(Color? outline = null)
        {
            var background = new GradientDrawable();
            background.SetShape(ShapeType.Rectangle);
            background.SetCornerRadius(AppLayout.DpToPixel(CornerRadiusDp));
            background.SetColor(AppLayout.AppStyle?.ColorBackground ?? Color.Argb(240, 30, 30, 30));
            background.SetStroke(Math.Max(1, AppLayout.DpToPixel(1)), outline ?? Accent);
            return background;
        }

        /// <summary>Gives the popup window the card background; the shadow follows the rounded outline.</summary>
        public static void Apply(PopupWindow popup, Color? outline = null)
        {
            popup.SetBackgroundDrawable(Background(outline));
            popup.Elevation = AppLayout.DpToPixel(ElevationDp);
        }

        /// <summary>Value row of an info popup; sub rows are indented, smaller and fainter.</summary>
        public readonly record struct DetailRow(string Label, string Value, bool Sub);

        /// <summary>Content of an info popup at a diagram: colored icon with title, table of values and hint texts (the first one more prominent).</summary>
        public static Android.Views.View DetailsContent(Android.Content.Context context, int icon, Color color, string title,
            IEnumerable<DetailRow> rows, IEnumerable<string> hints)
        {
            float density = context.Resources?.DisplayMetrics?.Density ?? 1f;
            int Dp(float v) => (int)(v * density);
            float textSize = context.Resources?.GetDimension(Resource.Dimension.fontSizeSmall) ?? 14 * density;
            float smallSize = context.Resources?.GetDimension(Resource.Dimension.fontSizeVerySmall) ?? 12 * density;
            Color text = Text;

            TextView Label(string value, float size, Color textColor)
            {
                var tv = new TextView(context) { Text = value };
                tv.SetTextSize(Android.Util.ComplexUnitType.Px, size);
                tv.SetTextColor(textColor);
                return tv;
            }

            var root = new LinearLayout(context) { Orientation = Orientation.Vertical };
            root.SetPadding(Dp(14), Dp(10), Dp(14), Dp(10));

            var header = new LinearLayout(context) { Orientation = Orientation.Horizontal };
            header.SetGravity(Android.Views.GravityFlags.CenterVertical);
            var image = new ImageView(context);
            image.SetImageResource(icon);
            image.ImageTintList = ColorStateList.ValueOf(color);
            int iconSize = (int)(textSize * 1.5f);
            header.AddView(image, new LinearLayout.LayoutParams(iconSize, iconSize) { RightMargin = Dp(8) });
            var heading = Label(title, textSize * 1.1f, text);
            heading.SetTypeface(null, TypefaceStyle.Bold);
            header.AddView(heading);
            root.AddView(header);

            var table = new TableLayout(context);
            table.SetColumnStretchable(0, true);
            foreach (var row in rows)
            {
                var tableRow = new TableRow(context);
                var label = Label(row.Label, row.Sub ? smallSize : textSize, WithAlpha(text, row.Sub ? 170 : 230));
                label.SetPadding(row.Sub ? Dp(12) : 0, Dp(2), Dp(16), Dp(2));
                var value = Label(row.Value, row.Sub ? smallSize : textSize, WithAlpha(text, row.Sub ? 170 : 255));
                value.Gravity = Android.Views.GravityFlags.End;
                value.SetPadding(0, Dp(2), 0, Dp(2));
                if (!row.Sub) value.SetTypeface(null, TypefaceStyle.Bold);
                tableRow.AddView(label);
                tableRow.AddView(value);
                table.AddView(tableRow);
            }
            root.AddView(table, new LinearLayout.LayoutParams(Android.Views.ViewGroup.LayoutParams.MatchParent, Android.Views.ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(6) });

            bool first = true;
            foreach (string hint in hints)
            {
                var tv = Label(hint, smallSize, WithAlpha(text, first ? 190 : 140));
                tv.SetMaxWidth(Dp(260));
                root.AddView(tv, new LinearLayout.LayoutParams(Android.Views.ViewGroup.LayoutParams.WrapContent, Android.Views.ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(8) });
                first = false;
            }
            return root;
        }

        /// <summary>
        /// Shows <paramref name="content"/> below the tapped area of <paramref name="host"/> (above it when there is no room),
        /// horizontally centered at <paramref name="x"/> and kept on screen. Coordinates are relative to the host.
        /// </summary>
        public static PopupWindow ShowDetails(Android.Views.View host, Android.Views.View content, Color outline, float x, float top, float bottom)
        {
            var popup = new PopupWindow(content, Android.Views.ViewGroup.LayoutParams.WrapContent, Android.Views.ViewGroup.LayoutParams.WrapContent, true)
            {
                OutsideTouchable = true
            };
            Apply(popup, outline);

            float density = host.Resources?.DisplayMetrics?.Density ?? 1f;
            int Dp(float v) => (int)(v * density);
            int unspecified = Android.Views.View.MeasureSpec.MakeMeasureSpec(0, Android.Views.MeasureSpecMode.Unspecified);
            content.Measure(unspecified, unspecified);
            int pw = content.MeasuredWidth, ph = content.MeasuredHeight;
            int[] location = new int[2];
            host.GetLocationInWindow(location);
            int windowW = host.RootView?.Width ?? host.Resources?.DisplayMetrics?.WidthPixels ?? pw;
            int windowH = host.RootView?.Height ?? host.Resources?.DisplayMetrics?.HeightPixels ?? ph;
            int px = (int)(location[0] + x - pw / 2f);
            px = Math.Clamp(px, Dp(8), Math.Max(Dp(8), windowW - pw - Dp(8)));
            int py = (int)(location[1] + bottom + Dp(6));
            if (py + ph > windowH - Dp(8))
                py = Math.Max(Dp(8), (int)(location[1] + top - Dp(6)) - ph);
            popup.ShowAtLocation(host, Android.Views.GravityFlags.NoGravity, px, py);
            return popup;
        }
    }
}
