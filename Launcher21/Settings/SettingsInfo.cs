using Android.Content;
using Android.Transitions;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using static Launcher21.AppDimension;

namespace Launcher21;

public sealed class InfoSettingsDialog
{
    public event EventHandler<SettingResult>? Closed;
    public event EventHandler<int>? RemoveRequest;

    private readonly SimpleStorage _settings;
    private readonly int _moduleId;
    private readonly Context _context;
    private Dialog? _popupDialog;
    private bool _isDirty;

    private List<CountryService.CountryInfo> _newsCountries = [];

    public InfoSettingsDialog(Context context, int moduleId)
    {
        ArgumentNullException.ThrowIfNull(context);
        
        _context = context;
        _moduleId = moduleId;
        _settings = new SimpleStorage($"SettingsInfo{moduleId}");
    }

    public void ShowDialog()
    {
        _popupDialog = new Dialog(_context);
        _popupDialog.SetContentView(Resource.Layout.SettingsInfo);
        AppLayout.SetPopUpLayout(_popupDialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
        _popupDialog.DismissEvent += (_, _) =>
        {
            if (_notesShowAllCountdownHandler is not null && _notesShowAllCountdownTick is not null)
            {
                _notesShowAllCountdownHandler.RemoveCallbacks(_notesShowAllCountdownTick);
            }
            Closed?.Invoke(this, new SettingResult(_moduleId, _isDirty));
        };
        _popupDialog.Show();

        InitializeDialogViews();
        InitSectionOrder();
        InfoWeatherInit();
        InfoNewsDisplayInit();
        InfoNewsCountryInit();
        InfoNewsDisplayItemsInit();
        InfoCalendarDisplayInit();
        InfoCalendarInitTimePeriod();
        InfoCalendarDisplayItemsInit();
        UpdateNotesShowAllButtonState();

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsDialogFooterClose) is { } footerClose)
            footerClose.Click += (_, _) => _popupDialog.Dismiss();

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonInfoRestoreDefaults) is { } restoreButton)
            {
                restoreButton.Click += InfoRestoreDefaultsClick;
                restoreButton.Click += SettingsFeedback.DefaultsRestored;
            }

        UpdateSummaries();
    }

    private void UpdateSummaries()
    {
        if (_popupDialog is null) return;

        string S(int id) => _context.Resources?.GetString(id) ?? string.Empty;
        static string Join(IEnumerable<string> parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));

        var weather = new List<string>();
        if (_settings.Get("InfoWeatherShowDetailCondition", false)) weather.Add(S(Resource.String.WeatherDescription));
        if (_settings.Get("InfoWeatherShowDetailRainWind", false)) weather.Add(S(Resource.String.WeatherDetails));
        SetSummary(Resource.Id.textViewSettingsInfoWeatherSummary, Join(weather));

        var news = new List<string>();
        var country = CountryService.GetByEnglishName(NewsSourceService.GetSelectedCountry());
        if (country is not null) news.Add(country.NativeName);
        int[] newsLabels = [Resource.String.NewsTop, Resource.String.NewsSport, Resource.String.NewsPolitics, Resource.String.NewsEconomy,
            Resource.String.NewsTechnology, Resource.String.NewsPanorama, Resource.String.NewsCulture];
        int selected = NewsCheckBoxes.Count(c => _settings.Get(c.Key, true));
        news.Add(selected == NewsCheckBoxes.Length
            ? $"{S(Resource.String.NewsDepartments)}: {selected}/{NewsCheckBoxes.Length}"
            : Join(NewsCheckBoxes.Select((c, i) => _settings.Get(c.Key, true) ? S(newsLabels[i]) : string.Empty)));
        news.Add(GetNewsItemsLabel(_settings.Get("InfoNewsCardsItemsMax", 1)));
        SetSummary(Resource.Id.textViewSettingsInfoNewsSummary, Join(news));

        var calendar = new List<string>
        {
            $"-{AppLayout.storageUserSettings?.Get("CalendarPeriodMonthPast", 3) ?? 3} / +{AppLayout.storageUserSettings?.Get("CalendarPeriodMonthFuture", 12) ?? 12} {S(Resource.String.SettingsCalendarPeriodMonth)}"
        };
        if (_settings.Get("InfoCalendarMonth", true)) calendar.Add(S(Resource.String.CalendarMonth));
        if (_settings.Get("InfoCalendarEvents", true)) calendar.Add(S(Resource.String.Appointments));
        SetSummary(Resource.Id.textViewSettingsInfoCalendarSummary, Join(calendar));

        SetSummary(Resource.Id.textViewSettingsInfoNotesSummary,
            $"{S(Resource.String.CardSize)}: {GetSizeLabel(_settings.Get("InfoNotesTileSize", 3))}");
    }

    private void SetSummary(int id, string text)
    {
        if (_popupDialog?.FindViewById<TextView>(id) is not { } tv) return;
        tv.Text = text;
        if (AppLayout.AppStyle is not null)
            tv.SetTextColor(AppLayout.AppStyle.ColorSubText);
    }

    private void InfoRestoreDefaultsClick(object? sender, EventArgs e)
    {
        _settings.Put("InfoWeatherShowDetailCondition", false);
        _settings.Put("InfoWeatherShowDetailRainWind", false);
        foreach (var (_, key) in NewsCheckBoxes)
            _settings.Put(key, true);
        _settings.Put("InfoNewsCardsItemsMax", 1);
        foreach (var (_, key) in CalendarCheckBoxes)
            _settings.Put(key, true);
        _settings.Put("InfoCalendarCardsItemSize", 3);
        _settings.Put("InfoNotesTileSize", 3);

        InfoWeatherInit();
        InfoNewsDisplayInit();
        InfoNewsDisplayItemsInit();
        InfoCalendarDisplayInit();
        InfoCalendarDisplayItemsInit();
        InfoNotesTileSizeInit();
        UpdateSummaries();
        _isDirty = true;
    }

    private void InitializeDialogViews()
    {
        if (_popupDialog is null) return;

        AppLayout.AppLayoutApply(_popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainSettingsInfo)!);

        _popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsInfoHeader)
            ?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);

        if (_popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsInfoClose) is { } closeButton)
            closeButton.Click += (_, _) => _popupDialog.Dismiss();

        if (_popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsInfoRemove) is { } removeButton)
            removeButton.Click += RemoveClick;

        SetupExpandableSection(Resource.Id.constraintLayoutSettingsInfoWeatherHeader, 
            Resource.Id.imageButtonSettingsInfoWeatherCollapse, WeatherExpandEvent);
        SetupExpandableSection(Resource.Id.constraintLayoutSettingsInfoNewsHeader, 
            Resource.Id.imageButtonSettingsInfoNewsCollapse, NewsExpandEvent);
        SetupExpandableSection(Resource.Id.constraintLayoutSettingsInfoCalendarHeader, 
            Resource.Id.imageButtonSettingsInfoCalendarCollapse, CalendarExpandEvent);
        SetupExpandableSection(Resource.Id.constraintLayoutSettingsInfoNotesHeader, 
            Resource.Id.imageButtonSettingsInfoNotesCollapse, NotesExpandEvent);

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonInfoNotesShowAllTemporary) is { } notesShowAllButton)
            notesShowAllButton.Click += NotesShowAllTemporaryClick;

        InfoNotesTileSizeInit();
    }

    private void SetupExpandableSection(int headerId, int collapseButtonId, EventHandler handler)
    {
        if (_popupDialog?.FindViewById<ConstraintLayout>(headerId) is { } header)
            header.Click += handler;
        
        if (_popupDialog?.FindViewById<ImageButton>(collapseButtonId) is { } button)
            button.Click += handler;
    }

    private async void RemoveClick(object? sender, EventArgs args)
    {
        var dialogs = new Dialogs(_context);
        var yesText = _context.Resources?.GetString(Resource.String.Yes) ?? string.Empty;
        var noText = _context.Resources?.GetString(Resource.String.No) ?? string.Empty;
        var titleText = _context.Resources?.GetString(Resource.String.SettingsModule) ?? string.Empty;
        var questionText = _context.Resources?.GetString(Resource.String.ModuleRemoveQuestion) ?? string.Empty;

        var response = await dialogs.QuestionBox(titleText, questionText, yesText, noText);

        if (string.Equals(response, yesText, StringComparison.CurrentCultureIgnoreCase))
        {
            RemoveRequest?.Invoke(this, _moduleId);
            _popupDialog?.Dismiss();
        }
    }

    private void WeatherExpandEvent(object? sender, EventArgs args) =>
        ToggleExpandableView(Resource.Id.linearLayoutSettingsInfoWeatherExpandable, 
            Resource.Id.imageButtonSettingsInfoWeatherCollapse);

    private void NewsExpandEvent(object? sender, EventArgs args) =>
        ToggleExpandableView(Resource.Id.linearLayoutSettingsInfoNewsExpandable, 
            Resource.Id.imageButtonSettingsInfoNewsCollapse);

    private void CalendarExpandEvent(object? sender, EventArgs args) =>
        ToggleExpandableView(Resource.Id.linearLayoutSettingsInfoCalendarExpandable, 
            Resource.Id.imageButtonSettingsInfoCalendarCollapse);

    private void NotesExpandEvent(object? sender, EventArgs args) =>
        ToggleExpandableView(Resource.Id.linearLayoutSettingsInfoNotesExpandable, 
            Resource.Id.imageButtonSettingsInfoNotesCollapse);

    private Android.OS.Handler? _notesShowAllCountdownHandler;
    private Action? _notesShowAllCountdownTick;

    private void NotesShowAllTemporaryClick(object? sender, EventArgs args)
    {
        Launcher21.Models.Notes.DataPoolStickyNotes.EnableTemporaryShowAll(TimeSpan.FromMinutes(5));
        UpdateNotesShowAllButtonState();
    }

    private void UpdateNotesShowAllButtonState()
    {
        if (_popupDialog?.FindViewById<Button>(Resource.Id.buttonInfoNotesShowAllTemporary) is not { } button) return;

        _notesShowAllCountdownHandler ??= new Android.OS.Handler(Android.OS.Looper.MainLooper!);
        if (_notesShowAllCountdownTick is not null)
        {
            _notesShowAllCountdownHandler.RemoveCallbacks(_notesShowAllCountdownTick);
        }

        if (Launcher21.Models.Notes.DataPoolStickyNotes.IsTemporaryShowAllActive)
        {
            var remaining = Launcher21.Models.Notes.DataPoolStickyNotes.GetTemporaryShowAllRemaining();
            button.Enabled = false;
            button.Text = string.Format(
                _context.Resources?.GetString(Resource.String.NotesShowAllTemporaryActive) ?? "{0}",
                $"{(int)remaining.TotalMinutes:00}:{remaining.Seconds:00}");

            _notesShowAllCountdownTick = UpdateNotesShowAllButtonState;
            _notesShowAllCountdownHandler.PostDelayed(_notesShowAllCountdownTick, 1000);
        }
        else
        {
            button.Enabled = true;
            button.Text = _context.Resources?.GetString(Resource.String.NotesShowAllTemporary) ?? string.Empty;
        }
    }

    private void InfoNotesTileSizeInit()
    {
        if (_popupDialog is null) return;

        var size = _settings.Get("InfoNotesTileSize", 3);

        if (_popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarNotesTileSize) is not { } seekBar)
            return;

        seekBar.Progress = size;

        var label = GetSizeLabel(size);
        if (_popupDialog.FindViewById<TextView>(Resource.Id.textViewNotesTileSize) is { } textView)
            textView.Text = label;

        seekBar.ProgressChanged -= InfoNotesTileSizeChanged;
        seekBar.ProgressChanged += InfoNotesTileSizeChanged;
    }

    private void InfoNotesTileSizeChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
    {
        var size = e.Progress;
        _settings.Put("InfoNotesTileSize", size);

        var label = GetSizeLabel(size);
        if (_popupDialog?.FindViewById<TextView>(Resource.Id.textViewNotesTileSize) is { } textView)
            textView.Text = label;

        UpdateSummaries(); _isDirty = true;
    }

    private void ToggleExpandableView(int expandableLayoutId, int collapseButtonId)
    {
        if (_popupDialog?.FindViewById<LinearLayout>(expandableLayoutId) is not { } collapseView) 
            return;

        var isVisible = collapseView.Visibility == ViewStates.Visible;
        var rotation = isVisible ? 180f : 0f;

        TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
        collapseView.Visibility = isVisible ? ViewStates.Gone : ViewStates.Visible;
        
        _popupDialog.FindViewById<ImageButton>(collapseButtonId)
            ?.Animate()
            ?.Rotation(rotation)
            ?.SetDuration(500)
            ?.Start();
    }

    private void InitSectionOrder()
    {
        if (_popupDialog is null) return;

        new SettingsSectionOrder(_popupDialog, _settings,
        [
            new(1, Resource.Id.constraintLayoutSettingsInfoWeatherHeader, Resource.Id.linearLayoutSettingsInfoWeatherExpandable,
                Resource.Id.imageButtonSettingsInfoWeatherUp, Resource.Id.imageButtonSettingsInfoWeatherDown,
                Resource.Id.imageButtonSettingsInfoWeatherVisible, "InfoWeather"),
            new(2, Resource.Id.constraintLayoutSettingsInfoNewsHeader, Resource.Id.linearLayoutSettingsInfoNewsExpandable,
                Resource.Id.imageButtonSettingsInfoNewsUp, Resource.Id.imageButtonSettingsInfoNewsDown,
                Resource.Id.imageButtonSettingsInfoNewsVisible, "InfoNews"),
            new(3, Resource.Id.constraintLayoutSettingsInfoCalendarHeader, Resource.Id.linearLayoutSettingsInfoCalendarExpandable,
                Resource.Id.imageButtonSettingsInfoCalendarUp, Resource.Id.imageButtonSettingsInfoCalendarDown,
                Resource.Id.imageButtonSettingsInfoCalendarVisible, "InfoCalendar"),
            new(4, Resource.Id.constraintLayoutSettingsInfoNotesHeader, Resource.Id.linearLayoutSettingsInfoNotesExpandable,
                Resource.Id.imageButtonSettingsInfoNotesUp, Resource.Id.imageButtonSettingsInfoNotesDown,
                Resource.Id.imageButtonSettingsInfoNotesVisible, "InfoNotes")
        ], "1,2,3,4", () =>
        {
            UpdateSummaries(); _isDirty = true;
            UpdateSectionEnabledStates();
        }).Init();

        UpdateSectionEnabledStates();
    }

    private static readonly (int Expandable, string Key)[] SectionVisibility =
    [
        (Resource.Id.linearLayoutSettingsInfoWeatherExpandable, "InfoWeather"),
        (Resource.Id.linearLayoutSettingsInfoNewsExpandable, "InfoNews"),
        (Resource.Id.linearLayoutSettingsInfoCalendarExpandable, "InfoCalendar"),
        (Resource.Id.linearLayoutSettingsInfoNotesExpandable, "InfoNotes")
    ];

    private void UpdateSectionEnabledStates()
    {
        foreach (var (expandable, key) in SectionVisibility)
        {
            if (_popupDialog?.FindViewById<View>(expandable) is { } view)
                view.Alpha = _settings.Get(key, true) ? 1f : 0.4f;
        }
    }



    private void InfoWeatherInit()
    {
        if (_popupDialog is null) return;

        var descCheckBox = _popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxInfoWeatherDesc);
        var detailsCheckBox = _popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxInfoWeatherDetails);

        if (descCheckBox is not null)
        {
            descCheckBox.Checked = _settings.Get("InfoWeatherShowDetailCondition", false);
            descCheckBox.CheckedChange -= InfoWeatherChanged;
            descCheckBox.CheckedChange += InfoWeatherChanged;
        }

        if (detailsCheckBox is not null)
        {
            detailsCheckBox.Checked = _settings.Get("InfoWeatherShowDetailRainWind", false);
            detailsCheckBox.CheckedChange -= InfoWeatherChanged;
            detailsCheckBox.CheckedChange += InfoWeatherChanged;
        }
    }

    private void InfoWeatherChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        if (sender is not CheckBox checkBox) return;

        switch (checkBox.Id)
        {
            case Resource.Id.checkBoxInfoWeatherDesc:
                _settings.Put("InfoWeatherShowDetailCondition", e.IsChecked);
                break;
            case Resource.Id.checkBoxInfoWeatherDetails:
                _settings.Put("InfoWeatherShowDetailRainWind", e.IsChecked);
                break;
        }

        UpdateSummaries(); _isDirty = true;
    }

    private static readonly (int Id, string Key)[] NewsCheckBoxes =
    [
        (Resource.Id.checkBoxInfoNewsTop, "InfoNewsTop"),
        (Resource.Id.checkBoxInfoNewsSport, "InfoNewsSport"),
        (Resource.Id.checkBoxInfoNewsPolitics, "InfoNewsPolitics"),
        (Resource.Id.checkBoxInfoNewsEconomy, "InfoNewsEconomy"),
        (Resource.Id.checkBoxInfoNewsTech, "InfoNewsTechnology"),
        (Resource.Id.checkBoxInfoNewsPanorama, "InfoNewsPanorama"),
        (Resource.Id.checkBoxInfoNewsCulture, "InfoNewsCulture")
    ];

    private static readonly (int Id, string Key)[] CalendarCheckBoxes =
    [
        (Resource.Id.checkBoxInfoCalendarMonth, "InfoCalendarMonth"),
        (Resource.Id.checkBoxInfoCalendarEvents, "InfoCalendarEvents")
    ];

    private void InfoNewsDisplayInit()
    {
        if (_popupDialog is null) return;

        foreach (var (id, key) in NewsCheckBoxes)
        {
            if (_popupDialog.FindViewById<CheckBox>(id) is { } checkBox)
            {
                checkBox.Checked = _settings.Get(key, true);
                checkBox.CheckedChange -= InfoNewsDisplayChanged;
                checkBox.CheckedChange += InfoNewsDisplayChanged;
            }
        }
    }

    private void InfoNewsDisplayChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        if (sender is not CheckBox checkBox) return;

        if (!e.IsChecked && !AnyNewsDepartmentChecked())
        {
            checkBox.Checked = true;
            return;
        }

        var settingKey = NewsCheckBoxes.FirstOrDefault(c => c.Id == checkBox.Id).Key;

        if (settingKey is not null)
        {
            _settings.Put(settingKey, e.IsChecked);
            UpdateSummaries(); _isDirty = true;
        }
    }

    private void InfoNewsCountryInit()
    {
        if (_popupDialog is null)
            return;

        var availableEnglish = NewsSourceService.GetAvailableCountries();
        if (availableEnglish.Count == 0) return;

        _newsCountries = availableEnglish
            .Select(name => CountryService.GetByEnglishName(name))
            .Where(c => c is not null)
            .Cast<CountryService.CountryInfo>()
            .OrderBy(c => c.NativeName, StringComparer.CurrentCulture)
            .ToList();

        var displayNames = _newsCountries.Select(c => c.NativeName).ToArray();

        string selectedEnglish = NewsSourceService.GetSelectedCountry();
        int index = _newsCountries.FindIndex(c =>
            string.Equals(c.EnglishName, selectedEnglish, StringComparison.OrdinalIgnoreCase));

        SelectionField.Bind(_context, _popupDialog, Resource.Id.spinnerNewsCountry, Resource.Id.spinnerNewsCountryButton,
            _context.GetString(Resource.String.NewsCountry), displayNames, Math.Max(0, index), InfoNewsCountryChanged);
    }

    private async void InfoNewsCountryChanged(int position)
    {
        if (position < 0 || position >= _newsCountries.Count) return;

        var selected = _newsCountries[position];
        string previous = NewsSourceService.GetSelectedCountry();
        if (string.Equals(previous, selected.EnglishName, StringComparison.OrdinalIgnoreCase)) return;

        NewsSourceService.SetSelectedCountry(selected.EnglishName);
        UpdateSummaries(); _isDirty = true;

        // Clear cached news and reload from the new country's feeds
        DataPoolNews.Invalidate();
        await DataPoolNews.Init(forceInit: true);
    }

    private void InfoNewsDisplayItemsInit()
    {
        if (_popupDialog is null) return;

        var maxItems = _settings.Get("InfoNewsCardsItemsMax", 1);
        var seekVal = maxItems switch
        {
            1 => 1,
            2 => 2,
            4 => 3,
            6 => 4,
            9 => 5,
            _ => 1
        };

        if (_popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarNewsItems) is not { } seekBar)
            return;

        seekBar.Progress = seekVal;

        if (_popupDialog.FindViewById<TextView>(Resource.Id.textViewNewsItems) is { } textView)
            textView.Text = GetNewsItemsLabel(maxItems);

        seekBar.ProgressChanged -= InfoNewsDisplayItemsChanged;
        seekBar.ProgressChanged += InfoNewsDisplayItemsChanged;
    }

    private void InfoNewsDisplayItemsChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
    {
        var max = e.Progress switch
        {
            1 => 1,
            2 => 2,
            3 => 4,
            4 => 6,
            5 => 9,
            _ => 1
        };

        _settings.Put("InfoNewsCardsItemsMax", max);
        
        if (_popupDialog?.FindViewById<TextView>(Resource.Id.textViewNewsItems) is { } textView)
            textView.Text = GetNewsItemsLabel(max);

        UpdateSummaries(); _isDirty = true;
    }

    private string GetNewsItemsLabel(int count) =>
        string.Format(_context.Resources?.GetString(Resource.String.NewsItemsCount) ?? "{0}", count);

    private void InfoCalendarDisplayInit()
    {
        if (_popupDialog is null) return;

        foreach (var (id, key) in CalendarCheckBoxes)
        {
            if (_popupDialog.FindViewById<CheckBox>(id) is { } checkBox)
            {
                checkBox.Checked = _settings.Get(key, true);
                checkBox.CheckedChange -= InfoCalendarDisplayChanged;
                checkBox.CheckedChange += InfoCalendarDisplayChanged;
            }
        }
    }

    private bool AnyNewsDepartmentChecked() =>
        NewsCheckBoxes.Any(c => _popupDialog?.FindViewById<CheckBox>(c.Id)?.Checked == true);

    private void UpdateCalendarItemsEnabled()
    {
        var enabled = _popupDialog?.FindViewById<CheckBox>(Resource.Id.checkBoxInfoCalendarEvents)?.Checked ?? true;
        if (_popupDialog?.FindViewById<SeekBar>(Resource.Id.seekBarCalendarItems) is { } seekBar) seekBar.Enabled = enabled;
        if (_popupDialog?.FindViewById(Resource.Id.linearLayoutInfoCalendarItems) is { } row) row.Alpha = enabled ? 1f : 0.4f;
    }

    private void InfoCalendarDisplayChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        if (sender is not CheckBox checkBox) return;

        if (!e.IsChecked)
        {
            var otherId = CalendarCheckBoxes.First(c => c.Id != checkBox.Id).Id;
            if (_popupDialog?.FindViewById<CheckBox>(otherId)?.Checked != true)
            {
                checkBox.Checked = true;
                return;
            }
        }

        var settingKey = CalendarCheckBoxes.FirstOrDefault(c => c.Id == checkBox.Id).Key;
        if (settingKey is not null)
            _settings.Put(settingKey, e.IsChecked);

        UpdateCalendarItemsEnabled();
        UpdateSummaries(); _isDirty = true;
    }

    private void InfoCalendarInitTimePeriod()
    {
        if (_popupDialog is null) return;

        var pickerFrom = _popupDialog.FindViewById<NumberPicker>(Resource.Id.numberPickerCalendarMonthPast);
        var pickerTo = _popupDialog.FindViewById<NumberPicker>(Resource.Id.numberPickerCalendarMonthFuture);

        if (pickerFrom is not null)
        {
            pickerFrom.MinValue = 0;
            pickerFrom.MaxValue = 24;
            pickerFrom.Value = AppLayout.storageUserSettings!.Get("CalendarPeriodMonthPast", 3);
            pickerFrom.ValueChanged -= InfoCalendarInitTimePeriodChanged;
            pickerFrom.ValueChanged += InfoCalendarInitTimePeriodChanged;
        }

        if (pickerTo is not null)
        {
            pickerTo.MinValue = 1;
            pickerTo.MaxValue = 48;
            pickerTo.Value = AppLayout.storageUserSettings!.Get("CalendarPeriodMonthFuture", 12);
            pickerTo.ValueChanged -= InfoCalendarInitTimePeriodChanged;
            pickerTo.ValueChanged += InfoCalendarInitTimePeriodChanged;
        }
    }

    private void InfoCalendarInitTimePeriodChanged(object? sender, NumberPicker.ValueChangeEventArgs e)
    {
        if (sender is not NumberPicker picker) return;

        switch (picker.Id)
        {
            case Resource.Id.numberPickerCalendarMonthPast:
                AppLayout.storageUserSettings!.Put("CalendarPeriodMonthPast", e.NewVal);
                break;
            case Resource.Id.numberPickerCalendarMonthFuture:
                AppLayout.storageUserSettings!.Put("CalendarPeriodMonthFuture", e.NewVal);
                break;
        }
        
        UpdateSummaries(); _isDirty = true;
    }

    private void InfoCalendarDisplayItemsInit()
    {
        if (_popupDialog is null) return;

        var size = _settings.Get("InfoCalendarCardsItemSize", 3);

        if (_popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarCalendarItems) is not { } seekBar)
            return;

        seekBar.Progress = size;

        var label = GetSizeLabel(size);
        if (_popupDialog.FindViewById<TextView>(Resource.Id.textViewCalendarItems) is { } textView)
            textView.Text = label;

        seekBar.ProgressChanged -= InfoCalendarDisplayItemsChanged;
        seekBar.ProgressChanged += InfoCalendarDisplayItemsChanged;
        UpdateCalendarItemsEnabled();
    }

    private void InfoCalendarDisplayItemsChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
    {
        var size = e.Progress;
        _settings.Put("InfoCalendarCardsItemSize", size);

        var label = GetSizeLabel(size);
        if (_popupDialog?.FindViewById<TextView>(Resource.Id.textViewCalendarItems) is { } textView)
            textView.Text = label;
        
        UpdateSummaries(); _isDirty = true;
    }

    private string GetSizeLabel(int size) => size switch
    {
        1 => _context.Resources?.GetString(Resource.String.VerySmall) ?? "",
        2 => _context.GetString(Resource.String.Small) ?? "",
        3 => _context.GetString(Resource.String.Medium) ?? "",
        4 => _context.GetString(Resource.String.Large) ?? "",
        5 => _context.GetString(Resource.String.VeryLarge) ?? "",
        _ => _context.GetString(Resource.String.Medium) ?? ""
    };
}
