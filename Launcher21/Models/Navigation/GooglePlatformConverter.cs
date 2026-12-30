using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Launcher21
{
    /// <summary>
    /// Builds requests for the Google Routes API and Places API (New) and converts their responses
    /// into the legacy Directions/Places JSON shape (ParserDirection, ParserLocation, ParserPlace)
    /// that the navigation UI and the other routing services use.
    /// </summary>
    internal static class GooglePlatformConverter
    {
        internal const string RoutesUrl = "https://routes.googleapis.com/directions/v2:computeRoutes";
        internal const string NearbyUrl = "https://places.googleapis.com/v1/places:searchNearby";
        internal const string PlacesBaseUrl = "https://places.googleapis.com/v1/";

        internal const string RoutesFieldMask =
            "routes.distanceMeters,routes.duration,routes.polyline.encodedPolyline," +
            "routes.legs.distanceMeters,routes.legs.duration,routes.legs.staticDuration,routes.legs.localizedValues," +
            "routes.legs.startLocation,routes.legs.endLocation,routes.legs.stepsOverview," +
            "routes.legs.steps.distanceMeters,routes.legs.steps.staticDuration,routes.legs.steps.localizedValues," +
            "routes.legs.steps.startLocation,routes.legs.steps.endLocation,routes.legs.steps.navigationInstruction," +
            "routes.legs.steps.travelMode,routes.legs.steps.transitDetails";

        internal const string NearbyFieldMask =
            "places.id,places.displayName,places.shortFormattedAddress,places.location,places.photos," +
            "places.currentOpeningHours.openNow,places.rating,places.userRatingCount,places.priceLevel,places.types";

        internal const string DetailsFieldMask =
            "internationalPhoneNumber,websiteUri,regularOpeningHours,currentOpeningHours.openNow";

        internal static string BuildRouteRequest(LatLng origin, LatLng destination, string travelMode, string language,
            DateTime departureTime, DateTime arrivalTime, DateTime now)
        {
            var request = new JsonObject
            {
                ["origin"] = Waypoint(origin),
                ["destination"] = Waypoint(destination),
                ["travelMode"] = travelMode switch
                {
                    "walking" => "WALK",
                    "bicycling" => "BICYCLE",
                    "transit" => "TRANSIT",
                    _ => "DRIVE"
                },
                ["languageCode"] = language
            };

            if (travelMode is not ("walking" or "bicycling" or "transit"))
                request["routingPreference"] = "TRAFFIC_AWARE";

            // Only transit accepts departure times in the past and arrival times
            if (departureTime != default && (travelMode == "transit" || departureTime > now.AddMinutes(1)))
                request["departureTime"] = ToTimestamp(departureTime);
            else if (travelMode == "transit" && arrivalTime != default)
                request["arrivalTime"] = ToTimestamp(arrivalTime);

            return request.ToJsonString();
        }

        internal static string BuildNearbyRequest(LatLng location, int radius, string types, string language)
        {
            var includedTypes = new JsonArray();
            foreach (string type in types == "store|shopping_mall" ? ["shopping_mall", "department_store"] : types.Split('|'))
                includedTypes.Add((JsonNode)type);

            return new JsonObject
            {
                ["includedTypes"] = includedTypes,
                ["maxResultCount"] = 20,
                ["languageCode"] = language,
                ["locationRestriction"] = new JsonObject
                {
                    ["circle"] = new JsonObject
                    {
                        ["center"] = Coordinates(location),
                        ["radius"] = (double)Math.Clamp(radius, 1, 50000)
                    }
                }
            }.ToJsonString();
        }

        internal static string PhotoUrl(string photoName, string sizeParameter, int size, string key) =>
            photoName.StartsWith("places/", StringComparison.Ordinal)
                ? $"{PlacesBaseUrl}{photoName}/media?{sizeParameter}={Math.Clamp(size, 1, 4800)}&key={key}"
                : "";

        internal static string ToDirectionsJson(string routesJson)
        {
            var route = JsonNode.Parse(routesJson)?["routes"]?.AsArray().FirstOrDefault();
            var leg = route?["legs"]?.AsArray().FirstOrDefault();
            if (route is null || leg is null) return "";

            var apiSteps = leg["steps"]?.AsArray().Where(s => s is not null).Select(s => s!).ToList() ?? [];
            bool isTransit = apiSteps.Any(s => s["transitDetails"] is not null);
            bool isDriving = apiSteps.Any(s => Text(s["travelMode"]) == "DRIVE");

            int duration = Seconds(leg["duration"]);
            int staticDuration = leg["staticDuration"] is null ? duration : Seconds(leg["staticDuration"]);
            string durationText = Text(leg["localizedValues"]?["duration"]?["text"]);
            string staticDurationText = Text(leg["localizedValues"]?["staticDuration"]?["text"]);
            int distance = Number(leg["distanceMeters"]);

            var result = new Leg
            {
                distance = new Distance { value = distance, text = Text(leg["localizedValues"]?["distance"]?["text"]) },
                duration = isDriving
                    ? new Duration { value = staticDuration, text = staticDurationText }
                    : new Duration { value = duration, text = durationText },
                duration_in_traffic = isDriving ? new DurationInTraffic { value = duration, text = durationText } : null!,
                start_location = new StartLocation { lat = Latitude(leg["startLocation"]), lng = Longitude(leg["startLocation"]) },
                end_location = new EndLocation { lat = Latitude(leg["endLocation"]), lng = Longitude(leg["endLocation"]) },
                steps = isTransit ? ConvertTransitSteps(apiSteps, leg) : apiSteps.Select(ConvertStep).ToList()
            };

            if (isTransit) SetTransitLegTimes(result);

            var direction = new ParserDirection
            {
                status = "OK",
                routes =
                [
                    new Route
                    {
                        legs = [result],
                        overview_polyline = new OverviewPolyline { points = Text(route["polyline"]?["encodedPolyline"]) }
                    }
                ]
            };
            return JsonSerializer.Serialize(direction);
        }

        internal static string ToNearbyJson(string placesJson)
        {
            var places = JsonNode.Parse(placesJson)?["places"]?.AsArray();
            var results = new List<PlacesResult>();
            foreach (var place in places ?? [])
            {
                if (place?["location"] is null) continue;

                string photoName = Text(place["photos"]?.AsArray().FirstOrDefault()?["name"]);
                var openNow = place["currentOpeningHours"]?["openNow"];
                results.Add(new PlacesResult
                {
                    place_id = Text(place["id"]),
                    name = Text(place["displayName"]?["text"]),
                    vicinity = Text(place["shortFormattedAddress"]),
                    geometry = new Geometry
                    {
                        location = new LocationLatLng
                        {
                            lat = place["location"]!["latitude"]?.GetValue<double>() ?? 0,
                            lng = place["location"]!["longitude"]?.GetValue<double>() ?? 0
                        }
                    },
                    photos = photoName == "" ? null! : [new LocationPhoto { photo_reference = photoName }],
                    opening_hours = openNow is null ? null! : new OpeningHours { open_now = openNow.GetValue<bool>() },
                    rating = place["rating"]?.GetValue<double>() ?? 0,
                    user_ratings_total = Number(place["userRatingCount"]),
                    price_level = Text(place["priceLevel"]) switch
                    {
                        "PRICE_LEVEL_INEXPENSIVE" => 1,
                        "PRICE_LEVEL_MODERATE" => 2,
                        "PRICE_LEVEL_EXPENSIVE" => 3,
                        "PRICE_LEVEL_VERY_EXPENSIVE" => 4,
                        _ => null
                    },
                    types = place["types"]?.AsArray().Select(Text).ToList()!
                });
            }
            return JsonSerializer.Serialize(new ParserLocation { results = results, status = "OK" });
        }

        internal static string ToPlaceDetailsJson(string placeJson)
        {
            var place = JsonNode.Parse(placeJson);
            if (place is null) return "";

            var hours = place["regularOpeningHours"];
            var openNow = place["currentOpeningHours"]?["openNow"] ?? hours?["openNow"];
            var result = new PlacesResult
            {
                international_phone_number = Text(place["internationalPhoneNumber"]),
                website = Text(place["websiteUri"]),
                opening_hours = hours is null && openNow is null
                    ? null!
                    : new OpeningHours
                    {
                        open_now = openNow?.GetValue<bool>() ?? true,
                        weekday_text = hours?["weekdayDescriptions"]?.AsArray().Select(Text).ToList()
                    }
            };
            return JsonSerializer.Serialize(new ParserPlace { result = result, status = "OK" });
        }

        private static Step ConvertStep(JsonNode step) => new()
        {
            distance = new Distance
            {
                value = Number(step["distanceMeters"]),
                text = Text(step["localizedValues"]?["distance"]?["text"])
            },
            duration = new Duration
            {
                value = Seconds(step["staticDuration"]),
                text = Text(step["localizedValues"]?["staticDuration"]?["text"])
            },
            start_location = new StartLocation { lat = Latitude(step["startLocation"]), lng = Longitude(step["startLocation"]) },
            end_location = new EndLocation { lat = Latitude(step["endLocation"]), lng = Longitude(step["endLocation"]) },
            html_instructions = Text(step["navigationInstruction"]?["instructions"]),
            maneuver = Maneuver(Text(step["navigationInstruction"]?["maneuver"])),
            travel_mode = Text(step["travelMode"]) switch
            {
                "WALK" => "WALKING",
                "BICYCLE" => "BICYCLING",
                "TRANSIT" => "TRANSIT",
                _ => "DRIVING"
            },
            transit_details = step["transitDetails"] is { } transit ? ConvertTransitDetails(transit) : null!
        };

        // The Routes API returns every single walking instruction; combine them like the Directions API did.
        private static List<Step> ConvertTransitSteps(List<JsonNode> apiSteps, JsonNode leg)
        {
            var segments = leg["stepsOverview"]?["multiModalSegments"]?.AsArray();
            var steps = new List<Step>();
            Step? walk = null;
            for (int i = 0; i < apiSteps.Count; i++)
            {
                var step = ConvertStep(apiSteps[i]);
                if (step.transit_details is not null)
                {
                    walk = null;
                    steps.Add(step);
                    continue;
                }

                if (walk is null)
                {
                    string summary = Text(segments?
                        .FirstOrDefault(s => Number(s?["stepStartIndex"]) == i)?["navigationInstruction"]?["instructions"]);
                    if (summary != "") step.html_instructions = summary;
                    step.maneuver = "";
                    step.distance.text = "";
                    step.duration.text = "";
                    walk = step;
                    steps.Add(walk);
                }
                else
                {
                    walk.distance.value += step.distance.value;
                    walk.duration.value += step.duration.value;
                    walk.end_location = step.end_location;
                }
            }

            foreach (var step in steps.Where(s => s.transit_details is null))
                step.duration.text = $"{Math.Max(1, (step.duration.value + 30) / 60)} min";
            return steps;
        }

        private static TransitDetails ConvertTransitDetails(JsonNode transit)
        {
            var stops = transit["stopDetails"];
            var line = transit["transitLine"];
            var vehicle = line?["vehicle"];
            string icon = Text(vehicle?["iconUri"]);

            return new TransitDetails
            {
                departure_stop = new DepartureStop { name = Text(stops?["departureStop"]?["name"]) },
                arrival_stop = new ArrivalStop { name = Text(stops?["arrivalStop"]?["name"]) },
                departure_time = new DepartureTime
                {
                    value = UnixSeconds(stops?["departureTime"]),
                    text = Text(transit["localizedValues"]?["departureTime"]?["time"]?["text"])
                },
                arrival_time = new ArrivalTime
                {
                    value = UnixSeconds(stops?["arrivalTime"]),
                    text = Text(transit["localizedValues"]?["arrivalTime"]?["time"]?["text"])
                },
                headsign = Text(transit["headsign"]),
                num_stops = Number(transit["stopCount"]),
                trip_short_name = Text(transit["tripShortText"]),
                line = line is null ? null! : new Line
                {
                    name = Text(line["name"]),
                    short_name = Text(line["nameShort"]),
                    color = Text(line["color"]),
                    vehicle = new Vehicle
                    {
                        type = Text(vehicle?["type"]),
                        name = Text(vehicle?["name"]?["text"]),
                        // The UI expects protocol-relative icon URLs
                        icon = icon.StartsWith("https:", StringComparison.Ordinal) ? icon["https:".Length..] : icon
                    }
                }
            };
        }

        // The Routes API has no leg departure/arrival time; derive it from the transit stops and walking times.
        private static void SetTransitLegTimes(Leg leg)
        {
            int first = leg.steps.FindIndex(s => s.transit_details is not null);
            int last = leg.steps.FindLastIndex(s => s.transit_details is not null);
            int departure = leg.steps[first].transit_details.departure_time.value;
            int arrival = leg.steps[last].transit_details.arrival_time.value;
            if (departure <= 0 || arrival <= 0) return;

            leg.departure_time = new DepartureTime { value = departure - leg.steps.Take(first).Sum(s => s.duration.value) };
            leg.arrival_time = new ArrivalTime { value = arrival + leg.steps.Skip(last + 1).Sum(s => s.duration.value) };
        }

        private static string Maneuver(string maneuver) =>
            maneuver is "" or "MANEUVER_UNSPECIFIED" or "DEPART" or "NAME_CHANGE"
                ? ""
                : maneuver.ToLowerInvariant().Replace('_', '-');

        private static JsonObject Waypoint(LatLng position) =>
            new() { ["location"] = new JsonObject { ["latLng"] = Coordinates(position) } };

        private static JsonObject Coordinates(LatLng position) =>
            new() { ["latitude"] = position.Latitude, ["longitude"] = position.Longitude };

        private static string ToTimestamp(DateTime time) =>
            time.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

        private static string Text(JsonNode? node) => node?.GetValue<string>() ?? "";

        private static int Number(JsonNode? node) => node?.GetValue<int>() ?? 0;

        // Durations are encoded as "123s" or "3.5s"
        private static int Seconds(JsonNode? node) =>
            double.TryParse(Text(node).TrimEnd('s'), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
                ? (int)Math.Round(seconds)
                : 0;

        private static int UnixSeconds(JsonNode? node) =>
            DateTimeOffset.TryParse(Text(node), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
                ? (int)time.ToUnixTimeSeconds()
                : 0;

        private static double Latitude(JsonNode? location) => location?["latLng"]?["latitude"]?.GetValue<double>() ?? 0;

        private static double Longitude(JsonNode? location) => location?["latLng"]?["longitude"]?.GetValue<double>() ?? 0;
    }
}
