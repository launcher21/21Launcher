using Android.App;
using Android.Content.Res;
using Android.Views;
using Android.Widget;
using System.Globalization;

namespace Launcher21
{
    /// <summary>
    /// Shared location search dialog for all tiers.
    /// Free/Standard: AlertDialog with Nominatim or HERE Geocoding.
    /// Returns (name, label, location) where name=short display name, label=full address for UI.
    /// Returns null when the user cancels.
    /// </summary>
    internal static class LocationSearchHelper
    {
        /// <summary>
        /// Shows the open-source location search dialog and waits for a selection.
        /// </summary>
        internal static async Task<(string name, string label, LatLng location)?> ShowAsync(
            Activity activity, string hint)
        {
            var tcs = new TaskCompletionSource<(string name, string label, LatLng location)?>();

            try
            {
                string lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                var results = new List<(string name, string label, LatLng location)>();

                LatLng? userLocation = null;
                try
                {
                    if (PermissionCheck.PermissionManager.HasPreciseLocationPermission())
                    {
                        var loc = await Microsoft.Maui.Devices.Sensors.Geolocation.GetLastKnownLocationAsync();
                        if (loc is not null)
                            userLocation = new LatLng(loc.Latitude, loc.Longitude);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                float density = activity.Resources!.DisplayMetrics!.Density;
                int padding = (int)(8 * density);

                var cardBg    = AppLayout.AppStyle?.CardColorBackground ?? Android.Graphics.Color.White;
                var textColor = AppLayout.AppStyle?.ColorText            ?? Android.Graphics.Color.Black;
                var accentCol = AppLayout.AppStyle?.ColorAccent          ?? Android.Graphics.Color.DarkGray;
                var hintColor = Android.Graphics.Color.Argb(150, textColor.R, textColor.G, textColor.B);

                var layout = new LinearLayout(activity) { Orientation = Android.Widget.Orientation.Vertical };
                layout.SetBackgroundColor(cardBg);

                var searchInput = new EditText(activity) { Hint = hint };
                searchInput.SetTextColor(textColor);
                searchInput.SetHintTextColor(hintColor);

                var listView = new ListView(activity);
                listView.SetBackgroundColor(cardBg);

                var dividerColor = accentCol;
                listView.Divider = new Android.Graphics.Drawables.ColorDrawable(dividerColor);
                listView.DividerHeight = Math.Max(1, (int)(1.0f * density));

                var adapter = new SearchResultAdapter(activity, results, density);
                listView.Adapter = adapter;

                layout.SetPadding(padding, 0, padding, 0);
                layout.AddView(searchInput);

                var statusRow = new LinearLayout(activity) { Orientation = Android.Widget.Orientation.Horizontal, Visibility = ViewStates.Gone };
                statusRow.SetGravity(GravityFlags.CenterVertical);
                statusRow.SetPadding(padding / 2, padding / 2, padding / 2, padding / 2);
                var statusSpinner = new ProgressBar(activity) { Indeterminate = true };
                int spinnerSize = (int)(20 * density);
                statusSpinner.IndeterminateTintList = ColorStateList.ValueOf(accentCol);
                statusRow.AddView(statusSpinner, new LinearLayout.LayoutParams(spinnerSize, spinnerSize) { RightMargin = padding });
                var statusText = new TextView(activity) { Tag = "nostyle" };
                statusText.SetTextColor(hintColor);
                statusRow.AddView(statusText);
                layout.AddView(statusRow);

                void ShowStatus(bool busy, string? text) => activity.RunOnUiThread(() =>
                {
                    statusRow.Visibility = text is null ? ViewStates.Gone : ViewStates.Visible;
                    statusSpinner.Visibility = busy ? ViewStates.Visible : ViewStates.Gone;
                    statusText.Text = text ?? "";
                });

                layout.AddView(listView);

                var dialog = new AlertDialog.Builder(activity)
                    .SetView(layout)!
                    .SetNegativeButton(Android.Resource.String.Cancel, (_, _) => tcs.TrySetResult(null))!
                    .Create();

                dialog!.SetCancelable(true);
                dialog.CancelEvent += (_, _) => tcs.TrySetResult(null);

                CancellationTokenSource? cts = null;
                searchInput.TextChanged += async (_, _) =>
                {
                    cts?.Cancel();
                    cts = new CancellationTokenSource();
                    var token = cts.Token;
                    try
                    {
                        await Task.Delay(500, token);
                        string query = searchInput.Text?.Trim() ?? "";
                        if (query.Length < 3)
                        {
                            ShowStatus(false, null);
                            activity.RunOnUiThread(() => adapter.UpdateResults([]));
                            return;
                        }
                        ShowStatus(true, activity.GetString(Resource.String.MapPoiSearchRunning));
                        bool isHere = NavigationServiceFactory.DataTier == PoiServiceTier.Standard;
                        var found = isHere
                            ? await HereGeocodingService.SearchAsync(query, lang, userLocation)
                            : await NominatimGeocodingService.SearchAsync(query, lang, userLocation, token);
                        if (token.IsCancellationRequested) return;
                        results = found;
                        activity.RunOnUiThread(() => adapter.UpdateResults(results));
                        if (found.Count > 0)
                            ShowStatus(false, null);
                        else if (!isHere && NominatimGeocodingService.LastRequestFailed)
                            ShowStatus(false, activity.GetString(Resource.String.AddressSearchFailed));
                        else
                            ShowStatus(false, activity.GetString(Resource.String.AddressSearchNoResult));
                    }
                    catch (OperationCanceledException) { }
                };

                listView.ItemClick += (_, e) =>
                {
                    if (e.Position < 0 || e.Position >= results.Count) return;
                    var selected = results[e.Position];
                    tcs.TrySetResult(selected);
                    dialog.Dismiss();
                };

                dialog.Show();

                searchInput.RequestFocus();
                dialog.Window?.SetSoftInputMode(Android.Views.SoftInput.StateAlwaysVisible);

                dialog.Window?.SetBackgroundDrawable(new Android.Graphics.Drawables.ColorDrawable(cardBg));
                AndroidX.Core.View.ViewCompat.SetBackgroundTintList(
                    searchInput,
                    ColorStateList.ValueOf(accentCol));
                dialog.GetButton(-2)?.SetTextColor(accentCol); // BUTTON_NEGATIVE
            }
            catch (Exception)
            {
                tcs.TrySetResult(null);
            }

            return await tcs.Task;
        }

        // ── Inner adapter (same as in NavigationRoute, kept local) ───────────

        private class SearchResultAdapter : BaseAdapter<string>
        {
            private readonly Activity _activity;
            private List<(string name, string label, LatLng location)> _results;
            private readonly int _itemPaddingPx;
            private readonly int _dividerHeightPx;
            private readonly Android.Graphics.Color _dividerColor;

            public SearchResultAdapter(Activity activity, List<(string name, string label, LatLng location)> results, float density)
            {
                _activity = activity;
                _results = results;
                _itemPaddingPx = (int)(12 * density);
                _dividerHeightPx = Math.Max(2, (int)(1.5f * density));
                _dividerColor = AppLayout.AppStyle?.ColorAccent ?? Android.Graphics.Color.DarkGray;
            }

            public void UpdateResults(List<(string name, string label, LatLng location)> results)
            {
                _results = results;
                NotifyDataSetChanged();
            }

            public override int Count => _results.Count;
            public override string this[int position] => _results[position].label;
            public override long GetItemId(int position) => position;

            public override View GetView(int position, View? convertView, ViewGroup? parent)
            {
                var layout = new LinearLayout(_activity) { Orientation = Android.Widget.Orientation.Vertical };

                var textView = new TextView(_activity);
                textView.Text = _results[position].label;
                textView.SetPadding(_itemPaddingPx, _itemPaddingPx, _itemPaddingPx, _itemPaddingPx);
                if (AppLayout.AppStyle is not null)
                    textView.SetTextColor(AppLayout.AppStyle.ColorText);
                layout.AddView(textView);

                var divider = new View(_activity);
                divider.SetBackgroundColor(_dividerColor);
                divider.LayoutParameters = new LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.MatchParent, _dividerHeightPx);
                layout.AddView(divider);

                return layout;
            }
        }
    }
}
