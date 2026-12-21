using Android.Content;
using Android.Transitions;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Launcher21.Models.Apps;
using static Launcher21.AppDimension;

namespace Launcher21
{
    public class ApplicationSettingsDialog
    {
        public event EventHandler<SettingResult>? Closed;
        public event EventHandler<int>? RemoveRequest;

        private readonly SimpleStorage mySettings;
        private readonly int myModuleID;
        private Android.App.Dialog popupDialog = null!;
        private bool isDirty = false;
        private readonly Context myContext;


        public ApplicationSettingsDialog(Context context, int moduleID)
        {
            myContext = context;
            myModuleID = moduleID;
            mySettings = new SimpleStorage($"SettingsApplications{myModuleID}");
        }

        public void ShowDialog()
        {
            System.Drawing.Size myPopUpSize = AppLayout.AppSize!.PopUpWindowGetSize();

            popupDialog = new Android.App.Dialog(myContext);
            popupDialog.SetContentView(Resource.Layout.SettingsApplications);
            AppLayout.SetPopUpLayout(popupDialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
            popupDialog.DismissEvent += (s, e) => Closed?.Invoke(this, new SettingResult(myModuleID, isDirty));
            popupDialog.Show();

            AppLayout.AppLayoutApply(popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainSettingsApplications)!);
            popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsApplicationsHeader)!
                .SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);

            popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsApplicationsClose)!.Click += (s, e) => popupDialog.Dismiss();
            popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsApplicationsRemove)!.Click += RemoveClick;

            popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsAppsAppsHeader)!.Click += AppsExpandEvent;
            popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsAppsAppsCollapse)!.Click += AppsExpandEvent;

            popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsAppsWebSearchHeader)!.Click += WebSearchExpandEvent;
            popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsAppsWebSearchCollapse)!.Click += WebSearchExpandEvent;

            popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsAppsWebSitesHeader)!.Click += WebSitesExpandEvent;
            popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsAppsWebSitesCollapse)!.Click += WebSitesExpandEvent;

            InitSectionOrder();
            ApplicationsAppDisplayInit();
            ApplicationsAppDisplayItemsInit();
            ApplicationsAppsSortFavoritesFirstInit();
            ApplicationsAppItemsResizeInit();
            ApplicationsAppsCategorizeInit();
            ApplicationsAppsSearchResetInit();
            ApplicationsAppsInitResetButtons();
            ApplicationsWebSearchInit();
            ApplicationsWebSitesAddInit();
            ApplicationsWebSitesManageInit();
        }

        private async void RemoveClick(object? sender, EventArgs args)
        {
            var myDialogs = new Dialogs(myContext);
            string? myResponse = await myDialogs.QuestionBox(
                myContext.Resources!.GetString(Resource.String.SettingsModule),
                myContext.Resources!.GetString(Resource.String.ModuleRemoveQuestion),
                myContext.Resources!.GetString(Resource.String.Yes),
                myContext.Resources!.GetString(Resource.String.No),
                null!);

            if (myResponse?.Equals(Android.App.Application.Context.Resources!.GetString(Resource.String.Yes), StringComparison.OrdinalIgnoreCase) == true)
            {
                RemoveRequest?.Invoke(this, myModuleID);
                popupDialog.Dismiss();
            }
        }

        private void InitSectionOrder()
        {
            new SettingsSectionOrder(popupDialog, mySettings,
            [
                new(1, Resource.Id.constraintLayoutSettingsAppsAppsHeader, Resource.Id.linearLayoutSettingsAppsAppsExpandable,
                    Resource.Id.imageButtonSettingsAppsAppsUp, Resource.Id.imageButtonSettingsAppsAppsDown,
                    Resource.Id.imageButtonSettingsAppsAppsVisible, "ApplicationApps"),
                new(2, Resource.Id.constraintLayoutSettingsAppsWebSearchHeader, Resource.Id.linearLayoutSettingsAppsWebSearchExpandable,
                    Resource.Id.imageButtonSettingsAppsWebSearchUp, Resource.Id.imageButtonSettingsAppsWebSearchDown,
                    Resource.Id.imageButtonSettingsAppsWebSearchVisible, "ApplicationWebSearch"),
                new(3, Resource.Id.constraintLayoutSettingsAppsWebSitesHeader, Resource.Id.linearLayoutSettingsAppsWebSitesExpandable,
                    Resource.Id.imageButtonSettingsAppsWebSitesUp, Resource.Id.imageButtonSettingsAppsWebSitesDown,
                    Resource.Id.imageButtonSettingsAppsWebSitesVisible, "ApplicationWebSites")
            ], "1,2,3", () => isDirty = true).Init();
        }

        private void AppsExpandEvent(object? sender, EventArgs args) => ToggleExpandable(
            popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsAppsAppsExpandable)!,
            popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsAppsAppsCollapse)!);

        private void WebSearchExpandEvent(object? sender, EventArgs args) => ToggleExpandable(
            popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsAppsWebSearchExpandable)!,
            popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsAppsWebSearchCollapse)!);

        private void WebSitesExpandEvent(object? sender, EventArgs args) => ToggleExpandable(
            popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsAppsWebSitesExpandable)!,
            popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsAppsWebSitesCollapse)!);

        private static void ToggleExpandable(LinearLayout collapseView, ImageButton collapseBtn)
        {
            TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
            if (collapseView.Visibility == ViewStates.Visible)
            {
                collapseView.Visibility = ViewStates.Gone;
                collapseBtn?.Animate()?.Rotation(180f)?.SetDuration(500)?.Start();
            }
            else
            {
                collapseView.Visibility = ViewStates.Visible;
                collapseBtn?.Animate()?.Rotation(0f)?.SetDuration(500)?.Start();
            }
        }






        private void ApplicationsAppDisplayInit()
        {
            int mySort = mySettings.Get("ApplicationAppsSort", 2); //0=alphabetical, 1=Usage, 2=user defined
            var myGroup = popupDialog.FindViewById<RadioGroup>(Resource.Id.AppsDisplayOptionGroup)!;
            switch (mySort)
            {
                case 0: myGroup.Check(Resource.Id.AppsDisplayOption1); break;
                case 1: myGroup.Check(Resource.Id.AppsDisplayOption2); break;
                default: myGroup.Check(Resource.Id.AppsDisplayOption3); break;
            }
            myGroup.CheckedChange -= ApplicationsAppDisplayChanged;
            myGroup.CheckedChange += ApplicationsAppDisplayChanged;
        }

        private void ApplicationsAppDisplayChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
        {
            switch (e.CheckedId)
            {
                case Resource.Id.AppsDisplayOption1: mySettings.Put("ApplicationAppsSort", 0); break;
                case Resource.Id.AppsDisplayOption2: mySettings.Put("ApplicationAppsSort", 1); break;
                case Resource.Id.AppsDisplayOption3: mySettings.Put("ApplicationAppsSort", 2); break;
            }
            UpdateSummaries();
            isDirty = true;
        }
        private void ApplicationsAppsSortFavoritesFirstInit()
        {
            var checkBox = popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxAppsSortFavoritesFirst);
            if (checkBox is null)
                return;

            checkBox.Checked = mySettings.Get("ApplicationAppsOrderFavoritesFirst", true);
            checkBox.CheckedChange -= ApplicationsAppsSortFavoritesFirstChanged;
            checkBox.CheckedChange += ApplicationsAppsSortFavoritesFirstChanged;
        }
        private void ApplicationsAppsSortFavoritesFirstChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
        {
            mySettings.Put("ApplicationAppsOrderFavoritesFirst", e.IsChecked);
            isDirty = true;
        }

        private void ApplicationsAppDisplayItemsInit()
        {
            int mySize = mySettings.Get("ApplicationAppsCardsItemSize", 3);
            var mySeekShort = popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarAppsItems);
            if (mySeekShort is null || myContext.Resources is null)
                return;

            mySeekShort.Progress = mySize;
            string myLabel = mySize switch
            {
                1 => myContext.Resources.GetString(Resource.String.VerySmall),
                2 => myContext.Resources.GetString(Resource.String.Small),
                3 => myContext.Resources.GetString(Resource.String.Medium),
                4 => myContext.Resources.GetString(Resource.String.Large),
                5 => myContext.Resources.GetString(Resource.String.VeryLarge),
                _ => myContext.Resources.GetString(Resource.String.Medium)
            };
            var textView = popupDialog.FindViewById<TextView>(Resource.Id.textViewAppsItems);
            if (textView is not null)
                textView.Text = myLabel;
            mySeekShort.ProgressChanged -= ApplicationsAppDisplayItemsChanged;
            mySeekShort.ProgressChanged += ApplicationsAppDisplayItemsChanged;
        }

        private void ApplicationsAppDisplayItemsChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
        {
            if (myContext.Resources is null)
                return;

            int mySize = e.Progress;
            mySettings.Put("ApplicationAppsCardsItemSize", mySize);
            string myLabel = mySize switch
            {
                1 => myContext.Resources.GetString(Resource.String.VerySmall),
                2 => myContext.Resources.GetString(Resource.String.Small),
                3 => myContext.Resources.GetString(Resource.String.Medium),
                4 => myContext.Resources.GetString(Resource.String.Large),
                5 => myContext.Resources.GetString(Resource.String.VeryLarge),
                _ => myContext.Resources.GetString(Resource.String.Medium)
            };
            var textView = popupDialog.FindViewById<TextView>(Resource.Id.textViewAppsItems);
            if (textView is not null)
                textView.Text = myLabel;
            isDirty = true;
        }

        private void ApplicationsAppItemsResizeInit()
        {
            var checkBox = popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxAppsItemsResize);
            if (checkBox is null)
                return;

            checkBox.Checked = mySettings.Get("ApplicationAppsCardsItemsResize", false);
            checkBox.CheckedChange -= ApplicationsAppItemsResizeChanged;
            checkBox.CheckedChange += ApplicationsAppItemsResizeChanged;
        }
        private void ApplicationsAppItemsResizeChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
        {
            mySettings.Put("ApplicationAppsCardsItemsResize", e.IsChecked);
            isDirty = true;
        }

        private void ApplicationsAppsCategorizeInit()
        {
            var checkBox = popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxAppsCategorize);
            if (checkBox is null)
                return;

            checkBox.Checked = mySettings.Get("ApplicationAppsShowCategories", true);
            checkBox.CheckedChange -= ApplicationsAppsCategorizeChanged;
            checkBox.CheckedChange += ApplicationsAppsCategorizeChanged;
            UpdateSummaries();
        }
        private void ApplicationsAppsCategorizeChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
        {
            mySettings.Put("ApplicationAppsShowCategories", e.IsChecked);
            UpdateSummaries();
            isDirty = true;
        }
        private void ApplicationsAppsSearchResetInit()
        {
            var checkBox = popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxAppsResetSearch);
            if (checkBox is null)
                return;

            checkBox.Checked = mySettings.Get("ApplicationAppsResetSearchOnAppStart", true);
            checkBox.CheckedChange -= ApplicationsAppsSearchResetChanged;
            checkBox.CheckedChange += ApplicationsAppsSearchResetChanged;
        }
        private void ApplicationsAppsSearchResetChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
        {
            mySettings.Put("ApplicationAppsResetSearchOnAppStart", e.IsChecked);
            isDirty = true;
        }
        private void UpdateSummaries()
        {
            try
            {
                var res = myContext.Resources;
                if (res is null)
                    return;

                string Yes(bool v) => res.GetString(v ? Resource.String.On : Resource.String.Off) ?? string.Empty;
                string sort = mySettings.Get("ApplicationAppsSort", 2) switch
                {
                    0 => res.GetString(Resource.String.SortAlphabatical),
                    1 => res.GetString(Resource.String.SortByUsage),
                    _ => res.GetString(Resource.String.SortByUser)
                } ?? string.Empty;
                string appsSummary = $"{sort} · {res.GetString(Resource.String.SettingsAppsCategorize)}: {Yes(mySettings.Get("ApplicationAppsShowCategories", true))}";
                string engine = mySettings.Get("ApplicationWebSearchEngine", "duckduck") switch
                {
                    "google" => res.GetString(Resource.String.WebSearchGoogle),
                    "bing" => res.GetString(Resource.String.WebSearchBing),
                    _ => res.GetString(Resource.String.WebSearchDuckDuckGo)
                } ?? string.Empty;

                SetSummary(Resource.Id.textViewSettingsAppsAppsSummary, appsSummary);
                SetSummary(Resource.Id.textViewSettingsAppsWebSearchSummary, engine);
                SetSummary(Resource.Id.textViewSettingsAppsWebSitesSummary, res.GetString(Resource.String.SettingsAppsWebSitesSummary) ?? string.Empty);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetSummary(int id, string text)
        {
            if (popupDialog.FindViewById<TextView>(id) is not { } tv)
                return;
            tv.Text = text;
            if (AppLayout.AppStyle is not null)
                tv.SetTextColor(AppLayout.AppStyle.ColorSubText);
        }

        private void ApplicationsAppsInitResetButtons()
        {
            popupDialog.FindViewById<Button>(Resource.Id.buttonAppsResetUsage)?.Click += (s, e) => { DataPoolApps.CallsReset(); isDirty = true; SettingsFeedback.ResetDone(s, e); };
            popupDialog.FindViewById<Button>(Resource.Id.buttonAppsResetSorting)?.Click += (s, e) => { DataPoolApps.SortOrderReset(); isDirty = true; SettingsFeedback.ResetDone(s, e); };
            popupDialog.FindViewById<Button>(Resource.Id.buttonAppsResetCategories)?.Click += AppsCategoriesReset;
            popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsDialogFooterClose)?.Click += (_, _) => popupDialog.Dismiss();
            popupDialog.FindViewById<Button>(Resource.Id.buttonAppsRestoreDefaults)?.Click += (s, e) =>
            {
                mySettings.Put("ApplicationAppsSort", 2);
                mySettings.Put("ApplicationAppsOrderFavoritesFirst", true);
                mySettings.Put("ApplicationAppsCardsItemSize", 3);
                mySettings.Put("ApplicationAppsCardsItemsResize", false);
                mySettings.Put("ApplicationAppsShowCategories", true);
                mySettings.Put("ApplicationAppsResetSearchOnAppStart", true);
                ApplicationsAppDisplayInit();
                ApplicationsAppDisplayItemsInit();
                ApplicationsAppsSortFavoritesFirstInit();
                ApplicationsAppItemsResizeInit();
                ApplicationsAppsCategorizeInit();
                ApplicationsAppsSearchResetInit();
                isDirty = true;
                SettingsFeedback.DefaultsRestored(s, e);
            };
        }

        private async void AppsCategoriesReset(object? sender, EventArgs args)
        {
            try
            {
                if (sender is View view)
                    AppLayout.AnimateClickedView(view);
                var res = myContext.Resources;
                if (res is null)
                    return;

                int result = await DataPoolApps.CheckAppsStillAvailableAndCategories(true);
                if (result == 0)
                {
                    Toast.MakeText(myContext, res.GetString(Resource.String.SettingsAppCategoriesResetMessage), ToastLength.Long)?.Show();
                    isDirty = true;
                }
                else if (result == 1)
                {
                    Toast.MakeText(myContext, res.GetString(Resource.String.AppsCleanUpMesssage), ToastLength.Long)?.Show();
                    await new Dialogs(myContext).MessageBox(res.GetString(Resource.String.Connectivity), res.GetString(Resource.String.AppGroupAutoReasignNoConnectionMsg), res.GetString(Resource.String.OK));
                    isDirty = true;
                }
                else if (result == -1)
                {
                    Toast.MakeText(myContext, res.GetString(Resource.String.ErrorOccurred), ToastLength.Long)?.Show();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ApplicationsWebSearchInit()
        {
            string myEngine = mySettings.Get("ApplicationWebSearchEngine", "duckduck");
            var myGroup = popupDialog.FindViewById<RadioGroup>(Resource.Id.WebSearchOptionGroup);
            if (myGroup is null)
                return;

            switch (myEngine)
            {
                case "bing": myGroup.Check(Resource.Id.WebSearchOption2); break;
                case "duckduck": myGroup.Check(Resource.Id.WebSearchOption3); break;
                default: myGroup.Check(Resource.Id.WebSearchOption1); break;
            }
            myGroup.CheckedChange -= ApplicationsAppWebSearchChanged;
            myGroup.CheckedChange += ApplicationsAppWebSearchChanged;
        }

        private void ApplicationsAppWebSearchChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
        {
            switch (e.CheckedId)
            {
                case Resource.Id.WebSearchOption1: mySettings.Put("ApplicationWebSearchEngine", "google"); break;
                case Resource.Id.WebSearchOption2: mySettings.Put("ApplicationWebSearchEngine", "bing"); break;
                case Resource.Id.WebSearchOption3: mySettings.Put("ApplicationWebSearchEngine", "duckduck"); break;
            }
            UpdateSummaries();
            isDirty = true;
        }

        private void ApplicationsWebSitesAddInit()
        {
            popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsAppsAddWebSite)?.Click += ButtonAddWebSiteClick;
        }

        private async void ButtonAddWebSiteClick(object? sender, EventArgs args)
        {
            try
            {
                var dialogs = new Dialogs(myContext);
                string okText = myContext.Resources?.GetString(Resource.String.OK) ?? "OK";
                string cancelText = myContext.Resources?.GetString(Resource.String.Cancel) ?? "Abbrechen";

                string? url = await dialogs.InputBox(
                    myContext.Resources?.GetString(Resource.String.WebsiteAddMessage) ?? "Website hinzuf\u00FCgen",
                    myContext.Resources?.GetString(Resource.String.MsgWebsiteURL) ?? "Bitte gib die URL der Website an.",
                    "https://",
                    okText,
                    cancelText,
                    "https://...");

                if (string.IsNullOrWhiteSpace(url) || url == "https://")
                    return;

                var webAlbum = new WebAlbum(myModuleID);
                if (webAlbum.CheckWebSiteExists(url))
                    return;

                string? title = await dialogs.InputBox(
                    myContext.Resources?.GetString(Resource.String.WebsiteAddMessage) ?? "Website hinzuf\u00FCgen",
                    myContext.Resources?.GetString(Resource.String.MsgWebsiteName) ?? "Bitte gib einen Namen an.",
                    "",
                    okText,
                    cancelText);

                if (string.IsNullOrEmpty(title))
                    return;

                webAlbum.AddWebSite(title, url);
                isDirty = true;
                Toast.MakeText(myContext, myContext.Resources?.GetString(Resource.String.WebsiteAdded) ?? "Website wurde hinzugef\u00FCgt.", ToastLength.Short)?.Show();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ApplicationsWebSitesManageInit()
        {
            popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsAppsManageWebSites)?.Click += ButtonManageWebSitesClick;
        }

        private void ButtonManageWebSitesClick(object? sender, EventArgs args)
        {
            try
            {
                var webAlbum = new WebAlbum(myModuleID);

                if (webAlbum.ItemsCount == 0)
                {
                    var dialogs = new Dialogs(myContext);
                    _ = dialogs.MessageBox(
                        myContext.Resources?.GetString(Resource.String.Websites) ?? "Websites",
                        myContext.Resources?.GetString(Resource.String.WebsitesNone) ?? "Keine Websites vorhanden.",
                        myContext.Resources?.GetString(Resource.String.OK) ?? "OK");
                    return;
                }

                ShowManageWebSitesDialog(webAlbum);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ShowManageWebSitesDialog(WebAlbum webAlbum)
        {
            try
            {
                var dialog = new Android.App.Dialog(myContext);
                dialog.SetContentView(Resource.Layout.WebsitesSavedDialog);
                AppLayout.SetPopUpLayout(dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);

                var mainLayout = dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainWebsitesSaved);
                if (mainLayout is not null)
                    AppLayout.AppLayoutApply(mainLayout);

                var headerLayout = dialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutWebsitesSavedHeader);
                if (headerLayout is not null && AppLayout.AppStyle is not null)
                    headerLayout.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);

                dialog.FindViewById<ImageButton>(Resource.Id.imageButtonWebsitesSavedClose)?.Click += (s, e) => dialog.Dismiss();

                var countText = dialog.FindViewById<TextView>(Resource.Id.textViewWebsitesSavedCount);
                if (countText is not null)
                    countText.Text = string.Format(Android.App.Application.Context.GetString(Resource.String.WebsiteCount), webAlbum.ItemsCount);

                var websiteListLayout = dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutWebsitesList);

                var deleteAllButton = dialog.FindViewById<ImageButton>(Resource.Id.imageButtonWebsitesSavedDeleteAll);
                if (deleteAllButton is not null)
                {
                    deleteAllButton.Click += async (s, e) =>
                    {
                        await DeleteAllWebSites(webAlbum, dialog, websiteListLayout, countText);
                    };
                }

                if (websiteListLayout is not null)
                    PopulateWebSiteList(websiteListLayout, webAlbum, dialog, countText);

                dialog.Show();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void PopulateWebSiteList(LinearLayout listLayout, WebAlbum webAlbum, Android.App.Dialog dialog, TextView? countText)
        {
            for (int i = 0; i < webAlbum.ItemsCount; i++)
            {
                var webSite = webAlbum[i];
                if (webSite is null) continue;

                var rowLayout = new LinearLayout(myContext)
                {
                    Orientation = Orientation.Horizontal,
                    LayoutParameters = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent,
                        ViewGroup.LayoutParams.WrapContent)
                    {
                        TopMargin = AppLayout.DpToPixel(6),
                        BottomMargin = AppLayout.DpToPixel(6)
                    }
                };
                rowLayout.SetGravity(GravityFlags.CenterVertical);
                rowLayout.SetPadding(AppLayout.DpToPixel(10), 0, 0, 0);

                var textLayout = new LinearLayout(myContext)
                {
                    Orientation = Orientation.Vertical,
                    LayoutParameters = new LinearLayout.LayoutParams(
                        0, ViewGroup.LayoutParams.WrapContent, 1f)
                };

                var titleText = new TextView(myContext)
                {
                    Text = webSite.Title,
                    LayoutParameters = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                };
                if (AppLayout.AppStyle is not null)
                    titleText.SetTextColor(AppLayout.AppStyle.ColorText);
                titleText.SetMaxLines(1);
                titleText.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                titleText.TextSize = 14;
                titleText.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
                textLayout.AddView(titleText);

                var urlText = new TextView(myContext)
                {
                    Text = webSite.PageURL,
                    LayoutParameters = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                };
                if (AppLayout.AppStyle is not null)
                    urlText.SetTextColor(AppLayout.AppStyle.ColorSubText);
                urlText.SetMaxLines(1);
                urlText.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                urlText.TextSize = 11;
                textLayout.AddView(urlText);

                rowLayout.AddView(textLayout);

                var deleteButton = new ImageButton(myContext)
                {
                    LayoutParameters = new LinearLayout.LayoutParams(
                        AppLayout.DpToPixel(36), AppLayout.DpToPixel(36))
                };
                deleteButton.SetImageResource(Resource.Drawable.FABDelete);
                deleteButton.SetBackgroundColor(Android.Graphics.Color.Transparent);
                if (AppLayout.AppStyle is not null)
                    deleteButton.SetColorFilter(AppLayout.AppStyle.ColorText);
                deleteButton.SetPadding(AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6));

                string pageUrl = webSite.PageURL;
                var rowRef = rowLayout;

                deleteButton.Click += async (s, args) =>
                {
                    await DeleteWebSite(pageUrl, webAlbum, rowRef, listLayout, countText);
                };

                rowLayout.AddView(deleteButton);
                listLayout.AddView(rowLayout);

                var separator = new View(myContext)
                {
                    LayoutParameters = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent, AppLayout.DpToPixel(1))
                };
                if (AppLayout.AppStyle is not null)
                    separator.SetBackgroundColor(AppLayout.AppStyle.ColorAccent);
                listLayout.AddView(separator);
            }
        }

        private async Task DeleteWebSite(string pageUrl, WebAlbum webAlbum, View rowLayout, LinearLayout listLayout, TextView? countText)
        {
            try
            {
                var dialogs = new Dialogs(myContext);
                string yesText = myContext.Resources?.GetString(Resource.String.Yes) ?? "Ja";
                string noText = myContext.Resources?.GetString(Resource.String.No) ?? "Nein";

                string? response = await dialogs.QuestionBox(
                    myContext.Resources?.GetString(Resource.String.Websites) ?? "Websites",
                    myContext.Resources?.GetString(Resource.String.WebsiteRemoveQuestion) ?? "Website entfernen?",
                    yesText,
                    noText);

                if (response is not null && response.Equals(yesText, StringComparison.OrdinalIgnoreCase))
                {
                    webAlbum.RemoveWebSite(pageUrl);

                    // Remove row and its separator from UI
                    int rowIndex = listLayout.IndexOfChild(rowLayout);
                    if (rowIndex >= 0)
                    {
                        listLayout.RemoveViewAt(rowIndex); // row
                        if (rowIndex < listLayout.ChildCount)
                            listLayout.RemoveViewAt(rowIndex); // separator
                    }

                    if (countText is not null)
                        countText.Text = string.Format(Android.App.Application.Context.GetString(Resource.String.WebsiteCount), webAlbum.ItemsCount);

                    Toast.MakeText(myContext, myContext.Resources?.GetString(Resource.String.WebsiteDeleted) ?? "Website entfernt.", ToastLength.Short)?.Show();
                    isDirty = true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async Task DeleteAllWebSites(WebAlbum webAlbum, Android.App.Dialog dialog, LinearLayout? listLayout, TextView? countText)
        {
            try
            {
                if (webAlbum.ItemsCount == 0) return;

                var dialogs = new Dialogs(myContext);
                string yesText = myContext.Resources?.GetString(Resource.String.Yes) ?? "Ja";
                string noText = myContext.Resources?.GetString(Resource.String.No) ?? "Nein";

                string? response = await dialogs.QuestionBox(
                    myContext.Resources?.GetString(Resource.String.Websites) ?? "Websites",
                    myContext.Resources?.GetString(Resource.String.WebsitesDeleteAllQuestion) ?? "Alle Websites l\u00F6schen?",
                    yesText,
                    noText);

                if (response is not null && response.Equals(yesText, StringComparison.OrdinalIgnoreCase))
                {
                    mySettings.Delete("WebSites");
                    mySettings.Delete("WebSitesInitilized");

                    listLayout?.RemoveAllViews();
                    if (countText is not null)
                        countText.Text = string.Format(Android.App.Application.Context.GetString(Resource.String.WebsiteCount), 0);

                    isDirty = true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

            }
        }
