using Newtonsoft.Json;
using System.Globalization;

namespace Launcher21
{
    /// <summary>
    /// Transit routing service using the HERE Public Transit API v8 (Standard tier).
    /// Returns route data in Google Directions API compatible format (ParserDirection).
    /// 
    /// Endpoints:
    ///   - Routes:     https://transit.router.hereapi.com/v8/routes
    ///   - Stations:   https://transit.router.hereapi.com/v8/stations (future use)
    ///   - Departures: https://transit.router.hereapi.com/v8/departures (future use)
    /// 
    /// Free tier: 250 000 requests/month (shared with all HERE APIs), no credit card.
    /// </summary>
    internal static class HereTransitService
    {
        private const string RoutesUrl = "https://transit.router.hereapi.com/v8/routes";
        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(30) };

        private static string GetApiKey() => global::Launcher21.NavigationSettingsDialog.GetHereApiKey();

        /// <summary>
        /// Queries the HERE Transit API and returns the result as a JSON string
        /// compatible with the Google Directions API format (ParserDirection).
        /// </summary>
        internal static async Task<string> GetRouteAsync(LatLng origin, LatLng destination,
            DateTime departureTime = default, DateTime arrivalTime = default)
        {
            try
            {
                string apiKey = GetApiKey();
                if (string.IsNullOrEmpty(apiKey) || apiKey == "YOUR_HERE_API_KEY_HERE")
                    return "";

                string language = GetCurrentLanguage();
                string originStr = FormatCoordinate(origin);
                string destStr = FormatCoordinate(destination);

                string url = $"{RoutesUrl}?origin={originStr}&destination={destStr}&lang={language}&return=polyline,travelSummary,intermediate&apiKey={apiKey}";

                // Departure or arrival time
                if (arrivalTime != default)
                {
                    url += $"&arrivalTime={arrivalTime.ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ}";
                }
                else if (departureTime != default)
                {
                    url += $"&departureTime={departureTime.ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ}";
                }

                string json = await _httpClient.GetStringAsync(url);
                var hereResponse = JsonConvert.DeserializeObject<HereTransitResponse>(json);

                if (hereResponse?.routes is null || hereResponse.routes.Count == 0)
                    return "";

                var parserDirection = ConvertToParserDirection(hereResponse, language);
                return JsonConvert.SerializeObject(parserDirection);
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

        private static string FormatCoordinate(LatLng latLng) =>
            latLng.Latitude.ToString(CultureInfo.InvariantCulture) + "," +
            latLng.Longitude.ToString(CultureInfo.InvariantCulture);

        private static ParserDirection ConvertToParserDirection(HereTransitResponse response, string language)
        {
            // Use the first route (best connection)
            var hereRoute = response.routes[0];
            var sections = hereRoute.sections;

            var steps = new List<Step>();
            double totalDistance = 0;
            double totalDuration = 0;
            double minLat = double.MaxValue, minLng = double.MaxValue;
            double maxLat = double.MinValue, maxLng = double.MinValue;
            var allPolylinePoints = new List<(double lat, double lng)>();

            DateTime? routeDeparture = null;
            DateTime? routeArrival = null;

            foreach (var section in sections)
            {
                double sectionDistance = section.travelSummary?.length ?? 0;
                double sectionDuration = section.travelSummary?.duration ?? 0;
                totalDistance += sectionDistance;
                totalDuration += sectionDuration;

                // Track departure/arrival
                if (routeDeparture is null && section.departure?.time is not null)
                    routeDeparture = ParseIso8601(section.departure.time);
                if (section.arrival?.time is not null)
                    routeArrival = ParseIso8601(section.arrival.time);

                double startLat = section.departure?.place?.location?.lat ?? 0;
                double startLng = section.departure?.place?.location?.lng ?? 0;
                double endLat = section.arrival?.place?.location?.lat ?? 0;
                double endLng = section.arrival?.place?.location?.lng ?? 0;

                UpdateBounds(ref minLat, ref minLng, ref maxLat, ref maxLng, startLat, startLng);
                UpdateBounds(ref minLat, ref minLng, ref maxLat, ref maxLng, endLat, endLng);

                string travelMode = section.type == "transit" ? "TRANSIT" : "WALKING";
                string instruction = BuildInstruction(section, language);

                // Polyline
                string polylinePoints = "";
                if (!string.IsNullOrEmpty(section.polyline))
                {
                    var pts = HereRoutingService.DecodeHereFlexPolyline(section.polyline);
                    allPolylinePoints.AddRange(pts);
                    polylinePoints = HereRoutingService.EncodeGooglePolyline(pts);
                }

                var step = new Step
                {
                    distance = new Distance
                    {
                        text = FormatDistance(sectionDistance, language),
                        value = (int)sectionDistance
                    },
                    duration = new Duration
                    {
                        text = FormatDuration(sectionDuration, language),
                        value = (int)sectionDuration
                    },
                    html_instructions = instruction,
                    maneuver = "",
                    travel_mode = travelMode,
                    polyline = new Polyline { points = polylinePoints },
                    start_location = new StartLocation { lat = startLat, lng = startLng },
                    end_location = new EndLocation { lat = endLat, lng = endLng },
                    transit_details = section.type == "transit" ? BuildTransitDetails(section, language) : null!
                };

                steps.Add(step);
            }

            // Fallback: derive duration from timestamps when travelSummary gave 0
            if (totalDuration == 0 && routeDeparture.HasValue && routeArrival.HasValue)
                totalDuration = (routeArrival.Value - routeDeparture.Value).TotalSeconds;

            // Build departure/arrival time objects
            var depTime = routeDeparture.HasValue ? BuildDepartureTimeObject(routeDeparture.Value) : null;
            var arrTime = routeArrival.HasValue ? BuildArrivalTimeObject(routeArrival.Value) : null;

            var leg = new Leg
            {
                distance = new Distance
                {
                    text = FormatDistance(totalDistance, language),
                    value = (int)totalDistance
                },
                duration = new Duration
                {
                    text = FormatDuration(totalDuration, language),
                    value = (int)totalDuration
                },
                duration_in_traffic = null!,
                departure_time = depTime!,
                arrival_time = arrTime!,
                start_address = sections.Count > 0 ? sections[0].departure?.place?.name ?? "" : "",
                end_address = sections.Count > 0 ? sections[^1].arrival?.place?.name ?? "" : "",
                start_location = steps.Count > 0
                    ? new StartLocation { lat = steps[0].start_location.lat, lng = steps[0].start_location.lng }
                    : new StartLocation(),
                end_location = steps.Count > 0
                    ? new EndLocation { lat = steps[^1].end_location.lat, lng = steps[^1].end_location.lng }
                    : new EndLocation(),
                steps = steps
            };

            string overviewPolyline = HereRoutingService.EncodeGooglePolyline(allPolylinePoints);

            var route = new Route
            {
                overview_polyline = new OverviewPolyline { points = overviewPolyline },
                legs = [leg],
                summary = language == "de" ? "ÖPNV" : "Transit",
                copyrights = "© HERE",
                bounds = new Bounds
                {
                    northeast = new Northeast { lat = maxLat, lng = maxLng },
                    southwest = new Southwest { lat = minLat, lng = minLng }
                }
            };

            return new ParserDirection
            {
                routes = [route],
                status = "OK"
            };
        }

        private static TransitDetails BuildTransitDetails(HereTransitSection section, string language)
        {
            var transport = section.transport;
            string lineName = transport?.name ?? "";
            string lineShortName = transport?.shortName ?? transport?.name ?? "";
            string headsign = transport?.headsign ?? "";
            string vehicleType = MapVehicleType(transport?.mode ?? "");
            string vehicleName = GetVehicleName(transport?.mode ?? "", language);
            int numStops = section.intermediateStops?.Count ?? 0;
            string color = transport?.color ?? "";
            string textColor = transport?.textColor ?? "";

            return new TransitDetails
            {
                departure_stop = new DepartureStop
                {
                    name = (section.departure?.place?.name ?? "").Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Trim(),
                    location = new LocationLatLng
                    {
                        lat = section.departure?.place?.location?.lat ?? 0,
                        lng = section.departure?.place?.location?.lng ?? 0
                    }
                },
                arrival_stop = new ArrivalStop
                {
                    name = (section.arrival?.place?.name ?? "").Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Trim(),
                    location = new LocationLatLng
                    {
                        lat = section.arrival?.place?.location?.lat ?? 0,
                        lng = section.arrival?.place?.location?.lng ?? 0
                    }
                },
                departure_time = section.departure?.time is not null
                    ? BuildDepartureTimeObject(ParseIso8601(section.departure.time))
                    : null!,
                arrival_time = section.arrival?.time is not null
                    ? BuildArrivalTimeObject(ParseIso8601(section.arrival.time))
                    : null!,
                headsign = headsign,
                num_stops = numStops,
                line = new Line
                {
                    name = lineName,
                    short_name = lineShortName,
                    color = color,
                    text_color = textColor,
                    agencies = [new Agency { name = transport?.name ?? "", phone = "", url = "" }],
                    vehicle = new Vehicle
                    {
                        type = vehicleType,
                        name = vehicleName,
                        icon = "",
                        local_icon = ""
                    }
                }
            };
        }

        private static string BuildInstruction(HereTransitSection section, string language)
        {
            if (section.type == "pedestrian" || section.type == "walk")
            {
                string destName = section.arrival?.place?.name ?? "";
                if (!string.IsNullOrEmpty(destName))
                {
                    return language == "de"
                        ? $"Zu Fuß nach <b>{destName}</b>"
                        : $"Walk to <b>{destName}</b>";
                }
                string dist = FormatDistance(section.travelSummary?.length ?? 0, language);
                return language == "de" ? $"Zu Fuß ({dist})" : $"Walk ({dist})";
            }

            if (section.type == "transit")
            {
                string lineName = section.transport?.shortName ?? section.transport?.name ?? "";
                string depStop = section.departure?.place?.name ?? "";
                string arrStop = section.arrival?.place?.name ?? "";
                string headsign = section.transport?.headsign ?? "";
                int stops = section.intermediateStops?.Count ?? 0;

                string stopsText = language == "de"
                    ? (stops == 1 ? "1 Haltestelle" : $"{stops} Haltestellen")
                    : (stops == 1 ? "1 stop" : $"{stops} stops");

                if (!string.IsNullOrEmpty(lineName))
                {
                    string direction = !string.IsNullOrEmpty(headsign) ? $" Richtung {headsign}" : "";
                    if (language == "de")
                        return $"<b>{lineName}</b>{direction} — {depStop} → {arrStop} ({stopsText})";
                    else
                    {
                        direction = !string.IsNullOrEmpty(headsign) ? $" towards {headsign}" : "";
                        return $"<b>{lineName}</b>{direction} — {depStop} → {arrStop} ({stopsText})";
                    }
                }

                return language == "de"
                    ? $"ÖPNV: {depStop} → {arrStop}"
                    : $"Transit: {depStop} → {arrStop}";
            }

            return "";
        }

        private static string MapVehicleType(string hereMode) => hereMode switch
        {
            "highSpeedTrain" or "intercityTrain" or "interRegionalTrain" or "regionalTrain" => "HEAVY_RAIL",
            "cityTrain" or "commuter" => "COMMUTER_TRAIN",
            "subway" or "metro" => "SUBWAY",
            "lightRail" or "tram" => "TRAM",
            "bus" or "busRapid" => "BUS",
            "ferry" or "waterTransport" => "FERRY",
            "inclined" or "aerial" => "CABLE_CAR",
            "monorail" => "MONORAIL",
            _ => "BUS"
        };

        private static string GetVehicleName(string hereMode, string language) => (hereMode, language == "de") switch
        {
            ("highSpeedTrain", true) => "Schnellzug",
            ("intercityTrain", true) => "Fernzug",
            ("interRegionalTrain", true) => "Interregio",
            ("regionalTrain", true) => "Regionalbahn",
            ("cityTrain" or "commuter", true) => "S-Bahn",
            ("subway" or "metro", true) => "U-Bahn",
            ("lightRail" or "tram", true) => "Straßenbahn",
            ("ferry" or "waterTransport", true) => "Fähre",
            ("bus" or "busRapid", _) => "Bus",
            ("highSpeedTrain", _) => "High-speed train",
            ("intercityTrain", _) => "Intercity train",
            ("interRegionalTrain", _) => "Interregional train",
            ("regionalTrain", _) => "Regional train",
            ("cityTrain" or "commuter", _) => "Commuter train",
            ("subway" or "metro", _) => "Metro",
            ("lightRail" or "tram", _) => "Tram",
            ("ferry" or "waterTransport", _) => "Ferry",
            (_, true) => "ÖPNV",
            _ => "Transit"
        };

        private static DepartureTime BuildDepartureTimeObject(DateTime dt) => new()
        {
            text = dt.ToLocalTime().ToString("HH:mm"),
            time_zone = TimeZoneInfo.Local.Id,
            value = (int)dt.ToUniversalTime().Subtract(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds
        };

        private static ArrivalTime BuildArrivalTimeObject(DateTime dt) => new()
        {
            text = dt.ToLocalTime().ToString("HH:mm"),
            time_zone = TimeZoneInfo.Local.Id,
            value = (int)dt.ToUniversalTime().Subtract(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds
        };

        private static DateTime ParseIso8601(string iso8601)
        {
            if (DateTime.TryParse(iso8601, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
                return dt;
            return DateTime.UtcNow;
        }

        private static void UpdateBounds(ref double minLat, ref double minLng, ref double maxLat, ref double maxLng,
            double lat, double lng)
        {
            if (lat == 0 && lng == 0) return;
            if (lat < minLat) minLat = lat;
            if (lat > maxLat) maxLat = lat;
            if (lng < minLng) minLng = lng;
            if (lng > maxLng) maxLng = lng;
        }

        private static string FormatDistance(double meters, string language)
        {
            if (meters >= 1000)
            {
                double km = meters / 1000.0;
                return language == "de"
                    ? km.ToString("0.#", CultureInfo.GetCultureInfo("de-DE")) + " km"
                    : km.ToString("0.#", CultureInfo.InvariantCulture) + " km";
            }
            return language == "de"
                ? ((int)meters).ToString() + " m"
                : ((int)meters).ToString() + " m";
        }

        private static string FormatDuration(double seconds, string language)
        {
            int totalMinutes = (int)(seconds / 60);
            if (totalMinutes < 1)
                return language == "de" ? "1 Min." : "1 min";

            int hours = totalMinutes / 60;
            int mins = totalMinutes % 60;

            if (hours > 0 && mins > 0)
                return language == "de" ? $"{hours} Std. {mins} Min." : $"{hours} hr {mins} min";
            if (hours > 0)
                return language == "de" ? $"{hours} Std." : $"{hours} hr";
            return language == "de" ? $"{mins} Min." : $"{mins} min";
        }
    }
}
