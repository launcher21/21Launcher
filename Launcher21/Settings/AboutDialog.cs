using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using Google.Android.Material.Tabs;
using static Launcher21.AppDimension;

namespace Launcher21;

public sealed class AboutDialog
{
    private readonly Context _context;
    private View[]? _tabContentViews;
    private TabLayout? _tabRow1;
    private TabLayout? _tabRow2;
    private int _activeTabIndex;
#if !WITHOUT_GOOGLE
    private PlayBillingDonations? _donations;
#endif

    public AboutDialog(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    public void ShowDialog(bool openSupportTab = false)
    {
        var popupDialog = new Dialog(_context);
        popupDialog.SetContentView(Resource.Layout.AboutDialog);
        AppLayout.SetPopUpLayout(popupDialog, PopUpDialogSize.Medium);
        popupDialog.Show();

        InitializeViews(popupDialog, openSupportTab);
    }

    private void InitializeViews(Dialog dialog, bool openSupportTab)
    {
        AppLayout.AppLayoutApply(dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutAbout)!);

        dialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutAboutHeader)
            ?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);

        if (dialog.FindViewById<ImageButton>(Resource.Id.imageButtonAboutClose) is { } closeButton)
            closeButton.Click += (_, _) => dialog.Dismiss();

        string appName = _context.GetString(Resource.String.ApplicationName);

        if (dialog.FindViewById<TextView>(Resource.Id.textViewAboutHeader) is { } header)
            header.Text = string.Format(_context.GetString(Resource.String.AboutTitle), appName);

        if (dialog.FindViewById<TextView>(Resource.Id.textViewAboutVersion) is { } versionView)
        {
            try
            {
                var packageInfo = _context.PackageManager?.GetPackageInfo(_context.PackageName ?? string.Empty, 0);
                string version = packageInfo?.VersionName ?? "1.0";
                versionView.Text = string.Format(_context.GetString(Resource.String.AboutVersion), version);
            }
            catch (Exception)
            {
                versionView.Visibility = ViewStates.Gone;
            }
        }

        // Tab content views (6 tabs)
        var projektView = dialog.FindViewById<ScrollView>(Resource.Id.scrollViewAboutProjekt);
        var impressumView = dialog.FindViewById<ScrollView>(Resource.Id.scrollViewAboutImpressum);
        var datenschutzView = dialog.FindViewById<ScrollView>(Resource.Id.scrollViewAboutDatenschutz);
        var berechtigungenView = dialog.FindViewById<ScrollView>(Resource.Id.scrollViewAboutBerechtigungen);
        var danksagungView = dialog.FindViewById<ScrollView>(Resource.Id.scrollViewAboutDanksagung);
        var supportView = dialog.FindViewById<ScrollView>(Resource.Id.scrollViewAboutSupport);

        _tabContentViews = [projektView!, impressumView!, datenschutzView!, berechtigungenView!, danksagungView!, supportView!];

        // Populate Projekt tab
        if (dialog.FindViewById<TextView>(Resource.Id.textViewAboutProjekt) is { } projektText)
        {
            string welcomeText = _context.GetString(Resource.String.WelcomeMessage);
#if !WITHOUT_GOOGLE
            welcomeText += " " + _context.GetString(Resource.String.WelcomeMessageGoogleHint);
#endif
            projektText.Text = welcomeText;
        }

        if (dialog.FindViewById<TextView>(Resource.Id.textViewAboutProjektFooter) is { } footerText)
            footerText.Text = _context.GetString(Resource.String.AboutProjektFooter);

        // Populate text content
        if (dialog.FindViewById<TextView>(Resource.Id.textViewAboutImpressum) is { } impressumText)
            impressumText.Text = string.Format(_context.GetString(Resource.String.AboutImpressumText), appName,
                $"{_context.GetString(Resource.String.SafetyNoticeTitle)}\n{_context.GetString(Resource.String.SafetyNoticeText)}");

        if (dialog.FindViewById<TextView>(Resource.Id.textViewAboutDatenschutz) is { } datenschutzText)
            datenschutzText.Text = string.Format(_context.GetString(Resource.String.AboutDatenschutzText), appName, GoogleServicesPrivacyText(), DonationPrivacyText());

        if (dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutAboutPermissions) is { } permContainer)
            BuildPermissionList(permContainer);

        if (dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutAboutLibraries) is { } container)
            AddLibraryEntries(container);

        if (dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutAboutFonts) is { } fontContainer)
            AddFontEntries(fontContainer);

        if (dialog.FindViewById<Button>(Resource.Id.buttonAboutLicenses) is { } licensesButton)
            licensesButton.Click += async (_, _) => await ShowLicenseTextsAsync();

        SetupSupportTab(dialog, appName);

        // Setup two tab rows
        _tabRow1 = dialog.FindViewById<TabLayout>(Resource.Id.tabLayoutAboutRow1);
        _tabRow2 = dialog.FindViewById<TabLayout>(Resource.Id.tabLayoutAboutRow2);

        if (_tabRow1 is not null && _tabRow2 is not null)
        {
            _tabRow1.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);
            _tabRow2.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);

            string[] row1Titles =
            [
                _context.GetString(Resource.String.AboutTabProjekt),
                _context.GetString(Resource.String.AboutTabImpressum),
                _context.GetString(Resource.String.AboutTabDatenschutz),
            ];

            string[] row2Titles =
            [
                _context.GetString(Resource.String.AboutTabBerechtigungen),
                _context.GetString(Resource.String.AboutTabDanksagung),
                _context.GetString(Resource.String.AboutTabSupport),
            ];

            AddTabsToLayout(_tabRow1, row1Titles);
            AddTabsToLayout(_tabRow2, row2Titles);

            _tabRow1.TabSelected += (_, args) =>
            {
                if (args.Tab is null) return;
                _activeTabIndex = args.Tab.Position;
                ShowTab(_activeTabIndex);
                UpdateTabVisuals();
            };

            _tabRow1.TabReselected += (_, args) =>
            {
                if (args.Tab is null) return;
                _activeTabIndex = args.Tab.Position;
                ShowTab(_activeTabIndex);
                UpdateTabVisuals();
            };

            _tabRow2.TabSelected += (_, args) =>
            {
                if (args.Tab is null) return;
                _activeTabIndex = args.Tab.Position + 3;
                ShowTab(_activeTabIndex);
                UpdateTabVisuals();
            };

            _tabRow2.TabReselected += (_, args) =>
            {
                if (args.Tab is null) return;
                _activeTabIndex = args.Tab.Position + 3;
                ShowTab(_activeTabIndex);
                UpdateTabVisuals();
            };

            _activeTabIndex = 0;
            ShowTab(0);
            UpdateTabVisuals();
            if (openSupportTab)
                _tabRow2.GetTabAt(2)?.Select();
        }
    }

    private void AddTabsToLayout(TabLayout tabLayout, string[] titles)
    {
        foreach (string title in titles)
        {
            var tab = tabLayout.NewTab();
            tab.SetCustomView(Resource.Layout.TabItem);
            tab.SetText(title);

            if (tab.View is ViewGroup viewGroup)
                AppLayout.SetTabItemsStyle(viewGroup);

            tabLayout.AddTab(tab);
        }
    }

    private void ShowTab(int index)
    {
        if (_tabContentViews is null) return;

        for (int i = 0; i < _tabContentViews.Length; i++)
        {
            if (_tabContentViews[i] is not null)
                _tabContentViews[i].Visibility = i == index ? ViewStates.Visible : ViewStates.Gone;
        }
    }

    private void UpdateTabVisuals()
    {
        if (AppLayout.AppStyle is not { } style) return;

        int row1Selected = _activeTabIndex is >= 0 and <= 2 ? _activeTabIndex : -1;
        int row2Selected = _activeTabIndex is >= 3 and <= 5 ? _activeTabIndex - 3 : -1;

        UpdateRowTabBackgrounds(_tabRow1, row1Selected, style.ColorText);
        UpdateRowTabBackgrounds(_tabRow2, row2Selected, style.ColorText);
    }

    private void UpdateRowTabBackgrounds(TabLayout? tabLayout, int selectedLocalIndex, Color colorText)
    {
        if (tabLayout?.GetChildAt(0) is not ViewGroup strip) return;

        float density = _context.Resources?.DisplayMetrics?.Density ?? 1f;
        int strokePx = Math.Max(1, (int)density);

        for (int i = 0; i < strip.ChildCount; i++)
        {
            if (strip.GetChildAt(i) is not { } tabView) continue;

            var bg = new GradientDrawable();
            bg.SetShape(ShapeType.Rectangle);
            bg.SetCornerRadius(density * 2f);
            bg.SetStroke(strokePx, colorText);
            bg.SetColor(i == selectedLocalIndex
                ? new Color(colorText.R, colorText.G, colorText.B, (byte)60)
                : Color.Transparent);

            tabView.Background = bg;
        }
    }

    private static readonly (int TitleRes, int DetailRes)[] PermissionItems =
    [
        (Resource.String.PermissionLoation,                   Resource.String.PermissionLoationMessage),
        (Resource.String.PermissionCalendar,                  Resource.String.PermissionCalendarMessage),
        (Resource.String.PermissionNearbyWifi,                Resource.String.PermissionNearbyWifiMessage),
        (Resource.String.PermissionMediaImages,               Resource.String.PermissionMediaImagesMessage),
        (Resource.String.PermissionNotificationsCreateButton, Resource.String.PermissionNotificationsCreateMessage),
        (Resource.String.PermissionNotifications,             Resource.String.PermissionNotificationsMessage),
        (Resource.String.PermissionLauncher,                  Resource.String.PermissionLauncherMessage),
        (Resource.String.PermissionBatteryOptimization,       Resource.String.PermissionBatteryOptimizationMessage),
        (Resource.String.PermissionCamera,                    Resource.String.PermissionCameraMessage),
        (Resource.String.PermissionBluetooth,                 Resource.String.PermissionBluetoothMessage),
    ];

    private void BuildPermissionList(LinearLayout container)
    {
        foreach (var (titleRes, detailRes) in PermissionItems)
            AddPermissionItem(container, _context.GetString(titleRes), _context.GetString(detailRes));
    }

    private void AddPermissionItem(LinearLayout container, string title, string detail)
    {
        var style = AppLayout.AppStyle;
        if (style is null) return;

        int dp2  = DpToPx(2);
        int dp8  = DpToPx(8);
        int dp12 = DpToPx(12);

        var wrapper = new LinearLayout(_context)
        {
            Orientation = Orientation.Vertical,
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent) { BottomMargin = dp2 }
        };

        var header = new LinearLayout(_context)
        {
            Orientation = Orientation.Horizontal,
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent)
        };
        header.SetBackgroundColor(style.ColorBackgroundAlternativ);
        header.SetPadding(dp12, dp12, dp12, dp12);

        var titleView = new TextView(_context)
        {
            Text = title,
            TextSize = 14f,
            LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        };
        titleView.SetTextColor(style.ColorText);

        var chevron = new TextView(_context)
        {
            Text = "▼",
            TextSize = 11f,
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent,
                ViewGroup.LayoutParams.WrapContent) { LeftMargin = dp8 }
        };
        chevron.SetTextColor(style.ColorAccent);

        header.AddView(titleView);
        header.AddView(chevron);

        var detailView = new TextView(_context)
        {
            Text = detail,
            TextSize = 13f,
            Visibility = ViewStates.Gone,
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent)
        };
        detailView.SetPadding(dp12, dp8, dp12, dp12);
        detailView.SetTextColor(style.ColorSubText);
        detailView.SetBackgroundColor(style.ColorBackground);

        header.Click += (_, _) =>
        {
            bool isExpanded = detailView.Visibility == ViewStates.Visible;
            detailView.Visibility = isExpanded ? ViewStates.Gone : ViewStates.Visible;
            chevron.Text = isExpanded ? "▼" : "▲";
        };

        wrapper.AddView(header);
        wrapper.AddView(detailView);
        container.AddView(wrapper);
    }

    private int DpToPx(int dp) =>
        (int)(dp * (_context.Resources?.DisplayMetrics?.Density ?? 1f) + 0.5f);

    private string GoogleServicesPrivacyText()
    {
#if WITHOUT_GOOGLE
        return string.Empty;
#else
        return _context.GetString(Resource.String.AboutDatenschutzGoogleServices);
#endif
    }

    // Muss zu den in SetupSupportTab tatsächlich angebotenen Spendenwegen passen.
    private string DonationPrivacyText()
    {
        var parts = new List<string>();
#if !WITHOUT_GOOGLE
        parts.Add(_context.GetString(Resource.String.AboutDatenschutzDonationPlay));
#endif
#if WITHOUT_GOOGLE || DEBUG
        parts.Add(_context.GetString(Resource.String.AboutDatenschutzDonationPayPal));
#endif
        return string.Join("\n\n", parts);
    }

    private void SetupSupportTab(Dialog dialog, string appName)
    {
        if (dialog.FindViewById<TextView>(Resource.Id.textViewAboutSupportIntro) is { } introText)
            introText.Text = string.Format(_context.GetString(Resource.String.AboutSupportIntro), appName);

        var statusText = dialog.FindViewById<TextView>(Resource.Id.textViewAboutSupportStatus);
        var payPalButton = dialog.FindViewById<Button>(Resource.Id.buttonAboutSupportPayPal);
        Button?[] donateButtons =
        [
            dialog.FindViewById<Button>(Resource.Id.buttonAboutSupportDonate1),
            dialog.FindViewById<Button>(Resource.Id.buttonAboutSupportDonate2),
            dialog.FindViewById<Button>(Resource.Id.buttonAboutSupportDonate3),
        ];

        void ShowStatus(int stringRes)
        {
            if (statusText is null) return;
            statusText.Text = _context.GetString(stringRes);
            statusText.Visibility = ViewStates.Visible;
        }

#if WITHOUT_GOOGLE || DEBUG
        // PayPal-Link: im WithoutGoogle-Build der einzige Weg (Play-Store-Richtlinien gelten dort nicht),
        // im Debug-Build zusätzlich zum Testen sichtbar. Im Play-Store-Release ausgeblendet.
        if (payPalButton is not null)
        {
            payPalButton.Visibility = ViewStates.Visible;
            payPalButton.Click += (_, _) =>
            {
                try
                {
                    var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(_context.GetString(Resource.String.AboutSupportPayPalUrl)));
                    intent.AddFlags(ActivityFlags.NewTask);
                    _context.StartActivity(intent);
                }
                catch (Exception ex)
                {
                    global::Launcher21.AppLog.Swallowed(ex);
                    ShowStatus(Resource.String.AboutSupportFailed);
                }
            };
        }
#else
        if (payPalButton is not null) payPalButton.Visibility = ViewStates.Gone;
#endif

#if !WITHOUT_GOOGLE
        // Mit Google-Diensten: Spenden über Google Play Billing.
        void ShowBillingHint(int stringRes)
        {
#if DEBUG
            // Im Debug-Build (ohne Play-Store-Installation) ist der PayPal-Button sichtbar;
            // Lade-/Nicht-verfügbar-Hinweise von Play Billing würden hier nur verwirren.
            _ = stringRes;
#else
            ShowStatus(stringRes);
#endif
        }

        if (_context is not Activity activity)
        {
            ShowBillingHint(Resource.String.AboutSupportUnavailable);
            return;
        }

        ShowBillingHint(Resource.String.AboutSupportLoading);

        var donations = new PlayBillingDonations(activity);
        _donations = donations;

        donations.ProductsLoaded += products =>
        {
            if (statusText is not null) statusText.Visibility = ViewStates.Gone;

            string format = _context.GetString(Resource.String.AboutSupportDonateFormat);
            for (int i = 0; i < donateButtons.Length; i++)
            {
                if (donateButtons[i] is not { } button) continue;

                string productId = i < PlayBillingDonations.ProductIds.Length ? PlayBillingDonations.ProductIds[i] : string.Empty;
                var product = products.FirstOrDefault(p => p.ProductId == productId);
                if (string.IsNullOrEmpty(product.ProductId))
                {
                    button.Visibility = ViewStates.Gone;
                    continue;
                }

                button.Text = string.Format(format, product.Price);
                button.Visibility = ViewStates.Visible;
                button.Click += (_, _) =>
                {
                    if (!donations.Donate(productId))
                        ShowBillingHint(Resource.String.AboutSupportUnavailable);
                };
            }
        };

        donations.Unavailable += () =>
        {
            foreach (var button in donateButtons)
                if (button is not null) button.Visibility = ViewStates.Gone;
            ShowBillingHint(Resource.String.AboutSupportUnavailable);
        };
        donations.DonationCompleted += () => ShowStatus(Resource.String.AboutSupportThanks);
        donations.DonationPending += () => ShowStatus(Resource.String.AboutSupportPending);
        donations.DonationFailed += () => ShowStatus(Resource.String.AboutSupportFailed);

        dialog.DismissEvent += (_, _) =>
        {
            _donations?.Dispose();
            _donations = null;
        };

        donations.Connect();
#endif
    }

    private static readonly string[] LicenseAssets =
        ["third_party_notices.txt", "gpl_linking_exception.txt", "gpl-3.0.txt"];

    private async Task ShowLicenseTextsAsync()
    {
        try
        {
            string text = await Task.Run(() => string.Join("\n\n\n", LicenseAssets.Select(ReadAsset)));
            await new Dialogs(_context).MessageBox(
                _context.GetString(Resource.String.AboutShowLicenses), text, _context.GetString(Resource.String.OK));
        }
        catch (Exception ex)
        {
            AppLog.Swallowed(ex);
        }
    }

    private string ReadAsset(string name)
    {
        using var reader = new StreamReader(_context.Assets!.Open(name));
        return reader.ReadToEnd();
    }

    private void AddLibraryEntries(LinearLayout container)
    {
        var libraries = new List<LibraryInfo>
        {
            new(
                "Android Color Picker",
                "Piotr Adamus",
                "Apache License 2.0",
                "https://github.com/chiralcode/Android-Color-Picker"),
            new(
                ".NET for Android",
                ".NET Foundation",
                "MIT License",
                "https://github.com/dotnet/android"),
            new(
                "EmbedIO",
                "Unosquare, Mario A. Di Vece, Geovanni Perez",
                "MIT License",
                "https://github.com/unosquare/embedio"),
            new(
                "SWAN",
                "Unosquare, Mario A. Di Vece, Geovanni Perez",
                "MIT License",
                "https://github.com/unosquare/swan"),
            new(
                "Bing",
                "Microsoft",
                "",
                "https://www.bing.com"),
            new(
                "AndroidX Car App",
                "Android Open Source Project",
                "Apache License 2.0",
                "https://developer.android.com/jetpack/androidx/releases/car-app"),
            new(
                "CodeHollow.FeedReader",
                "Armin Reiter",
                "MIT License",
                "https://github.com/arminreiter/FeedReader"),
            new(
                "ExoPlayer (AndroidX Media3)",
                "Android Open Source Project",
                "Apache License 2.0",
                "https://github.com/androidx/media"),
            new(
                "FlexboxLayout",
                "Google",
                "Apache License 2.0",
                "https://github.com/google/flexbox-layout"),
            new(
                "Glide",
                "Bump Technologies",
                "BSD, MIT, Apache License 2.0",
                "https://github.com/bumptech/glide"),
#if !WITHOUT_GOOGLE
            new(
                "Google Maps Android Utility Library",
                "Google",
                "Apache License 2.0",
                "https://github.com/googlemaps/android-maps-utils"),
            new(
                "Google Maps SDK for Android",
                "Google",
                _context.GetString(Resource.String.AboutGoogleMapsTerms),
                "https://developers.google.com/maps/documentation/android-sdk"),
            new(
                "Google Places SDK for Android",
                "Google",
                _context.GetString(Resource.String.AboutGoogleMapsTerms),
                "https://developers.google.com/maps/documentation/places/android-sdk"),
#endif
            new(
                "Google Material Components",
                "Google",
                "Apache License 2.0",
                "https://github.com/material-components/material-components-android"),
            new(
                "Microsoft MAUI Essentials",
                "Microsoft",
                "MIT License",
                "https://github.com/dotnet/maui"),
            new(
                "Newtonsoft.Json",
                "James Newton-King",
                "MIT License",
                "https://github.com/JamesNK/Newtonsoft.Json"),
            new(
                "SpotifyAPI-NET",
                "Jonas Dellinger",
                "MIT License",
                "https://github.com/JohnnyCrazy/SpotifyAPI-NET"),
            new(
                "Tmds.MDns",
                "Tom Deseyn",
                "MIT License",
                "https://github.com/tmds/Tmds.MDns"),
            new(
                "WLED.NET",
                "Kevin Smith",
                "MIT License",
                "https://github.com/kevbite/WLED.NET"),
            new(
                "ZXing.Net",
                "Michael Jahn",
                "Apache License 2.0",
                "https://github.com/micjahn/ZXing.Net"),
            new(
                "ARD Audiothek",
                "ARD",
                "",
                "https://www.ardaudiothek.de"),
            new(
                "Nager.Date",
                "Nager",
                "",
                "https://date.nager.at"),
            new(
                "Free-TV / IPTV",
                "Free-TV Community",
                "Unlicense (Public Domain)",
                "https://github.com/Free-TV/IPTV"),
            new(
                "Leaflet",
                "Volodymyr Agafonkin & Contributors",
                "BSD 2-Clause License",
                "https://leafletjs.com"),
            new(
                _context.GetString(Resource.String.AboutOpenStreetMapName),
                _context.GetString(Resource.String.AboutOpenStreetMapContributors),
                "ODbL 1.0, Tile Usage Policy",
                "https://www.openstreetmap.org/copyright"),
            new(
                "OSM Humanitarian Style",
                "Humanitarian OSM Team, OpenStreetMap France",
                _context.GetString(Resource.String.AboutOsmStyleLicense),
                "https://www.openstreetmap.fr"),
            new(
                "OpenTopoMap (Terrain)",
                "OpenTopoMap",
                "CC-BY-SA 3.0",
                "https://opentopomap.org"),
            new(
                _context.GetString(Resource.String.AboutOverpassName),
                _context.GetString(Resource.String.AboutOverpassContributors),
                _context.GetString(Resource.String.AboutOverpassLicense),
                "https://overpass-api.de"),
            new(
                _context.GetString(Resource.String.AboutNominatimName),
                "OpenStreetMap Foundation",
                _context.GetString(Resource.String.AboutNominatimLicense),
                "https://nominatim.org"),
            new(
                "OSRM / Valhalla (Routing)",
                "Project OSRM / Valhalla Contributors",
                "BSD 2-Clause / MIT License",
                "https://project-osrm.org"),
            new(
                _context.GetString(Resource.String.AboutTransitousName),
                "Transitous Community",
                _context.GetString(Resource.String.AboutTransitousLicense),
                "https://transitous.org"),
            new(
                _context.GetString(Resource.String.AboutHereName),
                "HERE Global B.V.",
                _context.GetString(Resource.String.AboutHereTerms),
                "https://www.here.com/terms"),
            new(
                "Pexels",
                "Pexels",
                _context.GetString(Resource.String.AboutPexelsTerms),
                "https://www.pexels.com/terms-of-service"),
            new(
                "radio-browser.info",
                "radio-browser.info Community",
                _context.GetString(Resource.String.AboutRadioBrowserLicense),
                "https://www.radio-browser.info"),
            new(
                _context.GetString(Resource.String.AboutOpenMeteoName),
                "Open-Meteo.com",
                _context.GetString(Resource.String.AboutOpenMeteoLicense),
                "https://open-meteo.com"),
        };

        libraries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));

        var inflater = LayoutInflater.From(_context);

        foreach (var lib in libraries)
        {
            var itemView = inflater?.Inflate(Resource.Layout.AboutDialogLibraryItem, container, false);
            if (itemView is null) continue;

            if (itemView.FindViewById<TextView>(Resource.Id.textViewLibraryName) is { } nameView)
                nameView.Text = lib.Name;

            if (itemView.FindViewById<TextView>(Resource.Id.textViewLibraryAuthor) is { } authorView)
                authorView.Text = lib.Author;

            if (itemView.FindViewById<TextView>(Resource.Id.textViewLibraryLicense) is { } licenseView)
            {
                if (!string.IsNullOrEmpty(lib.License))
                    licenseView.Text = string.Format(_context.GetString(Resource.String.AboutLicense), lib.License);
                else
                    licenseView.Visibility = ViewStates.Gone;
            }

            if (itemView.FindViewById<TextView>(Resource.Id.textViewLibraryUrl) is { } urlView)
                urlView.Text = lib.Url;

            container.AddView(itemView);
        }
    }

    private static readonly (string Name, string Author, string License, string Url)[] FontItems =
    [
        ("Akaya Kanadaka",        "Vaishnavi Murthy",             "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Akaya+Kanadaka"),
        ("Aldrich",               "Matthew Desmond",              "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Aldrich"),
        ("Andika",                "SIL International",            "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Andika"),
        ("Anuphan",               "Cadson Demak",                 "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Anuphan"),
        ("Bonbon",                "Ksenia Erulevich",             "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Bonbon"),
        ("Brawler",               "Cyreal",                       "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Brawler"),
        ("Carme",                 "Santiago Orozco",              "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Carme"),
        ("Caveat",                "Impallari Type",               "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Caveat"),
        ("Cutive Mono",           "Vernon Adams",                 "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Cutive+Mono"),
        ("Dekko",                 "Sorkin Type",                  "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Dekko"),
        ("Didact Gothic",         "Daniel Johnson, Huerta Tipográfica", "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Didact+Gothic"),
        ("Frank Ruhl Libre",      "Yanek Iontef",                 "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Frank+Ruhl+Libre"),
        ("Griffy",                "Neapolitan",                   "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Griffy"),
        ("Gruppo",                "Vernon Adams",                 "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Gruppo"),
        ("Inconsolata",           "Raph Levien",                  "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Inconsolata"),
        ("Indie Flower",          "Kimberly Geswein",             "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Indie+Flower"),
        ("Kumbh Sans",            "Saurabh Sharma",               "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Kumbh+Sans"),
        ("Lexend Exa",            "Thomas Jockin, Bonnie Shaver-Troup", "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Lexend+Exa"),
        ("Lora",                  "Cyreal",                       "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Lora"),
        ("Merriweather",          "Sorkin Type",                  "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Merriweather"),
        ("Montserrat",            "Julieta Ulanovsky",            "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Montserrat"),
        ("Montserrat Alternates", "Julieta Ulanovsky",            "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Montserrat+Alternates"),
        ("Nanum Gothic",          "Sandoll Communication, NAVER", "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Nanum+Gothic"),
        ("Nanum Pen Script",      "Sandoll Communication, NAVER", "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Nanum+Pen+Script"),
        ("Pavanam",               "Tharique Azeez",               "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Pavanam"),
        ("Playfair Display",      "Claus Eggers Sørensen",        "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Playfair+Display"),
        ("Poiret One",            "Denis Masharov",               "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Poiret+One"),
        ("Quicksand",             "Andrew Paglinawan",            "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Quicksand"),
        ("Roboto",                "Christian Robertson, Google",  "Apache License 2.0",        "https://fonts.google.com/specimen/Roboto"),
        ("Ruge Boogie",           "Robert Leuschke",              "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Ruge+Boogie"),
        ("Snippet",               "Gesine Todt",                  "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Snippet"),
        ("Sofia Sans Condensed",  "Lettersoup, Botio Nikoltchev", "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Sofia+Sans+Condensed"),
        ("Special Elite",         "Astigmatic",                   "Apache License 2.0",        "https://fonts.google.com/specimen/Special+Elite"),
        ("Work Sans",             "Wei Huang",                    "SIL Open Font License 1.1", "https://fonts.google.com/specimen/Work+Sans"),
    ];

    private void AddFontEntries(LinearLayout container)
    {
        var inflater = LayoutInflater.From(_context);

        foreach (var (name, author, license, url) in FontItems)
        {
            var itemView = inflater?.Inflate(Resource.Layout.AboutDialogLibraryItem, container, false);
            if (itemView is null) continue;

            if (itemView.FindViewById<TextView>(Resource.Id.textViewLibraryName) is { } nameView)
                nameView.Text = name;

            if (itemView.FindViewById<TextView>(Resource.Id.textViewLibraryAuthor) is { } authorView)
                authorView.Text = author;

            if (itemView.FindViewById<TextView>(Resource.Id.textViewLibraryLicense) is { } licenseView)
                licenseView.Text = string.Format(_context.GetString(Resource.String.AboutLicense), license);

            if (itemView.FindViewById<TextView>(Resource.Id.textViewLibraryUrl) is { } urlView)
                urlView.Text = url;

            container.AddView(itemView);
        }
    }

    private sealed record LibraryInfo(string Name, string Author, string? License = null, string? Url = null);
}
