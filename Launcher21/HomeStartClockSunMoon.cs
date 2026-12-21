using Android.Content.Res;
using Android.Views;
using Launcher21.Helpers;
using Launcher21.Models.Apps;
using System.Drawing;

namespace Launcher21
{
    /// <summary>
    /// Fragment displaying current weather, sun/moon information on home screen.
    /// </summary>
    public sealed class HomeStartClockSunMoon : AndroidX.Fragment.App.Fragment
    {
        private const int UpdateIntervalMinutes = 60; // ? FIX: Changed from 30 to 60 minutes to match DataPoolWeather
        private const int DataLoadTimeoutSeconds = 10;
        private const int RetryDelayMinutes = 1;
        
        public event EventHandler<int>? JumpToWeather;

        private readonly object _initLock = new();
        
        private View? _view;
        private Size _viewSize;
        private TimeSpan _sunlightDuration = TimeSpan.Zero;
        private DateTime _sunrise = DateTime.MinValue;
        private DateTime _sunset = DateTime.MinValue;
        
        private DateTime _updateLastTime = DateTime.MinValue;
        private DateTime _updateLastTry = DateTime.MinValue;
        
        private bool _viewIsDrawn;
        private bool _isVisibleToUser;
        private bool _isInitialized;
        private bool _isDisposed;

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            ResetState();
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                _view = inflater.Inflate(Resource.Layout.HomeStartClockSunMoon, null);
                
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                    _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                Init();
                return _view;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public override void OnDestroy()
        {
            try
            {
                _isDisposed = true;
                CleanupResources();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                base.OnDestroy();
            }
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            
            if (!AppLayout.VideoShowingFullScreen)
            {
                _viewSize = new Size(0, 0); // Force reload
            }
        }

        private void ResetState()
        {
            _viewIsDrawn = false;
            _isVisibleToUser = false;
            _isInitialized = false;
            _isDisposed = false;
            _updateLastTime = DateTime.MinValue;
            _updateLastTry = DateTime.MinValue;
            _sunlightDuration = TimeSpan.Zero;
        }

        private void CleanupResources()
        {
            try
            {
                // Unsubscribe from view observer
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                // Unsubscribe from data pools
                DataPoolApps.InitFinished -= DataPoolUpdated;
                DataPoolWeather.InitFinished -= WeatherDataPoolUpdated;

                // Unsubscribe from card clicks
                var weatherCard = _view?.FindViewById<NeoRectView>(Resource.Id.cardViewHomeWeatherActual);
                if (weatherCard is not null)
                {
                    weatherCard.Click -= HomeWeatherActualClicked;
                }

                var sunCard = _view?.FindViewById<NeoRectView>(Resource.Id.cardViewHomeInfoSun);
                if (sunCard is not null)
                {
                    sunCard.Click -= HomeSunClicked;
                }

                var moonCard = _view?.FindViewById<NeoRectView>(Resource.Id.cardViewHomeInfoMoon);
                if (moonCard is not null)
                {
                    moonCard.Click -= HomeMoonClicked;
                }

                _view = null;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var currentSize = new Size(_view.Width, _view.Height);

                if (!_viewIsDrawn)
                {
                    _viewIsDrawn = true;
                    _viewSize = currentSize;
                    SetLayout();
                    TaskTracker.RunAsync(() => InitDataAsync(), "HomeStartClockSunMoon.InitData");
                }
                else if (ShouldUpdateLayout(currentSize))
                {
                    _viewSize = currentSize;
                    SetLayout();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private bool ShouldUpdateLayout(Size newSize) =>
            !AppLayout.VideoShowingFullScreen && 
            (newSize.Width != _viewSize.Width || newSize.Height != _viewSize.Height);

        private void Init()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                InitializeCardClicks();
                SubscribeToDataPools();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitializeCardClicks()
        {
            var weatherCard = _view?.FindViewById<NeoRectView>(Resource.Id.cardViewHomeWeatherActual);
            if (weatherCard is not null)
            {
                weatherCard.Click -= HomeWeatherActualClicked;
                weatherCard.Click += HomeWeatherActualClicked;
            }

            var sunCard = _view?.FindViewById<NeoRectView>(Resource.Id.cardViewHomeInfoSun);
            if (sunCard is not null)
            {
                sunCard.Click -= HomeSunClicked;
                sunCard.Click += HomeSunClicked;
            }

            var moonCard = _view?.FindViewById<NeoRectView>(Resource.Id.cardViewHomeInfoMoon);
            if (moonCard is not null)
            {
                moonCard.Click -= HomeMoonClicked;
                moonCard.Click += HomeMoonClicked;
            }
        }

        private void SubscribeToDataPools()
        {
            DataPoolApps.InitFinished -= DataPoolUpdated;
            DataPoolApps.InitFinished += DataPoolUpdated;

            DataPoolWeather.InitFinished -= WeatherDataPoolUpdated;
            DataPoolWeather.InitFinished += WeatherDataPoolUpdated;
        }

        private void SetLayout()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var mainLayout = _view.FindViewById<LinearLayout>(Resource.Id.linearLayoutHomeSunMoonMain);
                if (mainLayout is not null)
                {
                    AppLayout.AppLayoutApply(mainLayout);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void DataPoolUpdated(object? sender, DataPoolInitEventArgs args)
        {
            if (_isDisposed || !_isVisibleToUser) return;

            try
            {
                if (args.Success && args.DataChanged)
                {
                    TaskTracker.RunAsync(() => InitDataAsync(), "HomeStartClockSunMoon.DataPoolUpdated");
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void WeatherDataPoolUpdated(object? sender, DataPoolInitEventArgs args)
        {
            if (_isDisposed || !_isVisibleToUser) return;

            try
            {
                // ? FIX: Check if DataPool has newer data OR if data changed
                bool hasNewerData = args.Success && 
                                   (args.DataChanged || args.LastUpdate > _updateLastTime);
                
                if (hasNewerData)
                {
                    TaskTracker.RunAsync(() => InitDataAsync(), "HomeStartClockSunMoon.WeatherUpdated");
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async Task InitDataAsync(bool forceReload = false)
        {
            lock (_initLock)
            {
                if (_isDisposed || Activity is null || _view is null)
                    return;

                _updateLastTry = DateTime.Now;
            }

            try
            {
                // Initialize weather data with timeout
                if (forceReload || !DataPoolWeather.IsInitialized)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(DataLoadTimeoutSeconds));
                    try
                    {
                        await DataPoolWeather.Init(forceReload).WaitAsync(cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        HideLoadingView();
                        return;
                    }
                }

                if (_isDisposed || Activity is null)
                    return;

                // Get current weather data (day 1)
                var currentWeather = DataPoolWeather.GetWeatherForDay(1);

                if (_isDisposed || Activity is null || _view is null)
                    return;

                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null)
                        return;

                    try
                    {
                        SetMoonPhase();

                        if (currentWeather is not null)
                        {
                            lock (_initLock)
                            {
                                _isInitialized = true;
                                _updateLastTime = DateTime.Now;
                            }

                            SetWeatherInformation(currentWeather);
                            SetSunInformation(currentWeather.Sunrise, currentWeather.Sunset);
                            _sunlightDuration = currentWeather.Sunset - currentWeather.Sunrise;
                            _sunrise = currentWeather.Sunrise;
                            _sunset = currentWeather.Sunset;
                        }
                        else
                        {
                        }

                        HideLoadingView();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception)
            {
                HideLoadingView();
            }
            finally
            {
                HideLoadingView();
            }
        }

        private void HideLoadingView()
        {
            if (_view is null || Activity is null)
                return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null)
                    return;

                var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingHomeStartSunMoon);
                if (loadingView is not null)
                {
                    loadingView.Visibility = ViewStates.Invisible;
                }
            });
        }

        private void SetWeatherInformation(Weather weather)
        {
            if (_isDisposed || _view is null || weather is null)
                return;

            try
            {
                var cardView = _view.FindViewById<NeoRectView>(Resource.Id.cardViewHomeWeatherActual);
                if (cardView is not null)
                {
                    AppLayout.SetNeoShapeStyle(cardView, AppLayout.AppStyle!.CardColorBackground);
                }

                var headerTime = _view.FindViewById<TextView>(Resource.Id.textViewHomeWeatherActualHeaderTime);
                if (headerTime is not null)
                {
                    headerTime.Text = weather.WeatherDateTime.ToString("t");
                }

                var weatherImage = _view.FindViewById<ImageView>(Resource.Id.imageViewHomeWeatherActualMain);
                if (weatherImage is not null)
                {
                    // ? FIX: Verwende monochrome Icons (werden durch AppLayout eingefärbt)
                    int iconResource = DataPoolWeather.GetWeatherIconResource(
                        weather.WeatherNumber, 
                        weather.IsDaylightTime, 
                        monochrome: true);

                    if (iconResource > 0)
                    {
                        weatherImage.SetImageResource(iconResource);
                    }
                }

                var tempText = _view.FindViewById<TextView>(Resource.Id.textViewHomeWeatherActualTemp);
                if (tempText is not null)
                {
                    tempText.Text = $"{weather.Temp}{weather.TempUnit}";
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetSunInformation(DateTime sunrise, DateTime sunset)
        {
            if (_isDisposed || _view is null)
                return;

            try
            {
                var cardView = _view.FindViewById<NeoRectView>(Resource.Id.cardViewHomeInfoSun);
                if (cardView is not null)
                {
                    AppLayout.SetNeoShapeStyle(cardView, AppLayout.AppStyle!.CardColorBackground);
                }

                var sunriseText = _view.FindViewById<TextView>(Resource.Id.textViewHomeInfoSunrise);
                if (sunriseText is not null)
                {
                    sunriseText.Text = sunrise.ToString("t");
                }

                var sunsetText = _view.FindViewById<TextView>(Resource.Id.textViewHomeInfoSunset);
                if (sunsetText is not null)
                {
                    sunsetText.Text = sunset.ToString("t");
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetMoonPhase()
        {
            if (_isDisposed || Activity is null || _view is null)
                return;

            try
            {
                var cardView = _view.FindViewById<NeoRectView>(Resource.Id.cardViewHomeInfoMoon);
                if (cardView is not null)
                {
                    AppLayout.SetNeoShapeStyle(cardView, AppLayout.AppStyle!.CardColorBackground);
                }

                var moonImage = _view.FindViewById<ImageView>(Resource.Id.imageViewHomeInfoMoon);
                var moonText = _view.FindViewById<TextView>(Resource.Id.textViewHomeInfoMoon);

                if (moonImage is null || moonText is null)
                    return;

                var now = DateTime.Now;
                MoonPhase.SetMoonImage(moonImage, now);

                var today = now.Date;
                var phaseToday = MoonPhase.GetPhaseOnDay(today);
                if (phaseToday == MoonPhase.Phase.NewMoon)
                {
                    moonText.Text = GetMoonPhaseText(Resource.String.MoonNew, "New Moon", maxLines: 1);
                    return;
                }
                if (phaseToday == MoonPhase.Phase.FullMoon)
                {
                    moonText.Text = GetMoonPhaseText(Resource.String.MoonFull, "Full Moon", maxLines: 1);
                    return;
                }

                var nextFull = MoonPhase.GetNextPhase(today, MoonPhase.Phase.FullMoon);
                var nextNew = MoonPhase.GetNextPhase(today, MoonPhase.Phase.NewMoon);

                moonText.Text = nextFull < nextNew
                    ? GetWaxingMoonText((nextFull.Date - today).Days, moonText)
                    : GetWaningMoonText((nextNew.Date - today).Days, moonText);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private string GetMoonPhaseText(int resourceId, string fallback, int maxLines = 1)
        {
            var text = _view?.FindViewById<TextView>(Resource.Id.textViewHomeInfoMoon);
            if (text is not null)
            {
                text.SetMaxLines(maxLines);
            }
            return Resources?.GetString(resourceId) ?? fallback;
        }

        private string GetWaxingMoonText(int daysToFull, TextView moonText)
        {
            if (daysToFull == 1)
            {
                moonText.SetMaxLines(2);
                return Resources?.GetString(Resource.String.MoonNextFullTommorrow) ?? "Full moon tomorrow";
            }

            moonText.SetMaxLines(3);
            string daysText = Resources?.GetString(Resource.String.DaysP) ?? "days";
            string nextFullText = Resources?.GetString(Resource.String.MoonNextFullDays) ?? "Next full moon in";
            return $"{nextFullText}\n{daysToFull} {daysText}";
        }

        private string GetWaningMoonText(int daysToNew, TextView moonText)
        {
            if (daysToNew == 1)
            {
                moonText.SetMaxLines(2);
                return Resources?.GetString(Resource.String.MoonNextNewTommorrow) ?? "New moon tomorrow";
            }

            moonText.SetMaxLines(3);
            string daysText = Resources?.GetString(Resource.String.DaysP) ?? "days";
            string nextNewText = Resources?.GetString(Resource.String.MoonNextNewDays) ?? "Next new moon in";
            return $"{nextNewText}\n{daysToNew} {daysText}";
        }

        private void HomeWeatherActualClicked(object? sender, EventArgs args)
        {
            try
            {
                if (!_isDisposed)
                {
                    ShowWeatherInfo();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ShowWeatherInfo()
        {
            if (_isDisposed || Activity is null)
                return;

            var activity = Activity;
            var res = Resources;
            var today = DataPoolWeather.GetWeatherForDay(1);
            if (today is null)
            {
                JumpToWeather?.Invoke(this, 0);
                return;
            }

            var now = DateTime.Now;
            bool showTomorrow = now.Hour >= 21;
            var tomorrow = showTomorrow ? DataPoolWeather.GetWeatherForDay(2) : null;

            var inflater = LayoutInflater.From(activity)!;
            var contentView = inflater.Inflate(Resource.Layout.HomeWeatherInfo, null)!;
            float density = activity.Resources?.DisplayMetrics?.Density ?? 1f;
            int Dp(int v) => (int)(v * density);

            // Current conditions
            if (contentView.FindViewById<ImageView>(Resource.Id.imageViewWeatherInfoCurrent) is { } image)
            {
                int icon = DataPoolWeather.GetWeatherIconResource(today.WeatherNumber, today.IsDaylightTime, monochrome: true);
                if (icon > 0) image.SetImageResource(icon);
            }
            if (contentView.FindViewById<TextView>(Resource.Id.textViewWeatherInfoCurrentName) is { } nameText)
                nameText.Text = string.IsNullOrEmpty(today.Description)
                    ? $"{today.Temp}{today.TempUnit}"
                    : $"{today.Temp}{today.TempUnit}  {today.Description}";
            if (contentView.FindViewById<TextView>(Resource.Id.textViewWeatherInfoCurrentDetails) is { } detailsText)
                detailsText.Text = $"{res?.GetString(Resource.String.WeatherFeelsLike) ?? "Feels like"}: {today.TempFeelsLike}{today.TempUnit}\n" +
                                   $"{today.TempMin}{today.TempUnit} \u2013 {today.TempMax}{today.TempUnit}";

            var sections = contentView.FindViewById<LinearLayout>(Resource.Id.linearLayoutWeatherInfoSections)!;
            bool firstSection = true;

            LinearLayout AddSection(string title)
            {
                var header = CreateAutoSizeTextView(activity, title, GravityFlags.Bottom, 1);
                header.Tag = "ColorAccent";
                header.SetPadding(0, Dp(firstSection ? 4 : 8), 0, 0);
                firstSection = false;
                sections.AddView(header, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

                var rows = new LinearLayout(activity) { Orientation = Android.Widget.Orientation.Vertical };
                var rowsParams = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 0f);
                rowsParams.MarginStart = Dp(10);
                sections.AddView(rows, rowsParams);
                return rows;
            }

            void AddRow(LinearLayout rows, string label, string value) =>
                AddAutoSizeRow(activity, rows, label, value);

            string Inv(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

            string RainText(Weather w)
            {
                string amount = (w.RainMin, w.RainMax) switch
                {
                    (0, 0) when w.Rain == 0 => res?.GetString(Resource.String.NoRain) ?? "No rain",
                    (0, 0) => $"{Inv(w.Rain)} {w.RainUnit}",
                    var (mn, mx) when mn == mx => $"{Inv(mn)} {w.RainUnit}",
                    (0, var mx) => $"{res?.GetString(Resource.String.RainUpTo) ?? "up to"} {Inv(mx)} {w.RainUnit}",
                    var (mn, mx) => $"{Inv(mn)}\u2013{Inv(mx)} {w.RainUnit}"
                };
                return w.RainProbability > 0 ? $"{amount} ({w.RainProbability}%)" : amount;
            }

            string WindText(Weather w) => w.WindMin == w.WindMax || w.WindMax == 0
                ? $"{w.Wind} {w.WindUnit}"
                : $"{w.WindMin}\u2013{w.WindMax} {w.WindUnit}";

            void AddDayRows(LinearLayout rows, Weather w, bool includePressure)
            {
                AddRow(rows, res?.GetString(Resource.String.WeatherRain) ?? "Rain", RainText(w));
                AddRow(rows, res?.GetString(Resource.String.Wind) ?? "Wind", WindText(w));
                if (!string.IsNullOrEmpty(w.HumidityUnit) || w.Humidity > 0)
                {
                    string humidity = $"{(int)w.Humidity}{w.HumidityUnit ?? "%"}";
                    if (w.IsMuggy) humidity += $" ({res?.GetString(Resource.String.WeatherMuggy) ?? "muggy"})";
                    AddRow(rows, res?.GetString(Resource.String.Humidity) ?? "Humidity", humidity);
                }
                AddRow(rows, res?.GetString(Resource.String.WeatherClouds) ?? "Clouds", $"{w.Clouds}%");
                if (includePressure && !string.IsNullOrEmpty(w.PressureUnit))
                    AddRow(rows, res?.GetString(Resource.String.Pressure) ?? "Pressure", $"{w.Pressure:0} {w.PressureUnit}");
            }

            // Today
            var todayRows = AddSection(res?.GetString(Resource.String.Today) ?? "Today");
            AddDayRows(todayRows, today, includePressure: true);
            if (_sunrise != DateTime.MinValue)
                AddRow(todayRows,
                    $"{res?.GetString(Resource.String.Sunrise) ?? "Sunrise"} / {res?.GetString(Resource.String.Sunset) ?? "Sunset"}",
                    $"{_sunrise:t} / {_sunset:t}");

            // Next hours
            var hourly = (today.Details ?? new List<Weather>())
                .Concat(DataPoolWeather.GetWeatherForDay(2)?.Details ?? new List<Weather>())
                .Where(h => h.WeatherDateTime >= now.AddMinutes(-30))
                .OrderBy(h => h.WeatherDateTime)
                .Take(6)
                .ToList();
            if (hourly.Count > 0)
            {
                var hourRows = AddSection(res?.GetString(Resource.String.WeatherNextHours) ?? "Next hours");
                foreach (var h in hourly)
                {
                    string value = $"{h.Temp}{h.TempUnit}";
                    if (h.RainProbability > 0) value += $"  \u00B7  {h.RainProbability}%";
                    string label = string.IsNullOrEmpty(h.Description)
                        ? h.WeatherDateTime.ToString("t")
                        : $"{h.WeatherDateTime:t}  {h.Description}";
                    AddRow(hourRows, label, value);
                }
            }

            // Tomorrow (from 21:00)
            if (tomorrow is not null)
            {
                var tomorrowRows = AddSection(res?.GetString(Resource.String.Tomorrow) ?? "Tomorrow");
                string summary = $"{tomorrow.TempMin}{tomorrow.TempUnit} \u2013 {tomorrow.TempMax}{tomorrow.TempUnit}";
                AddRow(tomorrowRows,
                    string.IsNullOrEmpty(tomorrow.Description) ? res?.GetString(Resource.String.WeatherTemp) ?? "Temperature" : tomorrow.Description,
                    summary);
                AddDayRows(tomorrowRows, tomorrow, includePressure: false);
            }

            for (int i = 0; i < sections.ChildCount; i++)
                if (sections.GetChildAt(i) is LinearLayout sectionRows)
                    UpdateWeightFromChildren(sectionRows);
            UpdateWeightFromChildren(sections);

            if (contentView is ViewGroup contentViewGroup)
                AppLayout.AppLayoutApply(contentViewGroup);

            var headerView = inflater.Inflate(Resource.Layout.SettingsDialogHeader, null)!;
            if (headerView.FindViewById<View>(Resource.Id.constraintLayoutSettingsDialogHeader) is { } headerLayout
                && AppLayout.AppStyle is not null)
                headerLayout.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);
            string title = tomorrow is not null
                ? res?.GetString(Resource.String.WeatherTodayAndTomorrow)
                : res?.GetString(Resource.String.WeatherToday) ?? "Weather today";
            if (!string.IsNullOrEmpty(today.City))
                title += $" \u2013 {today.City}";
            headerView.FindViewById<TextView>(Resource.Id.textViewSettingsDialogHeader)!.Text = title;
            var closeButton = headerView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsDialogClose)!;

            var alertDialog = new AndroidX.AppCompat.App.AlertDialog.Builder(activity, Resource.Style.AlertDialogTheme)
                .SetCustomTitle(headerView)!
                .SetView(contentView)!
                .Create()!;

            closeButton.Click += (_, _) => alertDialog.Dismiss();
            if (contentView.FindViewById<TextView>(Resource.Id.textViewWeatherInfoMore) is { } moreText)
                moreText.Click += (_, _) =>
                {
                    alertDialog.Dismiss();
                    JumpToWeather?.Invoke(this, 0);
                };

            alertDialog.Show();
            AppLayout.SetPopUpLayout(alertDialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? AppDimension.PopUpDialogSize.SmallSquare : AppDimension.PopUpDialogSize.Small);
            var sectionHeaders = new List<TextView?>();
            for (int i = 0; i < sections.ChildCount; i++)
                if (sections.GetChildAt(i) is TextView sectionHeader)
                    sectionHeaders.Add(sectionHeader);
            FinishInfoDialog(contentView, sections, sectionHeaders.ToArray());
        }

        private void HomeSunClicked(object? sender, EventArgs args)
        {
            if (_isDisposed || Activity is null)
                return;

            try
            {
                var activity = Activity;
                var inflater = LayoutInflater.From(activity)!;
                var now = DateTime.Now;
                var today = now.Date;
                var res = Resources;

                double? lat = DataPoolWeather.LastLatitude;
                double? lon = DataPoolWeather.LastLongitude;
                bool hasLocation = lat is not null && lon is not null;

                var contentView = inflater.Inflate(Resource.Layout.HomeSunInfo, null)!;

                // Current state
                string nameValue;
                string detailsValue = string.Empty;
                bool isDay;
                if (hasLocation)
                {
                    double elevation = SunPosition.GetElevation(now, lat!.Value, lon!.Value);
                    isDay = elevation > SunPosition.AltitudeSunriseSunset;
                    detailsValue = $"{res?.GetString(Resource.String.SunElevation) ?? "Elevation"}: {elevation:0.0}\u00B0";
                }
                else
                {
                    isDay = now >= _sunrise && now <= _sunset;
                }
                nameValue = isDay
                    ? res?.GetString(Resource.String.SunAboveHorizon) ?? "Sun above horizon"
                    : res?.GetString(Resource.String.SunBelowHorizon) ?? "Sun below horizon";

                contentView.FindViewById<ImageView>(Resource.Id.imageViewSunInfoCurrent)?
                    .SetImageResource(isDay ? Resource.Drawable.sunrise : Resource.Drawable.sunset);
                if (contentView.FindViewById<TextView>(Resource.Id.textViewSunInfoCurrentName) is { } nameText)
                    nameText.Text = nameValue;
                if (contentView.FindViewById<TextView>(Resource.Id.textViewSunInfoCurrentDetails) is { } detailsText)
                {
                    detailsText.Text = detailsValue;
                    detailsText.Visibility = string.IsNullOrEmpty(detailsValue) ? ViewStates.Gone : ViewStates.Visible;
                }

                // Course of the day
                var rows = new List<(string Label, string Value)>();
                string T(DateTime? t) => t?.ToString("t") ?? "\u2013";

                if (hasLocation)
                {
                    double la = lat!.Value, lo = lon!.Value;
                    var dawn = SunPosition.GetEventTime(today, la, lo, SunPosition.AltitudeCivilTwilight, rising: true);
                    var rise = SunPosition.GetEventTime(today, la, lo, SunPosition.AltitudeSunriseSunset, rising: true);
                    var noon = SunPosition.GetSolarNoon(today, lo);
                    var goldenStart = SunPosition.GetEventTime(today, la, lo, SunPosition.AltitudeGoldenHour, rising: false);
                    var set = SunPosition.GetEventTime(today, la, lo, SunPosition.AltitudeSunriseSunset, rising: false);
                    var dusk = SunPosition.GetEventTime(today, la, lo, SunPosition.AltitudeCivilTwilight, rising: false);
                    double maxElevation = SunPosition.GetMaxElevation(today, la, lo);

                    rows.Add((res?.GetString(Resource.String.SunDawn) ?? "Dawn", T(dawn)));
                    rows.Add((res?.GetString(Resource.String.Sunrise) ?? "Sunrise", T(rise)));
                    rows.Add((res?.GetString(Resource.String.SunNoon) ?? "Solar noon", $"{noon:t}  ({maxElevation:0}\u00B0)"));
                    rows.Add((res?.GetString(Resource.String.SunGoldenHour) ?? "Golden hour",
                        goldenStart is { } g && set is { } s ? $"{g:t} \u2013 {s:t}" : "\u2013"));
                    rows.Add((res?.GetString(Resource.String.Sunset) ?? "Sunset", T(set)));
                    rows.Add((res?.GetString(Resource.String.SunDusk) ?? "Dusk", T(dusk)));

                    var length = SunPosition.GetDayLength(today, la, lo);
                    var lengthYesterday = SunPosition.GetDayLength(today.AddDays(-1), la, lo);
                    string lengthText;
                    if (length is { } l)
                    {
                        lengthText = $"{(int)l.TotalHours}:{l.Minutes:00} h";
                        if (lengthYesterday is { } ly)
                        {
                            double diff = (l - ly).TotalMinutes;
                            string vs = res?.GetString(Resource.String.SunVsYesterday) ?? "vs. yesterday";
                            lengthText += $"\n{(diff >= 0 ? "+" : "\u2212")}{Math.Abs(diff):0.0} min {vs}";
                        }
                    }
                    else
                    {
                        lengthText = maxElevation > 0
                            ? res?.GetString(Resource.String.SunPolarDay) ?? "Polar day"
                            : res?.GetString(Resource.String.SunPolarNight) ?? "Polar night";
                    }
                    rows.Add((res?.GetString(Resource.String.SunDayLength) ?? "Day length", lengthText));
                }
                else
                {
                    rows.Add((res?.GetString(Resource.String.Sunrise) ?? "Sunrise", T(_sunrise)));
                    rows.Add((res?.GetString(Resource.String.Sunset) ?? "Sunset", T(_sunset)));
                    rows.Add((res?.GetString(Resource.String.SunDayLength) ?? "Day length", $"{_sunlightDuration:hh\\:mm} h"));
                }

                if (contentView.FindViewById<LinearLayout>(Resource.Id.linearLayoutSunInfoRows) is { } list)
                {
                    foreach (var (label, value) in rows)
                        AddAutoSizeRow(activity, list, label, value);
                    UpdateWeightFromChildren(list);
                }

                if (contentView is ViewGroup contentViewGroup)
                    AppLayout.AppLayoutApply(contentViewGroup);

                var headerView = inflater.Inflate(Resource.Layout.SettingsDialogHeader, null)!;
                if (headerView.FindViewById<View>(Resource.Id.constraintLayoutSettingsDialogHeader) is { } headerLayout
                    && AppLayout.AppStyle is not null)
                    headerLayout.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);
                headerView.FindViewById<TextView>(Resource.Id.textViewSettingsDialogHeader)!.Text =
                    res?.GetString(Resource.String.SunCourse) ?? "Sun course";
                var closeButton = headerView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsDialogClose)!;

                var alertDialog = new AndroidX.AppCompat.App.AlertDialog.Builder(activity, Resource.Style.AlertDialogTheme)
                    .SetCustomTitle(headerView)!
                    .SetView(contentView)!
                    .Create()!;

                closeButton.Click += (_, _) => alertDialog.Dismiss();
                alertDialog.Show();
                AppLayout.SetPopUpLayout(alertDialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? AppDimension.PopUpDialogSize.SmallSquare : AppDimension.PopUpDialogSize.Small);
                FinishInfoDialog(contentView,
                    contentView.FindViewById<LinearLayout>(Resource.Id.linearLayoutSunInfoRows),
                    contentView.FindViewById<TextView>(Resource.Id.textViewSunInfoHeader));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static TextView CreateAutoSizeTextView(Android.Content.Context context, string text, GravityFlags gravity, int maxLines)
        {
            var textView = new TextView(context) { Text = text, Gravity = gravity | GravityFlags.CenterVertical };
            textView.SetMaxLines(maxLines);
            var res = context.Resources;
            int maxSize = res?.GetDimensionPixelSize(Resource.Dimension.fontSizeMedium) ?? 48;
            int minSize = Math.Max(1, (int)Android.Util.TypedValue.ApplyDimension(Android.Util.ComplexUnitType.Sp, 1f, res?.DisplayMetrics));
            AndroidX.Core.Widget.TextViewCompat.SetAutoSizeTextTypeUniformWithConfiguration(
                textView, minSize, Math.Max(minSize, maxSize), 1, (int)Android.Util.ComplexUnitType.Px);
            return textView;
        }

        private static void AddAutoSizeRow(Android.Content.Context context, LinearLayout list, string label, string value)
        {
            int lines = Math.Max(label.Count(c => c == '\n'), value.Count(c => c == '\n')) + 1;
            var row = new LinearLayout(context) { Orientation = Android.Widget.Orientation.Horizontal };
            int padding = (int)(2 * (context.Resources?.DisplayMetrics?.Density ?? 1f));
            row.SetPadding(0, padding, 0, padding);
            row.AddView(CreateAutoSizeTextView(context, label, GravityFlags.Start, lines),
                new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
            row.AddView(CreateAutoSizeTextView(context, value, GravityFlags.End, lines),
                new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
            list.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, lines));
        }

        private static void UpdateWeightFromChildren(LinearLayout container)
        {
            float sum = 0f;
            for (int i = 0; i < container.ChildCount; i++)
                if (container.GetChildAt(i)?.LayoutParameters is LinearLayout.LayoutParams lp)
                    sum += lp.Weight;
            if (container.LayoutParameters is LinearLayout.LayoutParams own)
            {
                own.Height = 0;
                own.Weight = Math.Max(1f, sum);
                container.LayoutParameters = own;
            }
        }

        private static void SetAccentColor(TextView? textView)
        {
            if (textView is not null && AppLayout.AppStyle is not null)
                textView.SetTextColor(AppLayout.AppStyle.ColorAccent);
        }

        private static void CollectTextViews(ViewGroup group, List<TextView> result)
        {
            for (int i = 0; i < group.ChildCount; i++)
            {
                switch (group.GetChildAt(i))
                {
                    case TextView tv when tv.Visibility == ViewStates.Visible:
                        result.Add(tv);
                        break;
                    case ViewGroup child:
                        CollectTextViews(child, result);
                        break;
                }
            }
        }

        /// <summary>
        /// After the layout pass all autosized TextViews of the container get the smallest
        /// calculated size, so rows of the same list share one consistent font size.
        /// With <paramref name="applyToAllTextViews"/> the size is also applied to the non-autosized
        /// TextViews (EditText, CheckBox, ...) of the container.
        /// </summary>
        internal static void UnifyAutoSizeText(ViewGroup container, bool applyToAllTextViews = false)
        {
            var observer = container.ViewTreeObserver;
            if (observer is null)
                return;

            int measuredWidth = -1, measuredHeight = -1;
            bool autoSizeActive = true;
            HashSet<TextView>? autoSizeViews = null;

            void OnGlobalLayout(object? sender, EventArgs e)
            {
                try
                {
                    if (container.Width <= 0 || container.Height <= 0)
                        return;

                    var textViews = new List<TextView>();
                    CollectTextViews(container, textViews);
                    if (textViews.Count == 0)
                        return;

                    autoSizeViews ??= textViews
                        .Where(tv => AndroidX.Core.Widget.TextViewCompat.GetAutoSizeTextType(tv) == AndroidX.Core.Widget.TextViewCompat.AutoSizeTextTypeUniform)
                        .ToHashSet();
                    var sizedViews = textViews.Where(autoSizeViews.Contains).ToList();
                    if (sizedViews.Count == 0)
                        return;

                    if (container.Width != measuredWidth || container.Height != measuredHeight)
                    {
                        // Size changed (e.g. after the popup got its final size): let autosize recalculate first
                        measuredWidth = container.Width;
                        measuredHeight = container.Height;
                        if (!autoSizeActive)
                        {
                            foreach (var tv in sizedViews)
                                ApplyAutoSize(tv);
                            autoSizeActive = true;
                            container.RequestLayout();
                            return;
                        }
                    }

                    if (!autoSizeActive)
                        return;

                    float size = sizedViews.Where(tv => tv.Width > 0 && tv.Height > 0).Select(tv => tv.TextSize).DefaultIfEmpty(0f).Min();
                    if (size <= 0f)
                        return;

                    autoSizeActive = false;
                    foreach (var tv in applyToAllTextViews ? textViews : sizedViews)
                    {
                        if (autoSizeViews.Contains(tv))
                            AndroidX.Core.Widget.TextViewCompat.SetAutoSizeTextTypeWithDefaults(tv, AndroidX.Core.Widget.TextViewCompat.AutoSizeTextTypeNone);
                        tv.SetTextSize(Android.Util.ComplexUnitType.Px, size);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            void OnDetached(object? sender, View.ViewDetachedFromWindowEventArgs e)
            {
                container.ViewDetachedFromWindow -= OnDetached;
                container.RemoveGlobalLayout(OnGlobalLayout);
                autoSizeViews = null;
            }

            container.AddGlobalLayout(OnGlobalLayout);
            container.ViewDetachedFromWindow += OnDetached;
        }

        private static void ApplyAutoSize(TextView textView)
        {
            var res = textView.Context?.Resources;
            int maxSize = res?.GetDimensionPixelSize(Resource.Dimension.fontSizeMedium) ?? 48;
            int minSize = Math.Max(1, (int)Android.Util.TypedValue.ApplyDimension(Android.Util.ComplexUnitType.Sp, 1f, res?.DisplayMetrics));
            AndroidX.Core.Widget.TextViewCompat.SetAutoSizeTextTypeUniformWithConfiguration(
                textView, minSize, Math.Max(minSize, maxSize), 1, (int)Android.Util.ComplexUnitType.Px);
        }

        /// <summary>
        /// The AlertDialog wraps its custom view; stretch the custom panel so the content fills the popup height.
        /// </summary>
        private static void StretchDialogContent(View contentView)
        {
            View? current = contentView;
            while (current?.Parent is ViewGroup parent)
            {
                if (current.LayoutParameters is LinearLayout.LayoutParams linearParams && parent is LinearLayout { Orientation: Android.Widget.Orientation.Vertical })
                {
                    linearParams.Height = 0;
                    linearParams.Weight = 1f;
                    current.LayoutParameters = linearParams;
                }
                else if (current.LayoutParameters is { } lp)
                {
                    lp.Height = ViewGroup.LayoutParams.MatchParent;
                    current.LayoutParameters = lp;
                }

                if (parent.Id == Android.Resource.Id.Content)
                    break;
                current = parent;
            }
        }

        private static void FinishInfoDialog(View contentView, ViewGroup? unifyContainer, params TextView?[] accentHeaders)
        {
            StretchDialogContent(contentView);
            foreach (var header in accentHeaders)
                SetAccentColor(header);
            if (unifyContainer is not null)
                UnifyAutoSizeText(unifyContainer);
        }

        private string GetPhaseName(MoonPhase.Phase phase) => phase switch
        {
            MoonPhase.Phase.NewMoon => Resources?.GetString(Resource.String.MoonNew) ?? "New moon",
            MoonPhase.Phase.FirstQuarter => Resources?.GetString(Resource.String.MoonFirstQuarter) ?? "First quarter",
            MoonPhase.Phase.FullMoon => Resources?.GetString(Resource.String.MoonFull) ?? "Full moon",
            _ => Resources?.GetString(Resource.String.MoonLastQuarter) ?? "Last quarter"
        };

        private void HomeMoonClicked(object? sender, EventArgs args)
        {
            if (_isDisposed || Activity is null)
                return;

            try
            {
                var activity = Activity;
                var inflater = LayoutInflater.From(activity)!;
                var now = DateTime.Now;

                var headerView = inflater.Inflate(Resource.Layout.SettingsDialogHeader, null)!;
                if (headerView.FindViewById<View>(Resource.Id.constraintLayoutSettingsDialogHeader) is { } headerLayout
                    && AppLayout.AppStyle is not null)
                    headerLayout.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);
                headerView.FindViewById<TextView>(Resource.Id.textViewSettingsDialogHeader)!.Text =
                    Resources?.GetString(Resource.String.MoonCalendar) ?? "Moon calendar";
                var closeButton = headerView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsDialogClose)!;

                var contentView = inflater.Inflate(Resource.Layout.HomeMoonCalendar, null)!;

                // Current phase
                if (contentView.FindViewById<ImageView>(Resource.Id.imageViewMoonCalendarCurrent) is { } currentImage)
                    MoonPhase.SetMoonImage(currentImage, now);

                var phaseToday = MoonPhase.GetPhaseOnDay(now.Date);
                string currentName = phaseToday is { } p
                    ? GetPhaseName(p)
                    : MoonPhase.IsWaxing(now)
                        ? Resources?.GetString(Resource.String.MoonIncreasing) ?? "Waxing moon"
                        : Resources?.GetString(Resource.String.MoonWaning) ?? "Waning moon";
                if (contentView.FindViewById<TextView>(Resource.Id.textViewMoonCalendarCurrentName) is { } nameText)
                    nameText.Text = currentName;

                if (contentView.FindViewById<TextView>(Resource.Id.textViewMoonCalendarCurrentDetails) is { } detailsText)
                {
                    string ageLabel = Resources?.GetString(Resource.String.MoonAge) ?? "Moon age";
                    string illumLabel = Resources?.GetString(Resource.String.MoonIllumination) ?? "Illumination";
                    string daysLabel = Resources?.GetString(Resource.String.DaysP) ?? "days";
                    detailsText.Text = $"{ageLabel}: {MoonPhase.GetMoonAge(now):0.0} {daysLabel}\n" +
                                       $"{illumLabel}: {MoonPhase.GetIllumination(now) * 100:0} %";
                }

                // Upcoming phases (next 8, chronologically)
                if (contentView.FindViewById<LinearLayout>(Resource.Id.linearLayoutMoonCalendarUpcoming) is { } list)
                {
                    var upcoming = new List<(DateTime Time, MoonPhase.Phase Phase)>();
                    foreach (MoonPhase.Phase phase in Enum.GetValues<MoonPhase.Phase>())
                    {
                        var t = MoonPhase.GetNextPhase(now, phase);
                        upcoming.Add((t, phase));
                        upcoming.Add((MoonPhase.GetNextPhase(t.AddDays(1), phase), phase));
                    }

                    float density = activity.Resources?.DisplayMetrics?.Density ?? 1f;
                    int rowPadding = (int)(2 * density);

                    foreach (var (time, phase) in upcoming.OrderBy(x => x.Time))
                    {
                        var row = new LinearLayout(activity)
                        {
                            Orientation = Android.Widget.Orientation.Horizontal
                        };
                        row.SetGravity(GravityFlags.CenterVertical);
                        row.SetPadding(0, rowPadding, 0, rowPadding);

                        var icon = new ImageView(activity);
                        icon.SetScaleType(ImageView.ScaleType.FitCenter!);
                        MoonPhase.SetMoonImage(icon, time);
                        row.AddView(icon, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));

                        var name = CreateAutoSizeTextView(activity, GetPhaseName(phase), GravityFlags.Start, 1);
                        var nameParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 4f);
                        nameParams.MarginStart = (int)(12 * density);
                        row.AddView(name, nameParams);

                        var date = CreateAutoSizeTextView(activity, $"{time:ddd, dd.MM.yyyy  HH:mm}", GravityFlags.End, 1);
                        row.AddView(date, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 5f));

                        list.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
                    }
                    UpdateWeightFromChildren(list);
                }

                if (contentView is ViewGroup contentViewGroup)
                    AppLayout.AppLayoutApply(contentViewGroup);

                var alertDialog = new AndroidX.AppCompat.App.AlertDialog.Builder(activity, Resource.Style.AlertDialogTheme)
                    .SetCustomTitle(headerView)!
                    .SetView(contentView)!
                    .Create()!;

                closeButton.Click += (_, _) => alertDialog.Dismiss();
                alertDialog.Show();
                AppLayout.SetPopUpLayout(alertDialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? AppDimension.PopUpDialogSize.SmallSquare : AppDimension.PopUpDialogSize.Small);
                FinishInfoDialog(contentView,
                    contentView.FindViewById<LinearLayout>(Resource.Id.linearLayoutMoonCalendarUpcoming),
                    contentView.FindViewById<TextView>(Resource.Id.textViewMoonCalendarHeader));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Reload()
        {
            if (_isDisposed || _view is null)
                return;

            try
            {
                TaskTracker.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null)
                        return;

                    try
                    {
                        var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingHomeStartSunMoon);
                        if (loadingView is not null)
                        {
                            loadingView.Visibility = ViewStates.Visible;
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });

                TaskTracker.RunAsync(() => InitDataAsync(forceReload: true), "HomeStartClockSunMoon.Reload");
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_isDisposed || _view is null)
                return;

            try
            {
                SetLayout();

                if (settingsChange)
                {
                    lock (_initLock)
                    {
                        _updateLastTime = DateTime.MinValue;
                    }
                    Init();
                    TaskTracker.RunAsync(() => InitDataAsync(), "HomeStartClockSunMoon.Redraw");
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SetVisibleToUser(bool visible)
        {
            if (_isDisposed || Activity is null || _view is null)
                return;

            try
            {
                _isVisibleToUser = visible;

                if (!_isVisibleToUser)
                    return;

                SetLayout();

                TaskTracker.RunOnUiThread(() =>
                {
                    if (_isDisposed)
                        return;

                    try
                    {
                        var now = DateTime.Now;
                        
                        // ? FIX: Check if DataPool has newer data
                        bool dataPoolHasNewerData = DataPoolWeather.UpdateLastTime > _updateLastTime;
                        
                        bool needsUpdate = _updateLastTry.AddMinutes(RetryDelayMinutes) < now && 
                                         (!_isInitialized || 
                                          _updateLastTime.AddMinutes(UpdateIntervalMinutes) < now ||
                                          dataPoolHasNewerData);
                        
                        bool isNewDay = _updateLastTime.Date != now.Date;

                        if (needsUpdate || isNewDay)
                        {
                            TaskTracker.RunAsync(() => InitDataAsync(forceReload: isNewDay), "HomeStartClockSunMoon.SetVisible");
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }, "HomeStartClockSunMoon.SetVisibleToUser");
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void TimerSwitchTick()
        {
            if (_isDisposed || !_isVisibleToUser || Activity is null || _view is null)
                return;

            try
            {
                var now = DateTime.Now;

                // ? FIX: Check if DataPool has newer data
                bool dataPoolHasNewerData = DataPoolWeather.UpdateLastTime > _updateLastTime;

                // Check if we need to update (every UpdateInterval minutes OR new data available)
                bool needsPeriodicUpdate = _isInitialized && 
                                          (_updateLastTime.AddMinutes(UpdateIntervalMinutes) < now ||
                                           dataPoolHasNewerData);

                // Check if it's a new day
                bool isNewDay = _updateLastTime.Date != now.Date;

                if (needsPeriodicUpdate || isNewDay)
                {
                    TaskTracker.RunAsync(() => InitDataAsync(forceReload: isNewDay), "HomeStartClockSunMoon.TimerTick");
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
