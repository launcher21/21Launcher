namespace Launcher21
{
    public class WebPage
    {
        public WebPage()
        {
            Title = string.Empty;
            PageURL = string.Empty;
        }
        public WebPage(string title, string pageurl)
        {
            Title = title ?? string.Empty;
            PageURL = pageurl ?? string.Empty;
        }

        public string Title { get; set; }
        public string PageURL { get; set; }
    }

    public class WebAlbum
    {
        public event EventHandler<bool>? LoadFinished;

        private static SimpleStorage? mySettings;
        private List<WebPage>? listItems;

        public WebAlbum() { }

        public WebAlbum(int settingsID)
        {
            listItems = new List<WebPage>();
            mySettings = new SimpleStorage("SettingsApplications" + settingsID);

            try
            {
                string dataString = mySettings.Get("WebSites", "");
                bool isInitilized = mySettings.Get("WebSitesInitilized", false);
                if (dataString != "" && isInitilized)
                {
                    var data = Newtonsoft.Json.JsonConvert.DeserializeObject<List<WebPage>>(dataString);
                    if (data is not null && data.Count > 0)
                    {
                        listItems.AddRange(data);
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Init(int settingsID)
        {
            try
            {
                if (listItems == null)
                {
                    listItems = new List<WebPage>();
                }
                mySettings = new SimpleStorage("SettingsApplications" + settingsID);
                _ = LoadData();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private async Task LoadData()
        {
            bool retval = false;
            try
            {
                await Task.Run(async() =>
                {
                    try
                    {
                        List<WebPage> newListItems = new List<WebPage>();
                        Task<List<WebPage>> task = WebSitesGet();
                        newListItems = await task;
                        if (newListItems.Count > 0 && listItems is not null)
                        {
                            listItems.Clear();
                            foreach (WebPage item in newListItems) { listItems.Add(item); }
                            retval = true;
                        }
                        LoadFinished?.Invoke(this, retval);
                    }
                    catch (Exception) { LoadFinished?.Invoke(this, retval); }
                });
            }
            catch (Exception) { LoadFinished?.Invoke(this, retval); }
        }

        public bool CheckWebSiteExists(string pageURL, bool showMessage = true)
        {
            try
            {
                if (listItems is null)
                    return false;

                bool found = false;
                foreach (WebPage curPage in listItems)
                {
                    if (curPage.PageURL == pageURL || curPage.PageURL + "/" == pageURL)
                    {
                        found = true;
                        break;
                    }
                }
                if (found & showMessage)
                {
                    var context = Android.App.Application.Context;
                    if (context?.Resources is not null)
                    {
                    Toast.MakeText(context, context.Resources.GetString(Resource.String.MsgWebsiteExists), ToastLength.Short)?.Show();
                    }
                }
                return found;
            }
            catch (Exception) { return false; }
        }

        public void AddWebSite(string pageTitle, string pageURL)
        {
            try
            {
                if (listItems is null)
                    return;

                bool found = false;
                foreach (WebPage curPage in listItems)
                {
                    if (curPage.PageURL == pageURL || curPage.PageURL + "/" == pageURL)
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    listItems.Add(new WebPage(pageTitle, pageURL));
                    WebSitesSave();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void RemoveWebSite(string pageURL)
        {
            try
            {
                if (listItems is null)
                    return;

                foreach (WebPage curPage in listItems)
                {
                    if (curPage.PageURL == pageURL)
                    {
                        listItems.Remove(curPage);
                        WebSitesSave();
                        break;
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static List<WebPage> GetDefaultWebSitesList()
        {
            return new List<WebPage>();
        }

        private static async Task<List<WebPage>> GetDefaultWebSites()
        {
            return GetDefaultWebSitesList();
        }

        private void WebSitesSave()
        {
            try
            {
                if (listItems is null || mySettings is null)
                    return;

                List<WebPage> dataFeeds;
                if (listItems.Count > 0)
                {
                    dataFeeds = listItems;
                }
                else
                {
                    dataFeeds = GetDefaultWebSitesList();
                }
                mySettings.Put("WebSites", Newtonsoft.Json.JsonConvert.SerializeObject(dataFeeds));
                mySettings.Put("WebSitesInitilized", true);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async Task WebSitesSaveAsync()
        {
            try
            {
                await Task.Run(async() =>
                {
                    try
                    {
                        if (listItems is null || mySettings is null)
                            return;

                        List<WebPage> dataFeeds;
                        if (listItems.Count > 0)
                        {
                            dataFeeds = listItems;
                        }
                        else
                        {
                            dataFeeds = GetDefaultWebSitesList();
                        }
                        mySettings.Put("WebSites", Newtonsoft.Json.JsonConvert.SerializeObject(dataFeeds));
                        mySettings.Put("WebSitesInitilized", true);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private static async Task<List<WebPage>> WebSitesGet()
        {
            try
            {
                if (mySettings is null)
                    return await GetDefaultWebSites();

                List<WebPage>? dataSources;
                string dataString = mySettings.Get("WebSites", "");
                bool isInitilized = mySettings.Get("WebSitesInitilized", false);
                if (dataString != "" && isInitilized) 
                { 
                    dataSources = Newtonsoft.Json.JsonConvert.DeserializeObject<List<WebPage>>(dataString); 
                }
                else
                {
                    dataSources = await GetDefaultWebSites();
                }
                return dataSources ?? await GetDefaultWebSites();
            }
            catch (Exception) { return await GetDefaultWebSites(); }
        }

        public int ItemsCount
        {
            get { try { return listItems?.Count ?? 0; } catch (Exception) { return 0; } }
        }

        public WebPage? this[int i]
        {
            get { try { return listItems?[i]; } catch (Exception) { return null; } }
        }

    }

}