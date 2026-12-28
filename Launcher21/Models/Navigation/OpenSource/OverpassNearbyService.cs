using Newtonsoft.Json;
using System.Globalization;

namespace Launcher21
{
    /// <summary>
    /// POI search service using the Overpass API (OpenStreetMap).
    /// Returns data in Google Places Nearby API compatible format (ParserLocation/ParserPlace).
    /// 
    /// Uses Overpass for POI search and tags (phone, website, opening_hours),
    /// and Nominatim for structured address data (reverse geocoding by OSM ID).
    /// Both are completely free with no API key required.
    /// </summary>
    internal static class OverpassNearbyService
    {
        private const string DefaultOverpassUrl = "https://overpass-api.de/api/interpreter";
        internal const string DefaultNominatimBaseUrl = "https://nominatim.openstreetmap.org";
        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(30) };

        static OverpassNearbyService()
        {
            // Nominatim/Overpass usage policies require a User-Agent that identifies the application
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Launcher21/1.0 (+https://github.com/launcher21/21Launcher)");
        }

        /// <summary>
        /// Base URL for Nominatim. Must be switchable (Nominatim usage policy).
        /// </summary>
        internal static string NominatimBaseUrl { get; private set; } = DefaultNominatimBaseUrl;

        /// <summary>
        /// Sets the Nominatim base URL from user settings. Empty or invalid values use the public default server.
        /// </summary>
        internal static void SetNominatimBaseUrl(string? url)
        {
            url = url?.Trim().TrimEnd('/');
            NominatimBaseUrl = !string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                ? url : DefaultNominatimBaseUrl;
            lock (_nominatimCache) { _nominatimCache.Clear(); }
        }

        // After all Overpass servers failed, they are not queried again for a while.
        // The public Overpass servers block clients that retry aggressively.
        private static readonly TimeSpan OverpassCooldown = TimeSpan.FromMinutes(10);
        private static DateTime _overpassUnavailableUntil = DateTime.MinValue;

        /// <summary>
        /// Base URL for the Overpass API. Change for self-hosted instance.
        /// </summary>
        internal static string OverpassUrl { get; set; } = DefaultOverpassUrl;

        private static readonly string[] FallbackOverpassUrls =
        {
            "https://overpass.private.coffee/api/interpreter",
            "https://maps.mail.ru/osm/tools/overpass/api/interpreter",
            "https://overpass.kumi.systems/api/interpreter"
        };

        private static int _preferredUrlIndex;

        // Servers that recently failed are tried last for this period.
        private static readonly TimeSpan OverpassServerPenalty = TimeSpan.FromMinutes(5);
        private static readonly Dictionary<string, DateTime> _overpassServerFailedUntil = new();

        /// <summary>
        /// If true, POI searches query Nominatim first and use Overpass only as fallback.
        /// </summary>
        internal static bool PreferNominatim { get; set; }

        /// <summary>
        /// True if the last request failed because no Overpass server could answer.
        /// </summary>
        internal static bool LastRequestServerUnavailable { get; private set; }

        /// <summary>
        /// Raised when the first server failed and alternative servers are being tried.
        /// </summary>
        internal static event Action? RetryingAlternatives;

        /// <summary>
        /// Posts an Overpass query, trying the configured server and public mirrors with backoff.
        /// Public Overpass servers are frequently overloaded (HTTP 429/502/504).
        /// </summary>
        private static async Task<string?> PostOverpassAsync(string query, System.Threading.CancellationToken ct = default)
        {
            var urls = new List<string> { OverpassUrl };
            urls.AddRange(FallbackOverpassUrls.Where(u => u != OverpassUrl));
            int start = Math.Clamp(_preferredUrlIndex, 0, urls.Count - 1);
            var now = DateTime.UtcNow;
            var ordered = Enumerable.Range(0, urls.Count).Select(i => (start + i) % urls.Count).ToList();
            lock (_overpassServerFailedUntil)
            {
                ordered = ordered.OrderBy(i => _overpassServerFailedUntil.TryGetValue(urls[i], out var until) && until > now ? 1 : 0).ToList();
            }
            LastRequestServerUnavailable = false;
            if (DateTime.UtcNow < _overpassUnavailableUntil)
            {
                LastRequestServerUnavailable = true;
                return null;
            }
            bool retryNotified = false;

            for (int attempt = 0; attempt < 1; attempt++)
            {
                for (int i = 0; i < urls.Count; i++)
                {
                    int idx = ordered[i];
                    if ((attempt > 0 || i > 0) && !retryNotified)
                    {
                        retryNotified = true;
                        RetryingAlternatives?.Invoke();
                    }
                    try
                    {
                        using var cts = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(ct);
                        cts.CancelAfter(TimeSpan.FromSeconds(6));
                        using var content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("data", query) });
                        using var response = await _httpClient.PostAsync(urls[idx], content, cts.Token);
                        if (response.IsSuccessStatusCode)
                        {
                            string json = await response.Content.ReadAsStringAsync(cts.Token);
                            if (json.TrimStart().StartsWith('{'))
                            {
                                _preferredUrlIndex = idx;
                                lock (_overpassServerFailedUntil) { _overpassServerFailedUntil.Remove(urls[idx]); }
                                return json;
                            }
                        }
                    }
                    catch (Exception) when (!ct.IsCancellationRequested) { }
                    lock (_overpassServerFailedUntil) { _overpassServerFailedUntil[urls[idx]] = DateTime.UtcNow + OverpassServerPenalty; }
                }
            }
            _overpassUnavailableUntil = DateTime.UtcNow + OverpassCooldown;
            LastRequestServerUnavailable = true;
            return null;
        }

        /// <summary>
        /// Mapping from Google Place types to Overpass query filters (OSM tags).
        /// </summary>
        private static readonly Dictionary<string, string> TypeMapping = new()
        {
            ["cafe"] = "[\"amenity\"=\"cafe\"]",
            ["restaurant"] = "[\"amenity\"=\"restaurant\"]",
            ["bar"] = "[\"amenity\"=\"bar\"]",
            ["night_club"] = "[\"amenity\"=\"nightclub\"]",
            ["meal_delivery"] = "[\"amenity\"=\"fast_food\"]",
            ["meal_takeaway"] = "[\"amenity\"=\"fast_food\"]",
            ["supermarket"] = "[\"shop\"=\"supermarket\"]",
            ["bakery"] = "[\"shop\"=\"bakery\"]",
            ["store|shopping_mall"] = "[\"shop\"~\"mall|department_store\"]",
            ["lodging"] = "[\"tourism\"~\"hotel|hostel|motel|guest_house\"]",
            ["campground"] = "[\"tourism\"=\"camp_site\"]",
            // Multi-filter entries use \n as separator → union query (nwr[f1](...); nwr[f2](...);)
            ["transit_station"] = "[\"public_transport\"=\"station\"]\n[\"railway\"=\"station\"]\n[\"amenity\"=\"bus_station\"]",
            ["bus_station"] = "[\"amenity\"=\"bus_station\"]",
            ["subway_station|light_rail_station"] = "[\"railway\"~\"station|halt\"]",
            ["train_station"] = "[\"railway\"=\"station\"]",
            ["taxi_stand"] = "[\"amenity\"=\"taxi\"]",
            ["movie_theater"] = "[\"amenity\"=\"cinema\"]",
            ["museum"] = "[\"tourism\"=\"museum\"]",
            ["park"] = "[\"leisure\"=\"park\"]",
            ["zoo"] = "[\"tourism\"=\"zoo\"]",
            ["tourist_attraction"] = "[\"tourism\"=\"attraction\"]\n[\"historic\"~\"monument|castle|ruins|archaeological_site|memorial\"]",
            ["stadium"] = "[\"leisure\"=\"stadium\"]",
            ["gas_station"] = "[\"amenity\"=\"fuel\"]",
            ["parking"] = "[\"amenity\"=\"parking\"]",
            ["car_repair"] = "[\"shop\"=\"car_repair\"]",
            ["airport"] = "[\"aeroway\"=\"aerodrome\"]",
            ["police"] = "[\"amenity\"=\"police\"]",
            ["drugstore"] = "[\"shop\"=\"chemist\"]",
            ["pharmacy"] = "[\"amenity\"=\"pharmacy\"]",
            ["doctor"] = "[\"amenity\"=\"doctors\"]",
            ["dentist"] = "[\"amenity\"=\"dentist\"]",
            ["hospital"] = "[\"amenity\"=\"hospital\"]"
        };

        /// <summary>
        /// Searches for nearby POIs using Overpass API.
        /// Returns JSON string in ParserLocation format (Google Places compatible).
        /// </summary>
        internal static async Task<string> GetNearbyAsync(LatLng location, int radius, string types)
        {
            try
            {
                if (radius <= 50) radius = 500;

                string overpassFilter = GetOverpassFilter(types);
                if (string.IsNullOrEmpty(overpassFilter))
                    return "";

                string lat = location.Latitude.ToString(CultureInfo.InvariantCulture);
                string lng = location.Longitude.ToString(CultureInfo.InvariantCulture);

                string query;
                if (overpassFilter.Contains('\n'))
                {
                    // Union query: multiple tag filters → (nwr[f1](around:...); nwr[f2](around:...);)
                    string around = $"(around:{radius},{lat},{lng})";
                    var parts = overpassFilter.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    string union = string.Join(" ", parts.Select(p => $"nwr{p}{around};"));
                    query = $"[out:json][timeout:25];({union});out center;";
                }
                else
                {
                    query = $"[out:json][timeout:25];nwr{overpassFilter}(around:{radius},{lat},{lng});out center;";
                }

                if (PreferNominatim)
                {
                    var primary = await NominatimNearbyAsync(location, radius, overpassFilter, types);
                    if (primary is not null)
                    {
                        LastRequestServerUnavailable = false;
                        return primary.results.Count > 0 ? JsonConvert.SerializeObject(primary) : "";
                    }
                }

                string? json = await PostOverpassAsync(query);
                if (json is null)
                {
                    if (PreferNominatim) return "";
                    var fallback = await NominatimNearbyAsync(location, radius, overpassFilter, types);
                    if (fallback is null) return "";
                    LastRequestServerUnavailable = false;
                    return fallback.results.Count > 0 ? JsonConvert.SerializeObject(fallback) : "";
                }

                var overpassResponse = JsonConvert.DeserializeObject<OverpassResponse>(json);
                if (overpassResponse?.elements is null || overpassResponse.elements.Count == 0)
                    return "";

                var parserLocation = ConvertToParserLocation(overpassResponse, types);
                return JsonConvert.SerializeObject(parserLocation);
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>
        /// Fetches place details combining Overpass (tags) and Nominatim (address).
        /// Expects placeId in format "osm:node:12345" or "osm:way:12345".
        /// Both requests run in parallel for best performance.
        /// </summary>
        internal static async Task<string> GetPlaceDetailsAsync(string placeId)
        {
            try
            {
                if (!placeId.StartsWith("osm:"))
                    return "";

                string remaining = placeId["osm:".Length..];
                string elementType = "node";
                string osmId;

                if (remaining.StartsWith("way:"))
                {
                    elementType = "way";
                    osmId = remaining["way:".Length..];
                }
                else if (remaining.StartsWith("relation:"))
                {
                    elementType = "relation";
                    osmId = remaining["relation:".Length..];
                }
                else if (remaining.StartsWith("node:"))
                {
                    osmId = remaining["node:".Length..];
                }
                else
                {
                    osmId = remaining;
                }

                // Parallel: Overpass for tags (phone, website) + Nominatim for address
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(8));
                var overpassTask = GetOverpassElementAsync(elementType, osmId, cts.Token);
                var nominatimTask = NominatimLookupAsync(elementType, osmId, cts.Token);
                await Task.WhenAll(overpassTask, nominatimTask);

                var element = overpassTask.Result;
                var nominatimResult = nominatimTask.Result;

                if (element is null && nominatimResult is null)
                    return "";

                string phone = element is not null ? GetTagFallback(element.tags, "phone", "contact:phone") : "";
                string website = element is not null ? GetTagFallback(element.tags, "website", "contact:website", "url") : "";
                string name = element is not null ? GetTag(element.tags, "name") : "";
                string openingHours = element is not null ? GetTag(element.tags, "opening_hours") : "";
                string cuisine = element is not null ? GetTagFallback(element.tags, "cuisine", "description", "operator") : "";
                if (!string.IsNullOrEmpty(cuisine))
                    cuisine = cuisine.Replace(";", ", ");

                // Nominatim extratags as additional fallback for website and phone
                if (nominatimResult?.extratags is not null)
                {
                    if (string.IsNullOrEmpty(website))
                        website = GetTagFallback(nominatimResult.extratags, "website", "contact:website", "url");
                    if (string.IsNullOrEmpty(phone))
                        phone = GetTagFallback(nominatimResult.extratags, "phone", "contact:phone");
                    if (string.IsNullOrEmpty(openingHours))
                        openingHours = GetTagFallback(nominatimResult.extratags, "opening_hours");
                    if (string.IsNullOrEmpty(cuisine))
                    {
                        cuisine = GetTagFallback(nominatimResult.extratags, "cuisine", "description", "operator");
                        if (!string.IsNullOrEmpty(cuisine))
                            cuisine = cuisine.Replace(";", ", ");
                    }
                }

                // Prefer Nominatim address (always complete), fallback to Overpass addr:* tags
                string formattedAddress;
                List<AddressComponent> addressComponents;

                if (nominatimResult?.address is not null)
                {
                    formattedAddress = BuildFormattedAddressFromNominatim(nominatimResult);
                    addressComponents = BuildAddressComponentsFromNominatim(nominatimResult.address);
                }
                else
                {
                    formattedAddress = element is not null ? BuildAddress(element.tags) : "";
                    addressComponents = element is not null ? BuildAddressComponents(element.tags) : [];
                }

                if (string.IsNullOrEmpty(name) && nominatimResult is not null)
                    name = nominatimResult.display_name.Split(',')[0];

                var parserPlace = new ParserPlace
                {
                    status = "OK",
                    result = new PlacesResult
                    {
                        formatted_phone_number = phone,
                        international_phone_number = phone,
                        website = website,
                        name = name,
                        formatted_address = formattedAddress,
                        address_components = addressComponents,
                        adr_address = openingHours,   // reused: OSM opening_hours text
                        scope = cuisine               // reused: OSM cuisine/description
                    }
                };

                return JsonConvert.SerializeObject(parserPlace);
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static async Task<OverpassElement?> GetOverpassElementAsync(string elementType, string osmId, System.Threading.CancellationToken ct = default)
        {
            try
            {
                string query = $"[out:json][timeout:7];{elementType}({osmId});out body;";
                string? json = await PostOverpassAsync(query, ct);
                if (json is null) return null;
                var overpassResponse = JsonConvert.DeserializeObject<OverpassResponse>(json);
                return overpassResponse?.elements?.Count > 0 ? overpassResponse.elements[0] : null;
            }
            catch { return null; }
        }

        private static async Task<NominatimResult?> NominatimLookupAsync(string elementType, string osmId, System.Threading.CancellationToken ct = default)
        {
            try
            {
                string typePrefix = elementType switch
                {
                    "node" => "N",
                    "way" => "W",
                    "relation" => "R",
                    _ => "N"
                };
                string url = $"{NominatimBaseUrl}/lookup?osm_ids={typePrefix}{osmId}&format=json&addressdetails=1&extratags=1";
                string? json = await NominatimGetAsync(url, ct);
                if (json is null) return null;
                var results = JsonConvert.DeserializeObject<List<NominatimResult>>(json);
                return results?.Count > 0 ? results[0] : null;
            }
            catch { return null; }
        }

        private static string BuildFormattedAddressFromNominatim(NominatimResult result)
        {
            if (result.address is null) return result.display_name;

            var addr = result.address;
            var parts = new List<string>();

            if (!string.IsNullOrEmpty(addr.road))
            {
                string street = addr.road;
                if (!string.IsNullOrEmpty(addr.house_number))
                    street += " " + addr.house_number;
                parts.Add(street);
            }

            string city = addr.city ?? addr.town ?? addr.village ?? "";
            if (!string.IsNullOrEmpty(addr.postcode) && !string.IsNullOrEmpty(city))
                parts.Add(addr.postcode + " " + city);
            else if (!string.IsNullOrEmpty(city))
                parts.Add(city);

            return parts.Count > 0 ? string.Join(", ", parts) : result.display_name;
        }

        private static List<AddressComponent> BuildAddressComponentsFromNominatim(NominatimAddress addr)
        {
            var components = new List<AddressComponent>();

            if (!string.IsNullOrEmpty(addr.house_number))
                components.Add(new AddressComponent { long_name = addr.house_number, short_name = addr.house_number, types = ["street_number"] });

            if (!string.IsNullOrEmpty(addr.road))
                components.Add(new AddressComponent { long_name = addr.road, short_name = addr.road, types = ["route"] });

            if (!string.IsNullOrEmpty(addr.suburb))
                components.Add(new AddressComponent { long_name = addr.suburb, short_name = addr.suburb, types = ["sublocality"] });

            string city = addr.city ?? addr.town ?? addr.village ?? "";
            if (!string.IsNullOrEmpty(city))
                components.Add(new AddressComponent { long_name = city, short_name = city, types = ["locality"] });

            if (!string.IsNullOrEmpty(addr.state))
                components.Add(new AddressComponent { long_name = addr.state, short_name = addr.state, types = ["administrative_area_level_1"] });

            if (!string.IsNullOrEmpty(addr.postcode))
                components.Add(new AddressComponent { long_name = addr.postcode, short_name = addr.postcode, types = ["postal_code"] });

            if (!string.IsNullOrEmpty(addr.country))
                components.Add(new AddressComponent { long_name = addr.country, short_name = addr.country_code?.ToUpper() ?? addr.country, types = ["country"] });

            return components;
        }

        // ==================== Nominatim fallback for POI search ====================
        // Nominatim usage policy: max. 1 request/s, identifying User-Agent, only user-triggered
        // searches, results cached. See https://operations.osmfoundation.org/policies/nominatim/

        private const int NominatimMaxQueriesPerSearch = 3;
        private static readonly TimeSpan NominatimCacheDuration = TimeSpan.FromHours(1);
        private static readonly System.Threading.SemaphoreSlim _nominatimGate = new(1, 1);
        private static DateTime _nominatimLastRequest = DateTime.MinValue;
        private static readonly Dictionary<string, (DateTime Time, ParserLocation Result)> _nominatimCache = new();

        private static async Task<string?> NominatimGetAsync(string url, System.Threading.CancellationToken ct = default)
        {
            await _nominatimGate.WaitAsync(ct);
            try
            {
                var wait = _nominatimLastRequest.AddMilliseconds(1100) - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
                _nominatimLastRequest = DateTime.UtcNow;
                return await _httpClient.GetStringAsync(url, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested) { return null; }
            finally { _nominatimGate.Release(); }
        }

        /// <summary>
        /// Converts Overpass tag filters like ["tourism"~"hotel|hostel"] into Nominatim
        /// special phrases like [tourism=hotel].
        /// </summary>
        private static List<string> GetNominatimPhrases(string overpassFilter)
        {
            var phrases = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(overpassFilter, "\\[\"([^\"]+)\"[=~]\"([^\"]+)\"\\]"))
            {
                foreach (var value in m.Groups[2].Value.Split('|', StringSplitOptions.RemoveEmptyEntries))
                {
                    string phrase = $"[{m.Groups[1].Value}={value}]";
                    if (!phrases.Contains(phrase)) phrases.Add(phrase);
                }
            }
            return phrases.Take(NominatimMaxQueriesPerSearch).ToList();
        }

        private static async Task<ParserLocation?> NominatimNearbyAsync(LatLng location, int radius, string overpassFilter, string originalType, int maxResults = 20)
        {
            try
            {
                var phrases = GetNominatimPhrases(overpassFilter);
                if (phrases.Count == 0) return null;

                string cacheKey = $"{overpassFilter}|{Math.Round(location.Latitude, 3)}|{Math.Round(location.Longitude, 3)}|{radius}";
                lock (_nominatimCache)
                {
                    if (_nominatimCache.TryGetValue(cacheKey, out var cached) && DateTime.UtcNow - cached.Time < NominatimCacheDuration)
                        return cached.Result;
                }

                // Bounding box around the location (Nominatim has no radius search)
                double dLat = radius / 111320.0;
                double dLon = radius / (111320.0 * Math.Max(0.01, Math.Cos(location.Latitude * Math.PI / 180.0)));
                string viewbox = string.Join(",",
                    (location.Longitude - dLon).ToString(CultureInfo.InvariantCulture),
                    (location.Latitude + dLat).ToString(CultureInfo.InvariantCulture),
                    (location.Longitude + dLon).ToString(CultureInfo.InvariantCulture),
                    (location.Latitude - dLat).ToString(CultureInfo.InvariantCulture));

                var results = new List<PlacesResult>();
                var seen = new HashSet<string>();
                bool anyResponse = false;
                foreach (var phrase in phrases)
                {
                    if (results.Count >= maxResults) break;
                    string url = $"{NominatimBaseUrl}/search?q={Uri.EscapeDataString(phrase)}&format=jsonv2&limit={maxResults}&bounded=1&viewbox={viewbox}&addressdetails=1";
                    string? json = await NominatimGetAsync(url);
                    if (json is null) continue;
                    anyResponse = true;

                    var items = JsonConvert.DeserializeObject<List<NominatimResult>>(json);
                    if (items is null) continue;
                    foreach (var item in items)
                    {
                        if (results.Count >= maxResults) break;
                        if (string.IsNullOrEmpty(item.name) || (item.lat == 0 && item.lon == 0)) continue;
                        string placeId = $"osm:{item.osm_type}:{item.osm_id}";
                        if (!seen.Add(placeId)) continue;

                        results.Add(new PlacesResult
                        {
                            name = item.name,
                            place_id = placeId,
                            geometry = new Geometry { location = new LocationLatLng { lat = item.lat, lng = item.lon } },
                            vicinity = item.address is not null ? BuildFormattedAddressFromNominatim(item) : "",
                            opening_hours = null!,
                            types = new List<string> { originalType },
                            rating = 0,
                            user_ratings_total = 0,
                            photos = null!,
                            business_status = "OPERATIONAL"
                        });
                    }
                }
                if (!anyResponse) return null;

                var parserLocation = new ParserLocation { results = results, status = "OK" };
                lock (_nominatimCache) { _nominatimCache[cacheKey] = (DateTime.UtcNow, parserLocation); }
                return parserLocation;
            }
            catch (Exception) { return null; }
        }

        private static string GetOverpassFilter(string googleType)
        {
            if (TypeMapping.TryGetValue(googleType, out string? filter))
                return filter;

            // Handle compound types like "store|shopping_mall"
            if (googleType.Contains('|'))
            {
                var parts = googleType.Split('|');
                foreach (var part in parts)
                {
                    if (TypeMapping.TryGetValue(part, out filter))
                        return filter;
                }
            }

            // Fallback: try as amenity
            return $"[\"amenity\"=\"{googleType}\"]";
        }

        private static ParserLocation ConvertToParserLocation(OverpassResponse overpass, string originalType, int maxResults = 20)
        {
            var results = new List<PlacesResult>();

            foreach (var element in overpass.elements)
            {
                if (results.Count >= maxResults) break;

                double lat = element.lat;
                double lon = element.lon;

                // For ways/relations, use center coordinates
                if (element.center is not null)
                {
                    lat = element.center.lat;
                    lon = element.center.lon;
                }

                if (lat == 0 && lon == 0) continue;

                string name = GetTag(element.tags, "name");
                if (string.IsNullOrEmpty(name)) continue;

                var result = new PlacesResult
                {
                    name = name,
                    place_id = $"osm:{element.type}:{element.id}",
                    geometry = new Geometry
                    {
                        location = new LocationLatLng { lat = lat, lng = lon }
                    },
                    vicinity = BuildVicinity(element.tags),
                    opening_hours = null!,  // OSM opening_hours strings cannot be evaluated in real-time
                    types = new List<string> { originalType },
                    rating = 0,
                    user_ratings_total = 0,
                    photos = null!,
                    business_status = "OPERATIONAL"
                };

                results.Add(result);
            }

            return new ParserLocation
            {
                results = results,
                status = "OK"
            };
        }

        private static string GetTag(Dictionary<string, string>? tags, string key)
        {
            if (tags is null) return "";
            return tags.TryGetValue(key, out string? value) ? value : "";
        }

        private static string GetTagFallback(Dictionary<string, string>? tags, params string[] keys)
        {
            if (tags is null) return "";
            foreach (var key in keys)
            {
                if (tags.TryGetValue(key, out string? value) && !string.IsNullOrEmpty(value))
                    return value;
            }
            return "";
        }

        private static string BuildVicinity(Dictionary<string, string>? tags)
        {
            if (tags is null) return "";

            var parts = new List<string>();
            if (tags.TryGetValue("addr:street", out string? street))
            {
                string address = street;
                if (tags.TryGetValue("addr:housenumber", out string? number))
                    address += " " + number;
                parts.Add(address);
            }
            if (tags.TryGetValue("addr:postcode", out string? postcode))
                parts.Add(postcode);
            if (tags.TryGetValue("addr:city", out string? city))
                parts.Add(city);

            // If no address tags, add descriptive info so the popup isn't empty
            if (parts.Count == 0)
            {
                if (tags.TryGetValue("description", out string? desc))
                    parts.Add(desc);
                if (tags.TryGetValue("cuisine", out string? cuisine))
                    parts.Add(cuisine.Replace(";", ", "));
                if (tags.TryGetValue("operator", out string? op))
                    parts.Add(op);
                if (tags.TryGetValue("brand", out string? brand) && !parts.Contains(brand))
                    parts.Add(brand);
            }

            return string.Join(", ", parts);
        }

        private static string BuildAddress(Dictionary<string, string>? tags)
        {
            if (tags is null) return "";

            var parts = new List<string>();
            if (tags.TryGetValue("addr:street", out string? street))
            {
                string address = street;
                if (tags.TryGetValue("addr:housenumber", out string? number))
                    address += " " + number;
                parts.Add(address);
            }
            if (tags.TryGetValue("addr:postcode", out string? postcode) &&
                tags.TryGetValue("addr:city", out string? city))
            {
                parts.Add(postcode + " " + city);
            }
            else if (tags.TryGetValue("addr:city", out city))
            {
                parts.Add(city);
            }
            if (tags.TryGetValue("addr:country", out string? country))
                parts.Add(country);

            return string.Join(", ", parts);
        }

        private static List<AddressComponent> BuildAddressComponents(Dictionary<string, string>? tags)
        {
            var components = new List<AddressComponent>();
            if (tags is null) return components;

            if (tags.TryGetValue("addr:housenumber", out string? number))
                components.Add(new AddressComponent { long_name = number, short_name = number, types = new List<string> { "street_number" } });

            if (tags.TryGetValue("addr:street", out string? street))
                components.Add(new AddressComponent { long_name = street, short_name = street, types = new List<string> { "route" } });

            if (tags.TryGetValue("addr:suburb", out string? suburb))
                components.Add(new AddressComponent { long_name = suburb, short_name = suburb, types = new List<string> { "sublocality" } });

            if (tags.TryGetValue("addr:city", out string? city))
                components.Add(new AddressComponent { long_name = city, short_name = city, types = new List<string> { "locality" } });

            if (tags.TryGetValue("addr:state", out string? state))
                components.Add(new AddressComponent { long_name = state, short_name = state, types = new List<string> { "administrative_area_level_1" } });

            if (tags.TryGetValue("addr:postcode", out string? postcode))
                components.Add(new AddressComponent { long_name = postcode, short_name = postcode, types = new List<string> { "postal_code" } });

            if (tags.TryGetValue("addr:country", out string? country))
                components.Add(new AddressComponent { long_name = country, short_name = country, types = new List<string> { "country" } });

            return components;
        }
    }
}
