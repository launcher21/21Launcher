using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.OS;
using Android.Transitions;
using Android.Views;
using Android.Views.InputMethods;
using AndroidX.Activity.Result;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.TextField;
#if !WITHOUT_GOOGLE
using Xamarin.GoogleAndroid.Libraries.Places.Api.Model;
using Xamarin.GoogleAndroid.Libraries.Places.Widget;
using Xamarin.GoogleAndroid.Libraries.Places.Widget.Model;
#endif
using static Launcher21.AppDimension;

namespace Launcher21;

public sealed class NavigationSettingsDialog
{
    public event EventHandler<SettingResult>? Closed;
    public event EventHandler<int>? RemoveRequest;

    private readonly SimpleStorage _settings;
    private readonly int _moduleId;
    private readonly Context _context;
    private Dialog? _popupDialog;
    private bool _isDirty;

    private readonly ActivityResultLauncher? _mainActivityResultLauncher;

    private readonly SimpleStorage _navTargetsSettings = new("NavigationRouteDefaultDestinations");
    private View? _navTargetsView;
    private bool _navTargetsDirty;
    private int _navTargetsRequestCode;

    public NavigationSettingsDialog(Context context, int moduleId, ActivityResultLauncher? mainActivityResultLauncher = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        _context = context;
        _moduleId = moduleId;
        _settings = new SimpleStorage($"SettingsNavigation{moduleId}");
        _mainActivityResultLauncher = mainActivityResultLauncher;
    }

    public void ShowDialog()
    {
        _popupDialog = new Dialog(_context);
        _popupDialog.SetContentView(Resource.Layout.SettingsNavigation);
        AppLayout.SetPopUpLayout(_popupDialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
        _popupDialog.DismissEvent += (_, _) =>
        {
            if (_navTargetsDirty) UpdateSummaries(); _isDirty = true;
            Closed?.Invoke(this, new SettingResult(_moduleId, _isDirty));
        };
        _popupDialog.Show();

        InitializeDialogViews();
        InitSectionOrder();
        NavigationMapValuesInit();
        NavigationMapDisplayItemsInit();
        NavigationMapDefaultTravelModeInit();
        NavigationRouteDestinationsSortInit();
        NavigationLocationDisplayInit();
        NavigationLocationRotationInit();
        NavigationDisplayInCarInit();
        NavigationServiceTierInit();

        //keep last
        NavTargetsFragmentInit();

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsDialogFooterClose) is { } footerClose)
            footerClose.Click += (_, _) => _popupDialog.Dismiss();

        if (_popupDialog.FindViewById<Button>(Resource.Id.buttonNavigationRestoreDefaults) is { } restoreButton)
            {
                restoreButton.Click += NavigationRestoreDefaultsClick;
                restoreButton.Click += SettingsFeedback.DefaultsRestored;
            }

        UpdateSummaries();
    }

    private void UpdateSummaries()
    {
        if (_popupDialog is null) return;

        string S(int id) => _context.Resources?.GetString(id) ?? string.Empty;
        static string Join(IEnumerable<string> parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));

        var tier = AppLayout.storageUserSettings?.Get("NavigationServiceTier", "Free") ?? "Free";
        SetSummary(Resource.Id.textViewSettingsNavigationServiceTierSummary, S(tier switch
        {
            "Standard" => Resource.String.SettingsNavServiceTierStandard,
            "Premium" => Resource.String.SettingsNavServiceTierPremium,
            _ => Resource.String.SettingsNavServiceTierFree
        }));

        var map = new List<string>();
        if (_settings.Get("NavigationMapSearchShow", true)) map.Add(S(Resource.String.SettingsNavMapSearchShow));
        map.Add($"{S(Resource.String.CardSize)}: {GetSizeLabel(_settings.Get("NavigationMapCardsItemSize", 3))}");
        SetSummary(Resource.Id.textViewSettingsNavigationMapSummary, Join(map));

        var travel = S(_settings.Get("NavigationMapDefaultTravelMode", "driving") switch
        {
            "transit" => Resource.String.MapTravelMNodeTransit,
            "bicycling" => Resource.String.MapTravelMNodeBike,
            "walking" => Resource.String.MapTravelMNodeWalk,
            _ => Resource.String.MapTravelMNodeCar
        });
        var sort = S(_settings.Get("NavigationRouteSortAlphabetical", false) ? Resource.String.SortAlphabatical : Resource.String.SortByUsage);
        SetSummary(Resource.Id.textViewSettingsNavigationRouteSummary, Join([travel, sort]));

        var tools = new List<string>();
        if (_settings.Get("NavigationCompass", true)) tools.Add(S(Resource.String.Compass));
        if (_settings.Get("NavigationLeveler", true)) tools.Add(S(Resource.String.Leveler));
        if (_settings.Get("NavigationHorizon", false)) tools.Add(S(Resource.String.Horizon));
        if (_settings.Get("NavigationCar", false)) tools.Add(S(Resource.String.Car));
        SetSummary(Resource.Id.textViewSettingsNavigationToolsSummary, Join(tools));
    }

    private void SetSummary(int id, string text)
    {
        if (_popupDialog?.FindViewById<TextView>(id) is not { } tv) return;
        tv.Text = text;
        if (AppLayout.AppStyle is not null)
            tv.SetTextColor(AppLayout.AppStyle.ColorSubText);
    }

    private void NavigationRestoreDefaultsClick(object? sender, EventArgs e)
    {
        _settings.Put("NavigationMapSearchShow", true);
        _settings.Put("NavigationMapCardsItemSize", 3);
        _settings.Put("NavigationMapDefaultTravelMode", "driving");
        _settings.Put("NavigationRouteSortAlphabetical", false);
        _settings.Put("NavigationCompass", true);
        _settings.Put("NavigationLeveler", true);
        _settings.Put("NavigationHorizon", false);
        _settings.Put("NavigationCar", false);
        _settings.Put("NavigationLevelerSwitchTopBottom", false);
        _settings.Put("NavigationLevelerSwitchLeftRight", false);
        _settings.Put("NavigationLevelerSwitchXY", false);
        _settings.Put("NavigationDisplayPositionInCar", "front");

        NavigationMapValuesInit();
        NavigationMapDisplayItemsInit();
        NavigationMapDefaultTravelModeInit();
        NavigationRouteDestinationsSortInit();
        NavigationLocationDisplayInit();
        NavigationLocationRotationInit();
        NavigationDisplayInCarInit();
        UpdateSummaries();
        _isDirty = true;
    }

    private void InitializeDialogViews()
    {
        if (_popupDialog is null) return;

        AppLayout.AppLayoutApply(_popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainSettingsNavigation)!);

        _popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsNavigationHeader)
            ?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);

        if (_popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsNavigationClose) is { } closeButton)
            closeButton.Click += (_, _) => _popupDialog.Dismiss();

        if (_popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsNavigationRemove) is { } removeButton)
            removeButton.Click += RemoveClick;

        SetupExpandableSection(Resource.Id.constraintLayoutSettingsNavigationMapHeader,
            Resource.Id.imageButtonSettingsNavigationMapCollapse, MapExpandEvent);
        SetupExpandableSection(Resource.Id.constraintLayoutSettingsNavigationRouteHeader,
            Resource.Id.imageButtonSettingsNavigationRouteCollapse, RouteExpandEvent);
        SetupExpandableSection(Resource.Id.constraintLayoutSettingsNavigationToolsHeader,
            Resource.Id.imageButtonSettingsNavigationToolsCollapse, ToolsExpandEvent);
        SetupExpandableSection(Resource.Id.constraintLayoutSettingsNavigationServiceTierHeader,
            Resource.Id.imageButtonSettingsNavigationServiceTierCollapse, ServiceTierExpandEvent);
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

    private void MapExpandEvent(object? sender, EventArgs args) =>
        ToggleExpandableView(Resource.Id.linearLayoutSettingsNavigationMapExpandable,
            Resource.Id.imageButtonSettingsNavigationMapCollapse);

    private void RouteExpandEvent(object? sender, EventArgs args) =>
        ToggleExpandableView(Resource.Id.linearLayoutSettingsNavigationRouteExpandable,
            Resource.Id.imageButtonSettingsNavigationRouteCollapse);

    private void ToolsExpandEvent(object? sender, EventArgs args) =>
        ToggleExpandableView(Resource.Id.linearLayoutSettingsNavigationToolsExpandable,
            Resource.Id.imageButtonSettingsNavigationToolsCollapse);

    private void ServiceTierExpandEvent(object? sender, EventArgs args) =>
        ToggleExpandableView(Resource.Id.linearLayoutSettingsNavigationServiceTierExpandable,
            Resource.Id.imageButtonSettingsNavigationServiceTierCollapse);

    // Storage key for user-provided API keys (user key overrides the app-bundled key)
    private static readonly SimpleStorage _tierKeyStorage = new("NavigationTierKeys");

    private static string GetBundledString(int resId)
    {
        try
        {
            var val = Android.App.Application.Context.Resources?.GetString(resId) ?? "";
            return val.StartsWith("YOUR_") ? "" : val;
        }
        catch { return ""; }
    }

    internal static string GetHereApiKey() =>
        _tierKeyStorage.Get("UserHereApiKey", "") is { Length: > 0 } userKey ? userKey
        : GetBundledHereKey();

    private static string GetBundledHereKey()
    {
#if DEBUG
        var debugKey = GetBundledString(Resource.String.here_api_key_debug);
        if (debugKey.Length > 0) return debugKey;
#endif
        return GetBundledString(Resource.String.here_api_key);
    }

    internal static string GetGoogleMapsApiKey() =>
        _tierKeyStorage.Get("UserGoogleMapsApiKey", "") is { Length: > 0 } userKey ? userKey
        : GetBundledString(Resource.String.google_maps_api_key);

    private static bool HasHereKey() => GetHereApiKey().Length > 0;
#if WITHOUT_GOOGLE
    private static bool HasGoogleKey() => false;
#else
    private static bool HasGoogleKey() => GetGoogleMapsApiKey().Length > 0;
#endif

    /// <summary>
    /// Call this when an API returns an auth error (401/403).
    /// Clears the user key for the current tier and resets to Free.
    /// </summary>
    internal static void FallbackToFreeOnError()
    {
        try
        {
            var tier = NavigationServiceFactory.PoiTier;
            if (tier == PoiServiceTier.Standard)
                _tierKeyStorage.Put("UserHereApiKey", "");
            else if (tier == PoiServiceTier.Premium)
                _tierKeyStorage.Put("UserGoogleMapsApiKey", "");

            NavigationServiceFactory.PoiTier = PoiServiceTier.Free;
            AppLayout.storageUserSettings?.Put("NavigationServiceTier", "Free");
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void NavigationServiceTierInit()
    {
        if (_popupDialog is null) return;
        // Enable/disable radio buttons AND their parent containers based on key availability
        bool hereAvail   = HasHereKey();
        bool googleAvail = HasGoogleKey();

        // Show/hide row wrappers (each contains RadioButton + Edit button)
        var rowStandard      = _popupDialog.FindViewById<Android.Views.View>(Resource.Id.NavigationServiceTierRowStandard);
        var rowStandardNoKey = _popupDialog.FindViewById<Android.Views.View>(Resource.Id.NavigationServiceTierRowStandardNoKey);
        var rowPremium       = _popupDialog.FindViewById<Android.Views.View>(Resource.Id.NavigationServiceTierRowPremium);
        var rowPremiumNoKey  = _popupDialog.FindViewById<Android.Views.View>(Resource.Id.NavigationServiceTierRowPremiumNoKey);

        if (rowStandard is not null)
            rowStandard.Visibility = Android.Views.ViewStates.Visible;
        if (rowStandardNoKey is not null)
            rowStandardNoKey.Visibility = Android.Views.ViewStates.Gone;
        var rbStandardAvail = _popupDialog.FindViewById<RadioButton>(Resource.Id.NavigationServiceTierOptionStandard);
        if (rbStandardAvail is not null)
        {
            rbStandardAvail.Enabled = hereAvail;
            rbStandardAvail.Alpha = hereAvail ? 1f : 0.4f;
        }

        if (rowPremiumNoKey is not null)
            rowPremiumNoKey.Visibility = Android.Views.ViewStates.Gone;
#if WITHOUT_GOOGLE
        if (rowPremium is not null)
            rowPremium.Visibility = Android.Views.ViewStates.Gone;
#else
        if (rowPremium is not null)
            rowPremium.Visibility = Android.Views.ViewStates.Visible;
        var rbPremiumAvail = _popupDialog.FindViewById<RadioButton>(Resource.Id.NavigationServiceTierOptionPremium);
        if (rbPremiumAvail is not null)
        {
            rbPremiumAvail.Enabled = googleAvail;
            rbPremiumAvail.Alpha = googleAvail ? 1f : 0.4f;
        }
#endif

        // Wire add-key buttons on no-key rows
        var addStd = _popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationServiceTierAddStandard);
        var addPrm = _popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationServiceTierAddPremium);
        if (addStd is not null) { addStd.Click -= OnEditStandardClick; addStd.Click += OnEditStandardClick; }
#if !WITHOUT_GOOGLE
        if (addPrm is not null) { addPrm.Click -= OnEditPremiumClick;  addPrm.Click += OnEditPremiumClick; }
#endif

        // Wire info buttons
        var infoStd       = _popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationServiceTierInfoStandard);
        var infoStdNoKey  = _popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationServiceTierInfoStandardNoKey);
        if (infoStd      is not null) { infoStd.Click      -= OnInfoStandardClick; infoStd.Click      += OnInfoStandardClick; }
        if (infoStdNoKey is not null) { infoStdNoKey.Click -= OnInfoStandardClick; infoStdNoKey.Click += OnInfoStandardClick; }
#if !WITHOUT_GOOGLE
        var infoPrm       = _popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationServiceTierInfoPremium);
        var infoPrmNoKey  = _popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationServiceTierInfoPremiumNoKey);
        if (infoPrm      is not null) { infoPrm.Click      -= OnInfoPremiumClick; infoPrm.Click      += OnInfoPremiumClick; }
        if (infoPrmNoKey is not null) { infoPrmNoKey.Click -= OnInfoPremiumClick; infoPrmNoKey.Click += OnInfoPremiumClick; }
#endif

        // Wire edit buttons (detach first to avoid duplicates)
        var editStd = _popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationServiceTierEditStandard);
        var editPrm = _popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationServiceTierEditPremium);
        if (editStd is not null) { editStd.Click -= OnEditStandardClick; editStd.Click += OnEditStandardClick; }
#if !WITHOUT_GOOGLE
        if (editPrm is not null) { editPrm.Click -= OnEditPremiumClick;  editPrm.Click += OnEditPremiumClick; }
#endif

        // Wire RadioButton clicks manually (RadioGroup cannot auto-uncheck nested RadioButtons)
        var rbFree     = _popupDialog.FindViewById<RadioButton>(Resource.Id.NavigationServiceTierOptionFree);
        var rbStandard = _popupDialog.FindViewById<RadioButton>(Resource.Id.NavigationServiceTierOptionStandard);
        var rbPremium  = _popupDialog.FindViewById<RadioButton>(Resource.Id.NavigationServiceTierOptionPremium);
        if (rbFree     is not null) { rbFree.Click     -= OnTierRadioButtonClick; rbFree.Click     += OnTierRadioButtonClick; }
        if (rbStandard is not null) { rbStandard.Click -= OnTierRadioButtonClick; rbStandard.Click += OnTierRadioButtonClick; }
        #if !WITHOUT_GOOGLE
                if (rbPremium  is not null) { rbPremium.Click  -= OnTierRadioButtonClick; rbPremium.Click  += OnTierRadioButtonClick; }
        #endif

        var tier = AppLayout.storageUserSettings?.Get("NavigationServiceTier", "Free") ?? "Free";
        // Fall back to Free if saved tier is no longer available
        if (tier == "Standard" && !hereAvail)   tier = "Free";
        if (tier == "Premium"  && !googleAvail) tier = "Free";

        SetTierRadioButton(tier);
        ApplyServiceTierGlobal(tier);

        if (_popupDialog.FindViewById<EditText>(Resource.Id.editTextSettingsNavigationNominatimUrl) is { } nominatimEdit)
        {
            nominatimEdit.Hint = OverpassNearbyService.DefaultNominatimBaseUrl;
            nominatimEdit.Text = AppLayout.storageUserSettings?.Get("NavigationNominatimUrl", "") ?? "";
            nominatimEdit.TextChanged += (_, _) =>
            {
                var url = nominatimEdit.Text?.Trim() ?? "";
                AppLayout.storageUserSettings?.Put("NavigationNominatimUrl", url);
                OverpassNearbyService.SetNominatimBaseUrl(url);
            };
        }

        var rbOverpass = _popupDialog.FindViewById<RadioButton>(Resource.Id.radioButtonSettingsNavigationPoiSourceOverpass);
        var rbNominatim = _popupDialog.FindViewById<RadioButton>(Resource.Id.radioButtonSettingsNavigationPoiSourceNominatim);
        if (rbOverpass is not null && rbNominatim is not null)
        {
            bool preferNominatim = AppLayout.storageUserSettings?.Get("NavigationPoiPreferNominatim", false) ?? false;
            rbOverpass.Checked = !preferNominatim;
            rbNominatim.Checked = preferNominatim;
            void Apply(bool value)
            {
                AppLayout.storageUserSettings?.Put("NavigationPoiPreferNominatim", value);
                OverpassNearbyService.PreferNominatim = value;
            }
            rbOverpass.Click += (_, _) => Apply(false);
            rbNominatim.Click += (_, _) => Apply(true);
        }
    }

    private void SetTierRadioButton(string tier)
    {
        if (_popupDialog is null) return;
        var rbFree     = _popupDialog.FindViewById<RadioButton>(Resource.Id.NavigationServiceTierOptionFree);
        var rbStandard = _popupDialog.FindViewById<RadioButton>(Resource.Id.NavigationServiceTierOptionStandard);
        var rbPremium  = _popupDialog.FindViewById<RadioButton>(Resource.Id.NavigationServiceTierOptionPremium);
        if (rbFree     is not null) rbFree.Checked     = tier == "Free";
        if (rbStandard is not null) rbStandard.Checked = tier == "Standard";
#if !WITHOUT_GOOGLE
        if (rbPremium  is not null) rbPremium.Checked  = tier == "Premium";
#else
        if (rbPremium  is not null) rbPremium.Visibility = Android.Views.ViewStates.Gone;
#endif
    }

    private void OnTierRadioButtonClick(object? sender, EventArgs e)
    {
        if (sender is not RadioButton rb) return;
        var tier = rb.Id switch
        {
            Resource.Id.NavigationServiceTierOptionStandard => "Standard",
            Resource.Id.NavigationServiceTierOptionPremium  => "Premium",
            _                                               => "Free"
        };
        SetTierRadioButton(tier);
        AppLayout.storageUserSettings?.Put("NavigationServiceTier", tier);
        UpdateSummaries();
        ApplyServiceTierGlobal(tier);
        UpdateSummaries(); _isDirty = true;
    }

    private void OnEditStandardClick(object? sender, EventArgs e) =>
        ShowApiKeyDialog("HERE", Resource.String.SettingsNavTierKeyHereTitle, "UserHereApiKey",
            Resource.Id.NavigationServiceTierOptionStandard);

    #if !WITHOUT_GOOGLE
        private void OnEditPremiumClick(object? sender, EventArgs e) =>
            ShowApiKeyDialog("Google", Resource.String.SettingsNavTierKeyGoogleTitle, "UserGoogleMapsApiKey",
                Resource.Id.NavigationServiceTierOptionPremium);
    #endif

    private void OnInfoStandardClick(object? sender, EventArgs e) =>
        ShowApiKeyInfoDialog(Resource.String.SettingsNavHereInfoTitle, Resource.String.SettingsNavHereInfoText);

    #if !WITHOUT_GOOGLE
    private void OnInfoPremiumClick(object? sender, EventArgs e) =>
        ShowApiKeyInfoDialog(Resource.String.SettingsNavGoogleInfoTitle, Resource.String.SettingsNavGoogleInfoText);
    #endif

    private void ShowApiKeyInfoDialog(int titleResId, int messageResId)
    {
        _ = new Dialogs(_context).MessageBox(
            _context.GetString(titleResId),
            _context.GetString(messageResId),
            _context.GetString(Resource.String.OK));
    }

    private async void ShowApiKeyDialog(string providerName, int titleResId, string storageKey, int radioButtonId)
    {
        if (_popupDialog is null) return;
        string currentKey = _tierKeyStorage.Get(storageKey, "");
        bool isGoogleKey = storageKey.Contains("Google");
        string bundledKey = isGoogleKey ? GetBundledString(Resource.String.google_maps_api_key) : GetBundledHereKey();
        string keyStatus = currentKey.Length > 0
            ? _context.GetString(Resource.String.SettingsNavTierKeyStored, MaskApiKey(currentKey))
            : bundledKey.Length > 0
                ? _context.GetString(Resource.String.SettingsNavTierKeyBundled)
                : _context.GetString(Resource.String.SettingsNavTierKeyNone);
        var dialogs = new Dialogs(_context);
        var result = await dialogs.InputBox(
            _context.Resources?.GetString(titleResId) ?? providerName,
            keyStatus,
            currentKey,
            _context.GetString(Resource.String.ButtonSave),
            _context.GetString(Resource.String.SettingsNavTierKeyClear),
            "API Key",
            Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword);
        if (result is null) return;

        string entered = result.Trim();
        // Basic format validation: Google keys start with "AIza", HERE keys are long alphanumeric
        bool isGoogle = storageKey.Contains("Google");
        bool valid = string.IsNullOrEmpty(entered) ||
                     (isGoogle ? entered.StartsWith("AIza") && entered.Length > 30
                               : entered.Length > 20);
        if (!valid)
        {
            _ = dialogs.MessageBox(
                _context.Resources?.GetString(titleResId) ?? providerName,
                _context.GetString(Resource.String.SettingsNavTierKeyInvalid),
                _context.GetString(Resource.String.OK));
            return;
        }
        _tierKeyStorage.Put(storageKey, entered);
        // Refresh enabled state and re-select tier if now available
        NavigationServiceTierInit();
        if (!string.IsNullOrEmpty(entered))
        {
            _popupDialog?.FindViewById<RadioGroup>(Resource.Id.NavigationServiceTierOptionGroup)?.Check(radioButtonId);
        }
        UpdateSummaries(); _isDirty = true;
    }

    private static string MaskApiKey(string key) =>
        key.Length <= 8 ? new string('•', key.Length) : $"{key[..4]}••••••{key[^4..]}";

    private static void ApplyServiceTierGlobal(string tier)
    {
        NavigationServiceFactory.PoiTier = tier switch
        {
            "Standard" => PoiServiceTier.Standard,
            "Premium"  => PoiServiceTier.Premium,
            _          => PoiServiceTier.Free
        };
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
            new(1, Resource.Id.constraintLayoutSettingsNavigationMapHeader, Resource.Id.linearLayoutSettingsNavigationMapExpandable,
                Resource.Id.imageButtonSettingsNavigationMapUp, Resource.Id.imageButtonSettingsNavigationMapDown,
                Resource.Id.imageButtonSettingsNavigationMapVisible, "NavigationMap"),
            new(2, Resource.Id.constraintLayoutSettingsNavigationRouteHeader, Resource.Id.linearLayoutSettingsNavigationRouteExpandable,
                Resource.Id.imageButtonSettingsNavigationRouteUp, Resource.Id.imageButtonSettingsNavigationRouteDown,
                Resource.Id.imageButtonSettingsNavigationRouteVisible, "NavigationRoute"),
            new(3, Resource.Id.constraintLayoutSettingsNavigationToolsHeader, Resource.Id.linearLayoutSettingsNavigationToolsExpandable,
                Resource.Id.imageButtonSettingsNavigationToolsUp, Resource.Id.imageButtonSettingsNavigationToolsDown,
                Resource.Id.imageButtonSettingsNavigationToolsVisible, "NavigationTools")
        ], "1,2,3", () => _isDirty = true).Init();
    }



    private void NavigationMapValuesInit()
    {
        if (_popupDialog?.FindViewById<CheckBox>(Resource.Id.checkBoxNavigationMapSearchShow) is not { } checkBox)
            return;

        checkBox.Checked = _settings.Get("NavigationMapSearchShow", true);
        checkBox.CheckedChange -= NavigationMapValuesChanged;
        checkBox.CheckedChange += NavigationMapValuesChanged;
    }

    private void NavigationMapValuesChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        if (sender is not CheckBox checkBox) return;

        if (checkBox.Id == Resource.Id.checkBoxNavigationMapSearchShow)
        {
            _settings.Put("NavigationMapSearchShow", e.IsChecked);
            UpdateSummaries(); _isDirty = true;
        }
    }

    private void NavigationMapDisplayItemsInit()
    {
        if (_popupDialog is null) return;

        var size = _settings.Get("NavigationMapCardsItemSize", 3);

        if (_popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarSettingsNavigationDestinationItems) is not { } seekBar)
            return;

        seekBar.Progress = size;

        var label = GetSizeLabel(size);
        if (_popupDialog.FindViewById<TextView>(Resource.Id.textViewSettingsNavigationDestinationItems) is { } textView)
            textView.Text = label;

        seekBar.ProgressChanged -= NavigationMapDisplayItemsChanged;
        seekBar.ProgressChanged += NavigationMapDisplayItemsChanged;
    }

    private void NavigationMapDisplayItemsChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
    {
        var size = e.Progress;
        _settings.Put("NavigationMapCardsItemSize", size);

        var label = GetSizeLabel(size);
        if (_popupDialog?.FindViewById<TextView>(Resource.Id.textViewSettingsNavigationDestinationItems) is { } textView)
            textView.Text = label;

        UpdateSummaries(); _isDirty = true;
    }

    private void NavigationMapDefaultTravelModeInit()
    {
        if (_popupDialog?.FindViewById<RadioGroup>(Resource.Id.NavigationMapTravelModeOptionGroup) is not { } radioGroup)
            return;

        var travelMode = _settings.Get("NavigationMapDefaultTravelMode", "driving");
        var checkedId = travelMode switch
        {
            "driving" => Resource.Id.NavigationMapTravelModeOption1,
            "transit" => Resource.Id.NavigationMapTravelModeOption2,
            "bicycling" => Resource.Id.NavigationMapTravelModeOption3,
            "walking" => Resource.Id.NavigationMapTravelModeOption4,
            _ => Resource.Id.NavigationMapTravelModeOption1
        };

        radioGroup.Check(checkedId);
        radioGroup.CheckedChange -= NavigationMapDefaultTravelModeChanged;
        radioGroup.CheckedChange += NavigationMapDefaultTravelModeChanged;

        var transitOption = _popupDialog?.FindViewById<Android.Widget.RadioButton>(Resource.Id.NavigationMapTravelModeOption2);
        if (transitOption is not null)
            transitOption.Enabled = true;
    }

    private void NavigationMapDefaultTravelModeChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
    {
        var travelMode = e.CheckedId switch
        {
            Resource.Id.NavigationMapTravelModeOption1 => "driving",
            Resource.Id.NavigationMapTravelModeOption2 => "transit",
            Resource.Id.NavigationMapTravelModeOption3 => "bicycling",
            Resource.Id.NavigationMapTravelModeOption4 => "walking",
            _ => "driving"
        };

        _settings.Put("NavigationMapDefaultTravelMode", travelMode);
        UpdateSummaries(); _isDirty = true;
    }

    private void NavigationRouteDestinationsSortInit()
    {
        if (_popupDialog?.FindViewById<RadioGroup>(Resource.Id.NavigationRouteDestinationsOptionGroup) is not { } radioGroup)
            return;

        radioGroup.Check(_settings.Get("NavigationRouteSortAlphabetical", false)
            ? Resource.Id.NavigationRouteDestinationsOption1
            : Resource.Id.NavigationRouteDestinationsOption2);
        radioGroup.CheckedChange -= NavigationRouteDestinationsSortChanged;
        radioGroup.CheckedChange += NavigationRouteDestinationsSortChanged;
    }

    private void NavigationRouteDestinationsSortChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
    {
        _settings.Put("NavigationRouteSortAlphabetical", e.CheckedId == Resource.Id.NavigationRouteDestinationsOption1);
        UpdateSummaries(); _isDirty = true;
    }

    private void NavigationLocationDisplayInit()
    {
        if (_popupDialog is null) return;

        var checkBoxConfigs = new[]
        {
            (Id: Resource.Id.checkBoxNavigationLocationCompass, Key: "NavigationCompass", Default: true),
            (Id: Resource.Id.checkBoxNavigationLocationLeveler, Key: "NavigationLeveler", Default: true),
            (Id: Resource.Id.checkBoxNavigationLocationHorizon, Key: "NavigationHorizon", Default: false),
            (Id: Resource.Id.checkBoxNavigationLocationCar, Key: "NavigationCar", Default: false)
        };

        foreach (var (id, key, defaultValue) in checkBoxConfigs)
        {
            if (_popupDialog.FindViewById<CheckBox>(id) is { } checkBox)
            {
                checkBox.Checked = _settings.Get(key, defaultValue);
                checkBox.CheckedChange -= NavigationLocationDisplayChanged;
                checkBox.CheckedChange += NavigationLocationDisplayChanged;
            }
        }
    }

    private void NavigationLocationDisplayChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        if (sender is not CheckBox checkBox) return;

        var settingKey = checkBox.Id switch
        {
            Resource.Id.checkBoxNavigationLocationCompass => "NavigationCompass",
            Resource.Id.checkBoxNavigationLocationLeveler => "NavigationLeveler",
            Resource.Id.checkBoxNavigationLocationHorizon => "NavigationHorizon",
            Resource.Id.checkBoxNavigationLocationCar => "NavigationCar",
            _ => null
        };

        if (settingKey is not null)
        {
            _settings.Put(settingKey, e.IsChecked);
            UpdateSummaries(); _isDirty = true;
        }
    }

    private void NavigationLocationRotationInit()
    {
        if (_popupDialog is null) return;

        var checkBoxConfigs = new[]
        {
            (Id: Resource.Id.checkBoxNavigationLocationSwitchTopDown, Key: "NavigationLevelerSwitchTopBottom"),
            (Id: Resource.Id.checkBoxNavigationLocationSwitchLeftRight, Key: "NavigationLevelerSwitchLeftRight"),
            (Id: Resource.Id.checkBoxNavigationLocationSwitchXY, Key: "NavigationLevelerSwitchXY")
        };

        foreach (var (id, key) in checkBoxConfigs)
        {
            if (_popupDialog.FindViewById<CheckBox>(id) is { } checkBox)
            {
                checkBox.Checked = _settings.Get(key, false);
                checkBox.CheckedChange -= NavigationCompassRotationChanged;
                checkBox.CheckedChange += NavigationCompassRotationChanged;
            }
        }
    }

    private void NavigationCompassRotationChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
    {
        if (sender is not CheckBox checkBox) return;

        var settingKey = checkBox.Id switch
        {
            Resource.Id.checkBoxNavigationLocationSwitchTopDown => "NavigationLevelerSwitchTopBottom",
            Resource.Id.checkBoxNavigationLocationSwitchLeftRight => "NavigationLevelerSwitchLeftRight",
            Resource.Id.checkBoxNavigationLocationSwitchXY => "NavigationLevelerSwitchXY",
            _ => null
        };

        if (settingKey is not null)
        {
            _settings.Put(settingKey, e.IsChecked);
            UpdateSummaries(); _isDirty = true;
        }
    }

    private void NavigationDisplayInCarInit()
    {
        if (_popupDialog?.FindViewById<RadioGroup>(Resource.Id.radioGroupNavigationDisplayPositionInCar) is not { } radioGroup)
            return;

        var position = _settings.Get("NavigationDisplayPositionInCar", "front");
        var checkedId = position switch
        {
            "front" => Resource.Id.radioButtonDisplayPositionInCarOptionFront,
            "rear" => Resource.Id.radioButtonDisplayPositionInCarOptionRear,
            "left" => Resource.Id.radioButtonDisplayPositionInCarOptionLeft,
            "right" => Resource.Id.radioButtonDisplayPositionInCarOptionRight,
            _ => Resource.Id.radioButtonDisplayPositionInCarOptionFront
        };

        radioGroup.Check(checkedId);
        radioGroup.CheckedChange -= NavigationDisplayInCarChanged;
        radioGroup.CheckedChange += NavigationDisplayInCarChanged;
    }

    private void NavigationDisplayInCarChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
    {
        var position = e.CheckedId switch
        {
            Resource.Id.radioButtonDisplayPositionInCarOptionFront => "front",
            Resource.Id.radioButtonDisplayPositionInCarOptionRear => "rear",
            Resource.Id.radioButtonDisplayPositionInCarOptionLeft => "left",
            Resource.Id.radioButtonDisplayPositionInCarOptionRight => "right",
            _ => "front"
        };

        _settings.Put("NavigationDisplayPositionInCar", position);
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

    private void NavTargetsFragmentInit()
    {
        if (_mainActivityResultLauncher is null || _popupDialog is null) return;
        if (_popupDialog.FindViewById<Android.Widget.FrameLayout>(Resource.Id.frameLayoutNavTargetsContainer) is not { } container) return;

        var inflater = Android.Views.LayoutInflater.From(_context);
        if (inflater is null) return;
        _navTargetsView = inflater.Inflate(Resource.Layout.SettingsNavTargets, null);
        if (_navTargetsView is null) return;

        AppLayout.AppLayoutApply(_navTargetsView.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainSettingsNavTargets)!);

        if (_navTargetsView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsNavTargetsRemove) is { } removeButton)
            removeButton.Click += NavTargetsRemoveClick;

        NavTargetsInitTextInputStyles();
        NavTargetsInitExpandableSections();
        NavTargetsSetValues();
        NavTargetsInitDestinations();
        NavTargetsInitRouteSpinners();

        container.AddView(_navTargetsView);
    }

    private void NavTargetsInitTextInputStyles()
    {
        if (_navTargetsView is null) return;
        foreach (var id in new[] {
            Resource.Id.SettingNavTargetsDestination1TextInputEdit,
            Resource.Id.SettingNavTargetsDestination2TextInputEdit,
            Resource.Id.SettingNavTargetsDestination3TextInputEdit })
        {
            if (_navTargetsView.FindViewById<TextInputEditText>(id) is { } t)
                AppLayout.SetTextInputEditTextStyle(t);
        }
    }

    private void NavTargetsInitExpandableSections()
    {
        if (_navTargetsView is null) return;
        var sections = new[]
        {
            (Header: Resource.Id.constraintLayoutSettingsNavTargets1Header, Button: Resource.Id.imageButtonSettingsNavTargets1Collapse),
            (Header: Resource.Id.constraintLayoutSettingsNavTargets2Header, Button: Resource.Id.imageButtonSettingsNavTargets2Collapse),
            (Header: Resource.Id.constraintLayoutSettingsNavTargets3Header, Button: Resource.Id.imageButtonSettingsNavTargets3Collapse)
        };
        foreach (var (header, button) in sections)
        {
            if (_navTargetsView.FindViewById<ConstraintLayout>(header) is { } h) h.Click += NavTargetsExpandEvent;
            if (_navTargetsView.FindViewById<ImageButton>(button) is { } b) b.Click += NavTargetsExpandEvent;
        }
    }

    private void NavTargetsExpandEvent(object? sender, EventArgs args)
    {
        if (_navTargetsView is null || sender is not View view) return;

        var (collapseViewId, collapseButtonId) = view.Id switch
        {
            Resource.Id.constraintLayoutSettingsNavTargets1Header or Resource.Id.imageButtonSettingsNavTargets1Collapse =>
                (Resource.Id.linearLayoutSettingsNavTargets1Expandable, Resource.Id.imageButtonSettingsNavTargets1Collapse),
            Resource.Id.constraintLayoutSettingsNavTargets2Header or Resource.Id.imageButtonSettingsNavTargets2Collapse =>
                (Resource.Id.linearLayoutSettingsNavTargets2Expandable, Resource.Id.imageButtonSettingsNavTargets2Collapse),
            Resource.Id.constraintLayoutSettingsNavTargets3Header or Resource.Id.imageButtonSettingsNavTargets3Collapse =>
                (Resource.Id.linearLayoutSettingsNavTargets3Expandable, Resource.Id.imageButtonSettingsNavTargets3Collapse),
            _ => (0, 0)
        };

        if (collapseViewId == 0 || _navTargetsView.FindViewById<LinearLayout>(collapseViewId) is not { } collapseView)
            return;

        var isVisible = collapseView.Visibility == ViewStates.Visible;
        TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
        collapseView.Visibility = isVisible ? ViewStates.Gone : ViewStates.Visible;
        _navTargetsView.FindViewById<ImageButton>(collapseButtonId)
            ?.Animate()?.Rotation(isVisible ? 180f : 0f)?.SetDuration(500)?.Start();
    }

    private async void NavTargetsRemoveClick(object? sender, EventArgs args)
    {
        var dialogs = new Dialogs(_context);
        var yesText = _context.Resources?.GetString(Resource.String.Yes) ?? string.Empty;
        var noText = _context.Resources?.GetString(Resource.String.No) ?? string.Empty;
        var response = await dialogs.QuestionBox(
            _context.Resources?.GetString(Resource.String.Navigation) ?? string.Empty,
            _context.Resources?.GetString(Resource.String.SettingsNavTargetsRemoveQuestion) ?? string.Empty,
            yesText, noText);

        if (!string.Equals(response, yesText, StringComparison.CurrentCultureIgnoreCase)) return;

        for (int i = 1; i <= 3; i++)
        {
            _navTargetsSettings.Delete($"NavRouteDestination{i}");
            _navTargetsSettings.Delete($"NavRouteDestination{i}Name");
            _navTargetsSettings.Delete($"NavRouteDestination{i}TravelMode");
        }
        NavTargetsSetValues();
        _navTargetsDirty = true;
    }

    private void NavTargetsSetValues()
    {
        if (_navTargetsView is null) return;
        var destinations = new[]
        {
            (TextInput: Resource.Id.SettingNavTargetsDestination1TextInputEdit, TextView: Resource.Id.SettingNavTargetsDestination1TextView,
             NameKey: "NavRouteDestination1Name", ValueKey: "NavRouteDestination1", DefaultName: Resource.String.Destination1),
            (TextInput: Resource.Id.SettingNavTargetsDestination2TextInputEdit, TextView: Resource.Id.SettingNavTargetsDestination2TextView,
             NameKey: "NavRouteDestination2Name", ValueKey: "NavRouteDestination2", DefaultName: Resource.String.Destination2),
            (TextInput: Resource.Id.SettingNavTargetsDestination3TextInputEdit, TextView: Resource.Id.SettingNavTargetsDestination3TextView,
             NameKey: "NavRouteDestination3Name", ValueKey: "NavRouteDestination3", DefaultName: Resource.String.Destination3)
        };
        foreach (var dest in destinations)
        {
            if (_navTargetsView.FindViewById<TextInputEditText>(dest.TextInput) is { } t)
                t.Text = _navTargetsSettings.Get(dest.NameKey, _context.Resources?.GetText(dest.DefaultName) ?? "");
            if (_navTargetsView.FindViewById<TextView>(dest.TextView) is { } tv)
                tv.Text = _navTargetsSettings.Get(dest.ValueKey, "");
        }
    }

    private void NavTargetsInitDestinations()
    {
        if (_navTargetsView is null) return;

        foreach (var id in new[] {
            Resource.Id.SettingNavTargetsDestination1TextInputEdit,
            Resource.Id.SettingNavTargetsDestination2TextInputEdit,
            Resource.Id.SettingNavTargetsDestination3TextInputEdit })
        {
            if (_navTargetsView.FindViewById<TextInputEditText>(id) is { } t)
            {
                t.AfterTextChanged -= NavTargetsTextChanged;
                t.AfterTextChanged += NavTargetsTextChanged;
            }
        }
        foreach (var id in new[] {
            Resource.Id.SettingNavTargetsDestination1EditImageButton,
            Resource.Id.SettingNavTargetsDestination2EditImageButton,
            Resource.Id.SettingNavTargetsDestination3EditImageButton })
        {
            if (_navTargetsView.FindViewById<ImageButton>(id) is { } b)
            {
                b.Click -= NavTargetsEditButtonClick;
                b.Click += NavTargetsEditButtonClick;
            }
        }
        foreach (var id in new[] {
            Resource.Id.SettingNavTargetsDestination1SearchImageButton,
            Resource.Id.SettingNavTargetsDestination2SearchImageButton,
            Resource.Id.SettingNavTargetsDestination3SearchImageButton })
        {
            if (_navTargetsView.FindViewById<ImageButton>(id) is { } b)
            {
                b.Click -= NavTargetsSearchButtonClick;
                b.Click += NavTargetsSearchButtonClick;
            }
        }
        foreach (var id in new[] {
            Resource.Id.SettingNavTargetsDestination1TextView,
            Resource.Id.SettingNavTargetsDestination2TextView,
            Resource.Id.SettingNavTargetsDestination3TextView })
        {
            if (_navTargetsView.FindViewById<TextView>(id) is { } tv)
            {
                tv.Click -= NavTargetsSearchButtonClick;
                tv.Click += NavTargetsSearchButtonClick;
            }
        }
        foreach (var id in new[] {
            Resource.Id.SettingNavTargetsDestination1DeleteImageButton,
            Resource.Id.SettingNavTargetsDestination2DeleteImageButton,
            Resource.Id.SettingNavTargetsDestination3DeleteImageButton })
        {
            if (_navTargetsView.FindViewById<ImageButton>(id) is { } b)
            {
                b.Click -= NavTargetsDeleteButtonClick;
                b.Click += NavTargetsDeleteButtonClick;
            }
        }

        #if !WITHOUT_GOOGLE
                if (!Xamarin.GoogleAndroid.Libraries.Places.Api.Places.IsInitialized)
                {
                    var apiKey = GetGoogleMapsApiKey();
                    if (!string.IsNullOrEmpty(apiKey))
                    {
                        try
                        {
        #pragma warning disable CS0618
                            Xamarin.GoogleAndroid.Libraries.Places.Api.Places.Initialize(_context, apiKey);
        #pragma warning restore CS0618
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }
                }
        #endif
            }

    private void NavTargetsTextChanged(object? sender, Android.Text.AfterTextChangedEventArgs e)
    {
        if (sender is not TextInputEditText editText) return;
        var key = editText.Id switch
        {
            Resource.Id.SettingNavTargetsDestination1TextInputEdit => "NavRouteDestination1Name",
            Resource.Id.SettingNavTargetsDestination2TextInputEdit => "NavRouteDestination2Name",
            Resource.Id.SettingNavTargetsDestination3TextInputEdit => "NavRouteDestination3Name",
            _ => null
        };
        if (key is not null) { _navTargetsSettings.Put(key, editText.Text?.Trim() ?? ""); _navTargetsDirty = true; }
    }

    private void NavTargetsEditButtonClick(object? sender, EventArgs args)
    {
        if (_navTargetsView is null || sender is not ImageButton button) return;
        var textInputId = button.Id switch
        {
            Resource.Id.SettingNavTargetsDestination1EditImageButton => Resource.Id.SettingNavTargetsDestination1TextInputEdit,
            Resource.Id.SettingNavTargetsDestination2EditImageButton => Resource.Id.SettingNavTargetsDestination2TextInputEdit,
            Resource.Id.SettingNavTargetsDestination3EditImageButton => Resource.Id.SettingNavTargetsDestination3TextInputEdit,
            _ => 0
        };
        if (textInputId == 0 || _navTargetsView.FindViewById<TextInputEditText>(textInputId) is not { } textInput) return;
        textInput.RequestFocus();
        textInput.SelectAll();
        var focus = _navTargetsView.FindFocus();
        if (focus is not null && Android.App.Application.Context?.GetSystemService(Context.InputMethodService) is InputMethodManager imm)
            imm.ShowSoftInput(focus, ShowFlags.Forced);
    }

    private void NavTargetsDeleteButtonClick(object? sender, EventArgs args)
    {
        if (sender is not ImageButton button) return;
        var routeNum = button.Id switch
        {
            Resource.Id.SettingNavTargetsDestination1DeleteImageButton => 1,
            Resource.Id.SettingNavTargetsDestination2DeleteImageButton => 2,
            Resource.Id.SettingNavTargetsDestination3DeleteImageButton => 3,
            _ => 0
        };
        if (routeNum == 0) return;
        _navTargetsSettings.Delete($"NavRouteDestination{routeNum}");
        _navTargetsSettings.Delete($"NavRouteDestination{routeNum}Name");
        _navTargetsSettings.Delete($"NavRouteDestination{routeNum}TravelMode");
        NavTargetsSetValues();
        _navTargetsDirty = true;
    }

    private void NavTargetsSearchButtonClick(object? sender, EventArgs args)
    {
        _navTargetsRequestCode = sender switch
        {
            ImageButton { Id: Resource.Id.SettingNavTargetsDestination1SearchImageButton } => 1,
            ImageButton { Id: Resource.Id.SettingNavTargetsDestination2SearchImageButton } => 2,
            ImageButton { Id: Resource.Id.SettingNavTargetsDestination3SearchImageButton } => 3,
            TextView { Id: Resource.Id.SettingNavTargetsDestination1TextView } => 1,
            TextView { Id: Resource.Id.SettingNavTargetsDestination2TextView } => 2,
            TextView { Id: Resource.Id.SettingNavTargetsDestination3TextView } => 3,
            _ => 0
        };
        if (_navTargetsRequestCode <= 0) return;

        if (NavigationServiceFactory.PoiTier == PoiServiceTier.Premium)
        {
#if !WITHOUT_GOOGLE
            List<Place.Field> fields = [Place.Field.Id, Place.Field.DisplayName, Place.Field.Location, Place.Field.FormattedAddress];
#pragma warning disable CS0618
            var intent = new Autocomplete.IntentBuilder(AutocompleteActivityMode.Overlay, fields).Build(_context);
#pragma warning restore CS0618
            _mainActivityResultLauncher?.Launch(intent);
#else
            NavTargetsOpenSourceSearch(_navTargetsRequestCode);
#endif
        }
        else
        {
            NavTargetsOpenSourceSearch(_navTargetsRequestCode);
        }
    }

    private async void NavTargetsOpenSourceSearch(int requestCode)
    {
        try
        {
            if (_context is not Android.App.Activity activity) return;
            var hint = _context.Resources?.GetString(Resource.String.MapSearch) ?? "Ort suchen";
            var selected = await LocationSearchHelper.ShowAsync(activity, hint);
            if (selected is null) return;
            var (name, label, _) = selected.Value;
            await NavTargetsApplyResult(requestCode, label, name);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public async void NavTargetsDestinationSet(object? sender, ActivityResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.ResultCode != -1 || _navTargetsView is null || result.Data is null) return;
#if !WITHOUT_GOOGLE
#pragma warning disable CS0618
        var place = Autocomplete.GetPlaceFromIntent(result.Data);
#pragma warning restore CS0618
        if (place?.FormattedAddress is null) return;
        await NavTargetsApplyResult(_navTargetsRequestCode, place.FormattedAddress, place.DisplayName);
#endif
    }

    private async Task NavTargetsApplyResult(int requestCode, string address, string? displayName)
    {
        if (_navTargetsView is null) return;
        var (settingKey, textViewId, textInputId) = requestCode switch
        {
            1 => ("NavRouteDestination1", Resource.Id.SettingNavTargetsDestination1TextView, Resource.Id.SettingNavTargetsDestination1TextInputEdit),
            2 => ("NavRouteDestination2", Resource.Id.SettingNavTargetsDestination2TextView, Resource.Id.SettingNavTargetsDestination2TextInputEdit),
            3 => ("NavRouteDestination3", Resource.Id.SettingNavTargetsDestination3TextView, Resource.Id.SettingNavTargetsDestination3TextInputEdit),
            _ => (null, 0, 0)
        };
        if (settingKey is null) return;

        _navTargetsSettings.Put(settingKey, address);
        if (_navTargetsView.FindViewById<TextView>(textViewId) is { } tv) tv.Text = address;

        if (_navTargetsView.FindViewById<TextInputEditText>(textInputId) is { } textInput && !string.IsNullOrEmpty(displayName))
        {
            var yesText = _context.Resources?.GetString(Resource.String.Yes) ?? "";
            var noText = _context.Resources?.GetString(Resource.String.No) ?? "";
            var question = (_context.Resources?.GetString(Resource.String.SettingsNavTargetsRenameQuestion) ?? "")
                .Replace("#1", textInput.Text ?? "").Replace("#2", displayName);
            var response = await new Dialogs(_context).QuestionBox(
                _context.Resources?.GetString(Resource.String.Navigation) ?? "", question, yesText, noText);
            if (string.Equals(response, yesText, StringComparison.Ordinal))
                textInput.Text = displayName;
        }
        _navTargetsDirty = true;
    }

    private void NavTargetsInitRouteSpinners()
    {
        if (_navTargetsView is null) return;

        string[] items =
        [
            _context.Resources?.GetText(Resource.String.MapTravelMNodeCar) ?? "",
            _context.Resources?.GetText(Resource.String.MapTravelMNodeTransit) ?? "",
            _context.Resources?.GetText(Resource.String.MapTravelMNodeBike) ?? "",
            _context.Resources?.GetText(Resource.String.MapTravelMNodeWalk) ?? ""
        ];
        string[] modes = ["driving", "transit", "bicycling", "walking"];

        var spinners = new[]
        {
            (Id: Resource.Id.SettingNavTargetsDestination1TravelModeSpinner, ButtonId: Resource.Id.SettingNavTargetsDestination1TravelModeSpinnerButton, Key: "NavRouteDestination1TravelMode"),
            (Id: Resource.Id.SettingNavTargetsDestination2TravelModeSpinner, ButtonId: Resource.Id.SettingNavTargetsDestination2TravelModeSpinnerButton, Key: "NavRouteDestination2TravelMode"),
            (Id: Resource.Id.SettingNavTargetsDestination3TravelModeSpinner, ButtonId: Resource.Id.SettingNavTargetsDestination3TravelModeSpinnerButton, Key: "NavRouteDestination3TravelMode")
        };

        foreach (var (id, buttonId, key) in spinners)
        {
            var travelMode = _navTargetsSettings.Get(key, "driving");
            int index = Math.Max(0, Array.IndexOf(modes, travelMode));

            SelectionField.Bind(_context, _navTargetsView, id, buttonId, _context.GetString(Resource.String.NavTravelModeSelect), items, index, position =>
            {
                var newMode = modes[Math.Clamp(position, 0, modes.Length - 1)];
                if (_navTargetsSettings.Get(key, "driving") == newMode) return;
                _navTargetsSettings.Put(key, newMode);
                _navTargetsDirty = true;
            });
        }
    }

    private sealed class ConsumeTouch : Java.Lang.Object, Android.Views.View.IOnTouchListener
    {
        public bool OnTouch(Android.Views.View? v, Android.Views.MotionEvent? e) => true;
    }
}
