using Android.Content;
using Android.Transitions;
using Android.Views;
using Android.Widget;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using static Launcher21.AppDimension;

namespace Launcher21;

public sealed class MediaSettingsDialog
{
    public event EventHandler<SettingResult>? Closed;
    public event EventHandler<int>? RemoveRequest;

    private readonly SimpleStorage _settings;
    private readonly int _moduleId;
    private readonly Context _context;
    private Dialog? _popupDialog;
    private bool _isDirty;
    private bool _reloadRequired;

    public MediaSettingsDialog(Context context, int moduleId)
    {
        ArgumentNullException.ThrowIfNull(context);

        _context = context;
        _moduleId = moduleId;
        _settings = new SimpleStorage($"SettingsMedia{moduleId}");
    }

    public void ShowDialog()
    {
        _popupDialog = new Dialog(_context);
        _popupDialog.SetContentView(Resource.Layout.SettingsMedia);
        AppLayout.SetPopUpLayout(_popupDialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
        _popupDialog.DismissEvent += (_, _) =>
        {
            if (_reloadRequired)
            {
                _reloadRequired = false;
                _ = DataPoolMedia.Init(true);
            }
            Closed?.Invoke(this, new SettingResult(_moduleId, _isDirty));
        };
        _popupDialog.Show();

        InitializeDialogViews();
        InitSectionOrder();
        MediaSpotifyInit();
        MediaSpotifyDisplayInit();
        MediaSpotifyDisplayItemsInit();
        MediaSpotifyItemsResizeInit();
        MediaSpotifyInitResetButtons();
        MediaSpotifyUpdateInstalledState();
        MediaRadioSourcesInit();
        MediaRadioBrowserInit();
        MediaRadioDisplayInit();
        MediaRadioDisplayItemsInit();
        MediaRadioItemsResizeInit();
        MediaRadioInitResetButtons();
        MediaTVSourcesInit();
        MediaFreeTVInit();
        MediaTVRotateLandscapeInit();
        MediaTVDisplayInit();
        MediaTVDisplayItemsInit();
        MediaTVItemsResizeInit();
        MediaTVInitResetButtons();
        MediaPhotosDisplayInit();
        MediaPhotosDisplayItemsInit();
        MediaPhotosItemsResizeInit();
        MediaPhotosSourceInit();

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsDialogFooterClose) is { } footerClose)
            footerClose.Click += (_, _) => _popupDialog.Dismiss();

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonMediaRestoreDefaults) is { } restoreButton)
            {
                restoreButton.Click += MediaRestoreDefaultsClick;
                restoreButton.Click += SettingsFeedback.DefaultsRestored;
            }

        UpdateSummaries();
    }

    private void UpdateSummaries()
    {
        if (_popupDialog is null) return;

        string S(int id) => _context.Resources?.GetString(id) ?? string.Empty;
        static string Join(IEnumerable<string> parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));
        string Sort(int sort) => S(sort switch
        {
            0 => Resource.String.SortAlphabatical,
            1 => Resource.String.SortByUsage,
            _ => Resource.String.SortByUser
        });

        var radio = new List<string>();
        if (RadioBrowserService.IsEnabled()) radio.Add(S(Resource.String.RadioLive));
        radio.Add(Sort(_settings.Get("MediaRadioSort", 0)));
        radio.Add($"{S(Resource.String.CardSize)}: {GetSizeLabel(_settings.Get("MediaRadioCardsItemSize", 3))}");
        SetSummary(Resource.Id.textViewSettingsMediaRadioSummary, Join(radio));

        var spotify = new List<string>
        {
            S(!SpotifyPlayer.IsSpotifyInstalled() ? Resource.String.SettingsSpotifyNotInstalled
                : SpotifyPlayer.SpotifyConnected ? Resource.String.SettingsSpotifyConnected : Resource.String.SettingsSpotifyNotConnected)
        };
        if (SpotifyPlayer.IsSpotifyInstalled())
        {
            spotify.Add(Sort(_settings.Get("MediaSpotifySort", 0)));
            spotify.Add($"{S(Resource.String.CardSize)}: {GetSizeLabel(_settings.Get("MediaSpotifyCardsItemSize", 3))}");
        }
        SetSummary(Resource.Id.textViewSettingsMediaSpotifySummary, Join(spotify));

        var tv = new List<string>();
        if (_settings.Get("MediaTVShowLiveTV", true)) tv.Add(S(Resource.String.TVLive));
        if (_settings.Get("MediaTVShowRelaxVideos", false)) tv.Add(S(Resource.String.RelaxVideo));
        tv.Add(Sort(_settings.Get("MediaTVSort", 2)));
        tv.Add($"{S(Resource.String.CardSize)}: {GetSizeLabel(_settings.Get("MediaTVCardsItemSize", 3))}");
        SetSummary(Resource.Id.textViewSettingsMediaTVSummary, Join(tv));

        var photo = new List<string>();
        if (_settings.Get("MediaPhotoCamera", true)) photo.Add(S(Resource.String.PhotoFromCamera));
        if (_settings.Get("MediaPhotoOther", false)) photo.Add(S(Resource.String.PhotoFromOther));
        if (_settings.Get("MediaPhotoInternet", false)) photo.Add(S(Resource.String.PhotoFromPexels));
        photo.Add(S(_settings.Get("MediaPhotoOrderRandom", true) ? Resource.String.SortRandom : Resource.String.SortByDate));
        photo.Add($"{S(Resource.String.CardSize)}: {GetPhotoSizeLabel(_settings.Get("MediaPhotoCardsItemSize", 3))}");
        SetSummary(Resource.Id.textViewSettingsMediaPhotoSummary, Join(photo));
    }

    private void SetSummary(int id, string text)
    {
        if (_popupDialog?.FindViewById<TextView>(id) is not { } tv) return;
        tv.Text = text;
        if (AppLayout.AppStyle is not null)
            tv.SetTextColor(AppLayout.AppStyle.ColorSubText);
    }

    private void MediaRestoreDefaultsClick(object? sender, EventArgs e)
    {
        _settings.Put("MediaRadioSort", 0);
        _settings.Put("MediaRadioCardsItemSize", 3);
        _settings.Put("MediaRadioCardsItemsResize", false);
        _settings.Put("MediaSpotifySort", 0);
        _settings.Put("MediaSpotifyCardsItemSize", 3);
        _settings.Put("MediaSpotifyCardsItemsResize", false);
        _settings.Put("MediaTVRotateToLandscape", true);
        _settings.Put("MediaTVSort", 2);
        _settings.Put("MediaTVCardsItemSize", 3);
        _settings.Put("MediaTVCardsItemsResize", false);
        _settings.Put("MediaPhotoOrderRandom", true);
        _settings.Put("MediaPhotoCardsItemSize", 3);
        _settings.Put("MediaPhotoCardsItemsResize", false);
        _settings.Put("MediaPhotoOrderFavoritesFirst", true);
        _settings.Put("MediaPhotoCamera", true);
        _settings.Put("MediaPhotoOther", false);
        _settings.Put("MediaPhotoInternet", false);

        MediaRadioDisplayInit();
        MediaRadioDisplayItemsInit();
        MediaRadioItemsResizeInit();
        MediaSpotifyDisplayInit();
        MediaSpotifyDisplayItemsInit();
        MediaSpotifyItemsResizeInit();
        MediaTVRotateLandscapeInit();
        MediaTVDisplayInit();
        MediaTVDisplayItemsInit();
        MediaTVItemsResizeInit();
        MediaPhotosDisplayInit();
        MediaPhotosDisplayItemsInit();
        MediaPhotosItemsResizeInit();
        MediaPhotosSourceInit();
        UpdateSummaries();
        _isDirty = true;
    }

    private void InitializeDialogViews()
    {
        if (_popupDialog is null) return;

        AppLayout.AppLayoutApply(_popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainSettingsMedia)!);

        _popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsMediaHeader)
            ?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);

        if (_popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsMediaClose) is { } closeButton)
            closeButton.Click += (_, _) => _popupDialog.Dismiss();

        if (_popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsMediaRemove) is { } removeButton)
            removeButton.Click += RemoveClick;

        SetupExpandableSection(Resource.Id.constraintLayoutSettingsMediaRadioHeader,
            Resource.Id.imageButtonSettingsMediaRadioCollapse, RadioExpandEvent);
        SetupExpandableSection(Resource.Id.constraintLayoutSettingsMediaSpotifyHeader,
            Resource.Id.imageButtonSettingsMediaSpotifyCollapse, SpotifyExpandEvent);
        SetupExpandableSection(Resource.Id.constraintLayoutSettingsMediaTVHeader,
            Resource.Id.imageButtonSettingsMediaTVCollapse, TVExpandEvent);
        SetupExpandableSection(Resource.Id.constraintLayoutSettingsMediaPhotoHeader,
            Resource.Id.imageButtonSettingsMediaPhotoCollapse, PhotoExpandEvent);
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

    private void RadioExpandEvent(object? sender, EventArgs args) =>
        ToggleExpandableView(Resource.Id.linearLayoutSettingsMediaRadioExpandable,
            Resource.Id.imageButtonSettingsMediaRadioCollapse);

    private void SpotifyExpandEvent(object? sender, EventArgs args) =>
        ToggleExpandableView(Resource.Id.linearLayoutSettingsMediaSpotifyExpandable,
            Resource.Id.imageButtonSettingsMediaSpotifyCollapse);

    private void TVExpandEvent(object? sender, EventArgs args) =>
        ToggleExpandableView(Resource.Id.linearLayoutSettingsMediaTVExpandable,
            Resource.Id.imageButtonSettingsMediaTVCollapse);

    private void PhotoExpandEvent(object? sender, EventArgs args) =>
        ToggleExpandableView(Resource.Id.linearLayoutSettingsMediaPhotoExpandable,
            Resource.Id.imageButtonSettingsMediaPhotoCollapse);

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

        _settings.Put("FunctionsOrder", string.Join(",", MediaSpotify.GetFunctionsOrder(_settings)));

        new SettingsSectionOrder(_popupDialog, _settings,
        [
            new(1, Resource.Id.constraintLayoutSettingsMediaRadioHeader, Resource.Id.linearLayoutSettingsMediaRadioExpandable,
                Resource.Id.imageButtonSettingsMediaRadioUp, Resource.Id.imageButtonSettingsMediaRadioDown,
                Resource.Id.imageButtonSettingsMediaRadioVisible, "MediaRadio"),
            new(4, Resource.Id.constraintLayoutSettingsMediaSpotifyHeader, Resource.Id.linearLayoutSettingsMediaSpotifyExpandable,
                Resource.Id.imageButtonSettingsMediaSpotifyUp, Resource.Id.imageButtonSettingsMediaSpotifyDown,
                Resource.Id.imageButtonSettingsMediaSpotifyVisible, "MediaSpotify", false),
            new(2, Resource.Id.constraintLayoutSettingsMediaTVHeader, Resource.Id.linearLayoutSettingsMediaTVExpandable,
                Resource.Id.imageButtonSettingsMediaTVUp, Resource.Id.imageButtonSettingsMediaTVDown,
                Resource.Id.imageButtonSettingsMediaTVVisible, "MediaTV"),
            new(3, Resource.Id.constraintLayoutSettingsMediaPhotoHeader, Resource.Id.linearLayoutSettingsMediaPhotoExpandable,
                Resource.Id.imageButtonSettingsMediaPhotoUp, Resource.Id.imageButtonSettingsMediaPhotoDown,
                Resource.Id.imageButtonSettingsMediaPhotoVisible, "MediaPhoto")
        ], "1,4,2,3", () => _isDirty = true).Init();
    }



    #region Radio Settings

    private void MediaSpotifyInit()
    {
        if (_popupDialog is null) return;

        var connectionButton = _popupDialog.FindViewById<Button>(Resource.Id.buttonRadioSpotifyConnection);
        var editButton = _popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSpotifyClientIdEdit);
        var infoButton = _popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSpotifyClientIdInfo);

        // Hide key input buttons when a bundled Client-ID is already provided via secrets
        bool hasBundledKey = SpotifyPlayer.HasBundledSpotifyClientId();
        if (editButton is not null)
        {
            editButton.Visibility = hasBundledKey ? Android.Views.ViewStates.Gone : Android.Views.ViewStates.Visible;
            if (!hasBundledKey)
            {
                editButton.Click -= SpotifyClientIdEditClick;
                editButton.Click += SpotifyClientIdEditClick;
            }
        }
        if (infoButton is not null)
        {
            infoButton.Visibility = hasBundledKey ? Android.Views.ViewStates.Gone : Android.Views.ViewStates.Visible;
            if (!hasBundledKey)
            {
                infoButton.Click -= SpotifyClientIdInfoClick;
                infoButton.Click += SpotifyClientIdInfoClick;
            }
        }

        if (connectionButton is null) return;

        connectionButton.Text = _context.Resources?.GetString(SpotifyPlayer.SpotifyConnected
            ? Resource.String.SettingsSpotifyDisconnect
            : Resource.String.SettingsSpotifyConnect);

        connectionButton.Click -= MediaSpotifyConnectButtonClick;
        connectionButton.Click += MediaSpotifyConnectButtonClick;

        if (_popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxSpotifyPodcasts) is { } podcasts)
        {
            podcasts.CheckedChange -= MediaSpotifyPodcastsChanged;
            podcasts.Checked = SpotifyPlayer.PodcastsEnabled;
            podcasts.CheckedChange += MediaSpotifyPodcastsChanged;
        }
    }

    private void MediaSpotifyPodcastsChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        new SimpleStorage("UserSettings").Put("MediaSpotifyPodcasts", e.IsChecked);
        _isDirty = true;
        if (!SpotifyPlayer.SpotifyConnected) return;

        if (e.IsChecked && !SpotifyPlayer.HasPodcastScope())
            _ = SpotifyPlayer.Init(true);
        else
            _reloadRequired = true;
    }

    private void MediaSpotifyUpdateInstalledState()
    {
        if (_popupDialog is null) return;
        bool installed = SpotifyPlayer.IsSpotifyInstalled();

        if (_popupDialog.FindViewById<TextView>(Resource.Id.textViewSpotifyNotInstalled) is { } hint)
            hint.Visibility = installed ? ViewStates.Gone : ViewStates.Visible;

        SetEnabledRecursive(_popupDialog.FindViewById<View>(Resource.Id.linearLayoutSpotifyConnection), installed);
        SetEnabledRecursive(_popupDialog.FindViewById<View>(Resource.Id.linearLayoutSpotifyDisplayOptions), installed);
        if (installed)
            UpdateSpotifySortOptionsEnabled(_popupDialog.FindViewById<RadioGroup>(Resource.Id.SpotifyDisplayOptionGroup)?.CheckedRadioButtonId ?? 0);
    }

    private static void SetEnabledRecursive(View? view, bool enabled)
    {
        if (view is null) return;
        view.Enabled = enabled;
        if (view is ViewGroup group)
        {
            for (int i = 0; i < group.ChildCount; i++)
                SetEnabledRecursive(group.GetChildAt(i), enabled);
        }
        else
        {
            view.Alpha = enabled ? 1f : 0.4f;
        }
    }

    private void MediaSpotifyDisplayInit()
    {
        if (_popupDialog?.FindViewById<RadioGroup>(Resource.Id.SpotifyDisplayOptionGroup) is not { } radioGroup)
            return;

        var checkedId = _settings.Get("MediaSpotifySort", 0) switch
        {
            0 => Resource.Id.SpotifyDisplayOption1,
            1 => Resource.Id.SpotifyDisplayOption2,
            _ => Resource.Id.SpotifyDisplayOption3
        };

        radioGroup.CheckedChange -= MediaSpotifyDisplayChanged;
        radioGroup.Check(checkedId);
        UpdateSpotifySortOptionsEnabled(checkedId);
        radioGroup.CheckedChange += MediaSpotifyDisplayChanged;
    }

    private void MediaSpotifyDisplayChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
    {
        var sort = e.CheckedId switch
        {
            Resource.Id.SpotifyDisplayOption1 => 0,
            Resource.Id.SpotifyDisplayOption2 => 1,
            _ => 2
        };

        _settings.Put("MediaSpotifySort", sort);
        UpdateSpotifySortOptionsEnabled(e.CheckedId);
        UpdateSummaries(); _isDirty = true;
    }

    private void UpdateSpotifySortOptionsEnabled(int checkedId)
    {
        SetEnabled(Resource.Id.buttonSpotifyResetUsage, checkedId == Resource.Id.SpotifyDisplayOption2);
        SetEnabled(Resource.Id.buttonSpotifyResetSorting, checkedId == Resource.Id.SpotifyDisplayOption3);
    }

    private void MediaSpotifyDisplayItemsInit()
    {
        if (_popupDialog?.FindViewById<SeekBar>(Resource.Id.seekBarSpotifyItems) is not { } seekBar)
            return;

        var size = _settings.Get("MediaSpotifyCardsItemSize", 3);
        seekBar.ProgressChanged -= MediaSpotifyDisplayItemsChanged;
        seekBar.Progress = size;
        if (_popupDialog.FindViewById<TextView>(Resource.Id.textViewSpotifyItems) is { } textView)
            textView.Text = GetSizeLabel(size);
        seekBar.ProgressChanged += MediaSpotifyDisplayItemsChanged;
    }

    private void MediaSpotifyDisplayItemsChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
    {
        _settings.Put("MediaSpotifyCardsItemSize", e.Progress);
        if (_popupDialog?.FindViewById<TextView>(Resource.Id.textViewSpotifyItems) is { } textView)
            textView.Text = GetSizeLabel(e.Progress);
        UpdateSummaries(); _isDirty = true;
    }

    private void MediaSpotifyItemsResizeInit()
    {
        if (_popupDialog?.FindViewById<CheckBox>(Resource.Id.checkBoxSpotifyItemsResize) is not { } checkBox)
            return;

        checkBox.CheckedChange -= MediaSpotifyItemsResizeChanged;
        checkBox.Checked = _settings.Get("MediaSpotifyCardsItemsResize", false);
        checkBox.CheckedChange += MediaSpotifyItemsResizeChanged;
    }

    private void MediaSpotifyItemsResizeChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        _settings.Put("MediaSpotifyCardsItemsResize", e.IsChecked);
        UpdateSummaries(); _isDirty = true;
    }

    private void MediaSpotifyInitResetButtons()
    {
        if (_popupDialog is null) return;

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonSpotifyResetUsage) is { } resetUsageButton)
        {
            resetUsageButton.Click += (_, _) =>
            {
                DataPoolMedia.CallsReset(MediaCategory.Spotify);
                UpdateSummaries(); _isDirty = true;
                SettingsFeedback.ResetDone(resetUsageButton, EventArgs.Empty);
            };
        }

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonSpotifyResetSorting) is { } resetSortingButton)
        {
            resetSortingButton.Click += (_, _) =>
            {
                DataPoolMedia.SortOrderReset(MediaCategory.Spotify);
                _settings.Put("MediaSpotifySortOrderIDs", string.Empty);
                _settings.Put("MediaSpotifySortOrderIDsFav", string.Empty);
                UpdateSummaries(); _isDirty = true;
                SettingsFeedback.ResetDone(resetSortingButton, EventArgs.Empty);
            };
        }
    }

    private void MediaSpotifyConnectButtonClick(object? sender, EventArgs args)
    {
        if (_popupDialog is null) return;

        _isDirty = true;

        var connectionButton = _popupDialog.FindViewById<Button>(Resource.Id.buttonRadioSpotifyConnection);
        if (connectionButton is null) return;

        if (SpotifyPlayer.SpotifyConnected)
        {
            _ = SpotifyPlayer.Disconnect();
            connectionButton.Text = _context.Resources?.GetString(Resource.String.SettingsSpotifyConnect);
        }
        else
        {
            connectionButton.Text = _context.Resources?.GetString(Resource.String.SettingsSpotifyDisconnect);
            SpotifyPlayer.Authenticated -= SpotifyAuthenticated;
            SpotifyPlayer.Authenticated += SpotifyAuthenticated;
            _ = SpotifyPlayer.Init(true);
        }

        UpdateSummaries();
    }

    private void SpotifyAuthenticated(object? sender, EventArgs e)
    {
        SpotifyPlayer.Authenticated -= SpotifyAuthenticated;
        _settings.Put("MediaSpotify", true);
        _isDirty = true;

        if (_popupDialog?.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsMediaSpotifyVisible) is { } visibleButton)
        {
            visibleButton.SetImageResource(Resource.Drawable.devicevisible);
            visibleButton.Alpha = 1f;
        }
        UpdateSummaries();
    }

    private void SpotifyClientIdEditClick(object? sender, EventArgs e)
    {
        if (_popupDialog is null) return;
        var res = _context.Resources;
        string currentKey = SpotifyPlayer.GetSpotifyClientId();

        var builder = new Android.App.AlertDialog.Builder(_context);
        builder.SetTitle(res?.GetString(Resource.String.SettingsSpotifyClientIdTitle) ?? "Spotify Client-ID");

        var editText = new Android.Widget.EditText(_context)
        {
            Hint = res?.GetString(Resource.String.SettingsSpotifyClientIdHint) ?? "Client-ID",
            InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword,
        };
        if (!string.IsNullOrEmpty(currentKey)) editText.Text = currentKey;
        int padding = (int)(16 * _context.Resources!.DisplayMetrics!.Density);
        var container = new Android.Widget.FrameLayout(_context);
        container.SetPadding(padding, padding / 2, padding, 0);
        container.AddView(editText);
        builder.SetView(container);

        builder.SetPositiveButton(res?.GetString(Resource.String.SettingsSpotifyClientIdSave) ?? "Speichern", (_, _) =>
        {
            string entered = editText.Text?.Trim() ?? "";
            if (entered.Length > 0 && entered.Length != 32)
            {
                new Android.App.AlertDialog.Builder(_context)
                    .SetMessage(res?.GetString(Resource.String.SettingsSpotifyClientIdInvalid))!
                    .SetPositiveButton(_context.GetString(Resource.String.OK), (_, _) => { })!
                    .Show();
                return;
            }
            SpotifyPlayer.SetSpotifyClientId(entered);
            UpdateSummaries(); _isDirty = true;
        });

        builder.SetNeutralButton(res?.GetString(Resource.String.SettingsSpotifyClientIdClear) ?? "Löschen", (_, _) =>
        {
            SpotifyPlayer.SetSpotifyClientId("");
            UpdateSummaries(); _isDirty = true;
        });

        builder.SetNegativeButton(Android.Resource.String.Cancel, (_, _) => { });
        builder.Show();
    }

    private void SpotifyClientIdInfoClick(object? sender, EventArgs e)
    {
        var res = _context.Resources;
        new Android.App.AlertDialog.Builder(_context)
            .SetTitle(res?.GetString(Resource.String.SettingsSpotifyInfoTitle) ?? "Spotify Client-ID")!
            .SetMessage(res?.GetString(Resource.String.SettingsSpotifyInfoText))!
            .SetPositiveButton(res?.GetString(Resource.String.SettingsSpotifyInfoOk) ?? "OK", (_, _) => { })!
            .Show();
    }

    private void MediaRadioSourcesInit()
    {        if (_popupDialog is null) return;

        var liveRadioCheckBox = _popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxMediaRadioDisplayLiveRadio);
        var ardCheckBox = _popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxMediaRadioDisplayArd);
        var privateStationsCheckBox = _popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxMediaRadioDisplayPrivateStations);

        bool isGermany = RadioBrowserService.GetSelectedCountryCode().Equals("DE", StringComparison.OrdinalIgnoreCase);

        if (liveRadioCheckBox is not null)
        {
            liveRadioCheckBox.Checked = RadioBrowserService.IsEnabled();
            liveRadioCheckBox.CheckedChange -= MediaRadioSourcesChanged;
            liveRadioCheckBox.CheckedChange += MediaRadioSourcesChanged;
        }

        if (ardCheckBox is not null)
        {
            ardCheckBox.Visibility = isGermany ? ViewStates.Visible : ViewStates.Gone;
            ardCheckBox.Checked = RadioBrowserService.IsArdEnabled();
            ardCheckBox.CheckedChange -= MediaRadioSourcesChanged;
            ardCheckBox.CheckedChange += MediaRadioSourcesChanged;
        }

        if (privateStationsCheckBox is not null)
        {
            privateStationsCheckBox.Visibility = isGermany ? ViewStates.Visible : ViewStates.Gone;
            privateStationsCheckBox.Checked = RadioBrowserService.IsPrivateStationsEnabled();
            privateStationsCheckBox.CheckedChange -= MediaRadioSourcesChanged;
            privateStationsCheckBox.CheckedChange += MediaRadioSourcesChanged;
        }
    }

    private void MediaRadioSourcesChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        if (sender is not CheckBox checkBox) return;

        switch (checkBox.Id)
        {
            case Resource.Id.checkBoxMediaRadioDisplayLiveRadio:
                _settings.Put("MediaRadioShowLiveRadio", e.IsChecked);
                RadioBrowserService.SetEnabled(e.IsChecked);
                var settingsPanel = _popupDialog?.FindViewById<LinearLayout>(Resource.Id.linearLayoutRadioBrowserSettings);
                if (settingsPanel is not null)
                {
                    settingsPanel.Visibility = e.IsChecked ? ViewStates.Visible : ViewStates.Gone;
                }
                if (e.IsChecked)
                {
                    LoadRadioBrowserCountries();
                    InitMaxStationsInput();
                }
                _ = ApplyRadioSourceToggleAsync();
                break;
            case Resource.Id.checkBoxMediaRadioDisplayArd:
                RadioBrowserService.SetArdEnabled(e.IsChecked);
                _ = ApplyRadioSourceToggleAsync();
                break;
            case Resource.Id.checkBoxMediaRadioDisplayPrivateStations:
                RadioBrowserService.SetPrivateStationsEnabled(e.IsChecked);
                _ = ApplyRadioSourceToggleAsync();
                break;
        }

        UpdateSummaries(); _isDirty = true;
    }

    /// <summary>
    /// Applies the current LiveRadio/ARD enabled-source filters to the cached radio
    /// stations and refreshes the data pool so disabled sources disappear immediately
    /// without requiring a manual refresh or app restart.
    /// </summary>
    private async Task ApplyRadioSourceToggleAsync()
    {
        try
        {
            // Data pool reload is deferred until the dialog is closed.
            _reloadRequired = true;
            await RadioBrowserService.ApplyEnabledSourceFilters();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"ApplyRadioSourceToggleAsync: {ex.Message}");
        }
    }

    private void MediaRadioDisplayInit()
    {
        if (_popupDialog?.FindViewById<RadioGroup>(Resource.Id.RadioDisplayOptionGroup) is not { } radioGroup)
            return;

        var sort = _settings.Get("MediaRadioSort", 0);
        var checkedId = sort switch
        {
            0 => Resource.Id.RadioDisplayOption1,
            1 => Resource.Id.RadioDisplayOption2,
            _ => Resource.Id.RadioDisplayOption3
        };

        radioGroup.Check(checkedId);
        UpdateRadioSortOptionsEnabled(checkedId);
        radioGroup.CheckedChange -= MediaRadioDisplayChanged;
        radioGroup.CheckedChange += MediaRadioDisplayChanged;
    }

    private void MediaRadioDisplayChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
    {
        var sort = e.CheckedId switch
        {
            Resource.Id.RadioDisplayOption1 => 0,
            Resource.Id.RadioDisplayOption2 => 1,
            Resource.Id.RadioDisplayOption3 => 2,
            _ => 2
        };

        _settings.Put("MediaRadioSort", sort);
        UpdateRadioSortOptionsEnabled(e.CheckedId);
        UpdateSummaries(); _isDirty = true;
    }

    private void UpdateRadioSortOptionsEnabled(int checkedId)
    {
        SetEnabled(Resource.Id.buttonRadioResetUsage, checkedId == Resource.Id.RadioDisplayOption2);
        SetEnabled(Resource.Id.buttonRadioResetSorting, checkedId == Resource.Id.RadioDisplayOption3);
    }

    private void SetEnabled(int viewId, bool enabled)
    {
        if (_popupDialog?.FindViewById<View>(viewId) is not { } view) return;
        view.Enabled = enabled;
        view.Alpha = enabled ? 1f : 0.4f;
    }

    private void MediaRadioDisplayItemsInit()
    {
        if (_popupDialog is null) return;

        var size = _settings.Get("MediaRadioCardsItemSize", 3);

        if (_popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarRadioItems) is not { } seekBar)
            return;

        seekBar.Progress = size;

        var label = GetSizeLabel(size);
        if (_popupDialog.FindViewById<TextView>(Resource.Id.textViewRadioItems) is { } textView)
            textView.Text = label;

        seekBar.ProgressChanged -= MediaRadioDisplayItemsChanged;
        seekBar.ProgressChanged += MediaRadioDisplayItemsChanged;
    }

    private void MediaRadioDisplayItemsChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
    {
        var size = e.Progress;
        _settings.Put("MediaRadioCardsItemSize", size);

        var label = GetSizeLabel(size);
        if (_popupDialog?.FindViewById<TextView>(Resource.Id.textViewRadioItems) is { } textView)
            textView.Text = label;

        UpdateSummaries(); _isDirty = true;
    }

    private void MediaRadioItemsResizeInit()
    {
        if (_popupDialog?.FindViewById<CheckBox>(Resource.Id.checkBoxRadioItemsResize) is not { } checkBox)
            return;

        checkBox.Checked = _settings.Get("MediaRadioCardsItemsResize", false);
        checkBox.CheckedChange -= MediaRadioItemsResizeChanged;
        checkBox.CheckedChange += MediaRadioItemsResizeChanged;
    }

    private void MediaRadioItemsResizeChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        _settings.Put("MediaRadioCardsItemsResize", e.IsChecked);
        UpdateSummaries(); _isDirty = true;
    }

    private void MediaRadioInitResetButtons()
    {
        if (_popupDialog is null) return;

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonRadioResetUsage) is { } resetUsageButton)
        {
            resetUsageButton.Click += (_, _) =>
            {
                DataPoolMedia.CallsReset(MediaCategory.Radio);
                UpdateSummaries(); _isDirty = true;
                SettingsFeedback.ResetDone(resetUsageButton, EventArgs.Empty);
            };
        }

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonRadioResetSorting) is { } resetSortingButton)
        {
            resetSortingButton.Click += (_, _) =>
            {
                DataPoolMedia.SortOrderReset(MediaCategory.Radio);
                _settings.Put("MediaRadioSortOrderIDs", string.Empty);
                _settings.Put("MediaRadioSortOrderIDsFav", string.Empty);
                UpdateSummaries(); _isDirty = true;
                SettingsFeedback.ResetDone(resetSortingButton, EventArgs.Empty);
            };
        }

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonRadioResetFavorites) is { } resetFavoritesButton)
        {
            resetFavoritesButton.Click += (_, _) =>
                FavoritesResetClick(resetFavoritesButton, MediaCategory.Radio, RadioBrowserService.ResetFavoritesToDefault);
        }
    }

    private async void FavoritesResetClick(Button button, MediaCategory category, Func<Task<bool>> resetToDefault)
    {
        var res = _context.Resources;
        string defaultText = res?.GetString(Resource.String.RadioFavoritesResetDefault) ?? string.Empty;
        string deleteText = res?.GetString(Resource.String.RadioFavoritesResetDelete) ?? string.Empty;
        string cancelText = res?.GetString(Resource.String.Cancel) ?? string.Empty;

        var response = await new Dialogs(_context).QuestionBox(
            button.Text ?? string.Empty,
            res?.GetString(Resource.String.RadioFavoritesResetQuestion) ?? string.Empty,
            defaultText, deleteText, cancelText);

        if (response == defaultText)
        {
            DataPoolMedia.FavoritesReset(category);
            await resetToDefault();
        }
        else if (response == deleteText)
        {
            DataPoolMedia.FavoritesReset(category);
        }
        else
        {
            return;
        }

        _reloadRequired = true;
        UpdateSummaries(); _isDirty = true;
        SettingsFeedback.ResetDone(button, EventArgs.Empty);
    }

    #region FreeTV Settings

    private List<CountryService.CountryInfo> _freeTVCountries = [];

    private void MediaFreeTVInit()
    {
        if (_popupDialog is null) return;

        var settingsPanel = _popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutFreeTVSettings);
        var refreshButton = _popupDialog.FindViewById<Button>(Resource.Id.buttonFreeTVRefresh);
        var deleteAllButton = _popupDialog.FindViewById<Button>(Resource.Id.buttonFreeTVDeleteAll);

        bool isEnabled = _settings.Get("MediaTVShowLiveTV", true);
        FreeTVService.SetEnabled(isEnabled);

        if (settingsPanel is not null)
        {
            settingsPanel.Visibility = isEnabled ? ViewStates.Visible : ViewStates.Gone;
        }

        if (_popupDialog.FindViewById<TextView>(Resource.Id.textViewTVActionsHeader) is { } tvActionsHeader)
        {
            tvActionsHeader.Visibility = isEnabled ? ViewStates.Visible : ViewStates.Gone;
        }

        if (refreshButton is not null)
        {
            refreshButton.Visibility = isEnabled ? ViewStates.Visible : ViewStates.Gone;
            refreshButton.Click -= MediaFreeTVRefreshClick;
            refreshButton.Click += MediaFreeTVRefreshClick;
        }

        if (deleteAllButton is not null)
        {
            deleteAllButton.Visibility = isEnabled ? ViewStates.Visible : ViewStates.Gone;
            deleteAllButton.Click -= MediaFreeTVDeleteAllClick;
            deleteAllButton.Click += MediaFreeTVDeleteAllClick;
        }

        UpdateFreeTVLastUpdateText();

        if (isEnabled)
        {
            LoadFreeTVCountries();
        }
    }

    private void LoadFreeTVCountries()
    {
        if (_popupDialog is null) return;

        try
        {
            _freeTVCountries = CountryService.All
                .OrderBy(c => c.NativeName, StringComparer.CurrentCulture)
                .ToList();

            if (_freeTVCountries.Count == 0) return;

            var countryNames = _freeTVCountries.Select(c => c.NativeName).ToArray();

            string currentCode = FreeTVService.GetSelectedCountryCode();
            int index = _freeTVCountries.FindIndex(c =>
                string.Equals(c.Code, currentCode, StringComparison.OrdinalIgnoreCase));

            SelectionField.Bind(_context, _popupDialog, Resource.Id.spinnerFreeTVCountry, Resource.Id.spinnerFreeTVCountryButton,
                _context.GetString(Resource.String.FreeTVCountry), countryNames, Math.Max(0, index), FreeTVCountrySelected);
        }
        catch (Exception)
        {
            // Country loading failed silently
        }
    }

    private void FreeTVCountrySelected(int position)
    {
        if (position < 0 || position >= _freeTVCountries.Count) return;

        var selectedCountry = _freeTVCountries[position];
        string currentCode = FreeTVService.GetSelectedCountryCode();

        if (!string.Equals(selectedCountry.Code, currentCode, StringComparison.OrdinalIgnoreCase))
        {
            FreeTVService.SetSelectedCountryCode(selectedCountry.Code);
            UpdateSummaries(); _isDirty = true;

            // Auto-refresh when country changes
            MediaFreeTVRefreshClick(null, EventArgs.Empty);
        }
    }

    private async void MediaFreeTVRefreshClick(object? sender, EventArgs args)
    {
        if (_popupDialog is null) return;

        var refreshButton = _popupDialog.FindViewById<Button>(Resource.Id.buttonFreeTVRefresh);

        if (refreshButton is not null)
        {
            refreshButton.Enabled = false;
            refreshButton.Text = _context.Resources?.GetString(Resource.String.FreeTVRefreshing) ?? "...";
            refreshButton.SetBackgroundColor(AppLayout.AppStyle!.ColorOk);
        }

        try
        {
            bool tvOk = await FreeTVService.RefreshStations();
            _reloadRequired = true;
            UpdateSummaries(); _isDirty = true;

            UpdateFreeTVLastUpdateText();

            Toast.MakeText(_context,
                _context.Resources?.GetString(tvOk ? Resource.String.FreeTVRefreshDone : Resource.String.MediaRefreshFailed) ?? "",
                ToastLength.Short)?.Show();
        }
        catch (Exception)
        {
            // Refresh failed silently
        }
        finally
        {
            if (refreshButton is not null)
            {
                refreshButton.Enabled = true;
                refreshButton.Text = _context.Resources?.GetString(Resource.String.FreeTVRefresh) ?? "";
                AppLayout.SetButtonStyle(refreshButton);
            }
        }
    }

    private void UpdateFreeTVLastUpdateText()
    {
        if (_popupDialog is null) return;

        var lastUpdateText = _popupDialog.FindViewById<TextView>(Resource.Id.textViewFreeTVLastUpdate);
        if (lastUpdateText is null) return;

        try
        {
            var storage = new SimpleStorage("FreeTV");
            var lastRefresh = storage.Get("LastRefresh", DateTime.MinValue);
            if (lastRefresh != DateTime.MinValue)
            {
                string formatted = string.Format(
                    _context.Resources?.GetString(Resource.String.FreeTVLastUpdate) ?? "{0}",
                    lastRefresh.ToString("g"));
                lastUpdateText.Text = formatted;
                lastUpdateText.Visibility = ViewStates.Visible;
            }
            else
            {
                lastUpdateText.Visibility = ViewStates.Gone;
            }
        }
        catch (Exception)
        {
            lastUpdateText.Visibility = ViewStates.Gone;
        }
    }

    private async void MediaFreeTVDeleteAllClick(object? sender, EventArgs args)
    {
        if (_popupDialog is null) return;

        var deleteAllButton = _popupDialog.FindViewById<Button>(Resource.Id.buttonFreeTVDeleteAll);
        string? originalText = deleteAllButton?.Text;

        if (deleteAllButton is not null)
        {
            deleteAllButton.Enabled = false;
            deleteAllButton.Text = _context.Resources?.GetString(Resource.String.FreeTVDeleting) ?? "...";
            deleteAllButton.SetBackgroundColor(AppLayout.AppStyle!.ColorOk);
        }

        try
        {
            await FreeTVService.ClearAllStations();
            GraphicFunctions.ClearBitmapPool();
            _reloadRequired = true;
            UpdateSummaries(); _isDirty = true;

            UpdateFreeTVLastUpdateText();

            Toast.MakeText(_context,
                _context.Resources?.GetString(Resource.String.FreeTVDeleteAllDone) ?? "",
                ToastLength.Short)?.Show();
        }
        catch (Exception)
        {
            // Delete failed silently
        }
        finally
        {
            if (deleteAllButton is not null)
            {
                deleteAllButton.Enabled = true;
                deleteAllButton.Text = originalText ?? _context.Resources?.GetString(Resource.String.FreeTVDeleteAll) ?? "";
                AppLayout.SetButtonStyle(deleteAllButton);
            }
        }
    }

    #endregion

    private List<CountryService.CountryInfo> _radioBrowserCountries = [];

    private void MediaRadioBrowserInit()
    {
        if (_popupDialog is null) return;

        var settingsPanel = _popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutRadioBrowserSettings);
        var refreshButton = _popupDialog.FindViewById<Button>(Resource.Id.buttonRadioBrowserRefresh);

        bool isRadioBrowserEnabled = RadioBrowserService.IsEnabled();

        if (settingsPanel is not null)
        {
            settingsPanel.Visibility = isRadioBrowserEnabled ? ViewStates.Visible : ViewStates.Gone;
        }

        if (isRadioBrowserEnabled)
        {
            LoadRadioBrowserCountries();
            InitMaxStationsInput();
        }

        UpdateRadioBrowserLastUpdateText();

        if (refreshButton is not null)
        {
            refreshButton.Click -= MediaRadioBrowserRefreshClick;
            refreshButton.Click += MediaRadioBrowserRefreshClick;
        }

        var deleteAllButton = _popupDialog.FindViewById<Button>(Resource.Id.buttonRadioBrowserDeleteAll);
        if (deleteAllButton is not null)
        {
            deleteAllButton.Click -= MediaRadioBrowserDeleteAllClick;
            deleteAllButton.Click += MediaRadioBrowserDeleteAllClick;
        }

        var addManualButton = _popupDialog.FindViewById<Button>(Resource.Id.buttonRadioBrowserAddManual);
        if (addManualButton is not null)
        {
            addManualButton.Click -= MediaRadioBrowserAddManualClick;
            addManualButton.Click += MediaRadioBrowserAddManualClick;
        }
    }

    private void LoadRadioBrowserCountries()
    {
        if (_popupDialog is null) return;

        try
        {
            _radioBrowserCountries = CountryService.All
                .OrderBy(c => c.NativeName, StringComparer.CurrentCulture)
                .ToList();

            if (_radioBrowserCountries.Count == 0) return;

            var countryNames = _radioBrowserCountries.Select(c => c.NativeName).ToArray();

            string currentCode = RadioBrowserService.GetSelectedCountryCode();
            int index = _radioBrowserCountries.FindIndex(c =>
                string.Equals(c.Code, currentCode, StringComparison.OrdinalIgnoreCase));

            SelectionField.Bind(_context, _popupDialog, Resource.Id.spinnerRadioBrowserCountry, Resource.Id.spinnerRadioBrowserCountryButton,
                _context.GetString(Resource.String.RadioBrowserCountry), countryNames, Math.Max(0, index), RadioBrowserCountrySelected);
        }
        catch (Exception)
        {
            // Country loading failed silently
        }
    }

    private void InitMaxStationsInput()
    {
        if (_popupDialog is null) return;

        var editText = _popupDialog.FindViewById<EditText>(Resource.Id.editTextRadioBrowserMaxStations);
        if (editText is null) return;

        int currentMax = RadioBrowserService.GetMaxStations();
        editText.Text = currentMax.ToString();

        editText.TextChanged += (_, _) =>
        {
            if (int.TryParse(editText.Text, out int value) && value >= 1 && value <= 1000)
            {
                RadioBrowserService.SetMaxStations(value);
                UpdateSummaries(); _isDirty = true;
            }
        };

        editText.FocusChange += (_, e) =>
        {
            if (!e.HasFocus && int.TryParse(editText.Text, out int value))
            {
                value = Math.Clamp(value, 1, 1000);
                editText.Text = value.ToString();
                RadioBrowserService.SetMaxStations(value);
                UpdateSummaries(); _isDirty = true;
            }
        };

        editText.EditorAction += (_, e) =>
        {
            if (e.ActionId == Android.Views.InputMethods.ImeAction.Done)
            {
                if (int.TryParse(editText.Text, out int value))
                {
                    value = Math.Clamp(value, 1, 1000);
                    editText.Text = value.ToString();
                    RadioBrowserService.SetMaxStations(value);
                    UpdateSummaries(); _isDirty = true;
                }
                editText.ClearFocus();
            }
        };
    }

    private async void RadioBrowserCountrySelected(int position)
    {
        if (position < 0 || position >= _radioBrowserCountries.Count) return;

        var selectedCountry = _radioBrowserCountries[position];
        string currentCode = RadioBrowserService.GetSelectedCountryCode();

        if (!string.Equals(selectedCountry.Code, currentCode, StringComparison.OrdinalIgnoreCase))
        {
            RadioBrowserService.SetSelectedCountryCode(selectedCountry.Code);
            MediaRadioSourcesInit();
            UpdateSummaries(); _isDirty = true;

            if (RadioBrowserService.HasForeignFavorites(selectedCountry.Code))
            {
                var dialogs = new Dialogs(_context);
                var yesText = _context.Resources?.GetString(Resource.String.Yes) ?? string.Empty;
                var noText = _context.Resources?.GetString(Resource.String.No) ?? string.Empty;
                var titleText = _context.Resources?.GetString(Resource.String.RadioBrowserCountry) ?? string.Empty;
                var questionText = _context.Resources?.GetString(Resource.String.RadioBrowserKeepFavoritesQuestion) ?? string.Empty;
                var response = await dialogs.QuestionBox(titleText, questionText, yesText, noText);
                if (string.Equals(response, noText, StringComparison.CurrentCultureIgnoreCase))
                {
                    await RadioBrowserService.RemoveForeignFavorites(selectedCountry.Code);
                }
            }

            // Auto-refresh when country changes
            MediaRadioBrowserRefreshClick(null, EventArgs.Empty);
        }
    }

    private async void MediaRadioBrowserRefreshClick(object? sender, EventArgs args)
    {
        if (_popupDialog is null) return;

        var refreshButton = _popupDialog.FindViewById<Button>(Resource.Id.buttonRadioBrowserRefresh);
        var lastUpdateText = _popupDialog.FindViewById<TextView>(Resource.Id.textViewRadioBrowserLastUpdate);

        if (refreshButton is not null)
        {
            refreshButton.Enabled = false;
            refreshButton.Text = _context.Resources?.GetString(Resource.String.RadioBrowserRefreshing) ?? "...";
            refreshButton.SetBackgroundColor(AppLayout.AppStyle!.ColorOk);
        }

        try
        {
            bool radioOk = await RadioBrowserService.RefreshStations();
            _reloadRequired = true;
            UpdateSummaries(); _isDirty = true;

            if (lastUpdateText is not null)
            {
                UpdateRadioBrowserLastUpdateText();
            }

            Toast.MakeText(_context,
                _context.Resources?.GetString(radioOk ? Resource.String.RadioBrowserRefreshDone : Resource.String.MediaRefreshFailed) ?? "",
                ToastLength.Short)?.Show();
        }
        catch (Exception)
        {
            // Refresh failed silently
        }
        finally
        {
            if (refreshButton is not null)
            {
                refreshButton.Enabled = true;
                refreshButton.Text = _context.Resources?.GetString(Resource.String.RadioBrowserRefresh) ?? "";
                AppLayout.SetButtonStyle(refreshButton);
            }
        }
    }

    private void UpdateRadioBrowserLastUpdateText()
    {
        if (_popupDialog is null) return;

        var lastUpdateText = _popupDialog.FindViewById<TextView>(Resource.Id.textViewRadioBrowserLastUpdate);
        if (lastUpdateText is null) return;

        try
        {
            var storage = new SimpleStorage("RadioBrowser");
            var lastRefresh = storage.Get("LastRefresh", DateTime.MinValue);
            if (lastRefresh != DateTime.MinValue)
            {
                string formatted = string.Format(
                    _context.Resources?.GetString(Resource.String.RadioBrowserLastUpdate) ?? "{0}",
                    lastRefresh.ToString("g"));
                lastUpdateText.Text = formatted;
                lastUpdateText.Visibility = ViewStates.Visible;
            }
            else
            {
                lastUpdateText.Visibility = ViewStates.Gone;
            }
        }
        catch (Exception)
        {
            lastUpdateText.Visibility = ViewStates.Gone;
        }
    }

    private async void MediaRadioBrowserDeleteAllClick(object? sender, EventArgs args)
    {
        if (_popupDialog is null) return;

        try
        {
            await RadioBrowserService.ClearAllStations();
            GraphicFunctions.ClearBitmapPool();
            _reloadRequired = true;
            UpdateSummaries(); _isDirty = true;

            UpdateRadioBrowserLastUpdateText();

            Toast.MakeText(_context,
                _context.Resources?.GetString(Resource.String.RadioBrowserDeleteAllDone) ?? "",
                ToastLength.Short)?.Show();
        }
        catch (Exception)
        {
            // Delete failed silently
        }
    }

    private void MediaRadioBrowserAddManualClick(object? sender, EventArgs args)
    {
        try
        {
            var builder = new AlertDialog.Builder(_context);
            builder.SetTitle(_context.Resources?.GetString(Resource.String.RadioBrowserAddManual) ?? "");

            var input = new EditText(_context)
            {
                Hint = _context.Resources?.GetString(Resource.String.RadioBrowserSearchHint) ?? "",
                InputType = Android.Text.InputTypes.ClassText
            };
            input.SetPadding(40, 20, 40, 20);
            builder.SetView(input);

            builder.SetPositiveButton(_context.Resources?.GetString(Resource.String.Search) ?? "Search", (_, _) =>
            {
                string query = input.Text?.Trim() ?? "";
                if (!string.IsNullOrEmpty(query))
                {
                    PerformRadioBrowserSearch(query);
                }
            });

            builder.SetNegativeButton(_context.Resources?.GetString(Resource.String.Cancel) ?? "Cancel", (_, _) => { });

            var dialog = builder.Create();
            dialog?.Show();
        }
        catch (Exception)
        {
            // Search dialog failed silently
        }
    }

    private async void PerformRadioBrowserSearch(string query)
    {
        try
        {
            Toast.MakeText(_context,
                _context.Resources?.GetString(Resource.String.RadioBrowserSearching) ?? "",
                ToastLength.Short)?.Show();

            var results = await RadioBrowserService.SearchStations(query);

            if (results.Count == 0)
            {
                Toast.MakeText(_context,
                    _context.Resources?.GetString(Resource.String.RadioBrowserSearchNoResults) ?? "",
                    ToastLength.Short)?.Show();
                return;
            }

            var selectionItems = results.Select(station =>
            {
                string name = station.Name?.Trim() ?? "";
                string subTitle = string.IsNullOrEmpty(station.Country) ? "" : station.Country;
                if (station.Bitrate > 0)
                    subTitle += (subTitle.Length > 0 ? " - " : "") + $"{station.Bitrate} kbps";
                if (!string.IsNullOrEmpty(station.Tags))
                {
                    string tags = string.Join(", ", station.Tags.Split(',').Take(3).Select(t => t.Trim()));
                    if (tags.Length > 0)
                        subTitle += (subTitle.Length > 0 ? " - " : "") + tags;
                }

                return new SimpleSelectionBoxItem(
                    id: 0,
                    title: name,
                    key: station.StationUuid,
                    subTitle: subTitle,
                    imageLink: station.Favicon ?? "");
            }).ToList();

            var selectionBox = new SimpleSelectionBox(
                _context,
                $"{query} ({results.Count})",
                selectionItems,
                AppLayout.AppModeCurrent);

            selectionBox.ItemSelected += async (_, item) =>
            {
                try
                {
                    var selected = results.Find(s => s.StationUuid == item.Key);
                    if (selected is null) return;

                    await RadioBrowserService.AddStationAsFavorite(selected);
                    _reloadRequired = true;
                    UpdateSummaries(); _isDirty = true;

                    Toast.MakeText(_context,
                        $"{item.Title} - {_context.Resources?.GetString(Resource.String.RadioBrowserStationAdded) ?? ""}",
                        ToastLength.Short)?.Show();
                }
                catch (Exception)
                {
                    // Add failed silently
                }
            };
        }
        catch (Exception)
        {
            // Search failed silently
        }
    }

    #endregion

    #region TV Settings

    private void MediaTVSourcesInit()
    {
        if (_popupDialog is null) return;

        var liveTvCheckBox = _popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxMediaTVDisplayLiveTV);
        var relaxVideosCheckBox = _popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxMediaTVDisplayRelaxVideos);

        if (liveTvCheckBox is not null)
        {
            liveTvCheckBox.Checked = _settings.Get("MediaTVShowLiveTV", true);
            liveTvCheckBox.CheckedChange -= MediaTVSourcesChanged;
            liveTvCheckBox.CheckedChange += MediaTVSourcesChanged;
        }

        if (relaxVideosCheckBox is not null)
        {
            relaxVideosCheckBox.Checked = _settings.Get("MediaTVShowRelaxVideos", false);
            relaxVideosCheckBox.CheckedChange -= MediaTVSourcesChanged;
            relaxVideosCheckBox.CheckedChange += MediaTVSourcesChanged;
        }
    }

    private void MediaTVSourcesChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        if (sender is not CheckBox checkBox) return;

        switch (checkBox.Id)
        {
            case Resource.Id.checkBoxMediaTVDisplayLiveTV:
                _settings.Put("MediaTVShowLiveTV", e.IsChecked);
                FreeTVService.SetEnabled(e.IsChecked);
                var freeTVSettings = _popupDialog?.FindViewById<LinearLayout>(Resource.Id.linearLayoutFreeTVSettings);
                var freeTVRefresh = _popupDialog?.FindViewById<Button>(Resource.Id.buttonFreeTVRefresh);
                var freeTVLastUpdate = _popupDialog?.FindViewById<TextView>(Resource.Id.textViewFreeTVLastUpdate);
                var freeTVDeleteAll = _popupDialog?.FindViewById<Button>(Resource.Id.buttonFreeTVDeleteAll);
                if (freeTVSettings is not null)
                {
                    freeTVSettings.Visibility = e.IsChecked ? ViewStates.Visible : ViewStates.Gone;
                }
                if (_popupDialog?.FindViewById<TextView>(Resource.Id.textViewTVActionsHeader) is { } tvActionsHeader)
                {
                    tvActionsHeader.Visibility = e.IsChecked ? ViewStates.Visible : ViewStates.Gone;
                }
                if (freeTVRefresh is not null)
                {
                    freeTVRefresh.Visibility = e.IsChecked ? ViewStates.Visible : ViewStates.Gone;
                }
                if (freeTVLastUpdate is not null)
                {
                    freeTVLastUpdate.Visibility = e.IsChecked ? ViewStates.Visible : ViewStates.Gone;
                }
                if (freeTVDeleteAll is not null)
                {
                    freeTVDeleteAll.Visibility = e.IsChecked ? ViewStates.Visible : ViewStates.Gone;
                }
                if (e.IsChecked)
                {
                    LoadFreeTVCountries();
                    UpdateFreeTVLastUpdateText();
                }
                break;
            case Resource.Id.checkBoxMediaTVDisplayRelaxVideos:
                _settings.Put("MediaTVShowRelaxVideos", e.IsChecked);
                break;
        }

        UpdateSummaries(); _isDirty = true;
    }

    private void MediaTVRotateLandscapeInit()
    {
        if (_popupDialog?.FindViewById<CheckBox>(Resource.Id.checkBoxTVRotateToLandscape) is not { } checkBox)
            return;

        checkBox.Checked = _settings.Get("MediaTVRotateToLandscape", true);
        checkBox.CheckedChange -= MediaTVRotateLandscapeChanged;
        checkBox.CheckedChange += MediaTVRotateLandscapeChanged;
    }

    private void MediaTVRotateLandscapeChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        _settings.Put("MediaTVRotateToLandscape", e.IsChecked);
        UpdateSummaries(); _isDirty = true;
    }

    private void MediaTVDisplayInit()
    {
        if (_popupDialog?.FindViewById<RadioGroup>(Resource.Id.TVDisplayOptionGroup) is not { } radioGroup)
            return;

        var sort = _settings.Get("MediaTVSort", 2);
        var checkedId = sort switch
        {
            0 => Resource.Id.TVDisplayOption1,
            1 => Resource.Id.TVDisplayOption2,
            _ => Resource.Id.TVDisplayOption3
        };

        radioGroup.Check(checkedId);
        UpdateTVSortOptionsEnabled(checkedId);
        radioGroup.CheckedChange -= MediaTVDisplayChanged;
        radioGroup.CheckedChange += MediaTVDisplayChanged;
    }

    private void MediaTVDisplayChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
    {
        var sort = e.CheckedId switch
        {
            Resource.Id.TVDisplayOption1 => 0,
            Resource.Id.TVDisplayOption2 => 1,
            Resource.Id.TVDisplayOption3 => 2,
            _ => 2
        };

        _settings.Put("MediaTVSort", sort);
        UpdateTVSortOptionsEnabled(e.CheckedId);
        UpdateSummaries(); _isDirty = true;
    }

    private void UpdateTVSortOptionsEnabled(int checkedId)
    {
        SetEnabled(Resource.Id.buttonTVResetUsage, checkedId == Resource.Id.TVDisplayOption2);
        SetEnabled(Resource.Id.buttonTVResetSorting, checkedId == Resource.Id.TVDisplayOption3);
    }

    private void MediaTVDisplayItemsInit()
    {
        if (_popupDialog is null) return;

        var size = _settings.Get("MediaTVCardsItemSize", 3);

        if (_popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarTVItems) is not { } seekBar)
            return;

        seekBar.Progress = size;

        var label = GetSizeLabel(size);
        if (_popupDialog.FindViewById<TextView>(Resource.Id.textViewTVItems) is { } textView)
            textView.Text = label;

        seekBar.ProgressChanged -= MediaTVDisplayItemsChanged;
        seekBar.ProgressChanged += MediaTVDisplayItemsChanged;
    }

    private void MediaTVDisplayItemsChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
    {
        var size = e.Progress;
        _settings.Put("MediaTVCardsItemSize", size);

        var label = GetSizeLabel(size);
        if (_popupDialog?.FindViewById<TextView>(Resource.Id.textViewTVItems) is { } textView)
            textView.Text = label;

        UpdateSummaries(); _isDirty = true;
    }

    private void MediaTVItemsResizeInit()
    {
        if (_popupDialog?.FindViewById<CheckBox>(Resource.Id.checkBoxTVItemsResize) is not { } checkBox)
            return;

        checkBox.Checked = _settings.Get("MediaTVCardsItemsResize", false);
        checkBox.CheckedChange -= MediaTVItemsResizeChanged;
        checkBox.CheckedChange += MediaTVItemsResizeChanged;
    }

    private void MediaTVItemsResizeChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        _settings.Put("MediaTVCardsItemsResize", e.IsChecked);
        UpdateSummaries(); _isDirty = true;
    }

    private void MediaTVInitResetButtons()
    {
        if (_popupDialog is null) return;

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonTVResetUsage) is { } resetUsageButton)
        {
            resetUsageButton.Click += (_, _) =>
            {
                DataPoolMedia.CallsReset(MediaCategory.TV);
                UpdateSummaries(); _isDirty = true;
                SettingsFeedback.ResetDone(resetUsageButton, EventArgs.Empty);
            };
        }

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonTVResetSorting) is { } resetSortingButton)
        {
            resetSortingButton.Click += (_, _) =>
            {
                DataPoolMedia.SortOrderReset(MediaCategory.TV);
                _settings.Put("MediaTVSortOrderIDs", string.Empty);
                _settings.Put("MediaTVSortOrderIDsFav", string.Empty);
                UpdateSummaries(); _isDirty = true;
                SettingsFeedback.ResetDone(resetSortingButton, EventArgs.Empty);
            };
        }

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonTVResetFavorites) is { } resetTVFavoritesButton)
        {
            resetTVFavoritesButton.Click += (_, _) =>
                FavoritesResetClick(resetTVFavoritesButton, MediaCategory.TV, FreeTVService.ResetFavoritesToDefault);
        }
    }

    #endregion

    #region Photos Settings

    private void MediaPhotosDisplayInit()
    {
        if (_popupDialog?.FindViewById<RadioGroup>(Resource.Id.PhotosDisplayOptionGroup) is not { } radioGroup)
            return;

        var orderRandom = _settings.Get("MediaPhotoOrderRandom", true);
        var checkedId = orderRandom ? Resource.Id.PhotosDisplayOption2 : Resource.Id.PhotosDisplayOption1;

        radioGroup.Check(checkedId);
        radioGroup.CheckedChange -= MediaPhotosDisplayChanged;
        radioGroup.CheckedChange += MediaPhotosDisplayChanged;
    }

    private void MediaPhotosDisplayChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
    {
        var orderRandom = e.CheckedId == Resource.Id.PhotosDisplayOption2;
        _settings.Put("MediaPhotoOrderRandom", orderRandom);
        UpdateSummaries(); _isDirty = true;
    }

    private void MediaPhotosDisplayItemsInit()
    {
        if (_popupDialog is null) return;

        var size = _settings.Get("MediaPhotoCardsItemSize", 3);

        if (_popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarPhotosItems) is not { } seekBar)
            return;

        seekBar.Progress = size;

        var label = GetPhotoSizeLabel(size);
        if (_popupDialog.FindViewById<TextView>(Resource.Id.textViewPhotosItems) is { } textView)
            textView.Text = label;

        seekBar.ProgressChanged -= MediaPhotosDisplayItemsChanged;
        seekBar.ProgressChanged += MediaPhotosDisplayItemsChanged;
    }

    private void MediaPhotosDisplayItemsChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
    {
        var size = e.Progress;
        _settings.Put("MediaPhotoCardsItemSize", size);

        var label = GetPhotoSizeLabel(size);
        if (_popupDialog?.FindViewById<TextView>(Resource.Id.textViewPhotosItems) is { } textView)
            textView.Text = label;

        UpdateSummaries(); _isDirty = true;
    }

    private void MediaPhotosItemsResizeInit()
    {
        if (_popupDialog?.FindViewById<CheckBox>(Resource.Id.checkBoxPhotosItemsResize) is not { } checkBox)
            return;

        checkBox.Checked = _settings.Get("MediaPhotoCardsItemsResize", false);
        checkBox.CheckedChange -= MediaPhotosItemsResizeChanged;
        checkBox.CheckedChange += MediaPhotosItemsResizeChanged;
    }

    private void MediaPhotosItemsResizeChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        _settings.Put("MediaPhotoCardsItemsResize", e.IsChecked);
        UpdateSummaries(); _isDirty = true;
    }

    private void MediaPhotosSourceInit()
    {
        if (_popupDialog is null) return;

        var checkBoxConfigs = new[]
        {
            (Id: Resource.Id.checkBoxPhotosFavoritesFirst, Key: "MediaPhotoOrderFavoritesFirst", Default: true),
            (Id: Resource.Id.checkBoxPhotosCamera, Key: "MediaPhotoCamera", Default: true),
            (Id: Resource.Id.checkBoxPhotosOther, Key: "MediaPhotoOther", Default: false),
            (Id: Resource.Id.checkBoxPhotosBing, Key: "MediaPhotoInternet", Default: false)
        };

        foreach (var (id, key, defaultValue) in checkBoxConfigs)
        {
            if (_popupDialog.FindViewById<CheckBox>(id) is { } checkBox)
            {
                checkBox.Checked = _settings.Get(key, defaultValue);
                checkBox.CheckedChange -= MediaPhotosSourceChanged;
                checkBox.CheckedChange += MediaPhotosSourceChanged;
            }
        }
    }

    private void MediaPhotosSourceChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        if (sender is not CheckBox checkBox) return;

        var settingKey = checkBox.Id switch
        {
            Resource.Id.checkBoxPhotosFavoritesFirst => "MediaPhotoOrderFavoritesFirst",
            Resource.Id.checkBoxPhotosCamera => "MediaPhotoCamera",
            Resource.Id.checkBoxPhotosOther => "MediaPhotoOther",
            Resource.Id.checkBoxPhotosBing => "MediaPhotoInternet",
            _ => null
        };

        if (settingKey is not null)
        {
            _settings.Put(settingKey, e.IsChecked);
            UpdateSummaries(); _isDirty = true;
        }
    }

    #endregion

    #region Helper Methods

    private string GetSizeLabel(int size) => size switch
    {
        1 => _context.Resources?.GetString(Resource.String.VerySmall) ?? "",
        2 => _context.GetString(Resource.String.Small) ?? "",
        3 => _context.GetString(Resource.String.Medium) ?? "",
        4 => _context.GetString(Resource.String.Large) ?? "",
        5 => _context.GetString(Resource.String.VeryLarge) ?? "",
        _ => _context.GetString(Resource.String.Medium) ?? ""
    };

    private string GetPhotoSizeLabel(int size) => size switch
    {
        1 => _context.Resources?.GetString(Resource.String.VerySmall) ?? "",
        2 => _context.GetString(Resource.String.Small) ?? "",
        3 => _context.GetString(Resource.String.Medium) ?? "",
        4 => _context.GetString(Resource.String.Large) ?? "",
        5 => _context.GetString(Resource.String.VeryLarge) ?? "",
        6 => _context.GetString(Resource.String.ExtraLarge) ?? "",
        _ => _context.GetString(Resource.String.Medium) ?? ""
    };

    #endregion
}
