namespace Launcher21
{
    /// <summary>
    /// Service provider, chosen separately for the map display and for search, places and routing.
    /// The names are persisted in the user settings.
    /// </summary>
    public enum PoiServiceTier
    {
        /// <summary>OpenStreetMap: Leaflet map, Overpass + Nominatim, Valhalla/OSRM/Transitous (no API key)</summary>
        Free,
        /// <summary>HERE map and services (API key required)</summary>
        Standard,
        /// <summary>Google Maps; Google search, places and routes need the Google map and the user's own API key</summary>
        Premium
    }

    /// <summary>
    /// Factory for creating navigation service instances.
    /// 
    /// Usage:
    ///   NavigationServiceFactory.PoiTier = PoiServiceTier.Free;
    ///   INavigationFunctions nav = NavigationServiceFactory.Create();
    /// </summary>
    public static class NavigationServiceFactory
    {
        /// <summary>
        /// The map selected by the user.
        /// </summary>
        public static PoiServiceTier PoiTier { get; set; } = PoiServiceTier.Free;

        /// <summary>
        /// The search and route service selected by the user.
        /// </summary>
        public static PoiServiceTier DataChoice { get; set; } = PoiServiceTier.Free;

        /// <summary>
        /// The backend actually used for search, places and routes. Google content may only be shown on
        /// the Google map, and the bundled Google key is restricted to the map display.
        /// </summary>
        public static PoiServiceTier DataTier => DataChoice switch
        {
            PoiServiceTier.Premium when PoiTier == PoiServiceTier.Premium
                && NavigationSettingsDialog.GetGoogleMapsApiKey().Length > 0 => PoiServiceTier.Premium,
            PoiServiceTier.Standard when NavigationSettingsDialog.GetHereApiKey().Length > 0 => PoiServiceTier.Standard,
            _ => PoiServiceTier.Free
        };

        /// <summary>
        /// Creates a navigation functions instance based on the current configuration.
        /// </summary>
        public static INavigationFunctions Create() => new OpenSourceNavigationFunctions();
    }
}
