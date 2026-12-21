using AG = Android.Graphics;
using AV = Android.Views;

namespace Launcher21
{
    /// <summary>
    /// Visible areas of the tile overlays (online status, selection, favorite) that full-tile diagrams keep clear of.
    /// Only the drawn part of an icon counts, so transparent padding does not push the content away.
    /// </summary>
    internal static class TileOverlayAreas
    {
        public readonly record struct Area(float Left, float Top, float Right, float Bottom);

        /// <summary>Areas in coordinates of <paramref name="host"/>, enlarged by <paramref name="gap"/>.</summary>
        public static List<Area> Get(AV.View host, AV.View[] overlays, float gap)
        {
            var areas = new List<Area>();
            if (overlays.Length == 0) return areas;
            int[] own = new int[2], location = new int[2];
            host.GetLocationInWindow(own);
            foreach (var v in overlays)
            {
                if (v.Visibility != AV.ViewStates.Visible || v.Alpha <= 0f || v.Width <= 0 || v.Height <= 0) continue;
                v.GetLocationInWindow(location);
                float ox = location[0] - own[0], oy = location[1] - own[1];
                var area = new Area(ox, oy, ox + v.Width, oy + v.Height);
                if (v is Android.Widget.ImageView iv && iv.Drawable is { } drawable && drawable.IntrinsicWidth > 0 && drawable.IntrinsicHeight > 0)
                {
                    if (VisibleFraction(host.Resources, drawable) is not { } f) continue;
                    using var rect = new AG.RectF(f.Left * drawable.IntrinsicWidth, f.Top * drawable.IntrinsicHeight,
                        f.Right * drawable.IntrinsicWidth, f.Bottom * drawable.IntrinsicHeight);
                    iv.ImageMatrix?.MapRect(rect);
                    float px = ox + iv.PaddingLeft, py = oy + iv.PaddingTop;
                    area = new Area(px + rect.Left, py + rect.Top, px + rect.Right, py + rect.Bottom);
                }
                areas.Add(new Area(area.Left - gap, area.Top - gap, area.Right + gap, area.Bottom + gap));
            }
            return areas;
        }

        /// <summary>Changes when an overlay is shown, hidden, moved or gets another icon.</summary>
        public static int Signature(AV.View host, AV.View[] overlays)
        {
            var hash = new HashCode();
            hash.Add(host.Left); hash.Add(host.Top);
            foreach (var v in overlays)
            {
                hash.Add(v.Visibility); hash.Add(v.Left); hash.Add(v.Top); hash.Add(v.Width); hash.Add(v.Height);
                if (v is Android.Widget.ImageView iv) hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(iv.Drawable));
            }
            return hash.ToHashCode();
        }

        /// <summary>Bounds of the non-transparent pixels of a drawable as fractions of its size (null = invisible).</summary>
        private static (float Left, float Top, float Right, float Bottom)? VisibleFraction(Android.Content.Res.Resources? resources, AG.Drawables.Drawable drawable)
        {
            var copy = drawable.GetConstantState()?.NewDrawable(resources)?.Mutate();
            if (copy is null) return (0f, 0f, 1f, 1f);
            try
            {
                int w = Math.Clamp(drawable.IntrinsicWidth, 1, 128), h = Math.Clamp(drawable.IntrinsicHeight, 1, 128);
                using var bitmap = AG.Bitmap.CreateBitmap(w, h, AG.Bitmap.Config.Argb8888!);
                using (var canvas = new AG.Canvas(bitmap))
                {
                    copy.SetBounds(0, 0, w, h);
                    copy.Draw(canvas);
                }
                var pixels = new int[w * h];
                bitmap.GetPixels(pixels, 0, w, 0, 0, w, h);
                int minX = w, minY = h, maxX = -1, maxY = -1;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        if ((uint)pixels[y * w + x] >> 24 <= 32) continue;
                        minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                        minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                    }
                return maxX < 0 ? null : (minX / (float)w, minY / (float)h, (maxX + 1) / (float)w, (maxY + 1) / (float)h);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TileOverlayAreas.VisibleFraction: {ex.Message}");
                return (0f, 0f, 1f, 1f);
            }
            finally
            {
                copy.Dispose();
            }
        }
    }
}
