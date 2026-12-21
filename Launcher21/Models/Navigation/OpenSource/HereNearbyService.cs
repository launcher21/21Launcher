using Newtonsoft.Json;
using System.Globalization;

namespace Launcher21
{
    /// <summary>
    /// POI search service using the HERE Places API (Standard tier).
    /// Returns data in Google Places Nearby API compatible format (ParserLocation/ParserPlace).
    /// 
    /// Uses the Browse API for nearby search and the Lookup API for place details.
    /// Free tier: 250 000 requests/month, no credit card required.
    /// 
    /// API docs: https://developer.here.com/documentation/geocoding-search-api
    /// </summary>
    internal static class HereNearbyService
    {
        private const string BrowseUrl = "https://browse.search.hereapi.com/v1/browse";
        private const string LookupUrl = "https://lookup.search.hereapi.com/v1/lookup";
        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

        private static string? _apiKey;

        /// <summary>
        /// Lazily loads the HERE API key from Android string resources.
        /// </summary>
        private static string GetApiKey()
        {
            _apiKey = NavigationSettingsDialog.GetHereApiKey();
            return _apiKey;
        }

        /// <summary>
        /// Mapping from Google Place types to HERE category IDs.
        /// Uses parent category IDs for robustness (e.g., "100-1000" = Restaurant).
        /// Reference: https://developer.here.com/documentation/geocoding-search-api/dev_guide/topics/place-categories.html
        /// </summary>
        private static readonly Dictionary<string, string> CategoryMapping = new()
        {
            ["cafe"]                              = "100-1100-0010",   // Coffee/Tea
            ["restaurant"]                        = "100-1000",        // Restaurant
            ["bar"]                               = "200-2000-0011",   // Bar/Pub
            ["night_club"]                        = "200-2000-0013",   // Nightclub/Dance
            ["meal_delivery"]                     = "100-1000-0001",   // Fast Food
            ["meal_takeaway"]                     = "100-1000-0001",   // Fast Food
            ["supermarket"]                       = "600-6300",        // Grocery
            ["bakery"]                            = "100-1100",        // Coffee/Tea/Bakery
            ["store|shopping_mall"]               = "600-6100",        // Shopping Mall
            ["lodging"]                           = "500-5000",        // Hotel/Motel
            ["campground"]                        = "500-5100",        // Camping
            ["transit_station"]                   = "400-4100",        // Public Transport
            ["bus_station"]                       = "400-4100-0036",   // Bus Station
            ["subway_station|light_rail_station"] = "400-4100-0035",   // Railway Station
            ["train_station"]                     = "400-4100-0035",   // Railway Station
            ["taxi_stand"]                        = "400-4100-0043",   // Taxi Stand
            ["movie_theater"]                     = "200-2200-0017",   // Cinema
            ["museum"]                            = "300-3100-0025",   // Museum
            ["park"]                              = "550-5510",        // Outdoor/Recreation Area
            ["zoo"]                               = "300-3100-0030",   // Zoo
            ["tourist_attraction"]                = "300-3100",        // Tourist Attraction
            ["stadium"]                           = "200-2300-0019",   // Sports Complex
            ["gas_station"]                       = "700-7600",        // Fuel Station
            ["parking"]                           = "800-8200",        // Parking
            ["car_repair"]                        = "700-7400",        // Auto Service
            ["airport"]                           = "400-4000",        // Airport
            ["police"]                            = "800-8300-0360",   // Police Station
            ["drugstore"]                         = "600-6400",        // Drug Store/Chemist
            ["pharmacy"]                          = "800-8000-0159",   // Pharmacy
            ["doctor"]                            = "800-8000-0156",   // Physician
            ["dentist"]                           = "800-8000-0158",   // Dentist
            ["hospital"]                          = "800-8000-0155",   // Hospital
        };

        /// <summary>
        /// Searches for nearby POIs using HERE Browse API.
        /// Returns JSON string in ParserLocation format (Google Places compatible).
        /// </summary>
        internal static async Task<string> GetNearbyAsync(LatLng location, int radius, string types)
        {
            try
            {
                string apiKey = GetApiKey();
                if (string.IsNullOrEmpty(apiKey) || apiKey == "YOUR_HERE_API_KEY_HERE")
                    return "";

                if (radius <= 50) radius = 500;
                if (radius > 50000) radius = 50000;

                string? categoryId = GetHereCategoryId(types);
                if (categoryId is null)
                    return "";

                string lat = location.Latitude.ToString(CultureInfo.InvariantCulture);
                string lng = location.Longitude.ToString(CultureInfo.InvariantCulture);
                string lang = GetCurrentLanguage();

                string url = $"{BrowseUrl}?at={lat},{lng}&categories={categoryId}&in=circle:{lat},{lng};r={radius}&limit=20&lang={lang}&apiKey={apiKey}";

                string json = await _httpClient.GetStringAsync(url);
                var response = JsonConvert.DeserializeObject<HereBrowseResponse>(json);
                if (response?.items is null || response.items.Count == 0)
                    return "";

                var parserLocation = ConvertToParserLocation(response, types);
                return JsonConvert.SerializeObject(parserLocation);
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>
        /// Fetches place details using HERE Lookup API.
        /// Expects placeId in format "here:pds:place:276u33db-…".
        /// </summary>
        internal static async Task<string> GetPlaceDetailsAsync(string placeId)
        {
            try
            {
                string apiKey = GetApiKey();
                if (string.IsNullOrEmpty(apiKey))
                    return "";

                string lang = GetCurrentLanguage();
                string url = $"{LookupUrl}?id={placeId}&lang={lang}&apiKey={apiKey}";

                string json = await _httpClient.GetStringAsync(url);
                var place = JsonConvert.DeserializeObject<HerePlace>(json);
                if (place is null)
                    return "";

                var parserPlace = ConvertToParserPlace(place);
                return JsonConvert.SerializeObject(parserPlace);
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static string GetCurrentLanguage()
        {
            string lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return lang == "de" ? "de" : "en";
        }

        private static string? GetHereCategoryId(string googleType)
        {
            if (CategoryMapping.TryGetValue(googleType, out string? id))
                return id;

            // Handle compound types like "store|shopping_mall"
            if (googleType.Contains('|'))
            {
                foreach (var part in googleType.Split('|'))
                {
                    if (CategoryMapping.TryGetValue(part, out id))
                        return id;
                }
            }

            return null;
        }

        private static ParserLocation ConvertToParserLocation(HereBrowseResponse response, string originalType)
        {
            var results = new List<PlacesResult>();

            foreach (var item in response.items)
            {
                if (item.position is null) continue;
                if (string.IsNullOrEmpty(item.title)) continue;

                var result = new PlacesResult
                {
                    name = item.title,
                    place_id = item.id,  // HERE IDs naturally start with "here:"
                    geometry = new Geometry
                    {
                        location = new LocationLatLng
                        {
                            lat = item.position.lat,
                            lng = item.position.lng
                        }
                    },
                    vicinity = BuildVicinity(item.address),
                    opening_hours = null!,  // HERE browse API does not provide real-time open/closed status
                    types = [originalType],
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

        private static ParserPlace ConvertToParserPlace(HerePlace place)
        {
            string phone = "";
            string website = "";
            string email = "";

            if (place.contacts?.Count > 0)
            {
                var contact = place.contacts[0];
                phone = contact.phone?.Count > 0 ? contact.phone[0].value : "";
                website = contact.www?.Count > 0 ? contact.www[0].value : "";
                email = contact.email?.Count > 0 ? contact.email[0].value : "";
            }

            // opening_hours: isOpen flag + human-readable text (e.g. "Mon-Fri 09:00-18:00")
            string openingHoursText = "";
            bool? isOpen = null;
            if (place.openingHours?.Count > 0)
            {
                var oh = place.openingHours[0];
                isOpen = oh.isOpen;
                openingHoursText = oh.text?.Count > 0 ? string.Join(" | ", oh.text) : "";
            }

            // categories → use as cuisine/description (scope field)
            string categoryText = "";
            if (place.categories?.Count > 0)
                categoryText = string.Join(", ", place.categories.Select(c => c.name).Where(n => !string.IsNullOrEmpty(n)));

            string formattedAddress = BuildFormattedAddress(place.address);
            var addressComponents = BuildAddressComponents(place.address);

            return new ParserPlace
            {
                status = "OK",
                result = new PlacesResult
                {
                    name = place.title,
                    formatted_phone_number = phone,
                    international_phone_number = phone,
                    website = website,
                    formatted_address = formattedAddress,
                    address_components = addressComponents,
                    adr_address = openingHoursText,   // reused: opening hours text
                    scope = categoryText,             // reused: category/cuisine text
                    opening_hours = isOpen.HasValue ? new OpeningHours { open_now = isOpen.Value } : null!
                }
            };
        }

        private static string BuildVicinity(HereAddress? address)
        {
            if (address is null) return "";

            var parts = new List<string>();

            if (!string.IsNullOrEmpty(address.street))
            {
                string street = address.street;
                if (!string.IsNullOrEmpty(address.houseNumber))
                    street += " " + address.houseNumber;
                parts.Add(street);
            }

            if (!string.IsNullOrEmpty(address.city))
                parts.Add(address.city);

            return parts.Count > 0 ? string.Join(", ", parts) : address.label ?? "";
        }

        private static string BuildFormattedAddress(HereAddress? address)
        {
            if (address is null) return "";

            var parts = new List<string>();

            if (!string.IsNullOrEmpty(address.street))
            {
                string street = address.street;
                if (!string.IsNullOrEmpty(address.houseNumber))
                    street += " " + address.houseNumber;
                parts.Add(street);
            }

            string city = address.city ?? "";
            if (!string.IsNullOrEmpty(address.postalCode) && !string.IsNullOrEmpty(city))
                parts.Add(address.postalCode + " " + city);
            else if (!string.IsNullOrEmpty(city))
                parts.Add(city);

            return parts.Count > 0 ? string.Join(", ", parts) : address.label ?? "";
        }

        private static List<AddressComponent> BuildAddressComponents(HereAddress? address)
        {
            var components = new List<AddressComponent>();
            if (address is null) return components;

            if (!string.IsNullOrEmpty(address.houseNumber))
                components.Add(new AddressComponent { long_name = address.houseNumber, short_name = address.houseNumber, types = ["street_number"] });

            if (!string.IsNullOrEmpty(address.street))
                components.Add(new AddressComponent { long_name = address.street, short_name = address.street, types = ["route"] });

            if (!string.IsNullOrEmpty(address.district))
                components.Add(new AddressComponent { long_name = address.district, short_name = address.district, types = ["sublocality"] });

            if (!string.IsNullOrEmpty(address.city))
                components.Add(new AddressComponent { long_name = address.city, short_name = address.city, types = ["locality"] });

            if (!string.IsNullOrEmpty(address.state))
                components.Add(new AddressComponent { long_name = address.state, short_name = address.stateCode ?? address.state, types = ["administrative_area_level_1"] });

            if (!string.IsNullOrEmpty(address.postalCode))
                components.Add(new AddressComponent { long_name = address.postalCode, short_name = address.postalCode, types = ["postal_code"] });

            if (!string.IsNullOrEmpty(address.countryName))
                components.Add(new AddressComponent { long_name = address.countryName, short_name = address.countryCode ?? address.countryName, types = ["country"] });

            return components;
        }
    }
}
