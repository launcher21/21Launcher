using Newtonsoft.Json;
using System.Globalization;

namespace Launcher21
{
    /// <summary>
    /// Public transit routing via Transitous (https://transitous.org),
    /// a community-run MOTIS routing instance with worldwide GTFS data.
    /// Used for transit routing in the Free tier.
    /// Returns route data in Google Directions API compatible format (ParserDirection).
    ///
    /// API endpoint: https://api.transitous.org/api/v1/plan (MOTIS)
    /// No registration or API key required.
    /// </summary>
    internal static class TransitousRoutingService
    {
        private const string BaseUrl = "https://api.transitous.org/api/v1/plan";
        private static readonly HttpClient _httpClient = new(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(30),
            DefaultRequestHeaders = { { "User-Agent", "Launcher21/1.0 (Android; Transitous routing)" } }
        };

        internal static async Task<string> GetRouteAsync(LatLng origin, LatLng destination,
            DateTime departureTime = default, DateTime arrivalTime = default)
        {
            try
            {
                bool arriveBy = arrivalTime != default && departureTime == default;
                DateTime routeTime = arriveBy ? arrivalTime : (departureTime != default ? departureTime : DateTime.Now);

                // MOTIS API expects ISO 8601 UTC timestamp
                string time = routeTime.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                string language = GetCurrentLanguage();

                string fromPlace = origin.Latitude.ToString(CultureInfo.InvariantCulture) + "," +
                                   origin.Longitude.ToString(CultureInfo.InvariantCulture);
                string toPlace   = destination.Latitude.ToString(CultureInfo.InvariantCulture) + "," +
                                   destination.Longitude.ToString(CultureInfo.InvariantCulture);

                string url = $"{BaseUrl}?fromPlace={fromPlace}&toPlace={toPlace}" +
                             $"&time={Uri.EscapeDataString(time)}&numItineraries=1" +
                             $"&arriveBy={arriveBy.ToString(CultureInfo.InvariantCulture).ToLower()}";

                string json = await _httpClient.GetStringAsync(url);
                var motisResponse = JsonConvert.DeserializeObject<MotisResponse>(json);

                var itineraries = motisResponse?.itineraries;
                if (itineraries is null || itineraries.Count == 0)
                    return "";

                var parserDirection = ConvertToParserDirection(itineraries[0], language);
                return JsonConvert.SerializeObject(parserDirection);
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static ParserDirection ConvertToParserDirection(MotisItinerary itinerary, string language)
        {
            double totalDistanceM = itinerary.legs?.Sum(l => l.distance ?? 0) ?? 0;
            double totalDurationS = itinerary.duration ?? 0;

            var departureLocal = ParseIsoTime(itinerary.startTime).LocalDateTime;
            var arrivalLocal   = ParseIsoTime(itinerary.endTime).LocalDateTime;
            int departureUnixSec = (int)ParseIsoTime(itinerary.startTime).ToUnixTimeSeconds();
            int arrivalUnixSec   = (int)ParseIsoTime(itinerary.endTime).ToUnixTimeSeconds();

            var steps = new List<Step>();

            var legList = itinerary.legs ?? [];
            for (int legIdx = 0; legIdx < legList.Count; legIdx++)
            {
                var leg = legList[legIdx];
                bool isLastLeg = legIdx == legList.Count - 1;
                string mode = (leg.mode ?? "WALK").ToUpperInvariant();
                bool isTransit = mode != "WALK" && mode != "BICYCLE";
                string travelMode = mode switch
                {
                    "WALK"     => "WALKING",
                    "BICYCLE" => "BICYCLING",
                    _         => "TRANSIT"
                };

                double legDistM = leg.distance ?? 0;
                double legDurS  = leg.duration ?? 0;
                double startLat = leg.from?.lat ?? 0;
                double startLng = leg.from?.lon ?? 0;
                double endLat   = leg.to?.lat   ?? 0;
                double endLng   = leg.to?.lon   ?? 0;

                TransitDetails? transitDetails = null;
                if (isTransit)
                {
                    // MOTIS stores departure on from.departure, arrival on to.arrival
                    var legDep = ParseIsoTime(leg.from?.departure ?? leg.startTime);
                    var legArr = ParseIsoTime(leg.to?.arrival    ?? leg.endTime);

                    transitDetails = new TransitDetails
                    {
                        departure_stop = new DepartureStop
                        {
                            name     = (leg.from?.name ?? "").Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Trim(),
                            location = new LocationLatLng { lat = startLat, lng = startLng }
                        },
                        arrival_stop = new ArrivalStop
                        {
                            name     = (leg.to?.name ?? "").Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Trim(),
                            location = new LocationLatLng { lat = endLat, lng = endLng }
                        },
                        departure_time = new DepartureTime
                        {
                            text  = legDep.LocalDateTime.ToString("HH:mm"),
                            value = (int)legDep.ToUnixTimeSeconds()
                        },
                        arrival_time = new ArrivalTime
                        {
                            text  = legArr.LocalDateTime.ToString("HH:mm"),
                            value = (int)legArr.ToUnixTimeSeconds()
                        },
                        line = new Line
                        {
                            short_name = leg.routeShortName ?? leg.displayName ?? "",
                            name       = leg.routeLongName  ?? leg.displayName ?? "",
                            vehicle    = new Vehicle { type = MapModeToVehicleType(mode), name = mode, icon = "", local_icon = "" },
                            agencies   = [],
                            color      = leg.routeColor    ?? "",
                            text_color = leg.routeTextColor ?? ""
                        },
                        headsign        = leg.headsign ?? "",
                        num_stops       = leg.intermediateStops?.Count ?? 0,
                        trip_short_name = leg.routeShortName ?? leg.displayName ?? ""
                    };
                }

                // Convert precision-7 polyline to standard polyline5 for map rendering
                string legPolyline = "";
                if (!string.IsNullOrEmpty(leg.legGeometry?.points))
                {
                    var pts = DecodeLegGeometry(leg.legGeometry!);
                    legPolyline = EncodePolyline(pts, GooglePolylineFactor);
                }

                steps.Add(new Step
                {
                    distance          = new Distance { text = FormatDistance(legDistM, language), value = (int)legDistM },
                    duration          = new Duration  { text = FormatDuration(legDurS,  language), value = (int)legDurS  },
                    html_instructions = BuildInstruction(leg, language, isLastLeg),
                    maneuver          = "",
                    travel_mode       = travelMode,
                    polyline          = new Polyline { points = legPolyline },
                    start_location    = new StartLocation { lat = startLat, lng = startLng },
                    end_location      = new EndLocation   { lat = endLat,   lng = endLng   },
                    transit_details   = transitDetails!
                });
            }

            string overviewPolyline = BuildOverviewPolyline(legList);

            var routeLeg = new Leg
            {
                distance            = new Distance     { text = FormatDistance(totalDistanceM, language), value = (int)totalDistanceM },
                duration            = new Duration     { text = FormatDuration(totalDurationS, language), value = (int)totalDurationS },
                duration_in_traffic = null!,
                start_address       = itinerary.legs?.FirstOrDefault()?.from?.name ?? "",
                end_address         = itinerary.legs?.LastOrDefault()?.to?.name   ?? "",
                start_location      = steps.Count > 0 ? new StartLocation { lat = steps[0].start_location.lat,   lng = steps[0].start_location.lng   } : new StartLocation(),
                end_location        = steps.Count > 0 ? new EndLocation   { lat = steps[^1].end_location.lat,   lng = steps[^1].end_location.lng   } : new EndLocation(),
                steps               = steps,
                departure_time      = new DepartureTime { text = departureLocal.ToString("HH:mm"), value = departureUnixSec },
                arrival_time        = new ArrivalTime   { text = arrivalLocal.ToString("HH:mm"),   value = arrivalUnixSec   }
            };

            return new ParserDirection
            {
                routes = new List<Route>
                {
                    new Route
                    {
                        overview_polyline = new OverviewPolyline { points = overviewPolyline },
                        legs              = new List<Leg> { routeLeg },
                        summary           = "",
                        copyrights        = "© OpenStreetMap contributors, Transitous/OTP",
                        bounds            = new Bounds()
                    }
                },
                status = "OK"
            };
        }

        // ── Polyline helpers ──────────────────────────────────────────────────────

        // MOTIS uses precision-7 polyline encoding (factor 1e7)
        private const double MotisPolylineFactor = 1e7;
        // Google Maps / OTP5 uses precision-5 (factor 1e5)
        private const double GooglePolylineFactor = 1e5;

        private static string BuildOverviewPolyline(List<MotisLeg> legs)
        {
            try
            {
                var allPoints = new List<(double lat, double lng)>();
                foreach (var leg in legs)
                {
                    string? encoded = leg.legGeometry?.points;
                    if (string.IsNullOrEmpty(encoded)) continue;
                    var pts = DecodeLegGeometry(leg.legGeometry!);
                    if (allPoints.Count > 0 && pts.Count > 0)
                        pts.RemoveAt(0);
                    allPoints.AddRange(pts);
                }
                // Re-encode as standard polyline5 for the map renderer
                return EncodePolyline(allPoints, GooglePolylineFactor);
            }
            catch { return ""; }
        }

        // MOTIS liefert standardmäßig precision 7; fehlt das Feld (0), ebenfalls 7 annehmen.
        // Ungültige Punkte verwerfen, sonst zoomt die Karte auf die ganze Welt.
        private static List<(double lat, double lng)> DecodeLegGeometry(MotisGeometry geometry)
        {
            if (string.IsNullOrEmpty(geometry.points)) return [];
            double factor = geometry.precision is 0 or 7 ? MotisPolylineFactor : Math.Pow(10, geometry.precision);
            var pts = DecodePolyline(geometry.points, factor);
            pts.RemoveAll(p => double.IsNaN(p.lat) || double.IsNaN(p.lng) || Math.Abs(p.lat) > 90 || Math.Abs(p.lng) > 180);
            return pts;
        }

        private static DateTimeOffset ParseIsoTime(string? iso)
        {
            if (string.IsNullOrEmpty(iso)) return DateTimeOffset.Now;
            return DateTimeOffset.TryParse(iso, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt)
                ? dt : DateTimeOffset.Now;
        }

        private static List<(double lat, double lng)> DecodePolyline(string encoded, double factor)
        {
            var result = new List<(double, double)>();
            int index = 0, len = encoded.Length;
            long lat = 0, lng = 0;
            while (index < len)
            {
                int b, shift = 0;
                long result2 = 0;
                do { b = encoded[index++] - 63; result2 |= (long)(b & 0x1f) << shift; shift += 5; } while (b >= 0x20);
                lat += (result2 & 1) != 0 ? ~(result2 >> 1) : result2 >> 1;
                shift = 0; result2 = 0;
                do { b = encoded[index++] - 63; result2 |= (long)(b & 0x1f) << shift; shift += 5; } while (b >= 0x20);
                lng += (result2 & 1) != 0 ? ~(result2 >> 1) : result2 >> 1;
                result.Add((lat / factor, lng / factor));
            }
            return result;
        }

        private static string EncodePolyline(List<(double lat, double lng)> coords, double factor)
        {
            var sb = new System.Text.StringBuilder();
            int prevLat = 0, prevLng = 0;
            foreach (var (lat, lng) in coords)
            {
                int iLat = (int)Math.Round(lat * factor);
                int iLng = (int)Math.Round(lng * factor);
                EncodeValue(sb, iLat - prevLat);
                EncodeValue(sb, iLng - prevLng);
                prevLat = iLat; prevLng = iLng;
            }
            return sb.ToString();
        }

        private static void EncodeValue(System.Text.StringBuilder sb, int value)
        {
            value = value < 0 ? ~(value << 1) : value << 1;
            while (value >= 0x20) { sb.Append((char)((0x20 | (value & 0x1f)) + 63)); value >>= 5; }
            sb.Append((char)(value + 63));
        }

        // ── Formatting helpers ────────────────────────────────────────────────────

        private static string BuildInstruction(MotisLeg leg, string language, bool isLastLeg = false)
        {
            string mode = (leg.mode ?? "WALK").ToUpperInvariant();
            if (mode != "WALK" && mode != "BICYCLE")
            {
                string line = leg.routeShortName ?? leg.displayName ?? leg.routeLongName ?? "";
                string to   = (leg.to?.name ?? "").Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Trim();
                string head = leg.headsign ?? "";
                return string.IsNullOrEmpty(head) ? $"{line} → {to}" : $"{line} ({head}) → {to}";
            }
            if (mode == "BICYCLE")
                return language == "de" ? "Fahrrad" : "Bicycle";
            // WALK
            if (isLastLeg)
                return language == "de" ? "Zu Fuß zum Ziel" : "Walk to destination";
            string dest = (leg.to?.name ?? "").Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Trim();
            if (!string.IsNullOrEmpty(dest) && dest != "END" && dest != "START")
                return language == "de" ? $"Zu Fuß nach {dest}" : $"Walk to {dest}";
            return language == "de" ? "Zu Fuß" : "Walk";
        }

        private static string FormatDistance(double meters, string language)
        {
            if (meters >= 1000)
                return (meters / 1000).ToString("0.#", CultureInfo.InvariantCulture) + " km";
            return ((int)meters).ToString() + " m";
        }

        private static string FormatDuration(double seconds, string language)
        {
            int totalMin = (int)(seconds / 60);
            int hours = totalMin / 60;
            int mins  = totalMin % 60;
            if (language.StartsWith("de"))
                return hours > 0 ? $"{hours} Std. {mins} Min." : $"{mins} Min.";
            return hours > 0 ? $"{hours} hr {mins} min" : $"{mins} min";
        }

        private static string MapModeToVehicleType(string mode) => mode switch
        {
            "TRAM"      => "TRAM",
            "SUBWAY"    => "SUBWAY",
            "RAIL"      => "HEAVY_RAIL",
            "BUS"       => "BUS",
            "FERRY"     => "FERRY",
            "GONDOLA"   => "GONDOLA",
            "FUNICULAR" => "FUNICULAR",
            _           => "BUS"
        };

        private static string GetCurrentLanguage()
        {
            string lang = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return lang switch
            {
                "de" => "de",
                "fr" => "fr",
                "es" => "es",
                "it" => "it",
                "nl" => "nl",
                "pl" => "pl",
                _    => "en"
            };
        }

        // ── MOTIS REST response models ─────────────────────────────────────────────

        private class MotisResponse
        {
            public List<MotisItinerary>? itineraries { get; set; }
        }

        private class MotisItinerary
        {
            public string?          startTime { get; set; }  // ISO 8601 UTC
            public string?          endTime   { get; set; }  // ISO 8601 UTC
            public double?          duration  { get; set; }  // seconds
            public List<MotisLeg>?  legs      { get; set; }
        }

        private class MotisLeg
        {
            public string?           mode              { get; set; }
            public string?           startTime         { get; set; }  // ISO 8601 UTC
            public string?           endTime           { get; set; }  // ISO 8601 UTC
            public double?           duration          { get; set; }  // seconds
            public double?           distance          { get; set; }  // meters
            public string?           routeShortName    { get; set; }
            public string?           routeLongName     { get; set; }
            public string?           displayName       { get; set; }
            public string?           routeColor        { get; set; }
            public string?           routeTextColor    { get; set; }
            public string?           headsign          { get; set; }
            public MotisPlace?       from              { get; set; }
            public MotisPlace?       to                { get; set; }
            public MotisGeometry?    legGeometry       { get; set; }
            public List<MotisPlace>? intermediateStops { get; set; }
        }

        private class MotisPlace
        {
            public string? name      { get; set; }
            public double  lat       { get; set; }
            public double  lon       { get; set; }
            public string? departure { get; set; }  // ISO 8601 UTC (for from)
            public string? arrival   { get; set; }  // ISO 8601 UTC (for to)
        }

        private class MotisGeometry
        {
            public string? points    { get; set; }  // precision-7 encoded polyline
            public int     precision { get; set; }  // 7 for MOTIS, 5 for standard
        }
    }
}
