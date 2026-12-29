using Android.OS;
using Newtonsoft.Json;
using System.Globalization;

namespace Launcher21
{
    /// <summary>
    /// Routing service using OSRM (Open Source Routing Machine).
    /// Supports driving, walking, and bicycling profiles.
    /// Returns route data in Google Directions API compatible format (ParserDirection).
    /// 
    /// Default: uses public OSRM demo server (https://router.project-osrm.org).
    /// For production use, host your own OSRM instance and set BaseUrl accordingly.
    /// </summary>
    internal static class OsrmRoutingService
    {
        // Public OSRM servers per profile (router.project-osrm.org only has car)
        private const string CarBaseUrl  = "https://router.project-osrm.org";
        private const string BikeBaseUrl = "https://routing.openstreetmap.de/routed-bike";
        private const string FootBaseUrl = "https://routing.openstreetmap.de/routed-foot";

        private static readonly HttpClient _httpClient = new(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(30),
            DefaultRequestHeaders = { { "User-Agent", "Launcher21/1.0 (Android; OSRM routing)" } }
        };

        /// <summary>
        /// Override base URL (all profiles). When set, this takes precedence over the per-profile defaults.
        /// Leave null to use the public per-profile servers.
        /// </summary>
        internal static string? BaseUrl { get; set; } = null;

        /// <summary>
        /// Queries the OSRM routing API and returns the result as a JSON string
        /// compatible with the Google Directions API format (ParserDirection).
        /// </summary>
        internal static async Task<string> GetRouteAsync(LatLng origin, LatLng destination, string travelMode)
        {
            try
            {
                string language = GetCurrentLanguage();
                string profile = MapTravelModeToProfile(travelMode);
                string coordinates = FormatCoordinate(origin) + ";" + FormatCoordinate(destination);
                string serverBase = BaseUrl ?? travelMode switch
                {
                    "bicycling" => BikeBaseUrl,
                    "walking"   => FootBaseUrl,
                    _           => CarBaseUrl
                };
                string url = $"{serverBase}/route/v1/{profile}/{coordinates}?overview=full&steps=true&geometries=polyline";

                string json = await _httpClient.GetStringAsync(url);
                var osrmResponse = JsonConvert.DeserializeObject<OsrmResponse>(json);

                if (osrmResponse?.code != "Ok" || osrmResponse.routes is null || osrmResponse.routes.Count == 0)
                    return "";

                var parserDirection = ConvertToParserDirection(osrmResponse, travelMode, language);
                return JsonConvert.SerializeObject(parserDirection);
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return "";
            }
        }

        private static string MapTravelModeToProfile(string travelMode) => travelMode switch
        {
            "driving" => "car",
            "bicycling" => "bike",
            "walking" => "foot",
            _ => "car"
        };

        private static string FormatCoordinate(LatLng latLng) =>
            latLng.Longitude.ToString(CultureInfo.InvariantCulture) + "," +
            latLng.Latitude.ToString(CultureInfo.InvariantCulture);

        private static ParserDirection ConvertToParserDirection(OsrmResponse osrm, string travelMode, string language)
        {
            var osrmRoute = osrm.routes[0];
            var osrmLeg = osrmRoute.legs[0];

            string googleTravelMode = travelMode switch
            {
                "driving" => "DRIVING",
                "bicycling" => "BICYCLING",
                "walking" => "WALKING",
                _ => "DRIVING"
            };

            var steps = new List<Step>();

            for (int i = 0; i < osrmLeg.steps.Count; i++)
            {
                var osrmStep = osrmLeg.steps[i];
                var step = ConvertStep(osrmStep, googleTravelMode, language);

                // Set end_location from the next step's start location
                if (i < osrmLeg.steps.Count - 1)
                {
                    var nextStep = osrmLeg.steps[i + 1];
                    if (nextStep.maneuver?.location is not null && nextStep.maneuver.location.Length >= 2)
                    {
                        step.end_location = new EndLocation
                        {
                            lat = nextStep.maneuver.location[1],
                            lng = nextStep.maneuver.location[0]
                        };
                    }
                }
                else if (osrmStep.maneuver?.location is not null && osrmStep.maneuver.location.Length >= 2)
                {
                    step.end_location = new EndLocation
                    {
                        lat = osrmStep.maneuver.location[1],
                        lng = osrmStep.maneuver.location[0]
                    };
                }

                steps.Add(step);
            }

            var leg = new Leg
            {
                distance = new Distance
                {
                    text = FormatDistance(osrmLeg.distance, language),
                    value = (int)osrmLeg.distance
                },
                duration = new Duration
                {
                    text = FormatDuration(osrmLeg.duration, language),
                    value = (int)osrmLeg.duration
                },
                duration_in_traffic = null!,
                start_address = osrmLeg.summary,
                end_address = "",
                start_location = steps.Count > 0 && steps[0].start_location is not null
                    ? new StartLocation { lat = steps[0].start_location.lat, lng = steps[0].start_location.lng }
                    : new StartLocation(),
                end_location = steps.Count > 0 && steps[^1].end_location is not null
                    ? new EndLocation { lat = steps[^1].end_location.lat, lng = steps[^1].end_location.lng }
                    : new EndLocation(),
                steps = steps
            };

            var route = new Route
            {
                overview_polyline = new OverviewPolyline { points = osrmRoute.geometry },
                legs = new List<Leg> { leg },
                summary = osrmLeg.summary,
                copyrights = "© OpenStreetMap contributors",
                bounds = CalculateBounds(steps)
            };

            return new ParserDirection
            {
                routes = new List<Route> { route },
                status = "OK"
            };
        }

        private static Step ConvertStep(OsrmStep osrmStep, string googleTravelMode, string language)
        {
            string maneuver = MapManeuver(osrmStep.maneuver?.type ?? "", osrmStep.maneuver?.modifier ?? "");
            string instruction = GenerateInstruction(osrmStep, language, googleTravelMode);

            double startLat = 0, startLng = 0;
            if (osrmStep.maneuver?.location is not null && osrmStep.maneuver.location.Length >= 2)
            {
                startLat = osrmStep.maneuver.location[1];
                startLng = osrmStep.maneuver.location[0];
            }

            return new Step
            {
                distance = new Distance
                {
                    text = FormatDistance(osrmStep.distance, language),
                    value = (int)osrmStep.distance
                },
                duration = new Duration
                {
                    text = FormatDuration(osrmStep.duration, language),
                    value = (int)osrmStep.duration
                },
                html_instructions = instruction,
                maneuver = maneuver,
                travel_mode = googleTravelMode,
                polyline = new Polyline { points = osrmStep.geometry },
                start_location = new StartLocation { lat = startLat, lng = startLng },
                end_location = new EndLocation(),
                transit_details = null!
            };
        }

        private static string MapManeuver(string type, string modifier)
        {
            if (string.IsNullOrEmpty(type)) return "";

            return (type, modifier) switch
            {
                ("turn", "left") => "turn-left",
                ("turn", "right") => "turn-right",
                ("turn", "slight left") => "turn-slight-left",
                ("turn", "slight right") => "turn-slight-right",
                ("turn", "sharp left") => "turn-sharp-left",
                ("turn", "sharp right") => "turn-sharp-right",
                ("turn", "uturn") => "uturn-left",
                ("turn", "straight") => "straight",
                ("new name", _) => "straight",
                ("merge", _) => "merge",
                ("fork", "left") => "fork-left",
                ("fork", "right") => "fork-right",
                ("on ramp", "left") => "ramp-left",
                ("on ramp", "right") => "ramp-right",
                ("off ramp", "left") => "ramp-left",
                ("off ramp", "right") => "ramp-right",
                ("roundabout", _) => "roundabout-left",
                ("rotary", _) => "roundabout-left",
                ("continue", _) => "straight",
                ("end of road", "left") => "turn-left",
                ("end of road", "right") => "turn-right",
                _ => ""
            };
        }

        private static string GenerateInstruction(OsrmStep step, string language, string travelMode)
        {
            string name = string.IsNullOrEmpty(step.name) ? "" : $"<b>{step.name}</b>";
            string refText = string.IsNullOrEmpty(step.reference) ? "" : $" ({step.reference})";
            string nameRef = name + refText;

            string type = step.maneuver?.type ?? "";
            string modifier = step.maneuver?.modifier ?? "";

            if (language == "de")
                return GenerateInstructionDe(type, modifier, nameRef, travelMode);

            return GenerateInstructionEn(type, modifier, nameRef, travelMode);
        }

        private static string GenerateInstructionDe(string type, string modifier, string nameRef, string travelMode)
        {
            string goVerb = travelMode switch
            {
                "WALKING" => "Gehen Sie",
                "BICYCLING" => "Fahren Sie",
                _ => "Fahren Sie"
            };
            string departVerb = travelMode switch
            {
                "WALKING" => "Losgehen",
                "BICYCLING" => "Losfahren",
                _ => "Losfahren"
            };

            bool isWalking = travelMode == "WALKING";
            bool isCar = travelMode == "DRIVING";

            string mergeText = isCar ? $"Einfädeln auf {nameRef}" : $"Weiter auf {nameRef}";
            string onRampText = isCar ? $"Auffahrt nehmen auf {nameRef}" : $"Weiter auf {nameRef}";
            string offRampText = isCar ? $"Ausfahrt nehmen auf {nameRef}" : $"Weiter auf {nameRef}";
            string roundaboutText = isWalking
                ? $"Im Kreisverkehr weiter auf {nameRef}"
                : $"Im Kreisverkehr Ausfahrt nehmen auf {nameRef}";
            string endOfRoadLeft = isWalking
                ? $"Am Wegende <b>links</b> auf {nameRef}"
                : $"Am Straßenende <b>links</b> abbiegen auf {nameRef}";
            string endOfRoadRight = isWalking
                ? $"Am Wegende <b>rechts</b> auf {nameRef}"
                : $"Am Straßenende <b>rechts</b> abbiegen auf {nameRef}";

            return (type, modifier) switch
            {
                ("depart", _) when !string.IsNullOrEmpty(nameRef)
                    => $"{goVerb} auf {nameRef}",
                ("depart", _) => departVerb,
                ("arrive", _) => "Sie haben Ihr Ziel erreicht",
                ("turn", "left") => $"<b>Links</b> abbiegen auf {nameRef}",
                ("turn", "right") => $"<b>Rechts</b> abbiegen auf {nameRef}",
                ("turn", "slight left") => $"<b>Leicht links</b> abbiegen auf {nameRef}",
                ("turn", "slight right") => $"<b>Leicht rechts</b> abbiegen auf {nameRef}",
                ("turn", "sharp left") => $"<b>Scharf links</b> abbiegen auf {nameRef}",
                ("turn", "sharp right") => $"<b>Scharf rechts</b> abbiegen auf {nameRef}",
                ("turn", "uturn") => "<b>Wenden</b>",
                ("turn", "straight") => $"Weiter auf {nameRef}",
                ("new name", _) => $"Weiter auf {nameRef}",
                ("merge", _) => mergeText,
                ("fork", "left") => $"<b>Links</b> halten auf {nameRef}",
                ("fork", "right") => $"<b>Rechts</b> halten auf {nameRef}",
                ("on ramp", _) => onRampText,
                ("off ramp", _) => offRampText,
                ("roundabout", _) => roundaboutText,
                ("rotary", _) => roundaboutText,
                ("end of road", "left") => endOfRoadLeft,
                ("end of road", "right") => endOfRoadRight,
                ("continue", _) => $"Weiter auf {nameRef}",
                _ => $"Weiter auf {nameRef}"
            };
        }

        private static string GenerateInstructionEn(string type, string modifier, string nameRef, string travelMode)
        {
            string departVerb = travelMode switch
            {
                "WALKING" => "Walk on",
                "BICYCLING" => "Ride on",
                _ => "Head on"
            };

            return (type, modifier) switch
            {
                ("depart", _) when !string.IsNullOrEmpty(nameRef)
                    => $"{departVerb} {nameRef}",
                ("depart", _) => travelMode == "WALKING" ? "Start walking" : "Depart",
                ("arrive", _) => "Arrive at destination",
                ("turn", "left") => $"Turn <b>left</b> onto {nameRef}",
                ("turn", "right") => $"Turn <b>right</b> onto {nameRef}",
                ("turn", "slight left") => $"Turn <b>slightly left</b> onto {nameRef}",
                ("turn", "slight right") => $"Turn <b>slightly right</b> onto {nameRef}",
                ("turn", "sharp left") => $"Turn <b>sharply left</b> onto {nameRef}",
                ("turn", "sharp right") => $"Turn <b>sharply right</b> onto {nameRef}",
                ("turn", "uturn") => "Make a <b>U-turn</b>",
                ("turn", "straight") => $"Continue onto {nameRef}",
                ("new name", _) => $"Continue onto {nameRef}",
                ("merge", _) => $"Merge onto {nameRef}",
                ("fork", "left") => $"Take the <b>left</b> fork onto {nameRef}",
                ("fork", "right") => $"Take the <b>right</b> fork onto {nameRef}",
                ("on ramp", _) => $"Take the ramp onto {nameRef}",
                ("off ramp", _) => $"Take the exit onto {nameRef}",
                ("roundabout", _) => $"Enter the roundabout, exit onto {nameRef}",
                ("rotary", _) => $"Enter the roundabout, exit onto {nameRef}",
                ("end of road", "left") => $"Turn <b>left</b> at end of road onto {nameRef}",
                ("end of road", "right") => $"Turn <b>right</b> at end of road onto {nameRef}",
                ("continue", _) => $"Continue on {nameRef}",
                _ => $"Continue on {nameRef}"
            };
        }

        private static Bounds CalculateBounds(List<Step> steps)
        {
            if (steps.Count == 0)
                return new Bounds
                {
                    northeast = new Northeast(),
                    southwest = new Southwest()
                };

            double minLat = double.MaxValue, maxLat = double.MinValue;
            double minLng = double.MaxValue, maxLng = double.MinValue;

            foreach (var step in steps)
            {
                if (step.start_location is not null)
                {
                    minLat = Math.Min(minLat, step.start_location.lat);
                    maxLat = Math.Max(maxLat, step.start_location.lat);
                    minLng = Math.Min(minLng, step.start_location.lng);
                    maxLng = Math.Max(maxLng, step.start_location.lng);
                }
                if (step.end_location is not null)
                {
                    minLat = Math.Min(minLat, step.end_location.lat);
                    maxLat = Math.Max(maxLat, step.end_location.lat);
                    minLng = Math.Min(minLng, step.end_location.lng);
                    maxLng = Math.Max(maxLng, step.end_location.lng);
                }
            }

            return new Bounds
            {
                northeast = new Northeast { lat = maxLat, lng = maxLng },
                southwest = new Southwest { lat = minLat, lng = minLng }
            };
        }

        internal static string FormatDistance(double meters, string language)
        {
            if (language == "de")
            {
                if (meters < 1000)
                    return $"{(int)meters} m";
                return $"{(meters / 1000.0).ToString("F1", CultureInfo.GetCultureInfo("de-DE"))} km";
            }

            if (meters < 1000)
                return $"{(int)meters} m";
            return $"{meters / 1000.0:F1} km";
        }

        internal static string FormatDuration(double seconds, string language)
        {
            bool isDE = language == "de";
            string minLabel = isDE ? "Min." : "min";
            string hourLabel = isDE ? "Std." : "h";

            if (seconds < 60)
                return $"1 {minLabel}";
            if (seconds < 3600)
                return $"{(int)(seconds / 60)} {minLabel}";
            int hours = (int)(seconds / 3600);
            int mins = (int)(seconds % 3600 / 60);
            return mins > 0 ? $"{hours} {hourLabel} {mins} {minLabel}" : $"{hours} {hourLabel}";
        }

        private static string GetCurrentLanguage()
        {
            try
            {
                return Android.App.Application.Context.Resources?.Configuration?.Locales?.Get(0)?.Language ?? "en";
            }
            catch
            {
                return "en";
            }
        }
    }
}
