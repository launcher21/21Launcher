namespace Launcher21
{
    /// <summary>
    /// POI service tier — controls which backend is used for nearby search and place details.
    /// Routing always uses OSRM (except transit → Google).
    /// </summary>
    public enum PoiServiceTier
    {
        /// <summary>Overpass + Nominatim (free, no API key, unlimited)</summary>
        Free,
        /// <summary>HERE Places API (free 250k/month, API key required)</summary>
        Standard,
        /// <summary>Google Places API (paid, API key required)</summary>
        Premium
    }

    /// <summary>
    /// Factory for creating navigation service instances.
    /// 
    /// Three-tier POI architecture:
    ///   Free     → Overpass + Nominatim (no API key, unlimited, basic data)
    ///   Standard → HERE Places (free 250k/month, good addresses + contacts)
    ///   Premium  → Google Places (paid, best data with ratings + photos)
    /// 
    /// Routing is always OSRM for driving/walking/bicycling.
    /// Transit routing always uses Google Directions API.
    /// 
    /// Usage:
    ///   NavigationServiceFactory.PoiTier = PoiServiceTier.Free;
    ///   INavigationFunctions nav = NavigationServiceFactory.Create();
    /// </summary>
    public static class NavigationServiceFactory
    {
        /// <summary>
        /// The active POI service tier. Determines which backend handles
        /// nearby search and place details.
        /// </summary>
        public static PoiServiceTier PoiTier { get; set; } = PoiServiceTier.Free;

        /// <summary>
        /// Creates a navigation functions instance based on the current configuration.
        /// </summary>
        public static INavigationFunctions Create() => new OpenSourceNavigationFunctions();
    }
}
