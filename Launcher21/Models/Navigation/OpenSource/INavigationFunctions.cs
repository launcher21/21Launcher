using Android.Graphics;
using Android.Graphics.Drawables;
using Microsoft.Maui.Devices.Sensors;

namespace Launcher21
{
    /// <summary>
    /// Abstraction for navigation service functions.
    /// Enables switching between Google and OpenSource (OSRM/Overpass) implementations.
    /// </summary>
    public interface INavigationFunctions
    {
        Task<Location> GetLastKnownLocation();

        Task<string> GetRoute(LatLng location, LatLng destination, string travelMode = "driving",
            DateTime departureTime = default, DateTime arrivalTime = default);

        Task<string> GetLocationNearBy(LatLng location, int radius, string types);

        Task<string> GetPlaceDetails(string placeID);

        Task<MapPlaceInformations> GetPlaceAddress(LatLng forPosition, string placeName);

        void NavigationStart(LatLng placeLtLng, string travelMode);

        Task<Bitmap> GetBitmapFromURLAsync(string photoReference);

        Bitmap GetBitmapFromURL(string photoReference);

        Color GetPlaceColor(string placeType);

        Drawable GetPlaceIcon(string placeType);

        Bitmap? GetCombinedBitmap(Drawable background, Drawable foreground, System.Drawing.Size bitmapSize,
            int foregroundDivider = 3);

        double GetDistanceBetweenCoordinates(LatLng coordinates1, LatLng coordinates2);
    }
}
