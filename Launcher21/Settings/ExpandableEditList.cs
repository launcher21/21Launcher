using Android.Content;
using Android.Views;
using Launcher21.Models.Devices;

namespace Launcher21.Settings
{
    /// <summary>
    /// One entry of an <see cref="ExpandableEditList"/>: label and edit action.
    /// </summary>
    internal sealed record ExpandableEditItem(string Label, Func<Task> Edit);

    /// <summary>
    /// Collapsible list (header "▸ Title (n)") whose entries open their edit dialog.
    /// </summary>
    internal static class ExpandableEditList
    {
        public static View Create(Context context, string title, IReadOnlyList<ExpandableEditItem> items,
            bool expanded = false, Action<bool>? expandedChanged = null, Func<Task>? afterEdit = null, bool showCount = true)
        {
            float density = context.Resources?.DisplayMetrics?.Density ?? 1f;
            int Dp(int v) => (int)(v * density);
            var style = AppLayout.AppStyle;

            var root = new LinearLayout(context) { Orientation = Android.Widget.Orientation.Vertical };
            var header = new TextView(context) { Tag = "nostyle" };
            header.SetPadding(0, Dp(8), 0, Dp(8));
            if (style is not null) header.SetTextColor(style.ColorText);
            root.AddView(header, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var list = new LinearLayout(context) { Orientation = Android.Widget.Orientation.Vertical };
            list.SetPadding(Dp(10), 0, 0, 0);
            root.AddView(list, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            void Update()
            {
                header.Text = showCount ? $"{(expanded ? "▾" : "▸")} {title} ({items.Count})" : $"{(expanded ? "▾" : "▸")} {title}";
                list.Visibility = expanded && items.Count > 0 ? ViewStates.Visible : ViewStates.Gone;
            }

            header.Click += (_, _) =>
            {
                expanded = !expanded;
                Update();
                expandedChanged?.Invoke(expanded);
            };

            bool busy = false;
            foreach (var item in items)
            {
                var row = new LinearLayout(context) { Orientation = Android.Widget.Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                var label = new TextView(context) { Text = item.Label, Tag = "nostyle" };
                if (style is not null) label.SetTextColor(style.ColorText);
                row.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                var edit = new ImageButton(context) { Tag = "nostyle" };
                edit.SetImageResource(Resource.Drawable.FABEdit);
                edit.SetScaleType(ImageView.ScaleType.CenterInside);
                edit.SetBackgroundColor(Android.Graphics.Color.Transparent);
                if (style is not null) edit.SetColorFilter(style.ColorText);
                edit.SetPadding(Dp(6), Dp(6), Dp(6), Dp(6));
                row.AddView(edit, new LinearLayout.LayoutParams(Dp(36), Dp(36)));
                list.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

                async void OnEdit()
                {
                    if (busy) return;
                    busy = true;
                    try
                    {
                        await item.Edit();
                        if (afterEdit is not null) await afterEdit();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    finally { busy = false; }
                }
                edit.Click += (_, _) => OnEdit();
                label.Click += (_, _) => OnEdit();
            }

            Update();
            return root;
        }

        /// <summary>Opens the device settings dialog (detached if the device is not loaded) and completes when it closes.</summary>
        public static Task EditDeviceAsync(Context context, DeviceInfo info)
        {
            var live = DataPoolDevices.Devices.FirstOrDefault(d => d.Identifier == info.Identifier);
            if (live is not null) return EditDeviceAsync(context, live, false);
            return EditDeviceAsync(context, DevicesPersistence.CreateDetachedDevice(info), true);
        }

        public static Task EditDeviceAsync(Context context, DeviceItem device, bool isDetached = false)
        {
            var tcs = new TaskCompletionSource();
            var dialog = new DeviceSettingsDialog(context, device, isDetached);
            dialog.Closed += (_, _) => tcs.TrySetResult();
            dialog.ShowDialog();
            return tcs.Task;
        }
    }
}
