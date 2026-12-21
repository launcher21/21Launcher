using Newtonsoft.Json;

namespace Launcher21
{
    // ==================== OSRM Response Models ====================

    internal sealed class OsrmResponse
    {
        public string code { get; set; } = "";
        public List<OsrmRoute> routes { get; set; } = new();
    }

    internal sealed class OsrmRoute
    {
        public string geometry { get; set; } = "";
        public List<OsrmLeg> legs { get; set; } = new();
        public double distance { get; set; }
        public double duration { get; set; }
    }

    internal sealed class OsrmLeg
    {
        public string summary { get; set; } = "";
        public List<OsrmStep> steps { get; set; } = new();
        public double distance { get; set; }
        public double duration { get; set; }
    }

    internal sealed class OsrmStep
    {
        public string geometry { get; set; } = "";
        public OsrmManeuver maneuver { get; set; } = new();
        public string mode { get; set; } = "";
        public double duration { get; set; }
        public double distance { get; set; }
        public string name { get; set; } = "";
        [JsonProperty("ref")]
        public string? reference { get; set; }
    }

    internal sealed class OsrmManeuver
    {
        public string type { get; set; } = "";
        public string modifier { get; set; } = "";
        public double[] location { get; set; } = Array.Empty<double>();
    }

    // ==================== Overpass Response Models ====================

    internal sealed class OverpassResponse
    {
        public List<OverpassElement> elements { get; set; } = new();
    }

    internal sealed class OverpassElement
    {
        public string type { get; set; } = "";
        public long id { get; set; }
        public double lat { get; set; }
        public double lon { get; set; }
        public OverpassCenter? center { get; set; }
        public Dictionary<string, string> tags { get; set; } = new();
    }

    internal sealed class OverpassCenter
    {
        public double lat { get; set; }
        public double lon { get; set; }
    }

    // ==================== Nominatim Response Models ====================

    internal sealed class NominatimResult
    {
        public string display_name { get; set; } = "";
        public string name { get; set; } = "";
        public string osm_type { get; set; } = "";
        public long osm_id { get; set; }
        public double lat { get; set; }
        public double lon { get; set; }
        public NominatimAddress? address { get; set; }
        public Dictionary<string, string>? extratags { get; set; }
    }

    internal sealed class NominatimAddress
    {
        public string? amenity { get; set; }
        public string? house_number { get; set; }
        public string? road { get; set; }
        public string? neighbourhood { get; set; }
        public string? suburb { get; set; }
        public string? city { get; set; }
        public string? town { get; set; }
        public string? village { get; set; }
        public string? county { get; set; }
        public string? state { get; set; }
        public string? postcode { get; set; }
        public string? country { get; set; }
        public string? country_code { get; set; }
    }

    // ==================== HERE Places Response Models ====================

    internal sealed class HereBrowseResponse
    {
        public List<HerePlace> items { get; set; } = new();
    }

    internal sealed class HerePlace
    {
        public string id { get; set; } = "";
        public string title { get; set; } = "";
        public HereAddress? address { get; set; }
        public HerePosition? position { get; set; }
        public List<HereCategory>? categories { get; set; }
        public List<HereContact>? contacts { get; set; }
        public List<HereOpeningHours>? openingHours { get; set; }
    }

    internal sealed class HereAddress
    {
        public string? label { get; set; }
        public string? countryCode { get; set; }
        public string? countryName { get; set; }
        public string? stateCode { get; set; }
        public string? state { get; set; }
        public string? county { get; set; }
        public string? city { get; set; }
        public string? district { get; set; }
        public string? street { get; set; }
        public string? postalCode { get; set; }
        public string? houseNumber { get; set; }
    }

    internal sealed class HerePosition
    {
        public double lat { get; set; }
        public double lng { get; set; }
    }

    internal sealed class HereCategory
    {
        public string id { get; set; } = "";
        public string name { get; set; } = "";
    }

    internal sealed class HereContact
    {
        public List<HereContactValue>? phone { get; set; }
        public List<HereContactValue>? www { get; set; }
        public List<HereContactValue>? email { get; set; }
    }

    internal sealed class HereContactValue
    {
        public string value { get; set; } = "";
    }

    internal sealed class HereOpeningHours
    {
        public List<string>? text { get; set; }
        public bool isOpen { get; set; }
    }

    // ==================== HERE Transit Response Models ====================

    internal sealed class HereTransitResponse
    {
        public List<HereTransitRoute> routes { get; set; } = new();
    }

    internal sealed class HereTransitRoute
    {
        public List<HereTransitSection> sections { get; set; } = new();
    }

    internal sealed class HereTransitSection
    {
        public string type { get; set; } = "";          // "pedestrian", "transit"
        public HereTransitEndpoint? departure { get; set; }
        public HereTransitEndpoint? arrival { get; set; }
        public HereTransitTravelSummary? travelSummary { get; set; }
        public HereTransitTransport? transport { get; set; }
        public List<HereTransitIntermediateStop>? intermediateStops { get; set; }
        public string? polyline { get; set; }
    }

    internal sealed class HereTransitEndpoint
    {
        public string? time { get; set; }                // ISO 8601
        public HereTransitPlace? place { get; set; }
    }

    internal sealed class HereTransitPlace
    {
        public string? name { get; set; }
        public string? type { get; set; }                // "station", "place"
        public HerePosition? location { get; set; }
        public string? id { get; set; }
    }

    internal sealed class HereTransitTravelSummary
    {
        public int duration { get; set; }                // seconds
        public int length { get; set; }                  // meters
    }

    internal sealed class HereTransitTransport
    {
        public string? mode { get; set; }                // "bus", "subway", "tram", etc.
        public string? name { get; set; }                // line name
        public string? shortName { get; set; }           // short line name (e.g. "U6")
        public string? headsign { get; set; }            // direction
        public string? color { get; set; }
        public string? textColor { get; set; }
    }

    internal sealed class HereTransitIntermediateStop
    {
        public string? name { get; set; }
        public HerePosition? location { get; set; }
        public string? departureTime { get; set; }
        public string? arrivalTime { get; set; }
    }
}
