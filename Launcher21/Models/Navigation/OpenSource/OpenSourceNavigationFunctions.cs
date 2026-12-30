using Android.Graphics;
using Android.Graphics.Drawables;
using Microsoft.Maui.Devices.Sensors;

namespace Launcher21
{
    /// <summary>
    /// Central navigation facade — routes each call to the correct backend
    /// based on <see cref="NavigationServiceFactory.DataTier"/>.
    /// 
    /// Routing (driving/walking/bicycling):
       ///   Free     → Valhalla (openstreetmap.de) for all profiles, OSRM as fallback
       ///   Standard → HERE Routing API v8 (with real-time traffic)
       ///   Premium  → Google Directions API
    /// Routing (transit):
    ///   Free     → disabled (button hidden, no service available)
    ///   Standard → HERE Public Transit API
    ///   Premium  → Google Directions API
    /// 
    /// POI nearby search:
    ///   Free     → Overpass API (OpenStreetMap)
    ///   Standard → HERE Browse API
    ///   Premium  → Google Places Nearby API
    /// 
    /// Place details — routed by place-ID prefix:
    ///   "osm:…"  → Overpass + Nominatim
    ///   "here:…" → HERE Lookup API
    ///   other    → Google Places Details API
    /// 
    /// Utility methods (colors, icons, bitmaps, geocoding, distance) are delegated
    /// to NavigationFunctions since they don't depend on Google web services.
    /// </summary>
    public class OpenSourceNavigationFunctions : INavigationFunctions
    {
        private readonly NavigationFunctions _googleFallback = new();

        public Task<Location> GetLastKnownLocation() =>
            _googleFallback.GetLastKnownLocation();

        public async Task<string> GetRoute(LatLng location, LatLng destination,
            string travelMode = "driving", DateTime departureTime = default, DateTime arrivalTime = default)
        {
            try
            {
                if (travelMode == "transit")
                {
                    return NavigationServiceFactory.DataTier switch
                    {
                        // Free: Transitous (public OTP2, worldwide GTFS, no key required)
                        PoiServiceTier.Free => await TransitousRoutingService.GetRouteAsync(location, destination, departureTime, arrivalTime),
                        // Standard: HERE Public Transit API
                        PoiServiceTier.Standard => await HereTransitService.GetRouteAsync(location, destination, departureTime, arrivalTime),
                        // Premium: Google Directions API
                        _ => await _googleFallback.GetRoute(location, destination, travelMode, departureTime, arrivalTime),
                    };
                }

                // driving/walking/bicycling: Free → Valhalla (openstreetmap.de) with OSRM as fallback, Standard → HERE Routing v8, Premium → Google
                if (NavigationServiceFactory.DataTier == PoiServiceTier.Free)
                {
                    string valhallaResult = await ValhallaRoutingService.GetRouteAsync(location, destination, travelMode);
                    if (!string.IsNullOrEmpty(valhallaResult))
                        return valhallaResult;
                    return await OsrmRoutingService.GetRouteAsync(location, destination, travelMode);
                }
                return NavigationServiceFactory.DataTier switch
                {
                    PoiServiceTier.Standard => await HereRoutingService.GetRouteAsync(location, destination, travelMode),
                    _                       => await _googleFallback.GetRoute(location, destination, travelMode, departureTime, arrivalTime),
                };
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return "";
            }
        }

        public async Task<string> GetLocationNearBy(LatLng location, int radius, string types)
        {
            try
            {
                return NavigationServiceFactory.DataTier switch
                {
                    PoiServiceTier.Standard => await HereNearbyService.GetNearbyAsync(location, radius, types),
                    PoiServiceTier.Premium  => await _googleFallback.GetLocationNearBy(location, radius, types),
                    _                       => await OverpassNearbyService.GetNearbyAsync(location, radius, types),
                };
            }
            catch (Exception)
            {
                return "";
            }
        }

        public async Task<string> GetPlaceDetails(string placeID)
        {
            try
            {
                // Route by place-ID prefix (each service tags its own IDs)
                if (placeID.StartsWith("osm:"))
                    return await OverpassNearbyService.GetPlaceDetailsAsync(placeID);

                if (placeID.StartsWith("here:"))
                    return await HereNearbyService.GetPlaceDetailsAsync(placeID);

                // Google Place IDs (no special prefix)
                return await _googleFallback.GetPlaceDetails(placeID);
            }
            catch (Exception)
            {
                return "";
            }
        }

        // Methods below use platform APIs (MAUI Essentials), not Google web services
        public Task<MapPlaceInformations> GetPlaceAddress(LatLng forPosition, string placeName) =>
            _googleFallback.GetPlaceAddress(forPosition, placeName);

        public void NavigationStart(LatLng placeLtLng, string travelMode) =>
            _googleFallback.NavigationStart(placeLtLng, travelMode);

        public Task<Bitmap> GetBitmapFromURLAsync(string photoReference) =>
            _googleFallback.GetBitmapFromURLAsync(photoReference);

        public Bitmap GetBitmapFromURL(string photoReference) =>
            _googleFallback.GetBitmapFromURL(photoReference);

        public Color GetPlaceColor(string placeType) =>
            _googleFallback.GetPlaceColor(placeType);

        public Drawable GetPlaceIcon(string placeType) =>
            _googleFallback.GetPlaceIcon(placeType);

        public Bitmap? GetCombinedBitmap(Drawable background, Drawable foreground,
            System.Drawing.Size bitmapSize, int foregroundDivider = 3) =>
            _googleFallback.GetCombinedBitmap(background, foreground, bitmapSize, foregroundDivider);

        public double GetDistanceBetweenCoordinates(LatLng coordinates1, LatLng coordinates2) =>
            _googleFallback.GetDistanceBetweenCoordinates(coordinates1, coordinates2);
    }
}
