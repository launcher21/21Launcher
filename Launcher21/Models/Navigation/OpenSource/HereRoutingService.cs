using Newtonsoft.Json;
using System.Globalization;
using System.Text;

namespace Launcher21
{
    /// <summary>
    /// Routing service using HERE Routing API v8 for Standard and Premium tiers.
    /// Supports driving, bicycling, and walking with real-time traffic data.
    /// Returns route data in Google Directions API compatible format (ParserDirection).
    ///
    /// Endpoint: https://router.hereapi.com/v8/routes
    /// Free tier: 250,000 requests/month (shared with all HERE APIs).
    /// </summary>
    internal static class HereRoutingService
    {
        private const string BaseUrl = "https://router.hereapi.com/v8/routes";
        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(60) };
        private static readonly int[] _decodingTable = BuildDecodingTable();

        private static string GetApiKey() => global::Launcher21.NavigationSettingsDialog.GetHereApiKey();

        /// <summary>
        /// Queries the HERE Routing API v8 and returns the result as a JSON string
        /// compatible with the Google Directions API format (ParserDirection).
        /// Populates <c>duration_in_traffic</c> when real-time traffic delay data is available.
        /// </summary>
        internal static async Task<string> GetRouteAsync(LatLng origin, LatLng destination, string travelMode)
        {
            try
            {
                string apiKey = GetApiKey();
                if (string.IsNullOrEmpty(apiKey) || apiKey == "YOUR_HERE_API_KEY_HERE")
                    return "";

                string language = GetCurrentLanguage();
                string transportMode = MapTravelMode(travelMode);
                string departureParam = transportMode == "car" ? "&departure=now" : "";
                string url = $"{BaseUrl}?origin={FormatCoordinate(origin)}&destination={FormatCoordinate(destination)}" +
                             $"&transportMode={transportMode}&return=summary,travelSummary,polyline,actions,instructions" +
                             $"{departureParam}&lang={language}&apiKey={apiKey}";

                string json = await _httpClient.GetStringAsync(url);
                var response = JsonConvert.DeserializeObject<HereRoutingResponse>(json);

                if (response?.routes is null || response.routes.Count == 0)
                    return "";

                var parserDirection = ConvertToParserDirection(response, travelMode, language);
                return JsonConvert.SerializeObject(parserDirection);
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static string MapTravelMode(string travelMode) => travelMode switch
        {
            "driving" => "car",
            "bicycling" => "bicycle",
            _ => "pedestrian"
        };

        private static string FormatCoordinate(LatLng latLng) =>
            latLng.Latitude.ToString(CultureInfo.InvariantCulture) + "," +
            latLng.Longitude.ToString(CultureInfo.InvariantCulture);

private static string GetCurrentLanguage()
{
    try
    {
        return Android.App.Application.Context.Resources?.Configuration?.Locales?.Get(0)?.Language ?? "en";
    }
    catch { return "en"; }
}

        private static ParserDirection ConvertToParserDirection(HereRoutingResponse response, string travelMode, string language)
        {
            var sections = response.routes[0].sections;

            double totalDistance = 0, totalBaseDuration = 0, totalTrafficDuration = 0, totalTrafficDelay = 0;
            var allPolylinePoints = new List<(double lat, double lng)>();
            var allSteps = new List<Step>();

            string googleTravelMode = travelMode switch
            {
                "driving" => "DRIVING",
                "bicycling" => "BICYCLING",
                _ => "WALKING"
            };

            foreach (var section in sections)
            {
                var secSummary = section.travelSummary;
                double secBase = secSummary?.baseDuration > 0 ? secSummary.baseDuration : (secSummary?.duration ?? 0);
                totalDistance += secSummary?.length ?? 0;
                totalBaseDuration += secBase;
                totalTrafficDuration += secSummary?.duration ?? secBase;
                totalTrafficDelay += secSummary?.trafficDelay ?? 0;

                var pts = !string.IsNullOrEmpty(section.polyline)
                    ? DecodeHereFlexPolyline(section.polyline)
                    : new List<(double lat, double lng)>();

                allPolylinePoints.AddRange(pts);
                allSteps.AddRange(BuildSteps(section, pts, googleTravelMode, language));
            }

            // Use route-level summary (from return=summary) when section aggregation gives 0
            var routeSummary = response.routes[0].summary;
            if (routeSummary is not null && routeSummary.length > 0)
            {
                totalDistance = routeSummary.length;
                double routeBase = routeSummary.baseDuration > 0 ? routeSummary.baseDuration : routeSummary.duration;
                totalBaseDuration = routeBase;
                totalTrafficDuration = routeSummary.duration;
                totalTrafficDelay = routeSummary.trafficDelay;
            }

            // Last resort: sum from actions when both summary sources give 0
            if (totalDistance == 0 && totalBaseDuration == 0)
            {
                foreach (var section in sections)
                {
                    if (section.actions is null) continue;
                    foreach (var action in section.actions)
                    {
                        totalDistance += action.length;
                        totalBaseDuration += action.duration;
                    }
                }
                totalTrafficDuration = totalBaseDuration;
                totalTrafficDelay = 0;
            }

            var firstSection = sections[0];
            var lastSection = sections[^1];

            double startLat = firstSection.departure?.place?.location?.lat ?? (allPolylinePoints.Count > 0 ? allPolylinePoints[0].lat : 0);
            double startLng = firstSection.departure?.place?.location?.lng ?? (allPolylinePoints.Count > 0 ? allPolylinePoints[0].lng : 0);
            double endLat = lastSection.arrival?.place?.location?.lat ?? (allPolylinePoints.Count > 0 ? allPolylinePoints[^1].lat : 0);
            double endLng = lastSection.arrival?.place?.location?.lng ?? (allPolylinePoints.Count > 0 ? allPolylinePoints[^1].lng : 0);

            var leg = new Leg
            {
                departure_time = BuildDepartureTime(firstSection.departure?.time) ?? null!,
                arrival_time = BuildArrivalTime(lastSection.arrival?.time) ?? null!,
                distance = new Distance
                {
                    text = OsrmRoutingService.FormatDistance(totalDistance, language),
                    value = (int)totalDistance
                },
                duration = new Duration
                {
                    text = OsrmRoutingService.FormatDuration(totalBaseDuration, language),
                    value = (int)totalBaseDuration
                },
                duration_in_traffic = totalTrafficDelay > 0
                    ? new DurationInTraffic
                    {
                        text = OsrmRoutingService.FormatDuration(totalTrafficDuration, language),
                        value = (int)totalTrafficDuration
                    }
                    : null!,
                start_address = "",
                end_address = "",
                start_location = new StartLocation { lat = startLat, lng = startLng },
                end_location = new EndLocation { lat = endLat, lng = endLng },
                steps = allSteps
            };

            var route = new Route
            {
                overview_polyline = new OverviewPolyline { points = EncodeGooglePolyline(allPolylinePoints) },
                legs = [leg],
                summary = "",
                copyrights = "© HERE Maps",
                bounds = CalculateBounds(startLat, startLng, endLat, endLng, allPolylinePoints)
            };

            return new ParserDirection { routes = [route], status = "OK" };
        }

        private static List<Step> BuildSteps(HereRoutingSection section,
            List<(double lat, double lng)> polylinePoints, string travelMode, string language)
        {
            var actions = section.actions;

            if (actions is null || actions.Count == 0)
            {
                double dist = section.travelSummary?.length ?? 0;
                double dur = section.travelSummary?.duration ?? 0;
                double sLat = section.departure?.place?.location?.lat ?? 0;
                double sLng = section.departure?.place?.location?.lng ?? 0;
                double eLat = section.arrival?.place?.location?.lat ?? 0;
                double eLng = section.arrival?.place?.location?.lng ?? 0;

                return
                [
                    new Step
                    {
                        distance = new Distance { text = OsrmRoutingService.FormatDistance(dist, language), value = (int)dist },
                        duration = new Duration { text = OsrmRoutingService.FormatDuration(dur, language), value = (int)dur },
                        html_instructions = language == "de" ? "Fahren Sie zum Ziel" : "Head to destination",
                        maneuver = "",
                        travel_mode = travelMode,
                        polyline = new Polyline { points = EncodeGooglePolyline(polylinePoints) },
                        start_location = new StartLocation { lat = sLat, lng = sLng },
                        end_location = new EndLocation { lat = eLat, lng = eLng },
                        transit_details = null!
                    }
                ];
            }

            var steps = new List<Step>();
            int maxIdx = Math.Max(polylinePoints.Count - 1, 0);

            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                int startOffset = Math.Min(action.offset, maxIdx);
                int endOffset = i < actions.Count - 1
                    ? Math.Min(actions[i + 1].offset, maxIdx)
                    : maxIdx;
                if (endOffset < startOffset) endOffset = startOffset;

                double sLat = polylinePoints.Count > 0 ? polylinePoints[startOffset].lat : 0;
                double sLng = polylinePoints.Count > 0 ? polylinePoints[startOffset].lng : 0;
                double eLat = polylinePoints.Count > 0 ? polylinePoints[endOffset].lat : 0;
                double eLng = polylinePoints.Count > 0 ? polylinePoints[endOffset].lng : 0;

                int count = endOffset - startOffset + 1;
                var segment = polylinePoints.Count > 0 && count > 0
                    ? polylinePoints.GetRange(startOffset, Math.Min(count, polylinePoints.Count - startOffset))
                    : new List<(double, double)> { (sLat, sLng) };

                steps.Add(new Step
                {
                    distance = new Distance
                    {
                        text = OsrmRoutingService.FormatDistance(action.length, language),
                        value = (int)action.length
                    },
                    duration = new Duration
                    {
                        text = OsrmRoutingService.FormatDuration(action.duration, language),
                        value = (int)action.duration
                    },
                    html_instructions = action.instruction ?? "",
                    maneuver = MapHereAction(action.action, action.direction ?? ""),
                    travel_mode = travelMode,
                    polyline = new Polyline { points = EncodeGooglePolyline(segment) },
                    start_location = new StartLocation { lat = sLat, lng = sLng },
                    end_location = new EndLocation { lat = eLat, lng = eLng },
                    transit_details = null!
                });
            }

            return steps;
        }

        private static DepartureTime? BuildDepartureTime(string? iso8601)
        {
            if (iso8601 is null || !DateTime.TryParse(iso8601, null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
                return null;
            return new DepartureTime
            {
                text = dt.ToLocalTime().ToString("HH:mm"),
                time_zone = TimeZoneInfo.Local.Id,
                value = (int)dt.ToUniversalTime()
                    .Subtract(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds
            };
        }

        private static ArrivalTime? BuildArrivalTime(string? iso8601)
        {
            if (iso8601 is null || !DateTime.TryParse(iso8601, null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
                return null;
            return new ArrivalTime
            {
                text = dt.ToLocalTime().ToString("HH:mm"),
                time_zone = TimeZoneInfo.Local.Id,
                value = (int)dt.ToUniversalTime()
                    .Subtract(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds
            };
        }

        private static string MapHereAction(string action, string direction) =>
            (action, direction) switch
            {
                ("depart", _) => "",
                ("arrive", _) => "",
                ("turn", "left") => "turn-left",
                ("turn", "right") => "turn-right",
                ("turn", "slightLeft") => "turn-slight-left",
                ("turn", "slightRight") => "turn-slight-right",
                ("turn", "sharpLeft") => "turn-sharp-left",
                ("turn", "sharpRight") => "turn-sharp-right",
                ("turn", "uTurn") => "uturn-left",
                ("continue", _) => "straight",
                ("rampBoard", "left") => "ramp-left",
                ("rampBoard", "right") => "ramp-right",
                ("rampExit", "left") => "ramp-left",
                ("rampExit", "right") => "ramp-right",
                ("roundaboutEnter", _) => "roundabout-left",
                ("roundaboutExit", _) => "roundabout-right",
                ("merge", _) => "merge",
                _ => ""
            };

        private static Bounds CalculateBounds(double sLat, double sLng, double eLat, double eLng,
            List<(double lat, double lng)> points)
        {
            double minLat = Math.Min(sLat, eLat);
            double maxLat = Math.Max(sLat, eLat);
            double minLng = Math.Min(sLng, eLng);
            double maxLng = Math.Max(sLng, eLng);

            foreach (var (lat, lng) in points)
            {
                minLat = Math.Min(minLat, lat);
                maxLat = Math.Max(maxLat, lat);
                minLng = Math.Min(minLng, lng);
                maxLng = Math.Max(maxLng, lng);
            }

            return new Bounds
            {
                northeast = new Northeast { lat = maxLat, lng = maxLng },
                southwest = new Southwest { lat = minLat, lng = minLng }
            };
        }

        // ── HERE Flexible Polyline Decoder ──────────────────────────────────────

        private static int[] BuildDecodingTable()
        {
            const string lookup = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
            var table = new int[128];
            Array.Fill(table, -1);
            for (int i = 0; i < lookup.Length; i++) table[lookup[i]] = i;
            return table;
        }

        internal static List<(double lat, double lng)> DecodeHereFlexPolyline(string encoded)
        {
            int index = 0;
            (long version, index) = DecodeUnsignedVarint(encoded, index);
            if (version != 1) return [];

            (long header, index) = DecodeUnsignedVarint(encoded, index);
            int precision = (int)(header & 0xF);
            bool has3D = ((header >> 4) & 0x7) > 0;
            double factor = Math.Pow(10, precision);

            var result = new List<(double, double)>();
            long latAccum = 0, lngAccum = 0;

            while (index < encoded.Length)
            {
                (long latDelta, index) = DecodeSignedVarint(encoded, index);
                latAccum += latDelta;
                (long lngDelta, index) = DecodeSignedVarint(encoded, index);
                lngAccum += lngDelta;
                if (has3D) (_, index) = DecodeSignedVarint(encoded, index);
                result.Add(((double)latAccum / factor, (double)lngAccum / factor));
            }

            return result;
        }

        private static (long value, int index) DecodeUnsignedVarint(string encoded, int index)
        {
            long result = 0;
            int shift = 0;
            while (index < encoded.Length)
            {
                char ch = encoded[index++];
                int c = ch < 128 ? _decodingTable[ch] : -1;
                if (c < 0) break;
                result |= (long)(c & 0x1F) << shift;
                if ((c & 0x20) == 0) break;
                shift += 5;
            }
            return (result, index);
        }

        private static (long value, int index) DecodeSignedVarint(string encoded, int index)
        {
            (long result, index) = DecodeUnsignedVarint(encoded, index);
            if ((result & 1) != 0) result = ~result;
            result >>= 1;
            return (result, index);
        }

        // ── Google Polyline Encoder ─────────────────────────────────────────────

        internal static string EncodeGooglePolyline(List<(double lat, double lng)> coords)
        {
            if (coords.Count == 0) return "";
            var sb = new StringBuilder();
            double prevLat = 0, prevLng = 0;
            foreach (var (lat, lng) in coords)
            {
                AppendGoogleEncoded(sb, lat - prevLat);
                AppendGoogleEncoded(sb, lng - prevLng);
                prevLat = lat;
                prevLng = lng;
            }
            return sb.ToString();
        }

        private static void AppendGoogleEncoded(StringBuilder sb, double value)
        {
            int e5 = (int)Math.Round(value * 1e5);
            int v = e5 < 0 ? ~(e5 << 1) : e5 << 1;
            while (v >= 0x20)
            {
                sb.Append((char)((0x20 | (v & 0x1F)) + 63));
                v >>= 5;
            }
            sb.Append((char)(v + 63));
        }

        // ── Response Model Classes ──────────────────────────────────────────────

        private class HereRoutingResponse
        {
            public List<HereRoutingRoute> routes { get; set; } = null!;
        }

        private class HereRoutingRoute
        {
            public List<HereRoutingSection> sections { get; set; } = null!;
            public HereRouteSummary? summary { get; set; }
        }

        private class HereRouteSummary
        {
            public double duration { get; set; }
            public double length { get; set; }
            public double baseDuration { get; set; }
            public double trafficDelay { get; set; }
        }

        private class HereRoutingSection
        {
            public HereDepartureArrival? departure { get; set; }
            public HereDepartureArrival? arrival { get; set; }
            public HereTravelSummary? travelSummary { get; set; }
            public string? polyline { get; set; }
            public List<HereTurnByTurnAction>? actions { get; set; }
        }

        private class HereDepartureArrival
        {
            public string? time { get; set; }
            public HerePlaceInfo? place { get; set; }
        }

        private class HerePlaceInfo
        {
            public HereGeoLocation? location { get; set; }
        }

        private class HereGeoLocation
        {
            public double lat { get; set; }
            public double lng { get; set; }
        }

        private class HereTravelSummary
        {
            public double duration { get; set; }
            public double length { get; set; }
            public double baseDuration { get; set; }
            public double trafficDelay { get; set; }
        }

        private class HereTurnByTurnAction
        {
            public string action { get; set; } = null!;
            public string? direction { get; set; }
            public double duration { get; set; }
            public double length { get; set; }
            public string? instruction { get; set; }
            public int offset { get; set; }
        }
    }
}
