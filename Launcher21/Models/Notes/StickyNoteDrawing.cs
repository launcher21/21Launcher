using Android.Graphics;

namespace Launcher21.Models.Notes
{
    /// <summary>File storage for handwritten sticky note drawings (PNG per note).</summary>
    public static class StickyNoteDrawing
    {
        private static string Dir
        {
            get
            {
                var dir = System.IO.Path.Combine(Android.App.Application.Context.FilesDir!.AbsolutePath, "notes");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        private static string GetPath(string id) => System.IO.Path.Combine(Dir, id + ".png");

        /// <summary>Loads the drawing; <paramref name="maxDimension"/> &gt; 0 downsamples large images.</summary>
        public static Bitmap? Load(string id, int maxDimension = 0)
        {
            try
            {
                var path = GetPath(id);
                if (!File.Exists(path)) return null;

                var options = new BitmapFactory.Options();
                if (maxDimension > 0)
                {
                    options.InJustDecodeBounds = true;
                    BitmapFactory.DecodeFile(path, options);
                    int sample = 1;
                    while (Math.Max(options.OutWidth, options.OutHeight) / sample > maxDimension) sample *= 2;
                    options = new BitmapFactory.Options { InSampleSize = sample };
                }
                return BitmapFactory.DecodeFile(path, options);
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        public static void Save(string id, Bitmap bitmap)
        {
            using var stream = File.Create(GetPath(id));
            bitmap.Compress(Bitmap.CompressFormat.Png!, 100, stream);
        }

        public static void Delete(string id)
        {
            try
            {
                var path = GetPath(id);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }
    }
}
