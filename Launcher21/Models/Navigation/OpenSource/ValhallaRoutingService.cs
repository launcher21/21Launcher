using Newtonsoft.Json;
using System.Globalization;
using System.Text;

namespace Launcher21
{
    /// <summary>
    /// Routing service using the public Valhalla instance (openstreetmap.de).
    /// Used for bicycling and walking in the Free tier — avoids motorways correctly.
    /// Returns route data in Google Directions API compatible format (ParserDirection).
    /// </summary>
    internal static class ValhallaRoutingService
    {
        private const string BaseUrl = "https://valhalla1.openstreetmap.de/route";
        private static readonly HttpClient _httpClient = new(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(10),
            DefaultRequestHeaders = { { "User-Agent", "Launcher21/1.0 (Android; Valhalla routing)" } }
        };

        internal static async Task<string> GetRouteAsync(LatLng origin, LatLng destination, string travelMode)
        {
            try
            {
                string costing = travelMode switch
                {
                    "bicycling" => "bicycle",
                    "walking"   => "pedestrian",
                    _           => "auto"
                };

                string language = GetCurrentLanguage();

                var requestBody = new
                {
                    locations = new[]
                    {
                        new { lon = origin.Longitude, lat = origin.Latitude },
                        new { lon = destination.Longitude, lat = destination.Latitude }
                    },
                    costing,
                    directions_options = new { language }
                };

                string json = JsonConvert.SerializeObject(requestBody);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                var response = await _httpClient.PostAsync(BaseUrl, content);
                response.EnsureSuccessStatusCode();
                string responseJson = await response.Content.ReadAsStringAsync();

                var valhalla = JsonConvert.DeserializeObject<ValhallaResponse>(responseJson);
                if (valhalla?.trip?.legs is null || valhalla.trip.legs.Count == 0)
                    return "";

                var parserDirection = ConvertToParserDirection(valhalla, travelMode, language);
                return JsonConvert.SerializeObject(parserDirection);
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return "";
            }
        }

        private static ParserDirection ConvertToParserDirection(ValhallaResponse valhalla, string travelMode, string language)
        {
            var trip = valhalla.trip!;
            var leg = trip.legs![0];

            string googleTravelMode = travelMode switch
            {
                "bicycling" => "BICYCLING",
                "walking"   => "WALKING",
                _           => "DRIVING"
            };

            double totalDistanceM = (trip.summary?.length ?? 0) * 1000;
            double totalDurationS = trip.summary?.time ?? 0;

            var steps = new List<Step>();
            double runningLat = valhalla.trip!.locations?[0].lat ?? 0;
            double runningLng = valhalla.trip.locations?[0].lon ?? 0;

            foreach (var maneuver in leg.maneuvers ?? [])
            {
                double distM = (maneuver.length ?? 0) * 1000;
                double durS  = maneuver.time ?? 0;

                string instruction = maneuver.instruction ?? "";
                string googleManeuver = MapValhallaManeuver(maneuver.type ?? 0);

                double endLat = maneuver.end_lat ?? runningLat;
                double endLng = maneuver.end_lon ?? runningLng;

                steps.Add(new Step
                {
                    distance = new Distance
                    {
                        text  = FormatDistance(distM, language),
                        value = (int)distM
                    },
                    duration = new Duration
                    {
                        text  = FormatDuration(durS, language),
                        value = (int)durS
                    },
                    html_instructions = instruction,
                    maneuver          = googleManeuver,
                    travel_mode       = googleTravelMode,
                    polyline          = new Polyline { points = "" },
                    start_location    = new StartLocation { lat = runningLat, lng = runningLng },
                    end_location      = new EndLocation  { lat = endLat,     lng = endLng },
                    transit_details   = null!
                });

                runningLat = endLat;
                runningLng = endLng;
            }

            var routeLeg = new Leg
            {
                distance = new Distance
                {
                    text  = FormatDistance(totalDistanceM, language),
                    value = (int)totalDistanceM
                },
                duration = new Duration
                {
                    text  = FormatDuration(totalDurationS, language),
                    value = (int)totalDurationS
                },
                duration_in_traffic = null!,
                start_address       = "",
                end_address         = "",
                start_location      = steps.Count > 0 ? new StartLocation { lat = steps[0].start_location.lat, lng = steps[0].start_location.lng } : new StartLocation(),
                end_location        = steps.Count > 0 ? new EndLocation   { lat = steps[^1].end_location.lat, lng = steps[^1].end_location.lng } : new EndLocation(),
                steps               = steps
            };

            string overviewPolyline5 = string.IsNullOrEmpty(leg.shape)
                ? ""
                : Polyline6ToPolyline5(leg.shape);

            return new ParserDirection
            {
                routes = new List<Route>
                {
                    new Route
                    {
                        overview_polyline = new OverviewPolyline { points = overviewPolyline5 },
                        legs              = new List<Leg> { routeLeg },
                        summary           = "",
                        copyrights        = "© OpenStreetMap contributors, Valhalla",
                        bounds            = new Bounds()
                    }
                },
                status = "OK"
            };
        }

        /// <summary>Decodes a Valhalla polyline-6 string and re-encodes it as polyline-5 (Google format).</summary>
        private static string Polyline6ToPolyline5(string polyline6)
        {
            try
            {
                var coords = DecodePolyline(polyline6, 1e6);
                return EncodePolyline(coords, 1e5);
            }
            catch { return ""; }
        }

        private static List<(double lat, double lng)> DecodePolyline(string encoded, double factor)
        {
            var result = new List<(double, double)>();
            int index = 0, len = encoded.Length;
            int lat = 0, lng = 0;
            while (index < len)
            {
                int b, shift = 0, result2 = 0;
                do { b = encoded[index++] - 63; result2 |= (b & 0x1f) << shift; shift += 5; } while (b >= 0x20);
                lat += (result2 & 1) != 0 ? ~(result2 >> 1) : result2 >> 1;
                shift = 0; result2 = 0;
                do { b = encoded[index++] - 63; result2 |= (b & 0x1f) << shift; shift += 5; } while (b >= 0x20);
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

        private static string MapValhallaManeuver(int type) => type switch
        {
            1 or 2 or 3 => "",               // start / start right / start left
            4 or 5 or 6 => "",               // destination
            9           => "turn-slight-right",
            10          => "turn-right",
            11          => "turn-sharp-right",
            12 or 13    => "uturn-left",
            14          => "turn-sharp-left",
            15          => "turn-left",
            16          => "turn-slight-left",
            25          => "merge",
            26          => "roundabout-left",
            27          => "roundabout-right",
            _           => "straight"
        };

        private static string GetCurrentLanguage()
        {
            string lang = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            // Valhalla language codes
            return lang switch
            {
                "de" => "de-DE",
                "fr" => "fr-FR",
                "es" => "es-ES",
                "it" => "it-IT",
                "nl" => "nl-NL",
                "pl" => "pl-PL",
                "pt" => "pt-PT",
                "ru" => "ru-RU",
                _    => "en-US"
            };
        }

        private static string FormatDistance(double meters, string language)
        {
            if (meters >= 1000)
            {
                double km = meters / 1000.0;
                return language.StartsWith("de") || language.StartsWith("fr") || language.StartsWith("es") || language.StartsWith("it") || language.StartsWith("nl") || language.StartsWith("pl") || language.StartsWith("pt") || language.StartsWith("ru")
                    ? km.ToString("F1", CultureInfo.InvariantCulture) + " km"
                    : km.ToString("F1", CultureInfo.InvariantCulture) + " km";
            }
            return (int)meters + " m";
        }

        private static string FormatDuration(double seconds, string language)
        {
            var ts = TimeSpan.FromSeconds(seconds);
            bool isDe = language.StartsWith("de");
            if (ts.TotalHours >= 1)
                return isDe
                    ? $"{(int)ts.TotalHours} Std. {ts.Minutes} Min."
                    : $"{(int)ts.TotalHours} hr {ts.Minutes} min";
            return isDe ? $"{ts.Minutes} Min." : $"{ts.Minutes} min";
        }

        // ── Valhalla response model ──────────────────────────────────────────

        private class ValhallaResponse
        {
            public ValhallaTrip? trip { get; set; }
        }

        private class ValhallaTrip
        {
            public List<ValhallaLeg>?      legs      { get; set; }
            public ValhallaSummary?        summary   { get; set; }
            public List<ValhallaLocation>? locations { get; set; }
        }

        private class ValhallaLeg
        {
            public List<ValhallaManeuver>? maneuvers { get; set; }
            public string? shape { get; set; }  // Polyline-6 encoded route geometry
        }

        private class ValhallaManeuver
        {
            public int?    type        { get; set; }
            public string? instruction { get; set; }
            public double? length      { get; set; }  // km
            public double? time        { get; set; }  // seconds
            public double? end_lat     { get; set; }
            public double? end_lon     { get; set; }
        }

        private class ValhallaSummary
        {
            public double length { get; set; }  // km
            public double time   { get; set; }  // seconds
        }

        private class ValhallaLocation
        {
            public double lat { get; set; }
            public double lon { get; set; }
        }
    }
}
