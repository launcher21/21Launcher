namespace Launcher21
{
    /// <summary>
    /// Lightweight coordinate pair – replaces Android.Gms.Maps.Model.LatLng
    /// so the project has no dependency on Google Play Services.
    /// </summary>
    public sealed record LatLng(double Latitude, double Longitude);

    // Root myDeserializedClass = JsonConvert.DeserializeObject<Root>(myJsonResponse); 
    public class AddressComponent
    {
        public string long_name { get; set; } = null!;
        public string short_name { get; set; } = null!;
        public List<string> types { get; set; } = null!;
    }
    public class LocationLatLng
    {
        public double lat { get; set; }
        public double lng { get; set; }
    }

    public class Viewport
    {
        public Northeast northeast { get; set; } = null!;
        public Southwest southwest { get; set; } = null!;
    }

    public class Geometry
    {
        public LocationLatLng location { get; set; } = null!;
        public Viewport viewport { get; set; } = null!;
    }

    public class OpeningHours
    {
        public bool open_now { get; set; }
        public List<string>? weekday_text { get; set; }
    }

    public class LocationPhoto
    {
        public int height { get; set; }
        public List<string> html_attributions { get; set; } = null!;
        public string photo_reference { get; set; } = null!;
        public int width { get; set; }
    }

    public class PlusCode
    {
        public string compound_code { get; set; } = null!;
        public string global_code { get; set; } = null!;
    }

    public class Review
    {
        public string author_name { get; set; } = null!;
        public string author_url { get; set; } = null!;
        public string language { get; set; } = null!;
        public string profile_photo_url { get; set; } = null!;
        public int rating { get; set; }
        public string relative_time_description { get; set; } = null!;
        public string text { get; set; } = null!;
        public int time { get; set; }
    }

    public class PlacesResult
    {
        public List<AddressComponent> address_components { get; set; } = null!;
        public string adr_address { get; set; } = null!;
        public string business_status { get; set; } = null!;
        public Geometry geometry { get; set; } = null!;
        public string icon { get; set; } = null!;
        public string name { get; set; } = null!;
        public OpeningHours opening_hours { get; set; } = null!;
        public List<LocationPhoto> photos { get; set; } = null!;
        public string place_id { get; set; } = null!;
        public PlusCode plus_code { get; set; } = null!;
        public double rating { get; set; }
        public string reference { get; set; } = null!;
        public List<Review> reviews { get; set; } = null!;
        public string scope { get; set; } = null!;
        public List<string> types { get; set; } = null!;
        public int user_ratings_total { get; set; }
        public string vicinity { get; set; } = null!;
        public int? price_level { get; set; }
        public bool? permanently_closed { get; set; }
        public string formatted_phone_number { get; set; } = null!;
        public string formatted_address { get; set; } = null!;
        public string international_phone_number { get; set; } = null!;
        public string website { get; set; } = null!;
    }

    public class ParserLocation
    {
        public List<object> html_attributions { get; set; } = null!;
        public string next_page_token { get; set; } = null!;
        public List<PlacesResult> results { get; set; } = null!;
        public string status { get; set; } = null!;
    }

    public class ParserPlace
    {
        public List<object> html_attributions { get; set; } = null!;
        public PlacesResult result { get; set; } = null!;
        public string status { get; set; } = null!;
    }


    //**********************************************************************************
    //**************************D I R E C T I O N S ************************************
    //**********************************************************************************

    public class GeocodedWaypoint
    {
        public string geocoder_status { get; set; } = null!;
        public string place_id { get; set; } = null!;
        public List<string> types { get; set; } = null!;
    }

    public class Northeast
    {
        public double lat { get; set; }
        public double lng { get; set; }
    }

    public class Southwest
    {
        public double lat { get; set; }
        public double lng { get; set; }
    }

    public class Bounds
    {
        public Northeast northeast { get; set; } = null!;
        public Southwest southwest { get; set; } = null!;
    }

    public class ArrivalTime
    {
        public string text { get; set; } = null!;
        public string time_zone { get; set; } = null!;
        public int value { get; set; }
    }

    public class DepartureTime
    {
        public string text { get; set; } = null!;
        public string time_zone { get; set; } = null!;
        public int value { get; set; }
    }

    public class Distance
    {
        public string text { get; set; } = null!;
        public int value { get; set; }
    }

    public class Duration
    {
        public string text { get; set; } = null!;
        public int value { get; set; }
    }
    public class DurationInTraffic
    {
        public string text { get; set; } = null!;
        public int value { get; set; }
    }

    public class EndLocation
    {
        public double lat { get; set; }
        public double lng { get; set; }
    }

    public class StartLocation
    {
        public double lat { get; set; }
        public double lng { get; set; }
    }

    public class Polyline
    {
        public string points { get; set; } = null!;
    }

    public class Step
    {
        public Distance distance { get; set; } = null!;
        public Duration duration { get; set; } = null!;
        public EndLocation end_location { get; set; } = null!;
        public string html_instructions { get; set; } = null!;
        public Polyline polyline { get; set; } = null!;
        public StartLocation start_location { get; set; } = null!;
        public string travel_mode { get; set; } = null!;
        public string maneuver { get; set; } = null!;
        public List<Step> steps { get; set; } = null!;
        public TransitDetails transit_details { get; set; } = null!;
    }

    public class ArrivalStop
    {
        public LocationLatLng location { get; set; } = null!;
        public string name { get; set; } = null!;
    }

    public class DepartureStop
    {
        public LocationLatLng location { get; set; } = null!;
        public string name { get; set; } = null!;
    }

    public class Agency
    {
        public string name { get; set; } = null!;
        public string phone { get; set; } = null!;
        public string url { get; set; } = null!;
    }

    public class Vehicle
    {
        public string icon { get; set; } = null!;
        public string name { get; set; } = null!;
        public string type { get; set; } = null!;
        public string local_icon { get; set; } = null!;
    }

    public class Line
    {
        public List<Agency> agencies { get; set; } = null!;
        public string name { get; set; } = null!;
        public string short_name { get; set; } = null!;
        public Vehicle vehicle { get; set; } = null!;
        public string color { get; set; } = null!;
        public string text_color { get; set; } = null!;
    }

    public class TransitDetails
    {
        public ArrivalStop arrival_stop { get; set; } = null!;
        public ArrivalTime arrival_time { get; set; } = null!;
        public DepartureStop departure_stop { get; set; } = null!;
        public DepartureTime departure_time { get; set; } = null!;
        public string headsign { get; set; } = null!;
        public Line line { get; set; } = null!;
        public int num_stops { get; set; }
        public string trip_short_name { get; set; } = null!;
    }

    public class Leg
    {
        public ArrivalTime arrival_time { get; set; } = null!;
        public DepartureTime departure_time { get; set; } = null!;
        public Distance distance { get; set; } = null!;
        public Duration duration { get; set; } = null!;
        public DurationInTraffic duration_in_traffic { get; set; } = null!;
        public string end_address { get; set; } = null!;
        public EndLocation end_location { get; set; } = null!;
        public string start_address { get; set; } = null!;
        public StartLocation start_location { get; set; } = null!;
        public List<Step> steps { get; set; } = null!;
        public List<object> traffic_speed_entry { get; set; } = null!;
        public List<object> via_waypoint { get; set; } = null!;
    }

    public class OverviewPolyline
    {
        public string points { get; set; } = null!;
    }

    public class Route
    {
        public Bounds bounds { get; set; } = null!;
        public string copyrights { get; set; } = null!;
        public List<Leg> legs { get; set; } = null!;
        public OverviewPolyline overview_polyline { get; set; } = null!;
        public string summary { get; set; } = null!;
        public List<string> warnings { get; set; } = null!;
        public List<object> waypoint_order { get; set; } = null!;
    }

    public class Root
    {
        public List<GeocodedWaypoint> geocoded_waypoints { get; set; } = null!;
        public List<Route> routes { get; set; } = null!;
        public string status { get; set; } = null!;
    }

    public class ParserDirection
    {
        public IList<GeocodedWaypoint> geocoded_waypoints { get; set; } = null!;
        public IList<Route> routes { get; set; } = null!;
        public string status { get; set; } = null!;
    }

}