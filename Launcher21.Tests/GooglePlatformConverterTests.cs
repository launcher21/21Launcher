using System.Text.Json;

namespace Launcher21.Tests;

public class GooglePlatformConverterTests
{
    private static readonly LatLng Origin = new(52.5, 13.4);
    private static readonly LatLng Destination = new(52.6, 13.5);
    private static readonly DateTime Now = new(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void DrivingRequestUsesTrafficAndOmitsPastDeparture()
    {
        var request = Parse(GooglePlatformConverter.BuildRouteRequest(Origin, Destination, "driving", "de",
            Now.AddHours(-1), default, Now));

        Assert.Equal("DRIVE", request.GetProperty("travelMode").GetString());
        Assert.Equal("TRAFFIC_AWARE", request.GetProperty("routingPreference").GetString());
        Assert.False(request.TryGetProperty("departureTime", out _));
        Assert.Equal(52.5, request.GetProperty("origin").GetProperty("location").GetProperty("latLng").GetProperty("latitude").GetDouble());
    }

    [Fact]
    public void TransitRequestSendsArrivalTime()
    {
        var request = Parse(GooglePlatformConverter.BuildRouteRequest(Origin, Destination, "transit", "de",
            default, Now.AddHours(2), Now));

        Assert.Equal("TRANSIT", request.GetProperty("travelMode").GetString());
        Assert.Equal("2026-12-29T14:00:00Z", request.GetProperty("arrivalTime").GetString());
        Assert.False(request.TryGetProperty("routingPreference", out _));
    }

    [Theory]
    [InlineData("restaurant", new[] { "restaurant" })]
    [InlineData("store|shopping_mall", new[] { "shopping_mall", "department_store" })]
    [InlineData("subway_station|light_rail_station", new[] { "subway_station", "light_rail_station" })]
    public void NearbyRequestMapsTypes(string types, string[] expected)
    {
        var request = Parse(GooglePlatformConverter.BuildNearbyRequest(Origin, 80000, types, "en"));

        Assert.Equal(expected, request.GetProperty("includedTypes").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(50000, request.GetProperty("locationRestriction").GetProperty("circle").GetProperty("radius").GetDouble());
    }

    [Fact]
    public void ConvertsDrivingRouteWithTraffic()
    {
        const string response = """
            {"routes":[{"polyline":{"encodedPolyline":"abc"},"legs":[{
              "distanceMeters":1500,"duration":"420s","staticDuration":"300s",
              "localizedValues":{"distance":{"text":"1,5 km"},"duration":{"text":"7 Min."},"staticDuration":{"text":"5 Min."}},
              "startLocation":{"latLng":{"latitude":52.5,"longitude":13.4}},
              "steps":[{"distanceMeters":100,"staticDuration":"20s","travelMode":"DRIVE",
                "navigationInstruction":{"maneuver":"TURN_SLIGHT_LEFT","instructions":"Leicht links"}}]}]}]}
            """;

        var direction = JsonSerializer.Deserialize<ParserDirection>(GooglePlatformConverter.ToDirectionsJson(response))!;

        var leg = direction.routes[0].legs[0];
        Assert.Equal("abc", direction.routes[0].overview_polyline.points);
        Assert.Equal(300, leg.duration.value);
        Assert.Equal(420, leg.duration_in_traffic.value);
        Assert.Equal("7 Min.", leg.duration_in_traffic.text);
        Assert.Equal(52.5, leg.start_location.lat);
        Assert.Equal("turn-slight-left", leg.steps[0].maneuver);
        Assert.Equal("DRIVING", leg.steps[0].travel_mode);
        Assert.Equal("Leicht links", leg.steps[0].html_instructions);
    }

    [Fact]
    public void CombinesTransitWalkingStepsAndDerivesLegTimes()
    {
        const string response = """
            {"routes":[{"legs":[{"distanceMeters":5000,"duration":"900s",
              "stepsOverview":{"multiModalSegments":[{"stepStartIndex":0,"stepEndIndex":1,
                "navigationInstruction":{"instructions":"Gehe zum Bahnhof"}}]},
              "steps":[
                {"distanceMeters":100,"staticDuration":"60s","travelMode":"WALK"},
                {"distanceMeters":200,"staticDuration":"120s","travelMode":"WALK"},
                {"distanceMeters":4000,"staticDuration":"600s","travelMode":"TRANSIT","transitDetails":{
                  "stopDetails":{"departureStop":{"name":"A"},"arrivalStop":{"name":"B"},
                    "departureTime":"2026-12-29T12:10:00Z","arrivalTime":"2026-12-29T12:20:00Z"},
                  "stopCount":3,"headsign":"C",
                  "transitLine":{"nameShort":"S1","vehicle":{"type":"COMMUTER_TRAIN","iconUri":"https://maps.gstatic.com/a.png"}}}},
                {"distanceMeters":50,"staticDuration":"30s","travelMode":"WALK"}]}]}]}
            """;

        var leg = JsonSerializer.Deserialize<ParserDirection>(GooglePlatformConverter.ToDirectionsJson(response))!.routes[0].legs[0];

        Assert.Equal(3, leg.steps.Count);
        Assert.Equal("WALKING", leg.steps[0].travel_mode);
        Assert.Equal(300, leg.steps[0].distance.value);
        Assert.Equal(180, leg.steps[0].duration.value);
        Assert.Equal("3 min", leg.steps[0].duration.text);
        Assert.Equal("Gehe zum Bahnhof", leg.steps[0].html_instructions);
        Assert.Equal("S1", leg.steps[1].transit_details.line.short_name);
        Assert.Equal("//maps.gstatic.com/a.png", leg.steps[1].transit_details.line.vehicle.icon);
        Assert.Equal(new DateTimeOffset(2026, 12, 29, 12, 7, 0, TimeSpan.Zero).ToUnixTimeSeconds(), leg.departure_time.value);
        Assert.Equal(new DateTimeOffset(2026, 12, 29, 12, 20, 30, TimeSpan.Zero).ToUnixTimeSeconds(), leg.arrival_time.value);
        Assert.Null(leg.duration_in_traffic);
    }

    [Fact]
    public void EmptyRouteResponseReturnsEmptyString() =>
        Assert.Equal("", GooglePlatformConverter.ToDirectionsJson("{}"));

    [Fact]
    public void ConvertsNearbyPlaces()
    {
        const string response = """
            {"places":[
              {"id":"a","displayName":{"text":"Cafe"},"shortFormattedAddress":"Weg 1","priceLevel":"PRICE_LEVEL_MODERATE",
               "location":{"latitude":52.1,"longitude":13.1},"photos":[{"name":"places/a/photos/p"}],
               "currentOpeningHours":{"openNow":false},"userRatingCount":12,"rating":4.5},
              {"id":"b","location":{"latitude":52.2,"longitude":13.2}}]}
            """;

        var results = JsonSerializer.Deserialize<ParserLocation>(GooglePlatformConverter.ToNearbyJson(response))!.results;

        Assert.Equal("Cafe", results[0].name);
        Assert.Equal("places/a/photos/p", results[0].photos[0].photo_reference);
        Assert.False(results[0].opening_hours.open_now);
        Assert.Equal(2, results[0].price_level);
        Assert.Equal(12, results[0].user_ratings_total);
        Assert.Null(results[1].photos);
        Assert.Null(results[1].opening_hours);
    }

    [Fact]
    public void ConvertsPlaceDetails()
    {
        const string response = """
            {"internationalPhoneNumber":"+49 30 1","websiteUri":"https://example.org",
             "regularOpeningHours":{"openNow":true,"weekdayDescriptions":["Montag: 9-18"]},
             "currentOpeningHours":{"openNow":false}}
            """;

        var result = JsonSerializer.Deserialize<ParserPlace>(GooglePlatformConverter.ToPlaceDetailsJson(response))!.result;

        Assert.Equal("+49 30 1", result.international_phone_number);
        Assert.Equal("https://example.org", result.website);
        Assert.False(result.opening_hours.open_now);
        Assert.Equal("Montag: 9-18", Assert.Single(result.opening_hours.weekday_text!));
    }

    [Fact]
    public void PhotoUrlIgnoresForeignReferences()
    {
        Assert.Equal("https://places.googleapis.com/v1/places/a/photos/p/media?maxWidthPx=400&key=k",
            GooglePlatformConverter.PhotoUrl("places/a/photos/p", "maxWidthPx", 400, "k"));
        Assert.Equal("", GooglePlatformConverter.PhotoUrl("legacyReference", "maxWidthPx", 400, "k"));
    }
}
