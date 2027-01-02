using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Webkit;
using AndroidX.CardView.Widget;
using AndroidX.ConstraintLayout.Widget;
using Android.Widget;
using Google.Android.Material.FloatingActionButton;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.Communication;
using Microsoft.Maui.Devices.Sensors;
using Newtonsoft.Json;
using System.Text;
using static Launcher21.AppDimension;
using Bitmap = Android.Graphics.Bitmap;
using Color = Android.Graphics.Color;
using DateTime = System.DateTime;

namespace Launcher21
{

    public class MapPlaceInformations
    {
        public MapPlaceInformations(string locationName, string locationAddress, string locationCountry, double locationLat, double locationLng)
        {
            LocationName = locationName;
            LocationAddress = locationAddress;
            LocationCountry = locationCountry;
            LocationLat = locationLat;
            LocationLng = locationLng;
        }

        public string LocationName { get; set; }
        public string LocationAddress { get; set; }
        public string LocationCountry { get; set; }
        public double LocationLat { get; set; }
        public double LocationLng { get; set; }
    }

    public class MapRouteInformations
    {
        public MapRouteInformations(MapPlaceInformations start, MapPlaceInformations destination, string travelMode, string routeData)
        {
            Start = start;
            Destination = destination;
            TravelMode = travelMode;
            RouteData = routeData;
        }

        public MapPlaceInformations Start { get; }
        public MapPlaceInformations Destination { get; }
        public string TravelMode { get; }
        public string RouteData { get; }
    }

    public class NavigationFunctions : INavigationFunctions
    {
        private static readonly HttpClient _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

private static string GetCurrentLanguage()
{
    try
    {
        return Android.App.Application.Context.Resources?.Configuration?.Locales?.Get(0)?.Language ?? "en";
    }
    catch { return "en"; }
}

        private static string GetGoogleApiKey()
        {
            try { return NavigationSettingsDialog.GetGoogleMapsApiKey(); }
            catch { return ""; }
        }

        public async Task<Location> GetLastKnownLocation()
        {
            var country = CountryService.DetectFromLocale();
            Location myCoordinates = new Location(country.Latitude, country.Longitude);
            try
            {
                if (PermissionCheck.PermissionManager.HasLocationPermission())
                {
                    // Use a short timeout: GetLastKnownLocationAsync can block for several
                    // seconds when no cached position is available, stalling the weather init.
                    Location? myPosition = null;
                    try
                    {
                        if (PermissionCheck.PermissionManager.HasPreciseLocationPermission())
                        {
                            var locationTask = Geolocation.GetLastKnownLocationAsync();
                            var completed = await Task.WhenAny(locationTask, Task.Delay(3000));
                            if (completed == locationTask)
                                myPosition = await locationTask;
                        }
                        else
                        {
                            myPosition = GetLastKnownApproximateLocation();
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                    if (myPosition != null)
                    {
                        myCoordinates.Latitude = myPosition.Latitude;
                        myCoordinates.Longitude = myPosition.Longitude;
                        if (AppLayout.storageUserSettings is not null)
                        {
                            AppLayout.storageUserSettings.Put("LastLocationLatitude", myPosition.Latitude);
                            AppLayout.storageUserSettings.Put("LastLocationLongitude", myPosition.Longitude);
                        }
                    }
                    else
                    {
                        if (AppLayout.storageUserSettings is not null)
                        {
                            myCoordinates.Latitude = AppLayout.storageUserSettings.Get("LastLocationLatitude", myCoordinates.Latitude);
                            myCoordinates.Longitude = AppLayout.storageUserSettings.Get("LastLocationLongitude", myCoordinates.Longitude);
                        }
                    }
                }
                else
                {
                    if (AppLayout.storageUserSettings is not null)
                    {
                        myCoordinates.Latitude = AppLayout.storageUserSettings.Get("LastLocationLatitude", myCoordinates.Latitude);
                        myCoordinates.Longitude = AppLayout.storageUserSettings.Get("LastLocationLongitude", myCoordinates.Longitude);
                    }
                }

                return myCoordinates;
            }
            catch (Exception)
            {
                return myCoordinates;
            }
        }

        private static Location? GetLastKnownApproximateLocation()
        {
            if (Android.App.Application.Context.GetSystemService(Context.LocationService) is not Android.Locations.LocationManager manager)
                return null;

            Android.Locations.Location? newest = null;
            foreach (string provider in manager.GetProviders(true))
            {
                try
                {
                    var candidate = manager.GetLastKnownLocation(provider);
                    if (candidate is not null && (newest is null || candidate.Time > newest.Time))
                        newest = candidate;
                }
                catch (Java.Lang.SecurityException) { } // provider needs precise access
            }

            return newest is null ? null : new Location(newest.Latitude, newest.Longitude);
        }

        public async Task<string> GetRoute(LatLng location, LatLng destination, string travelMode = "driving", DateTime departureTime = default, DateTime arrivalTime = default)
        {
            try
            {
                if (travelMode != "transit" && arrivalTime != default)
                {
                    string myRouteData = await GetRouteFromService(location, destination, travelMode);
                    var directionData = JsonConvert.DeserializeObject<ParserDirection>(myRouteData);
                    if (directionData?.routes?[0] is not null)
                    {
                        DateTime newDepartureTime = arrivalTime.AddSeconds(-directionData.routes[0].legs[0].duration.value);
                        myRouteData = newDepartureTime < DateTime.Now.AddMinutes(1)
                            ? await GetRouteFromService(location, destination, travelMode)
                            : await GetRouteFromService(location, destination, travelMode, newDepartureTime);
                    }
                    return myRouteData;
                }
                return await GetRouteFromService(location, destination, travelMode, departureTime, arrivalTime);
            }
            catch (Exception) { return ""; }
        }
        private async Task<string> GetRouteFromService(LatLng location, LatLng destination, string travelMode = "driving", DateTime departureTime = default, DateTime arrivalTime = default)
        {
            try
            {
                string key = GetGoogleApiKey();
                if (string.IsNullOrEmpty(key)) return "";

                string body = GooglePlatformConverter.BuildRouteRequest(location, destination, travelMode, GetCurrentLanguage(),
                    departureTime, arrivalTime, DateTime.Now);
                string json = await SendGoogleRequestAsync(HttpMethod.Post, GooglePlatformConverter.RoutesUrl, key,
                    GooglePlatformConverter.RoutesFieldMask, body);
                return json == "" ? "" : GooglePlatformConverter.ToDirectionsJson(json);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return ""; }
        }

        public async Task<string> GetLocationNearBy(LatLng location, int radius, string types)
        {
            try
            {
                if (radius <= 50) radius = 500;
                string key = GetGoogleApiKey();
                if (string.IsNullOrEmpty(key)) return "";

                string body = GooglePlatformConverter.BuildNearbyRequest(location, radius, types, GetCurrentLanguage());
                string json = await SendGoogleRequestAsync(HttpMethod.Post, GooglePlatformConverter.NearbyUrl, key,
                    GooglePlatformConverter.NearbyFieldMask, body);
                return json == "" ? "" : GooglePlatformConverter.ToNearbyJson(json);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return ""; }
        }

        public async Task<string> GetPlaceDetails(string PlaceID)
        {
            try
            {
                string key = GetGoogleApiKey();
                if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(PlaceID)) return "";

                string url = $"{GooglePlatformConverter.PlacesBaseUrl}places/{Uri.EscapeDataString(PlaceID)}?languageCode={GetCurrentLanguage()}";
                string json = await SendGoogleRequestAsync(HttpMethod.Get, url, key, GooglePlatformConverter.DetailsFieldMask);
                return json == "" ? "" : GooglePlatformConverter.ToPlaceDetailsJson(json);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return ""; }
        }

        public async Task<MapPlaceInformations> GetPlaceAddress(LatLng forPosition, string PlaceName)
        {
            try
            {
                var placemarks = await Geocoding.GetPlacemarksAsync(forPosition.Latitude, forPosition.Longitude);

                var placemark = placemarks?.FirstOrDefault();
                if (placemark != null)
                {
                    string myAddress = placemark.Thoroughfare + " " + placemark.SubThoroughfare + ", " + placemark.PostalCode + " " + placemark.Locality;
                    MapPlaceInformations retVal = new MapPlaceInformations(PlaceName, myAddress, placemark.CountryName, placemark.Location.Latitude, placemark.Location.Longitude);
                    return retVal;
                }
                return new MapPlaceInformations("", "", "", 0, 0);
            }
            catch (Exception) { return new MapPlaceInformations("", "", "", 0, 0); }
        }

        public async void NavigationStart(LatLng placeLtLng, string travelMode)
        {
            try
            {
                if (placeLtLng is not null)
                {
                    var routeOptions = new MapLaunchOptions();
                    switch (travelMode)
                    {
                        case "driving": routeOptions.NavigationMode = NavigationMode.Driving; break;
                        case "bicycling": routeOptions.NavigationMode = NavigationMode.Bicycling; break;
                        case "transit": routeOptions.NavigationMode = NavigationMode.Transit; break;
                        case "walking": routeOptions.NavigationMode = NavigationMode.Walking; break;
                        default: routeOptions.NavigationMode = NavigationMode.Driving; break;
                    }
                    await Map.OpenAsync(placeLtLng.Latitude, placeLtLng.Longitude, routeOptions);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public async Task<Android.Graphics.Bitmap> GetBitmapFromURLAsync(string photoReference)
        {
            try
            {
                string url = GooglePlatformConverter.PhotoUrl(photoReference, "maxWidthPx", 400, GetGoogleApiKey());
                using var stream = await _httpClient.GetStreamAsync(url);
                return Android.Graphics.BitmapFactory.DecodeStream(stream)
                    ?? Bitmap.CreateBitmap(1, 1, Bitmap.Config.Argb8888!)!;
            }
            catch (Exception) { return Bitmap.CreateBitmap(1, 1, Bitmap.Config.Argb8888!)!; }
        }

        public Android.Graphics.Bitmap GetBitmapFromURL(string photoReference)
            => GetBitmapFromURLAsync(photoReference).GetAwaiter().GetResult();

        private static async Task<string> SendGoogleRequestAsync(HttpMethod method, string url, string key,
            string fieldMask, string? body = null)
        {
            try
            {
                using var request = new HttpRequestMessage(method, url);
                request.Headers.Add("X-Goog-Api-Key", key);
                request.Headers.Add("X-Goog-FieldMask", fieldMask);
                if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");

                using var response = await _httpClient.SendAsync(request);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return ""; }
        }

        public Color GetPlaceColor(string placeType)
        {
            try
            {
                switch (placeType)
                {
                    case "cafe": return Color.Peru;
                    case "restaurant": return Color.Chocolate;
                    case "bar": return Color.Firebrick;
                    case "night_club": return Color.Maroon;
                    case "meal_delivery": return Color.DarkOliveGreen;
                    case "meal_takeaway": return Color.OliveDrab;
                    case "supermarket": return Color.LightSeaGreen;
                    case "bakery": return Color.Goldenrod;
                    case "store|shopping_mall": return Color.CornflowerBlue;
                    case "lodging": return Color.Teal;
                    case "campground": return Color.SeaGreen;
                    case "transit_station": return Color.Orange;
                    case "bus_station": return Color.Coral;
                    case "subway_station|light_rail_station": return Color.DimGray;
                    case "train_station": return Color.DarkOrange;
                    case "taxi_stand": return Color.Gold;
                    case "movie_theater": return Color.Black;
                    case "museum": return Color.SlateGray;
                    case "park": return Color.ForestGreen;
                    case "zoo": return Color.Olive;
                    case "tourist_attraction": return Color.MidnightBlue;
                    case "stadium": return Color.Turquoise;
                    case "gas_station": return Color.SteelBlue;
                    case "parking": return Color.RoyalBlue;
                    case "car_repair": return Color.DodgerBlue;
                    case "airport": return Color.MediumVioletRed;
                    case "police": return Color.Navy;
                    case "drugstore": return Color.Salmon;
                    case "pharmacy": return Color.Tomato;
                    case "doctor": return Color.Crimson;
                    case "dentist": return Color.OrangeRed;
                    case "hospital": return Color.Red;

                    //special
                    case "positionsearch": return Color.Red;
                    case "routestart": return Color.DarkGreen;
                    case "routedestination": return Color.DarkRed;
                    case "routedescription": return Color.Teal;



                    default: return new Color(Android.App.Application.Context.GetColor(Resource.Color.AccentApp));
                }
            }
            catch (Exception) { return new Color(Android.App.Application.Context.GetColor(Resource.Color.AccentApp)); }
        }

        public Drawable GetPlaceIcon(string placeType)
        {
            try
            {
                Drawable? drawable = null;

                switch (placeType)
                {
                    case "cafe": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceCafe); break;
                    case "restaurant": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceRestaurant); break;
                    case "bar": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceBar); break;
                    case "night_club": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceClub); break;
                    case "meal_delivery": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceDelivery); break;
                    case "meal_takeaway": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceTakeAway); break;
                    case "supermarket": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceSupermarket); break;
                    case "bakery": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceBakery); break;
                    case "store|shopping_mall": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceStore); break;
                    case "lodging": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceHotel); break;
                    case "campground": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceCamping); break;
                    case "transit_station": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceBusses); break;
                    case "bus_station": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceBus); break;
                    case "subway_station|light_rail_station": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceSubway); break;
                    case "train_station": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceTrain); break;
                    case "taxi_stand": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceTaxi); break;
                    case "movie_theater": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceMovieTheater); break;
                    case "museum": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceMuseum); break;
                    case "park": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceForest); break;
                    case "zoo": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceZoo); break;
                    case "tourist_attraction": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceAttraction); break;
                    case "stadium": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceStadium); break;
                    case "gas_station": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceGasStation); break;
                    case "parking": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceParking); break;
                    case "car_repair": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceRepair); break;
                    case "airport": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceAirport); break;
                    case "police": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlacePolice); break;
                    case "drugstore": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceDrugstore); break;
                    case "pharmacy": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlacePharmacy); break;
                    case "doctor": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceDoctor); break;
                    case "dentist": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceDentist); break;
                    case "hospital": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceHospital); break;
                    case "positionsearch": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceDestination); break;
                    case "routestart": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceStart); break;
                    case "routedestination": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.PlaceDestination); break;
                    case "routedescription": drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.FABMapRoute); break;
                    default: drawable = Android.App.Application.Context.GetDrawable(Resource.Drawable.placemarker); break;
                }

                // Fallback if drawable is null
                return drawable ?? Android.App.Application.Context.GetDrawable(Resource.Drawable.placemarker) ?? new ColorDrawable(Color.Gray);
            }
            catch (Exception) 
            { 
                return Android.App.Application.Context.GetDrawable(Resource.Drawable.placemarker) ?? new ColorDrawable(Color.Gray);
            }
        }

        public Bitmap? GetCombinedBitmap(Drawable background, Drawable foreground, System.Drawing.Size bitmapSize, int foregroundDivider = 3)
        {
            try
            {
                Paint myPaint = new Paint();
                myPaint.SetColorFilter(new PorterDuffColorFilter(Color.White, PorterDuff.Mode.SrcIn!)); //Set Image allways to white

                Bitmap? bmBackground = VectorGraphicToBitmap(background, bitmapSize);
                if (bmBackground is null) return null;

                Bitmap? bmForeground;
                if (bitmapSize.Width > bitmapSize.Height)
                {
                    bmForeground = VectorGraphicToBitmap(foreground, new System.Drawing.Size(bitmapSize.Height / 2, bitmapSize.Height / 2));
                }
                else
                {
                    bmForeground = VectorGraphicToBitmap(foreground, new System.Drawing.Size(bitmapSize.Width / 2, bitmapSize.Width / 2));
                }

                if (bmForeground is null) return bmBackground;

                var config = bmBackground.GetConfig();
                if (config is null) return null;

                Bitmap? resultBitmap = Bitmap.CreateBitmap(bitmapSize.Width, bitmapSize.Height, config);
                if (resultBitmap is null) return null;

                Canvas canvas = new Canvas(resultBitmap);
                canvas.DrawBitmap(bmBackground, new Matrix(), null);
                canvas.DrawBitmap(bmForeground, ((bmBackground.Width - bmForeground.Width) / 2), ((bmBackground.Height - bmForeground.Height) / foregroundDivider), myPaint);

                return resultBitmap;
            }
            catch (Exception) { return null; }
        }

        private Bitmap? VectorGraphicToBitmap(Drawable drawable, System.Drawing.Size imageSize)
        {
            try
            {
                Bitmap.Config? config = Bitmap.Config.Argb8888;
                if (config is null) return null;

                Bitmap? bitmap = Bitmap.CreateBitmap(imageSize.Width, imageSize.Height, config);
                if (bitmap is null) return null;

                Canvas canvas = new Canvas(bitmap);
                drawable.SetBounds(0, 0, canvas.Width, canvas.Height);
                drawable.Draw(canvas);
                return bitmap;
            }
            catch (Exception) { return null; }
        }

        public double GetDistanceBetweenCoordinates(LatLng coordinates1, LatLng coordinates2)
        {
            //The result is the distance between the two points in meters.
            try
            {
                if (coordinates1 == null || coordinates2 == null) { return 0; }

                var d1 = coordinates1.Latitude * (Math.PI / 180.0);
                var num1 = coordinates1.Longitude * (Math.PI / 180.0);
                var d2 = coordinates2.Latitude * (Math.PI / 180.0);
                var num2 = coordinates2.Longitude * (Math.PI / 180.0) - num1;
                var d3 = Math.Pow(Math.Sin((d2 - d1) / 2.0), 2.0) + Math.Cos(d1) * Math.Cos(d2) * Math.Pow(Math.Sin(num2 / 2.0), 2.0);

                return 6376500.0 * (2.0 * Math.Atan2(Math.Sqrt(d3), Math.Sqrt(1.0 - d3)));
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }

    public class CustomMarkerPopupInfos
    {
        public CustomMarkerPopupInfos(string placeID, string placeType, string name, string address, double locationLat, double locationLng, string photoReference, bool openNow, double rating, int ratingCount, int? priceLevel)
        {
            PlaceID = placeID;
            PlaceType = placeType;
            Name = name;
            Address = address;
            LocationLat = locationLat;
            LocationLng = locationLng;
            PhotoReference = photoReference;
            OpenNow= openNow;
            Rating = rating;
            RatingCount = ratingCount;
            PriceLevel = priceLevel;
        }

        public string PlaceID { get; }
        public string PlaceType { get; }
        public string Name { get; }
        public string Address { get; }
        public double LocationLat { get; }
        public double LocationLng { get; }
        public string PhotoReference { get; }
        public bool OpenNow { get; }
        public double Rating { get; }
        public int RatingCount { get; }
        public int? PriceLevel { get; }
    }

    public class PlaceInfoWindow
    {
        public async void ShowPlaceInfo(Context context, string MarkerInfos, string curTravelMode)
        {
            Android.App.Dialog? popupDialog = null;
            try
            {
                if (MarkerInfos is null) return;

                CustomMarkerPopupInfos? placeInfo;
                try { placeInfo = JsonConvert.DeserializeObject<CustomMarkerPopupInfos>(MarkerInfos); }
                catch (Exception) { return; }
                if (placeInfo is null) return;

                LatLng placeLocation = new LatLng(placeInfo.LocationLat, placeInfo.LocationLng);

                var config = Android.App.Application.Context.Resources?.Configuration;
                System.Drawing.Size myInfoSize = new System.Drawing.Size(200, 200);
                if (config?.Orientation == Android.Content.Res.Orientation.Portrait)
                {
                    myInfoSize = new System.Drawing.Size(
                        AppLayout.DpToPixel((int)(Convert.ToDouble(config.ScreenWidthDp) * 0.75)),
                        AppLayout.DpToPixel(config.ScreenHeightDp / 2));
                }
                else if (config is not null)
                {
                    myInfoSize = new System.Drawing.Size(
                        AppLayout.DpToPixel(config.ScreenWidthDp / 2),
                        AppLayout.DpToPixel((int)(Convert.ToDouble(config.ScreenHeightDp) * 0.75)));
                }

                // Show dialog immediately with basic info from snippet
                popupDialog = new Android.App.Dialog(context);
                popupDialog.SetContentView(Resource.Layout.NavigationPlaceInfo);
                AppLayout.SetPopUpLayout(popupDialog, PopUpDialogSize.Small);
                popupDialog.Show();
                popupDialog.Window?.SetLayout(myInfoSize.Width, myInfoSize.Height);

                // Wire close and navigate buttons immediately after Show() so they always work
                INavigationFunctions myNavFunctions = NavigationServiceFactory.Create();
                var btnNavigate = popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationPlaceInfoButtonNavigate);
                var btnClose = popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationPlaceInfoButtonClose);
                if (btnNavigate is not null) btnNavigate.Click += delegate { myNavFunctions.NavigationStart(placeLocation, curTravelMode); popupDialog.Cancel(); };
                if (btnClose is not null) btnClose.Click += delegate { popupDialog.Cancel(); };

                AppLayout.AppLayoutApply(popupDialog.FindViewById<FrameLayout>(Resource.Id.NavigationPlaceInfoMain)!);
                popupDialog.FindViewById<AndroidX.CardView.Widget.CardView>(Resource.Id.cardViewNavigationPlaceInfo)!.SetCardBackgroundColor(AppLayout.AppStyle?.CardColorBackground ?? Android.Graphics.Color.White);
                popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoName)!.SetTextColor(AppLayout.AppStyle?.ColorNewsHeaderText ?? Android.Graphics.Color.Black);
                popupDialog.Window?.SetBackgroundDrawableResource(Resource.Drawable.Blank);

                // Build basic address from snippet
                List<string> myAddressList = (placeInfo.Address ?? "").Split(",").ToList();
                //Hausnummern checken
                if (myAddressList.Count >= 4)
                {
                    if (IsNumeric(myAddressList[1]) & IsNumeric(myAddressList[2]))
                    {
                        myAddressList[0] = myAddressList[0] + " " + myAddressList[1] + "-" + myAddressList[2];
                        myAddressList[1] = myAddressList[3];
                        myAddressList.RemoveAt(3);
                        myAddressList.RemoveAt(2);
                    }
                }
                if (myAddressList.Count >= 3)
                {
                    if (IsNumeric(myAddressList[1]))
                    {
                        myAddressList[0] = myAddressList[0] + " " + myAddressList[1];
                        myAddressList[1] = myAddressList[2];
                        myAddressList.RemoveAt(2);
                    }
                }
                SetAddressFields(popupDialog, placeInfo.Name, myAddressList);

                if (placeInfo.PlaceType == "routedescription")
                {
                    popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoRating)!.Text = placeInfo.PhotoReference; //Distance and duration
                    popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoPrice)!.Visibility = ViewStates.Gone;
                    popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoClosed)!.Visibility = ViewStates.Gone;
                }
                else
                {
                    if (placeInfo.RatingCount > 0)
                    {
                        string strRating = "";
                        for (int i = 0; i < (int)(placeInfo.Rating); i++) strRating += "\u2b50";
                        strRating += " " + placeInfo.Rating.ToString("0.0") + " (" + placeInfo.RatingCount + ")";
                        popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoRating)!.Text = strRating;
                    }
                    else
                    {
                        popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoRating)!.Visibility = ViewStates.Gone;
                    }

                    if (placeInfo.PriceLevel > 0)
                    {
                        string strPrice = "";
                        for (int i = 0; i < placeInfo.PriceLevel; i++) strPrice += "\ud83d\udcb0";
                        switch (placeInfo.PriceLevel)
                        {
                            case 1: strPrice += " (" + (Android.App.Application.Context.Resources?.GetString(Resource.String.PlacePriceLevel1) ?? "") + ")"; break;
                            case 2: strPrice += " (" + (Android.App.Application.Context.Resources?.GetString(Resource.String.PlacePriceLevel2) ?? "") + ")"; break;
                            case 3: strPrice += " (" + (Android.App.Application.Context.Resources?.GetString(Resource.String.PlacePriceLevel3) ?? "") + ")"; break;
                            case 4: strPrice += " (" + (Android.App.Application.Context.Resources?.GetString(Resource.String.PlacePriceLevel4) ?? "") + ")"; break;
                        }
                        popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoPrice)!.Text = strPrice;
                    }
                    else
                    {
                        popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoPrice)!.Visibility = ViewStates.Gone;
                    }

                    popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoClosed)!.Visibility =
                        placeInfo.OpenNow ? ViewStates.Gone : ViewStates.Visible;
                    if (!placeInfo.OpenNow)
                        popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoClosed)!.Text =
                            Android.App.Application.Context.Resources?.GetString(Resource.String.PlaceClosed) ?? "";
                }

                // Set placeholder icon immediately
                NavigationFunctions myNavigationFunctions = new NavigationFunctions();
                int myImageHeight = (myInfoSize.Height / 7) * 3;
                System.Drawing.Size myBitmapSize = new System.Drawing.Size(myInfoSize.Width, myImageHeight);
                popupDialog.FindViewById<ImageView>(Resource.Id.NavigationPlaceInfoPhoto)!.SetImageBitmap(
                    myNavigationFunctions.GetCombinedBitmap(
                        new Android.Graphics.Drawables.ColorDrawable(myNavigationFunctions.GetPlaceColor(placeInfo.PlaceType)),
                        myNavigationFunctions.GetPlaceIcon(placeInfo.PlaceType), myBitmapSize, 4));

                // If photo is already a direct URL, show it right away
                if (placeInfo.PhotoReference is not null && placeInfo.PhotoReference != "" && placeInfo.PhotoReference.StartsWith("http"))
                    Launcher21.Helpers.GlideImageLoader.LoadImage(
                        popupDialog.FindViewById<ImageView>(Resource.Id.NavigationPlaceInfoPhoto),
                        placeInfo.PhotoReference,
                        myInfoSize.Width,
                        myImageHeight);

                // Hide web/phone buttons and phone text until details are loaded
                popupDialog.FindViewById<View>(Resource.Id.cardViewNavigationPlaceInfoButtonWeb)!.Visibility = ViewStates.Gone;
                popupDialog.FindViewById<View>(Resource.Id.cardViewNavigationPlaceInfoButtonPhone)!.Visibility = ViewStates.Gone;
                popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoPhone)!.Visibility = ViewStates.Gone;

                // Show distance to POI from current location
                try
                {
                    var myLoc = await new NavigationFunctions().GetLastKnownLocation();
                    double distM = myNavigationFunctions.GetDistanceBetweenCoordinates(new LatLng(myLoc.Latitude, myLoc.Longitude), new LatLng(placeInfo.LocationLat, placeInfo.LocationLng));
                    string distText = UnitsService.FormatNavigationDistance(distM);
                    var tvDist = popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoDistance);
                    if (tvDist is not null) { SetTextWithIcon(tvDist, Resource.Drawable.FABNavigation, distText); tvDist.Visibility = ViewStates.Visible; }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                var loadingOverlay = popupDialog.FindViewById<FrameLayout>(Resource.Id.frameLayoutPlaceInfoLoading);
                if (loadingOverlay is not null) loadingOverlay.Visibility = ViewStates.Gone;

                try
                {
                    // Start fetching details; only show overlay if task does not complete immediately
                    var detailsTask = myNavFunctions.GetPlaceDetails(placeInfo.PlaceID);
                    if (!detailsTask.IsCompleted && loadingOverlay is not null)
                        loadingOverlay.Visibility = ViewStates.Visible;

                    string strPlacesInfoJson = await detailsTask;
                    PlacesResult? placeInfoAdditional = null;
                    if (!string.IsNullOrEmpty(strPlacesInfoJson))
                    {
                        try { placeInfoAdditional = JsonConvert.DeserializeObject<ParserPlace>(strPlacesInfoJson)?.result; }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }

                    if (!popupDialog.IsShowing) return;

                    if (placeInfoAdditional is not null)
                    {
                        // Update address with detailed data if available
                        List<string>? detailedAddress = BuildPlaceAddress(placeInfoAdditional);
                        if (detailedAddress is not null && detailedAddress.Count > 0)
                            SetAddressFields(popupDialog, placeInfo.Name, detailedAddress);

                        // Set photo URL from place reference if not already a direct URL
                        if (placeInfo.PhotoReference is not null && placeInfo.PhotoReference != "" && !placeInfo.PhotoReference.StartsWith("http"))
                        {
                            string photoLink = GooglePlatformConverter.PhotoUrl(placeInfo.PhotoReference, "maxHeightPx",
                                myImageHeight, NavigationSettingsDialog.GetGoogleMapsApiKey());
                            Launcher21.Helpers.GlideImageLoader.LoadImage(
                                popupDialog.FindViewById<ImageView>(Resource.Id.NavigationPlaceInfoPhoto),
                                photoLink,
                                myInfoSize.Width,
                                myImageHeight);
                        }

                        if (!string.IsNullOrEmpty(placeInfoAdditional.website))
                        {
                            string website = placeInfoAdditional.website;
                            try { popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationPlaceInfoButtonWeb)!.Click -= delegate { ShowWebsite(context, website); }; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            try { popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationPlaceInfoButtonWeb)!.Click += delegate { try { ShowWebsite(context, website); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } }; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            popupDialog.FindViewById<View>(Resource.Id.cardViewNavigationPlaceInfoButtonWeb)!.Visibility = ViewStates.Visible;
                        }

                        if (!string.IsNullOrEmpty(placeInfoAdditional.international_phone_number))
                        {
                            string phoneNumber = placeInfoAdditional.international_phone_number;
                            try { popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationPlaceInfoButtonPhone)!.Click -= delegate { PhoneDialer.Open(phoneNumber); }; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            try { popupDialog.FindViewById<ImageButton>(Resource.Id.NavigationPlaceInfoButtonPhone)!.Click += delegate { PhoneDialer.Open(phoneNumber); }; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            popupDialog.FindViewById<View>(Resource.Id.cardViewNavigationPlaceInfoButtonPhone)!.Visibility = ViewStates.Visible;

                            var phoneView = popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoPhone);
                            if (phoneView is not null)
                            {
                                SetTextWithIcon(phoneView, Resource.Drawable.FABPhone, phoneNumber);
                                phoneView.Visibility = ViewStates.Visible;
                            }
                        }

                        // opening_hours: text from OSM/HERE (adr_address) or weekday_text/open_now from Google
                        // adr_address is a real Google Places field containing HTML - ignore it if it contains HTML tags
                        if (!string.IsNullOrEmpty(placeInfoAdditional.adr_address) && !placeInfoAdditional.adr_address.Contains('<'))
                        {
                            // OSM/HERE: show opening hours text in dedicated field, update badge
                            var ohView = popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoOpeningHours);
                            if (ohView is not null)
                            {
                                SetTextWithIcon(ohView, Resource.Drawable.FABClock, placeInfoAdditional.adr_address);
                                ohView.Visibility = ViewStates.Visible;
                            }
                            // update badge from open_now if available
                            if (placeInfoAdditional.opening_hours is not null)
                            {
                                var closedView = popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoClosed);
                                if (closedView is not null)
                                {
                                    if (placeInfoAdditional.opening_hours.open_now)
                                        closedView.Visibility = ViewStates.Gone;
                                    else
                                    {
                                        closedView.Text = Android.App.Application.Context.Resources?.GetString(Resource.String.PlaceClosed) ?? "";
                                        closedView.Visibility = ViewStates.Visible;
                                    }
                                }
                            }
                        }
                        else if (placeInfoAdditional.opening_hours is not null)
                        {
                            // Google: weekday_text for today in dedicated field, badge for open/closed
                            var oh = placeInfoAdditional.opening_hours;
                            var closedView = popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoClosed);
                            if (closedView is not null)
                            {
                                if (oh.open_now)
                                    closedView.Visibility = ViewStates.Gone;
                                else
                                {
                                    closedView.Text = Android.App.Application.Context.Resources?.GetString(Resource.String.PlaceClosed) ?? "";
                                    closedView.Visibility = ViewStates.Visible;
                                }
                            }
                            if (oh.weekday_text?.Count == 7)
                            {
                                int dow = (int)DateTime.Now.DayOfWeek;
                                int idx = dow == 0 ? 6 : dow - 1;
                                string todayText = oh.weekday_text[idx];
                                int colon = todayText.IndexOf(':');
                                if (colon >= 0 && colon < todayText.Length - 1)
                                    todayText = todayText[(colon + 1)..].Trim();
                                var ohView = popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoOpeningHours);
                                if (ohView is not null)
                                {
                                    SetTextWithIcon(ohView, Resource.Drawable.FABClock, todayText);
                                    ohView.Visibility = ViewStates.Visible;
                                }
                            }
                        }

                        if (!string.IsNullOrEmpty(placeInfoAdditional.scope))
                        {
                            var priceView = popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoPrice);
                            if (priceView is not null && !priceView.IsShown)
                            {
                                SetTextWithIcon(priceView, Resource.Drawable.FABInfo, placeInfoAdditional.scope);
                                priceView.Visibility = ViewStates.Visible;
                            }
                        }
                    }
                }
                finally
                {
                    // Always hide loading overlay, even if details fetch failed or returned empty
                    if (loadingOverlay is not null) loadingOverlay.Visibility = ViewStates.Gone;
                }
            }
            catch (Exception)
            {
                try { if (popupDialog?.IsShowing == true) popupDialog.Cancel(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        /// <summary>
        /// Prefixes the text with an inline app icon tinted in the text color (emojis render inconsistently).
        /// </summary>
        private static void SetTextWithIcon(TextView view, int drawableId, string text)
        {
            try
            {
                var drawable = AndroidX.Core.Content.ContextCompat.GetDrawable(view.Context!, drawableId)?.Mutate();
                if (drawable is null) { view.Text = text; return; }
                int size = (int)(view.TextSize * 1.1f);
                drawable.SetBounds(0, 0, size, size);
                drawable.SetTint(view.CurrentTextColor);
                var span = new Android.Text.SpannableString("  " + text);
                var align = OperatingSystem.IsAndroidVersionAtLeast(29) ? Android.Text.Style.SpanAlign.Center : Android.Text.Style.SpanAlign.Baseline;
                span.SetSpan(new Android.Text.Style.ImageSpan(drawable, align), 0, 1, Android.Text.SpanTypes.ExclusiveExclusive);
                view.TextFormatted = span;
            }
            catch (Exception) { view.Text = text; }
        }

        private void SetAddressFields(Android.App.Dialog popupDialog, string name, List<string> addressList)
        {
            if (addressList.Count >= 2)
            {
                popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoName)!.Visibility = ViewStates.Visible;
                popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoName)!.Text = name;
                popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoAddress1)!.Text = addressList.Count >= 1 ? addressList[0] : "";
                popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoAddress2)!.Text = addressList.Count >= 2 ? addressList[1] : "";
                if (addressList.Count >= 3)
                {
                    popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoAddress3)!.Text = addressList[2];
                    popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoAddress3)!.Visibility = ViewStates.Visible;
                }
                else
                {
                    popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoAddress3)!.Visibility = ViewStates.Gone;
                }
            }
            else
            {
                popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoName)!.Visibility = ViewStates.Gone;
                popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoAddress1)!.Text = name;
                popupDialog.FindViewById<TextView>(Resource.Id.NavigationPlaceInfoAddress2)!.Text = addressList.Count >= 1 ? addressList[0] : "";
            }
        }

        private List<string> BuildPlaceAddress(PlacesResult placeInfoAdditional)
        {
            try
            {
                List<string> myRetList = new List<string>();
                string myCountry = "";
                string myAddress = "";

                foreach (AddressComponent addrComp in placeInfoAdditional.address_components)
                {
                    foreach (string myValue in addrComp.types)
                    {
                        if (myValue.ToLower() == "country")
                        {
                            myCountry = addrComp.long_name;
                        }
                    }
                }

                if (placeInfoAdditional.formatted_address is not null && placeInfoAdditional.formatted_address != "")
                {
                    myAddress = placeInfoAdditional.formatted_address;
                    if (myCountry != "") { myAddress = myAddress.Replace(myCountry, ""); }
                    myRetList = myAddress.Split(",").ToList();
                }
                else
                {
                    foreach (AddressComponent addrComp in placeInfoAdditional.address_components)
                    {
                        foreach (string myValue in addrComp.types)
                        {
                            if (myValue.ToLower() == "administrative_area_level_3")
                            {
                                myRetList.Add(addrComp.long_name);
                            }
                        }
                    }
                    foreach (AddressComponent addrComp in placeInfoAdditional.address_components)
                    {
                        foreach (string myValue in addrComp.types)
                        {
                            if (myValue.ToLower() == "administrative_area_level_2")
                            {
                                myRetList.Add(addrComp.long_name);
                            }
                        }
                    }
                    foreach (AddressComponent addrComp in placeInfoAdditional.address_components)
                    {
                        foreach (string myValue in addrComp.types)
                        {
                            if (myValue.ToLower() == "administrative_area_level_1")
                            {
                                myRetList.Add(addrComp.long_name);
                            }
                        }
                    }
                    bool postCodeFound = false;
                    foreach (AddressComponent addrComp in placeInfoAdditional.address_components)
                    {
                        foreach (string myValue in addrComp.types)
                        {
                            if (myValue.ToLower() == "postal_code")
                            {
                                myRetList.Add(addrComp.long_name);
                                postCodeFound = true;
                            }
                        }
                    }
                    foreach (AddressComponent addrComp in placeInfoAdditional.address_components)
                    {
                        foreach (string myValue in addrComp.types)
                        {
                            if (myValue.ToLower() == "locality")
                            {
                                if (postCodeFound)
                                {
                                    myRetList[myRetList.Count - 1] = myRetList[myRetList.Count - 1] + " " + addrComp.long_name;
                                }
                                else
                                {
                                    myRetList.Add(addrComp.long_name);
                                }
                            }
                        }
                    }
                }

                for (int i = myRetList.Count - 1; i >= 0; i--)
                {
                    if (myRetList[i].Trim() == "")
                    {
                        myRetList.RemoveAt(i);
                    }
                }

                return myRetList;
            }
            catch (Exception) { return []; }
        }

        public static bool IsNumeric(string sValue)
        {
            try
            {
                float output;
                return float.TryParse(sValue, out output);
            }
            catch (Exception) { return false; }
        }

        private void ShowWebsite(Context context, string PageURL)
        {
            try
            {
                Android.App.Dialog myDialog = new Android.App.Dialog(context);
                LayoutInflater? myInflater = LayoutInflater.FromContext(context);
                View? myDialogLayout = myInflater?.Inflate(Resource.Layout.InfoNewsWebViewHost, null);
                if (myDialogLayout is null) return;

                myDialog.SetContentView(myDialogLayout);
                FrameLayout? myWebHost = myDialogLayout.FindViewById<FrameLayout>(Resource.Id.webViewNewsHost);
                WebView? myWebView = myWebHost is null ? null : Launcher21.SharedPopupWebView.Acquire(context, myWebHost);
                if (myWebView is not null)
                {
                    myWebView.Settings.JavaScriptEnabled = true;
                    myWebView.Settings.LoadsImagesAutomatically = true;
                    myWebView.ScrollBarStyle = ScrollbarStyles.InsideInset;
                    myWebView.SetInitialScale(1);
                    myWebView.Settings.LoadWithOverviewMode = true;
                    myWebView.Settings.UseWideViewPort = true;
                    myWebView.Settings.SetSupportZoom(true);
                    //myWebView.Settings.BuiltInZoomControls = true; // allow pinch to zooom

                    CustomWebViewClient myWebViewClient = new CustomWebViewClient();
                    myWebView.SetWebViewClient(myWebViewClient);
                    myWebView.LoadUrl(PageURL);
                }

                FloatingActionButton? myActionButton = myDialogLayout.FindViewById<FloatingActionButton>(Resource.Id.fabActionNewsWeb);
                if (myActionButton is not null)
                {
                    try { myActionButton.Click -= delegate { myDialog.Dismiss(); }; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { myActionButton.Click += delegate { myDialog.Dismiss(); }; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    AppLayout.SetFABStyle(myActionButton);
                }

                Window? window = myDialog.Window;
                if (window is not null && AppLayout.AppSize is not null)
                {
                    System.Drawing.Size mySize = new System.Drawing.Size((AppLayout.AppSize.Width / 10 * 9), (AppLayout.AppSize.Height / 10 * 9));
                    window.SetLayout(mySize.Width, mySize.Height);
                }

                myDialog.DismissEvent += (s, e) => Launcher21.SharedPopupWebView.Release(myWebView);
                myDialog.Show();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

    }

    public class MapStyleWindow
    {
        public event EventHandler<bool> Closed = null!;
        public event EventHandler<bool> ValueChanged = null!;

        private SimpleStorage mySettings = null!;
        public void ShowMapStyleSelection(Context context, int settingsID)
        {
            try
            {
                mySettings = new SimpleStorage("SettingsNavigation" + settingsID);

                bool dark = AppLayout.AppModeCurrent == AppLayout.AppModeValue.dark;
                int myMapStyle = dark
                    ? mySettings.Get("NavigationMapTypeDark", 3)
                    : mySettings.Get("NavigationMapTypeLight", 1);

                var tier = NavigationServiceFactory.PoiTier;
                bool isPremium = tier == PoiServiceTier.Premium;
                bool isStandard = tier == PoiServiceTier.Standard;

                // Clamp stored style ID to the valid range for the current tier.
                // A value saved for one provider may be out of range for another
                // (e.g. 5 = "Light" for Free/OSM is invalid for Standard/HERE which
                // only has IDs 1–4), which would leave no item highlighted.
                if (!isPremium)
                {
                    int maxValidStyle = isStandard ? 4 : 5;
                    if (myMapStyle < 1 || myMapStyle > maxValidStyle)
                        myMapStyle = 1;
                }

                // Build style items per tier
                // Free (OSM):      1=Standard 2=Satellite 3=Humanitarian 4=Terrain 5=Light
                // Standard (HERE): 1=Standard 2=Satellite 3=Reduced 4=Traffic
                // Premium (Google):
                //   Toggles:       101=3D  102=Traffic
                //   Native types:  201=Normal 202=Satellite 203=Hybrid 204=Terrain 205=None
                //   Custom styles: 1=Standard 2=Night 3=Elegant 4=Blue 5=Aubergine
                //                  6=Details 7=Nature 8=Retro 9=Dark Blue 10=Silver
                var items = new List<SimpleSelectionBoxItem>();

                if (isPremium)
                {
                    bool is3D = mySettings.Get("NavigationMap3D", false);
                    bool isTraffic = mySettings.Get("NavigationMapTraffic", false);
                    items.Add(new SimpleSelectionBoxItem(101, "3D", selected: is3D,
                        subTitle: context.GetString(is3D ? Resource.String.On : Resource.String.Off)));
                    items.Add(new SimpleSelectionBoxItem(102, context.GetString(Resource.String.Traffic),
                        selected: isTraffic, subTitle: context.GetString(isTraffic ? Resource.String.On : Resource.String.Off)));

                    List<(int id, int title)> nativeEntries =
                        [(201, Resource.String.MapStyleStandard), (202, Resource.String.MapStyleSatellite),
                         (203, Resource.String.MapStyleHybrid), (204, Resource.String.MapStyleTerrain)];
                    foreach (var (id, title) in nativeEntries)
                        items.Add(new SimpleSelectionBoxItem(id, context.GetString(title), selected: myMapStyle == id));

                    List<(int id, int title)> customEntries =
                        [(2, Resource.String.MapStyleNight), (3, Resource.String.MapStyleElegant),
                         (4, Resource.String.MapStyleBlue), (5, Resource.String.MapStyleAubergine),
                         (6, Resource.String.Details), (7, Resource.String.MapStyleNature),
                         (8, Resource.String.MapStyleRetro), (9, Resource.String.MapStyleDarkBlue),
                         (10, Resource.String.MapStyleSilver)];
                    foreach (var (id, title) in customEntries)
                        items.Add(new SimpleSelectionBoxItem(id, context.GetString(title), selected: myMapStyle == id));
                }
                else
                {
                    List<(int id, int title)> styleEntries = isStandard
                        ? [(1, Resource.String.MapStyleStandard), (2, Resource.String.MapStyleSatellite),
                           (3, Resource.String.MapStyleReduced), (4, Resource.String.Traffic)]
                        : [(1, Resource.String.MapStyleStandard), (3, Resource.String.MapStyleHumanitarian),
                           (4, Resource.String.MapStyleTerrain), (5, Resource.String.MapStyleLight)];
                    foreach (var (id, title) in styleEntries)
                        items.Add(new SimpleSelectionBoxItem(id, context.GetString(title), selected: myMapStyle == id));
                }

                var box = new SimpleSelectionBox(context, context.GetString(Resource.String.MapView),
                    items, dark ? AppLayout.AppModeValue.dark : AppLayout.AppModeValue.light);

                box.ItemSelected += (_, item) =>
                {
                    if (item.ID == 101)
                    {
                        mySettings.Put("NavigationMap3D", !mySettings.Get("NavigationMap3D", false));
                        ValueChanged?.Invoke(this, true);
                    }
                    else if (item.ID == 102)
                    {
                        mySettings.Put("NavigationMapTraffic", !mySettings.Get("NavigationMapTraffic", false));
                        ValueChanged?.Invoke(this, true);
                    }
                    else
                    {
                        SetMapType(item.ID);
                        ValueChanged?.Invoke(this, true);
                    }
                    Closed?.Invoke(this, true);
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetMapType(int mapType)
        {
            try
            {
                if (AppLayout.AppModeCurrent == AppLayout.AppModeValue.dark)
                {
                    mySettings.Put("NavigationMapTypeDark", mapType);
                }
                else
                {
                    mySettings.Put("NavigationMapTypeLight", mapType);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    public class LocationFunctions
    {
        private Context myContext = null!;
        public double CalibrationFactorX { get; private set; } = 0;
        public double CalibrationFactorY { get; private set; } = 0;
        public string CalibrationIgnoreAxis { get; private set; } = "z";
        public bool SwitchXY { get; private set; } = false;
        public bool SwitchLeftRight { get; private set; } = false;
        public bool SwitchTopBottom { get; private set; } = false;

        private SimpleStorage mySettings = null!;

        public LocationFunctions(Context context, int settingsID)
        {
            try
            {
                mySettings = new SimpleStorage("SettingsNavigation" + settingsID);
                myContext = context;
                Init();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public void Init()
        {
            try
            {
                CalibrationFactorX = mySettings.Get("CompassLevelerNullPointX", 0.0);
                CalibrationFactorY = mySettings.Get("CompassLevelerNullPointY", 0.0);
                CalibrationIgnoreAxis = mySettings.Get("CompassLevelerNullPointIgnoreAxis", "z");
                SwitchXY = mySettings.Get("LocationLevelerSwitchXY", false);
                SwitchLeftRight = mySettings.Get("LocationLevelerSwitchLeftRight", false);
                SwitchTopBottom = mySettings.Get("LocationLevelerSwitchTopBottom", false);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }


        public async void Calibrate(double AngleX, double AngleY, double AngleZ)
        {
            try
            {
                Dialogs myDialogs = new Dialogs(myContext);
                var resources = Android.App.Application.Context.Resources;
                if (resources is null) return;

                string? calibrateStr = resources.GetString(Resource.String.CompassCalibrate);
                string? setNullQ = resources.GetString(Resource.String.CompassSetNullQuestion);
                string? yesStr = resources.GetString(Resource.String.CompassSetNullQuestionYes);
                string? noStr = resources.GetString(Resource.String.CompassSetNullQuestionNo);
                string? cancelStr = resources.GetString(Resource.String.Cancel);

                if (calibrateStr is null || setNullQ is null || yesStr is null || noStr is null || cancelStr is null) return;

                string? response = await myDialogs.QuestionBox(calibrateStr, setNullQ, yesStr, noStr, cancelStr);
                if (response?.ToLower() == yesStr.ToLower())
                {
                    SetZeroPoint(AngleX, AngleY, AngleZ);
                }
                if (response?.ToLower() == noStr.ToLower())
                {
                    CalibrationFactorX = 0;
                    CalibrationFactorY = 0;
                    CalibrationIgnoreAxis = "z";

                    mySettings.Delete("CompassLevelerNullPointX");
                    mySettings.Delete("CompassLevelerNullPointY");
                    mySettings.Delete("CompassLevelerNullPointIgnoreAxis");
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetZeroPoint(double AngleX, double AngleY, double AngleZ)
        {
            try
            {
                double maxVal = Math.Max(Math.Abs(AngleX), Math.Max(Math.Abs(AngleY), Math.Abs(AngleZ)));
                double angleX = 0;
                double angleY = 0;
                string ignoreAxis = "z";

                if (maxVal == Math.Abs(AngleZ))
                {
                    angleX = AngleX;
                    angleY = AngleY;
                    ignoreAxis = "z";
                }
                else if (maxVal == Math.Abs(AngleY))
                {
                    angleX = AngleX;
                    angleY = AngleZ;
                    ignoreAxis = "y";
                }
                else if (maxVal == Math.Abs(AngleX))
                {
                    angleX = AngleY;
                    angleY = AngleZ;
                    ignoreAxis = "x";
                }
                CalibrationFactorX = angleX;
                CalibrationFactorY = angleY;
                CalibrationIgnoreAxis = ignoreAxis;

                mySettings.Put("CompassLevelerNullPointX", CalibrationFactorX);
                mySettings.Put("CompassLevelerNullPointY", CalibrationFactorY);
                mySettings.Put("CompassLevelerNullPointIgnoreAxis", CalibrationIgnoreAxis);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public double GetAngleDistance(double a, double b)
        {
            try
            {
                double d = Math.Abs(a - b) % 360;
                double r = d > 180 ? 360 - d : d;

                //calculate sign 
                int sign = (a - b >= 0 && a - b <= 180) || (a - b <= -180 && a - b >= -360) ? 1 : -1;
                r *= sign;
                return r;
            }
            catch (Exception) { return a; }
        }

    }

    //***********************************************************************************************************************

    public class NavigationRouteSpinnerAdapter : ArrayAdapter<string>
    {
        IList<string> myItems = null!;
        Activity myContext = null!;
        int ViewResourceID;
        public NavigationRouteSpinnerAdapter(Activity context, int viewResourceID, IList<string> items) : base(context, viewResourceID, items)
        {
            try
            {
                myContext = context;
                myItems = items;
                ViewResourceID = viewResourceID;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public override long GetItemId(int position)
        {
            try
            {
                return position;
            }
            catch (Exception) { return 0; }
        }
        public override int Count
        {
            get { return myItems.Count; }
        }
        public override View GetView(int position, View? convertView, ViewGroup parent)
        {
            try
            {
                View? view = convertView; // re-use an existing view, if one is available
                if (view == null) { view = myContext.LayoutInflater?.Inflate(this.ViewResourceID, null); } // otherwise create a new one

                if (view is null) return new View(myContext);

                TextView? myTextView = view.FindViewById<TextView>(Resource.Id.textViewNavigationRouteSpinner);
                if (myTextView is not null)
                {
                    myTextView.Text = myItems[position];
                    myTextView.SetAutoSizeTextTypeUniformWithConfiguration(3, Android.App.Application.Context.Resources?.GetDimensionPixelSize(Resource.Dimension.fontSizeSmall) ?? 12, 1, (int)Android.Util.ComplexUnitType.Px);
                    myTextView.Typeface = AppLayout.AppStyle?.FontTypeFace;
                    myTextView.SetTextColor(AppLayout.AppStyle?.ColorText ?? Color.Black);
                }
                return view;
            }
            catch (Exception) { return new View(myContext); }
        }

        public override View GetDropDownView(int position, View? convertView, ViewGroup? parent)
        {
            try
            {
                View? view = convertView; // re-use an existing view, if one is available
                if (view == null) { view = myContext.LayoutInflater?.Inflate(this.ViewResourceID, null); } // otherwise create a new one

                if (view is null) return new View(myContext);

                view.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavigationRouteSpinnerLine)?.SetBackgroundColor(AppLayout.AppStyle?.ColorSettingsBackground ?? Color.White);

                TextView? myTextView = view.FindViewById<TextView>(Resource.Id.textViewNavigationRouteSpinner);
                if (myTextView is not null)
                {
                    myTextView.Text = myItems[position];
                    myTextView.SetAutoSizeTextTypeUniformWithConfiguration(3, Android.App.Application.Context.Resources?.GetDimensionPixelSize(Resource.Dimension.fontSizeSmall) ?? 12, 1, (int)Android.Util.ComplexUnitType.Px);
                    myTextView.Typeface = AppLayout.AppStyle?.FontTypeFace;
                    myTextView.SetTextColor(AppLayout.AppStyle?.ColorText ?? Color.Black);
                }
                return view;
            }
            catch (Exception) { return new View(myContext); }
        }
    }
}
