using CodeHollow.FeedReader;
using Microsoft.Maui.Networking;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Launcher21
{
    public sealed class NewsSource(string category, string sourcelink, string name = "")
    {
        public NewsSource() : this(string.Empty, string.Empty) { }

        public string Category { get; set; } = category;
        public string SourceLink { get; set; } = sourcelink;
        public string Name { get; set; } = name;
    }

    public sealed class News(
        int id, 
        string category, 
        string header, 
        string content, 
        string imagelink, 
        string link, 
        string source, 
        DateTime pubdate)
    {
        private static readonly FrozenSet<string> ValidCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "topnews", "politics", "economy", "panorama", "sport", "technology", "culture"
        }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

        public int NewsID { get; } = id;
        public string Category { get; } = ValidCategories.Contains(category) ? category.ToLowerInvariant() : "topnews";
        public string Header { get; } = header;
        public string Content { get; } = content;
        public string ImageLink { get; } = imagelink;
        public string Link { get; } = link;
        public string Source { get; } = source;
        public DateTime PubDate { get; } = pubdate;
    }

    public static partial class DataPoolNews
    {
        public static event EventHandler<DataPoolInitEventArgs>? InitFinished;
        private static readonly SemaphoreSlim InitSemaphore = new(1, 1);
        private static readonly Android.OS.Handler _mainHandler = new Android.OS.Handler(Android.OS.Looper.MainLooper!);
        private static readonly object _lockObject = new();
        
        [GeneratedRegex(@"\s+", RegexOptions.NonBacktracking)]
        internal static partial Regex WhitespaceRegex();
        
        [GeneratedRegex(@"<head.*?</head>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
        internal static partial Regex HeadTagRegex();
        
        [GeneratedRegex(@"<script.*?</script>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
        internal static partial Regex ScriptTagRegex();
        
        [GeneratedRegex(@"<[^>]*>", RegexOptions.NonBacktracking)]
        internal static partial Regex HtmlTagRegex();
        
        // ? Thread-Safe Properties mit backing fields
        private static DateTime _updateLastTime = DateTime.MinValue;
        private static bool _isInitialized;
        private static bool _isInitializing;
        
        public static DateTime UpdateLastTime
        {
            get { lock (_lockObject) { return _updateLastTime; } }
            private set { lock (_lockObject) { _updateLastTime = value; } }
        }
        
        public static bool IsInitialized
        {
            get { lock (_lockObject) { return _isInitialized; } }
            private set { lock (_lockObject) { _isInitialized = value; } }
        }
        
        public static IReadOnlyList<News> NewsInfos => _newsInfos;
        private static List<News> _newsInfos = [];
        
        private static int _isBlocked;
        private const int UpdateIntervalMin = 1;
        private const int UpdateIntervalMax = 5;
        private static DateTime _updateLastTry = DateTime.MinValue;
        private static bool _isDataChanged;
        private const int PoolID = 4;

        // HTML Entity replacements
        private static readonly FrozenDictionary<string, string> HtmlEntities = new Dictionary<string, string>
        {
            ["&nbsp;"] = " ",
            ["&amp;"] = "&",
            ["&quot;"] = "\"",
            ["&lt;"] = "<",
            ["&gt;"] = ">",
            ["&reg;"] = "\u00AE",   // - registered trademark
            ["&copy;"] = "\u00A9",  // - copyright
            ["&bull;"] = "\u2022",  // - bullet
            ["&trade;"] = "\u2122", // - trademark
            ["&#39;"] = "'"
        }.ToFrozenDictionary();

        /// <summary>
        /// Clears all cached news so the next <see cref="Init"/> call
        /// fetches fresh feeds (e.g. after a country change).
        /// </summary>
        public static void Invalidate()
        {
            lock (_lockObject)
            {
                _newsInfos.Clear();
                _isInitialized = false;
                _isInitializing = false;
                _updateLastTime = DateTime.MinValue;
                _updateLastTry = DateTime.MinValue;
            }
        }

        public static async Task Init(bool forceInit = false)
        {
            if (!await InitSemaphore.WaitAsync(0))
                return;

            try
            {
                // ? Thread-Safe: Initialize if needed
                lock (_lockObject)
                {
                    if (_newsInfos.Count == 0)
                    {
                        _isInitialized = false;
                        _isInitializing = false;
                        Interlocked.Exchange(ref _isBlocked, 0);
                        _updateLastTime = DateTime.MinValue;
                        _updateLastTry = DateTime.MinValue;
                    }
                }

                // ? Thread-Safe: Check if already initializing
                bool isInitializing;
                lock (_lockObject)
                {
                    isInitializing = _isInitializing;
                }
                
                if (isInitializing)
                    return;

                lock (_lockObject)
                {
                    _isInitializing = true;
                }

                var now = DateTime.Now;

                // ? Thread-Safe: Read state under lock
                bool isInitialized;
                DateTime updateLastTry;
                DateTime updateLastTime;
                lock (_lockObject)
                {
                    isInitialized = _isInitialized;
                    updateLastTry = _updateLastTry;
                    updateLastTime = _updateLastTime;
                }

                // ? FIX: Improved update logic (same as Weather)
                // 1. Always update if not initialized
                // 2. Update if more than 1 hour since LAST SUCCESSFUL update
                // 3. Allow forced updates with cooldown (prevent spam)
                // FIX: Use _updateLastTry for cooldown ("when did we last check?"),
                // not _updateLastTime ("when did data last change?").
                // _updateLastTime only advances on actual data changes now.
                var hoursSinceLastTry = (now - updateLastTry).TotalHours;
                var minutesSinceLastTry = (now - updateLastTry).TotalMinutes;

                bool shouldUpdate = !isInitialized ||
                                 hoursSinceLastTry >= UpdateIntervalMin ||
                                 (forceInit && minutesSinceLastTry >= UpdateIntervalMax);


                if (shouldUpdate && Connectivity.NetworkAccess == NetworkAccess.Internet)
                {
                    // Thread-Safe: Set _updateLastTry
                    lock (_lockObject)
                    {
                        _updateLastTry = now;
                    }

                    await NewsReadRSSFeeds();
                }

                InitDone();
            }
            catch
            {
                InitDone();
            }
            finally
            {
                InitSemaphore.Release();
            }
        }

        private static void InitDone()
        {
            try
            {
                bool initResult;
                bool dataChanged;
                DateTime lastUpdate;
                
                // ? Thread-Safe: Read all state under ONE lock
                lock (_lockObject)
                {
                    _isInitializing = false;
                    _isInitialized = _newsInfos.Count > 0;
                    initResult = _isInitialized;
                    dataChanged = _isDataChanged;
                    lastUpdate = _updateLastTime;
                    _isDataChanged = false;
                }
                
                // Invoke on UI thread
                _mainHandler.Post(() =>
                {
                    try
                    {
                        InitFinished?.Invoke(Android.App.Application.Context, 
                            new DataPoolInitEventArgs(PoolID, "news", initResult, dataChanged, lastUpdate));
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static async Task NewsReadRSSFeeds()
        {
            try
            {
                var newsFeeds = GetNewsFeeds();
                var tempNewsList = new ConcurrentBag<News>();
                
                await Parallel.ForEachAsync(
                    newsFeeds.Select((feed, index) => (feed, idOffset: index * 1000)),
                    new ParallelOptions { MaxDegreeOfParallelism = 4 },
                    async (item, cancellationToken) =>
                    {
                        var news = await NewsReadRSSFeed(item.feed, item.idOffset);
                        foreach (var newsItem in news)
                            tempNewsList.Add(newsItem);
                    });

                if (tempNewsList.Count > 0)
                {
                    Interlocked.Exchange(ref _isBlocked, 1);
                    
                    var newsList = tempNewsList
                        .DistinctBy(n => (n.Header, n.PubDate))
                        .OrderByDescending(n => n.PubDate)
                        .ToList();

                    // ?? KRITISCH: Atomare List-Ersetzung unter EINEM Lock!
                    lock (_lockObject)
                    {
                        _isDataChanged = IsDataChanged(_newsInfos, newsList);

                        _newsInfos.Clear();
                        _newsInfos.AddRange(newsList);

                        // FIX: _updateLastTime nur bei tatsächlicher Datenänderung aktualisieren.
                        // Vorher wurde DateTime.Now IMMER gesetzt, was dazu führte, dass
                        // InfoNews.DataPoolUpdated und SetVisibleToUser fälschlicherweise
                        // einen Daten-Reload auslösten (args.LastUpdate > _updateLastTime),
                        // obwohl sich nichts geändert hat.
                        if (_isDataChanged)
                        {
                            _updateLastTime = DateTime.Now;
                        }
                    }
                    
                    Interlocked.Exchange(ref _isBlocked, 0);
                }
            }
            catch
            {
                Interlocked.Exchange(ref _isBlocked, 0);
            }
        }

        private static bool IsDataChanged(List<News> oldList, List<News> newList)
        {
            try
            {
                if (oldList.Count != newList.Count) 
                    return true;

                var oldSpan = CollectionsMarshal.AsSpan(oldList);
                var newSpan = CollectionsMarshal.AsSpan(newList);
                
                for (int i = 0; i < oldSpan.Length; i++)
                {
                    if (!string.Equals(oldSpan[i].Header, newSpan[i].Header, StringComparison.Ordinal) 
                        || oldSpan[i].PubDate != newSpan[i].PubDate)
                    {
                        return true;
                    }
                }
                
                return false;
            }
            catch { return true; }
        }

        private static async Task<List<News>> NewsReadRSSFeed(NewsSource newsSource, int idOffset)
        {
            var curNewsList = new List<News>();
            
            try
            {
                var feedContent = await FeedReader.ReadAsync(newsSource.SourceLink);
                if (feedContent is null) 
                    return curNewsList;

                // Use curated name from newssources.json; fall back to RSS feed title
                if (string.IsNullOrWhiteSpace(newsSource.Name) && !string.IsNullOrWhiteSpace(feedContent.Title))
                    newsSource.Name = feedContent.Title;

                var cutoffDate = DateTime.Now.AddYears(-1);

                switch (feedContent.Type)
                {
                    case FeedType.Atom:
                        ProcessAtomFeed(feedContent, newsSource, idOffset, curNewsList, cutoffDate);
                        break;
                    case FeedType.MediaRss:
                        ProcessMediaRssFeed(feedContent, newsSource, idOffset, curNewsList, cutoffDate);
                        break;
                    case FeedType.Rss_0_91:
                        ProcessRss091Feed(feedContent, newsSource, idOffset, curNewsList, cutoffDate);
                        break;
                    case FeedType.Rss_0_92:
                        ProcessRss092Feed(feedContent, newsSource, idOffset, curNewsList, cutoffDate);
                        break;
                    case FeedType.Rss_1_0:
                        ProcessRss10Feed(feedContent, newsSource, idOffset, curNewsList, cutoffDate);
                        break;
                    case FeedType.Rss_2_0:
                        ProcessRss20Feed(feedContent, newsSource, idOffset, curNewsList, cutoffDate);
                        break;
                    default:
                        ProcessGenericFeed(feedContent, newsSource, idOffset, curNewsList, cutoffDate);
                        break;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return curNewsList;
        }

        private static void ProcessAtomFeed(Feed feedContent, NewsSource newsSource, int idOffset, List<News> curNewsList, DateTime cutoffDate)
        {
            var atomfeed = (CodeHollow.FeedReader.Feeds.AtomFeed)feedContent.SpecificFeed;
            foreach (CodeHollow.FeedReader.Feeds.AtomFeedItem feedItemAtom in atomfeed.Items)
            {
                var newsItem = CreateNewsItem(
                    idOffset + curNewsList.Count,
                    newsSource.Category,
                    feedItemAtom.Title,
                    feedItemAtom.Summary,
                    GetNewsImageLink(feedItemAtom.Content),
                    feedItemAtom.Link,
                    newsSource.Name,
                    feedItemAtom.PublishedDate ?? DateTime.Now);

                if (newsItem is not null && newsItem.PubDate > cutoffDate)
                    curNewsList.Add(newsItem);
            }
        }

        private static void ProcessMediaRssFeed(Feed feedContent, NewsSource newsSource, int idOffset, List<News> curNewsList, DateTime cutoffDate)
        {
            var mediarssfeed = (CodeHollow.FeedReader.Feeds.MediaRssFeed)feedContent.SpecificFeed;
            foreach (CodeHollow.FeedReader.Feeds.MediaRssFeedItem feedItemMediaRSS in mediarssfeed.Items)
            {
                string imageLink = feedItemMediaRSS.Enclosure?.Url 
                    ?? (feedItemMediaRSS.Media?.Count > 0 ? feedItemMediaRSS.Media.FirstOrDefault()?.Url : null)
                    ?? GetNewsImageLink(feedItemMediaRSS.Description);

                var newsItem = CreateNewsItem(
                    idOffset + curNewsList.Count,
                    newsSource.Category,
                    feedItemMediaRSS.Title,
                    OptimizeNewsContent(feedItemMediaRSS.Description),
                    imageLink,
                    feedItemMediaRSS.Link,
                    newsSource.Name,
                    feedItemMediaRSS.PublishingDate ?? DateTime.Now);

                if (newsItem is not null && newsItem.PubDate > cutoffDate)
                    curNewsList.Add(newsItem);
            }
        }

        private static void ProcessRss091Feed(Feed feedContent, NewsSource newsSource, int idOffset, List<News> curNewsList, DateTime cutoffDate)
        {
            var rss91feed = (CodeHollow.FeedReader.Feeds.Rss091Feed)feedContent.SpecificFeed;
            foreach (CodeHollow.FeedReader.Feeds.Rss091FeedItem feedItem91 in rss91feed.Items)
            {
                var newsItem = CreateNewsItem(
                    idOffset + curNewsList.Count,
                    newsSource.Category,
                    feedItem91.Title,
                    feedItem91.Description,
                    GetNewsImageLink(feedItem91.ToString()),
                    feedItem91.Link,
                    newsSource.Name,
                    feedItem91.PublishingDate ?? DateTime.Now);

                if (newsItem is not null && newsItem.PubDate > cutoffDate)
                    curNewsList.Add(newsItem);
            }
        }

        private static void ProcessRss092Feed(Feed feedContent, NewsSource newsSource, int idOffset, List<News> curNewsList, DateTime cutoffDate)
        {
            var rss92feed = (CodeHollow.FeedReader.Feeds.Rss092Feed)feedContent.SpecificFeed;
            foreach (CodeHollow.FeedReader.Feeds.Rss092FeedItem feedItem92 in rss92feed.Items)
            {
                string imageLink = feedItem92.Enclosure?.Url 
                    ?? GetNewsImageLink(feedItem92.Enclosure?.ToString() ?? string.Empty);

                var newsItem = CreateNewsItem(
                    idOffset + curNewsList.Count,
                    newsSource.Category,
                    feedItem92.Title,
                    feedItem92.Description,
                    imageLink,
                    feedItem92.Link,
                    newsSource.Name,
                    feedItem92.PublishingDate ?? DateTime.Now);

                if (newsItem is not null && newsItem.PubDate > cutoffDate)
                    curNewsList.Add(newsItem);
            }
        }

        private static void ProcessRss10Feed(Feed feedContent, NewsSource newsSource, int idOffset, List<News> curNewsList, DateTime cutoffDate)
        {
            var rss10feed = (CodeHollow.FeedReader.Feeds.Rss10Feed)feedContent.SpecificFeed;
            foreach (CodeHollow.FeedReader.Feeds.Rss10FeedItem feedItem10 in rss10feed.Items)
            {
                var newsItem = CreateNewsItem(
                    idOffset + curNewsList.Count,
                    newsSource.Category,
                    feedItem10.Title,
                    feedItem10.Description,
                    GetNewsImageLink(feedItem10.ToString()),
                    feedItem10.Link,
                    newsSource.Name,
                    feedItem10.DC?.Date ?? DateTime.Now);

                if (newsItem is not null && newsItem.PubDate > cutoffDate)
                    curNewsList.Add(newsItem);
            }
        }

        private static void ProcessRss20Feed(Feed feedContent, NewsSource newsSource, int idOffset, List<News> curNewsList, DateTime cutoffDate)
        {
            var rss20feed = (CodeHollow.FeedReader.Feeds.Rss20Feed)feedContent.SpecificFeed;
            foreach (CodeHollow.FeedReader.Feeds.Rss20FeedItem feedItem2 in rss20feed.Items)
            {
                string imageLink = feedItem2.Enclosure?.Url 
                    ?? GetNewsImageLink(feedItem2.Content);

                var newsItem = CreateNewsItem(
                    idOffset + curNewsList.Count,
                    newsSource.Category,
                    feedItem2.Title,
                    OptimizeNewsContent(feedItem2.Description),
                    imageLink,
                    feedItem2.Link,
                    newsSource.Name,
                    feedItem2.PublishingDate ?? DateTime.Now);

                if (newsItem is not null && newsItem.PubDate > cutoffDate)
                    curNewsList.Add(newsItem);
            }
        }

        private static void ProcessGenericFeed(Feed feedContent, NewsSource newsSource, int idOffset, List<News> curNewsList, DateTime cutoffDate)
        {
            foreach (var feedItem in feedContent.Items)
            {
                var newsItem = CreateNewsItem(
                    idOffset + curNewsList.Count,
                    newsSource.Category,
                    feedItem.Title,
                    feedItem.Description,
                    GetNewsImageLink(feedItem.Content),
                    feedItem.Link,
                    newsSource.Name,
                    feedItem.PublishingDate ?? DateTime.Now);

                if (newsItem is not null && newsItem.PubDate > cutoffDate)
                    curNewsList.Add(newsItem);
            }
        }

        private const int MaxContentLength = 500;

        private static News? CreateNewsItem(int id, string category, string header, string content, 
            string? imageLink, string link, string source, DateTime pubDate)
        {
            // Skip news items that have no meaningful content beyond the header
            if (string.IsNullOrWhiteSpace(content) && string.IsNullOrWhiteSpace(imageLink))
                return null;

            // Truncate overly long content to keep cards readable
            if (content is not null && content.Length > MaxContentLength)
            {
                int cutoff = content.LastIndexOf(' ', MaxContentLength);
                if (cutoff <= 0) cutoff = MaxContentLength;
                content = string.Concat(content.AsSpan(0, cutoff), "...");
            }

            string optimizedImageLink = string.IsNullOrEmpty(imageLink) 
                ? string.Empty 
                : OptimizeNewsImageLink(imageLink);

            // ? FIX: Setze PubDate auf gestern, wenn Feed Zukunftsdatum enth?lt
            // Dadurch landen fehlerhafte News unten in der Liste, sind aber noch sichtbar
            DateTime validPubDate = pubDate;
            if (pubDate > DateTime.Now)
            {
                validPubDate = DateTime.Now.AddDays(-1);
            }

            // Derive source from article URL domain when feed title is missing
            string validSource = source;
            if (string.IsNullOrWhiteSpace(validSource) && !string.IsNullOrWhiteSpace(link))
            {
                try
                {
                    var host = new Uri(link).Host;
                    // "www.spiegel.de" ? "spiegel.de"
                    validSource = host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                        ? host[4..]
                        : host;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            return new News(id, category, header, content ?? "", optimizedImageLink, link, validSource, validPubDate);
        }

        public static List<News> GetNews()
        {
            try
            {
                // Thread-Safe: Check _isBlocked and create defensive copy under lock
                if (Interlocked.CompareExchange(ref _isBlocked, 0, 0) == 0)
                {
                    lock (_lockObject)
                    {
                        return new List<News>(_newsInfos);
                    }
                }

                return [];
            }
            catch
            {
                return [];
            }
        }

        public static List<string> GetAvailableNewsCategories()
        {
            try
            {
                // ? Thread-Safe: Read _newsInfos under lock
                lock (_lockObject)
                {
                    return _newsInfos.Select(n => n.Category).Distinct().ToList();
                }
            }
            catch { return []; }
        }

        
        private static List<NewsSource> GetNewsFeeds()
        {
            try
            {
                string country = NewsSourceService.GetSelectedCountry();
                var feeds = NewsSourceService.GetFeedsForCountry(country);
                if (feeds.Count > 0)
                    return feeds;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // Fallback to hardcoded German feeds
            return CachedNewsFeeds;
        }

        private static readonly List<NewsSource> CachedNewsFeeds =
        [
            new("topnews", "https://www.tagesschau.de/xml/rss2"),
            new("topnews", "https://www.n-tv.de/rss"),
            new("topnews", "https://www.spiegel.de/schlagzeilen/tops/index.rss"),
            new("politics", "https://www.n-tv.de/politik/rss"),
            new("politics", "https://www.spiegel.de/politik/index.rss"),
            new("politics", "https://www.handelsblatt.com/contentexport/feed/politik"),
            new("economy", "https://www.n-tv.de/wirtschaft/rss"),
            new("economy", "https://www.spiegel.de/wirtschaft/index.rss"),
            new("economy", "https://www.handelsblatt.com/contentexport/feed/wirtschaft"),
            new("panorama", "https://www.spiegel.de/panorama/index.rss"),
            new("panorama", "https://www.n-tv.de/leute/rss"),
            new("panorama", "https://www.faz.net/rss/aktuell/feuilleton"),
            new("panorama", "https://www.faz.net/rss/aktuell/gesellschaft"),
            new("panorama", "https://www.handelsblatt.com/contentexport/feed/panorama"),
            new("panorama", "https://www.stern.de/feed/standard/lifestyle/"),
            new("sport", "https://www.spiegel.de/sport/index.rss"),
            new("sport", "https://www.fussballdaten.de/rss/"),
            new("sport", "https://www.faz.net/rss/aktuell/sport"),
            new("sport", "https://www.n-tv.de/sport/rss"),
            new("technology", "https://www.faz.net/rss/aktuell/technik-motor"),
            new("technology", "https://www.spiegel.de/netzwelt/index.rss"),
            new("technology", "https://www.chip.de/rss/chip_komplett.xml"),
            new("technology", "https://www.handelsblatt.com/contentexport/feed/technologie"),
            new("technology", "https://www.heise.de/rss/heise.rdf"),
            new("culture", "https://www.spiegel.de/kultur/index.rss"),
            new("culture", "https://www.stern.de/feed/standard/kultur/"),
            new("culture", "https://www.welt.de/feeds/section/kultur.rss")
        ];

        private static string GetNewsImageLink(string? sourceText)
        {
            if (string.IsNullOrWhiteSpace(sourceText))
                return string.Empty;

            try
            {
                return TryExtractUrl(sourceText, "<img src=\"", 10)
                    ?? TryExtractUrl(sourceText, "<enclosure url=\"", 16)
                    ?? string.Empty;
            }
            catch { return string.Empty; }
        }

        private static string? TryExtractUrl(string text, string marker, int offset)
        {
            int startPos = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (startPos < 0) 
                return null;

            startPos += offset;
            int endPos = text.IndexOf('"', startPos);
            
            return endPos > startPos ? text[startPos..endPos] : null;
        }

        private static string OptimizeNewsImageLink(string imageURL) =>
            imageURL switch
            {
                _ when imageURL.Contains("www.tagesschau.de", StringComparison.OrdinalIgnoreCase)
                    => imageURL.Replace("v-mittel16x9", "v-videowebl"),
                _ when imageURL.Contains(".n-tv.de/", StringComparison.OrdinalIgnoreCase)
                    => imageURL.Replace("_4_3-w250", "_16_9-w750"),
                _ when imageURL.Contains("www.heise.de/", StringComparison.OrdinalIgnoreCase)
                    => imageURL.Replace(
                        "https://www.heise.de/scale/geometry/450/q80//",
                        "https://heise.cloudimg.io/width/450/q80.webp-lossy-80.foil1/_www-heise-de_/"),
                _ => imageURL
            };

        private static string OptimizeNewsContent(string? newsText)
        {
            if (string.IsNullOrWhiteSpace(newsText))
                return string.Empty;

            try
            {
                string newText = newsText;
                
                if (newsText.Length > 10 && 
                    newsText.Contains("chip.de", StringComparison.OrdinalIgnoreCase) &&
                    newsText.StartsWith("<img", StringComparison.OrdinalIgnoreCase))
                {
                    int endTagPos = newsText.IndexOf("\">", StringComparison.Ordinal);
                    if (endTagPos > 0)
                        newText = newsText[(endTagPos + 2)..].Trim();
                }
                
                return HTMLToText(newText).Trim();
            }
            catch { return newsText; }
        }

        private static string HTMLToText(string htmlCode)
        {
            try
            {
                htmlCode = htmlCode.Replace("\n", " ", StringComparison.Ordinal)
                                  .Replace("\t", " ", StringComparison.Ordinal);
                htmlCode = WhitespaceRegex().Replace(htmlCode, " ");
                htmlCode = HeadTagRegex().Replace(htmlCode, string.Empty);
                htmlCode = ScriptTagRegex().Replace(htmlCode, string.Empty);
                
                var sbHTML = new StringBuilder(htmlCode);
                
                foreach (var (entity, replacement) in HtmlEntities)
                    sbHTML.Replace(entity, replacement);
                
                sbHTML.Replace("<br>", "\n<br>")
                      .Replace("<br ", "\n<br ")
                      .Replace("<p ", "\n<p ");
                
                return HtmlTagRegex().Replace(sbHTML.ToString(), string.Empty);
            }
            catch { return htmlCode; }
        }
    }
}
