using Android.Content;
using Android.OS;
using Android.Views;
using AndroidX.CardView.Widget;
using AndroidX.RecyclerView.Widget;
using Android.Widget;

namespace Launcher21
{
    public class NavigationRouteWay
    {
        public NavigationRouteWay(int id, string travelMode, string instructionHTML,  string maneuver, string distance, string duration, int durationSeconds, string tripName = "", string transitHeadsign = "", string transitVehicleType = "",
            string transitVehicleName = "", string transitVehicleIcon = "", string transitLineName = "", string transitLineStops = "", string departureTime = "", string transitDepartureName = "",
            string arrivalTime = "", string transitArrivalName = "", string transitAgencyColor = "")
        {
            try
            {
                NavigationRouteWayID = id;
                TravelMode = travelMode;
                InstructionHTML = instructionHTML;
                Maneuver = maneuver;
                Distance = distance;
                Duration = duration;
                DurationSeconds = durationSeconds;
                TripName = tripName;
                TransitHeadsign = transitHeadsign;
                TransitVehicleType = transitVehicleType;
                TransitVehicleName = transitVehicleName;
                TransitVehicleIcon = transitVehicleIcon;
                TransitLineName = transitLineName;
                TransitLineStops = transitLineStops;
                TransitAgencyColor = transitAgencyColor;
                DepartureTime = departureTime;
                TransitDepartureName = transitDepartureName;
                ArrivalTime = arrivalTime;
                TransitArrivalName = transitArrivalName;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public int NavigationRouteWayID { get; }
        public string TravelMode { get; } = null!;
        public string InstructionHTML { get; } = null!;
        public string Maneuver { get; } = null!;
        public string Distance { get; } = null!;
        public string Duration { get; } = null!;
        public int DurationSeconds { get; }
        public string TripName { get; } = null!;
        public string TransitHeadsign { get; } = null!;
        public string TransitVehicleType { get; } = null!;
        public string TransitVehicleName { get; } = null!;
        public string TransitVehicleIcon { get; } = null!;
        public string TransitLineName { get; } = null!;
        public string TransitLineStops { get; } = null!;
        public string TransitAgencyColor { get; } = null!;
        public string DepartureTime { get; } = null!;
        public string TransitDepartureName { get; } = null!;
        public string ArrivalTime { get; } = null!;
        public string TransitArrivalName { get; } = null!;
    }

    public class NavigationRouteWayAlbum
    {
#pragma warning disable CS0414 // Field is assigned but never used
        public event EventHandler<bool> LoadFinished = null!;
#pragma warning restore CS0414

        private List<NavigationRouteWay> listItems = null!;

        public NavigationRouteWayAlbum()
        {
            try
            {
                Init();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public void Init()
        {
            try
            {
                if (listItems is null) { listItems = new List<NavigationRouteWay>(); } else { listItems.Clear(); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
       
        public void ListItemsAdd(int id, string travelMode, string instruction, string maneuver, string distance, string duration, int durationSeconds, string tripName = "", string transitHeadsign = "", string transitVehicleType = "",
            string transitVehicleName = "", string transitVehicleIcon = "", string transitLineName = "", string transitLineStops = "", string transitDepartureTime = "", string transitDepartureName = "",
            string transitArrivalTime = "", string transitArrivalName = "", string transitAgencyColor = "")
        {
            try
            {
                if (listItems is null) { listItems = new List<NavigationRouteWay>(); }
                NavigationRouteWay myItem = new NavigationRouteWay(id, travelMode, instruction, maneuver, distance, duration, durationSeconds, tripName, transitHeadsign, transitVehicleType,
                    transitVehicleName, transitVehicleIcon, transitLineName, transitLineStops, transitDepartureTime, transitDepartureName, transitArrivalTime, transitArrivalName, transitAgencyColor);
                listItems.Add(myItem);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public int ItemsCount
        {
            get { try { return listItems.Count; } catch (Exception) { return 0; } }
        }

        public NavigationRouteWay? this[int i]
        {
            get { try { return i >= 0 && i < listItems.Count ? listItems[i] : null; } catch (Exception) { return null; } }
        }

    }

    class NavigationRouteWayAlbumAdapter : RecyclerView.Adapter
    {
        public event EventHandler<int> ItemClick = null!;
        private NavigationRouteWayAlbum myDataAlbum = null!;
        public int CardHeight { get; set; } = 200;
        public bool FullSize { get; set; } = false;
        private Context myContext = null!;
        private RecyclerView? _recyclerView;

        public NavigationRouteWayAlbumAdapter(NavigationRouteWayAlbum NavigationRouteWayAlbum, Context context)
        {
            try
            {
                myDataAlbum = NavigationRouteWayAlbum;
                myContext = context;
                HasStableIds = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnAttachedToRecyclerView(RecyclerView recyclerView)
        {
            base.OnAttachedToRecyclerView(recyclerView);
            _recyclerView = recyclerView;
        }

        public override void OnDetachedFromRecyclerView(RecyclerView recyclerView)
        {
            base.OnDetachedFromRecyclerView(recyclerView);
            _recyclerView = null;
        }
        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            try
            {
                var itemView = LayoutInflater.From(parent.Context)?.Inflate(Resource.Layout.NavigationRouteWayCard, parent, false);
                if (itemView is null) 
                    throw new InvalidOperationException("Failed to inflate layout");

                var vh = new NavigationRouteWayViewHolder(itemView, OnClick);
                return vh;
            }
            catch (Exception) 
            { 
                // Fallback: Create dummy holder
                var dummyView = new View(parent.Context);
                return new NavigationRouteWayViewHolder(dummyView, OnClick);
            }
        }

        private string SecondsAsTimeString(int seconds)
        {
            try
            {
                DateTime myValue = DateTime.MinValue.AddSeconds(seconds);
                string retVal = "";
                if (myValue.Day > 1)
                {
                    retVal = myValue.Day + " " + (myContext.Resources?.GetString(Resource.String.Days) ?? "days") + " " + myValue.Hour + " " + (myContext.Resources?.GetString(Resource.String.HoursShort) ?? "h") + " " + myValue.Minute + " " + (myContext.Resources?.GetString(Resource.String.MinutesShort) ?? "min");
                }
                else if (myValue.Hour > 0)
                {
                    retVal = myValue.Hour + " " + (myContext.Resources?.GetString(Resource.String.HoursShort) ?? "h") + " " + myValue.Minute + " " + (myContext.Resources?.GetString(Resource.String.MinutesShort) ?? "min");
                }
                else if (myValue.Minute > 0)
                {
                    retVal = myValue.Minute + " " + (myContext.Resources?.GetString(Resource.String.MinutesShort) ?? "min");
                }
                else 
                {
                    retVal = "1 " + (myContext.Resources?.GetString(Resource.String.MinutesShort) ?? "min");
                }
                return retVal;
            }
            catch (Exception) { return ""; }
        }

        private static string CleanStopName(string name) =>
            name?.Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Trim() ?? "";

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            try
            {
                if (holder is not NavigationRouteWayViewHolder vh)
                    return;

                var routeWay = myDataAlbum?[position];
                if (routeWay is null)
                    return;

                vh.NavigationRouteWayCardView.LayoutParameters!.Height = CardHeight;

                vh.linearViewImage.LayoutParameters!.Width = CardHeight;
                vh.linearViewDistance.LayoutParameters!.Width = CardHeight;
                LinearLayout.LayoutParams myParams = new LinearLayout.LayoutParams(vh.linearViewImage.LayoutParameters);
                myParams.SetMargins(0, 0, AppLayout.AppSize?.LayoutBaseSize ?? 10, 0);
                vh.linearViewImage.LayoutParameters = myParams;
                vh.linearViewDistance.LayoutParameters = myParams;

                AppLayout.SetCardViewStyle(vh.NavigationRouteWayCardView, false, true, tileSize: CardHeight);

                AppLayout.SetTextViewStyle(vh.DistanceStart);
                AppLayout.SetTextViewStyle(vh.DistanceTime);
                AppLayout.SetTextViewStyle(vh.DistanceEnd);
                AppLayout.SetTextViewStyle(vh.ImageDescription);
                AppLayout.SetTextViewStyle(vh.DescriptionDeparture);
                AppLayout.SetTextViewStyle(vh.DescriptionMain);
                AppLayout.SetTextViewStyle(vh.DescriptionArrival);

                if (AppLayout.AppStyle is not null)
                {
                    vh.Image.SetColorFilter(AppLayout.AppStyle.ColorAccent);
                }

                vh.DistanceEnd.Visibility = ViewStates.Visible;

                if (routeWay.TravelMode.ToLower() == "walking")
                {
                    vh.Image.SetImageResource(Resource.Drawable.FABWalk);
                    vh.ImageDescription.Text = routeWay.Distance;

                    if (routeWay.DepartureTime != "")
                    {
                        vh.DistanceStart.Text = routeWay.DepartureTime;
                        vh.DistanceTime.Text = SecondsAsTimeString(routeWay.DurationSeconds);
                        vh.DistanceStart.Visibility = ViewStates.Visible;
                        vh.DistanceTime.Visibility = ViewStates.Visible;
                        vh.DistanceEnd.Visibility = ViewStates.Invisible;
                    }
                    else if (routeWay.ArrivalTime != "")
                    {
                        vh.DistanceTime.Text = SecondsAsTimeString(routeWay.DurationSeconds);
                        vh.DistanceEnd.Text = routeWay.ArrivalTime;
                        vh.DistanceStart.Visibility = ViewStates.Invisible;
                        vh.DistanceTime.Visibility = ViewStates.Visible;
                        vh.DistanceEnd.Visibility = ViewStates.Visible;
                    }
                    else
                    {
                        if (position == 0 && myDataAlbum is not null && myDataAlbum.ItemsCount > position + 1)
                        {
                            var nextRouteWay = myDataAlbum?[position + 1];
                            if (nextRouteWay?.DepartureTime is not null && nextRouteWay.DepartureTime != "")
                            {
                                if (DateTime.TryParse(nextRouteWay.DepartureTime, out DateTime myTime))
                                {
                                    try
                                    {
                                        vh.DistanceStart.Text = myTime.AddSeconds(routeWay.DurationSeconds * -1).ToShortTimeString();
                                        vh.DistanceEnd.Text = SecondsAsTimeString(routeWay.DurationSeconds);
                                        vh.DistanceStart.Visibility = ViewStates.Visible;
                                        vh.DistanceTime.Visibility = ViewStates.Invisible;
                                        vh.DistanceEnd.Visibility = ViewStates.Visible;
                                    }
                                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                }
                            }
                            else
                            {
                                vh.DistanceTime.Text = SecondsAsTimeString(routeWay.DurationSeconds);
                                vh.DistanceStart.Visibility = ViewStates.Invisible;
                                vh.DistanceTime.Visibility = ViewStates.Visible;
                                vh.DistanceEnd.Visibility = ViewStates.Invisible;
                            }
                        }
                        else
                        {
                            var prevRouteWay = myDataAlbum?[position - 1];
                            if (prevRouteWay?.ArrivalTime is not null && prevRouteWay.ArrivalTime != "")
                            {
                                try
                                {
                                    vh.DistanceStart.Text = prevRouteWay.ArrivalTime;
                                    DateTime myTime = DateTime.Parse(prevRouteWay.ArrivalTime);
                                    vh.DistanceEnd.Text = myTime.AddSeconds(routeWay.DurationSeconds).ToShortTimeString();
                                    vh.DistanceStart.Visibility = ViewStates.Visible;
                                    vh.DistanceTime.Visibility = ViewStates.Invisible;
                                    vh.DistanceEnd.Visibility = ViewStates.Visible;
                                }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            }
                            else
                            {
                                vh.DistanceTime.Text = SecondsAsTimeString(routeWay.DurationSeconds);
                                vh.DistanceStart.Visibility = ViewStates.Invisible;
                                vh.DistanceTime.Visibility = ViewStates.Visible;
                                vh.DistanceEnd.Visibility = ViewStates.Invisible;
                            }
                        }
                    }
                    vh.DescriptionDeparture.Visibility = ViewStates.Gone;
                    vh.DescriptionArrival.Visibility = ViewStates.Gone;
                    vh.DescriptionMain.SetMaxLines(3);
                }
                else if (routeWay.TravelMode.ToLower() == "transit")
                {
                    if (routeWay.TransitVehicleIcon != "")
                    {
                        //if (routeWay.TransitAgencyColor != "") { myViewHolder.Image.SetColorFilter(Android.Graphics.RGB.ParseColor(routeWay.TransitAgencyColor)); }
                        Launcher21.Helpers.GlideImageLoader.LoadImage(
                            vh.Image,
                            "https:" + routeWay.TransitVehicleIcon.Replace("/6/", "/8/"),
                            vh.Image.Width > 0 ? vh.Image.Width : 96,
                            vh.Image.Height > 0 ? vh.Image.Height : 96);
                    }
                    else
                    {
                        vh.Image.SetImageResource(Resource.Drawable.PlaceBusses);
                    }
                    vh.ImageDescription.Text = routeWay.TransitLineName;
                    vh.DistanceStart.Text = routeWay.DepartureTime;
                    vh.DistanceTime.Text = SecondsAsTimeString(routeWay.DurationSeconds);
                    vh.DistanceEnd.Text = routeWay.ArrivalTime;

                    vh.DistanceStart.Visibility = ViewStates.Visible;
                    vh.DistanceTime.Visibility = ViewStates.Visible;
                    vh.DistanceEnd.Visibility = ViewStates.Visible;

                    if (routeWay.TripName != "" & routeWay.TransitDepartureName != "")
                    {
                        vh.DescriptionDeparture.Text = CleanStopName(routeWay.TransitDepartureName);
                        vh.DescriptionDeparture.Visibility = ViewStates.Visible;
                    }
                    else if (routeWay.TripName != "" )
                    {
                        vh.DescriptionDeparture.Text = CleanStopName(routeWay.TripName);
                        vh.DescriptionDeparture.Visibility = ViewStates.Visible;
                    }
                    else if (routeWay.TransitDepartureName != "")
                    {
                        vh.DescriptionDeparture.Text = CleanStopName(routeWay.TransitDepartureName);
                        vh.DescriptionDeparture.Visibility = ViewStates.Visible;
                    }
                    else
                    {
                        vh.DescriptionDeparture.Visibility = ViewStates.Gone;
                        vh.DescriptionMain.SetMaxLines(3);
                    }

                    if (routeWay.TransitArrivalName != "") 
                    { 
                        vh.DescriptionArrival.Text = CleanStopName(routeWay.TransitArrivalName);
                    }
                    else
                    {
                        vh.DescriptionArrival.Visibility = ViewStates.Gone;
                        vh.DescriptionMain.SetMaxLines(3);
                    }
                }
                else //driving, bicycling,
                {
                    switch (routeWay.Maneuver)
                    {
                        case "turn-slight-left": vh.Image.SetImageResource(Resource.Drawable.directionturnslightleft); break;
                        case "turn-sharp-left": vh.Image.SetImageResource(Resource.Drawable.directionturnsharpleft); break;
                        case "uturn-left": vh.Image.SetImageResource(Resource.Drawable.directionuturnleft); break;
                        case "turn-left": vh.Image.SetImageResource(Resource.Drawable.directionturnleft); break;
                        case "turn-slight-right": vh.Image.SetImageResource(Resource.Drawable.directionturnslightright); break;
                        case "turn-sharp-right": vh.Image.SetImageResource(Resource.Drawable.directionturnsharpright); break;
                        case "uturn-right": vh.Image.SetImageResource(Resource.Drawable.directionuturnright); break;
                        case "turn-right": vh.Image.SetImageResource(Resource.Drawable.directionturnright); break;
                        case "straight": vh.Image.SetImageResource(Resource.Drawable.directionstraight); break;
                        case "ramp-left": vh.Image.SetImageResource(Resource.Drawable.directionrampleft); break;
                        case "ramp-right": vh.Image.SetImageResource(Resource.Drawable.directionrampright); break;
                        case "merge": vh.Image.SetImageResource(Resource.Drawable.directionmerge); break;
                        case "fork-left": vh.Image.SetImageResource(Resource.Drawable.directionforkleft); break;
                        case "fork-right": vh.Image.SetImageResource(Resource.Drawable.directionforkright); break;
                        case "ferry": vh.Image.SetImageResource(Resource.Drawable.directionferry); break;
                        case "ferry-train": vh.Image.SetImageResource(Resource.Drawable.directionferrytrain); break;
                        case "roundabout-left": vh.Image.SetImageResource(Resource.Drawable.directionroundaboutleft); break;
                        case "roundabout-right": vh.Image.SetImageResource(Resource.Drawable.directionroundaboutright); break;
                        default: vh.Image.SetImageResource(Resource.Drawable.directionstraight); break;
                    }
                    vh.ImageDescription.Text = routeWay.Distance;

                    if (routeWay.DepartureTime != "" & routeWay.ArrivalTime != "")
                    {
                        vh.DistanceStart.Text = routeWay.DepartureTime;
                        vh.DistanceEnd.Text = routeWay.ArrivalTime;
                        vh.DistanceStart.Visibility = ViewStates.Visible;
                        vh.DistanceTime.Visibility = ViewStates.Invisible;
                        vh.DistanceEnd.Visibility = ViewStates.Visible;
                    }
                    else if (routeWay.DepartureTime != "" )
                    {
                        vh.DistanceStart.Text = routeWay.DepartureTime;
                        vh.DistanceTime.Text = SecondsAsTimeString(routeWay.DurationSeconds);
                        vh.DistanceStart.Visibility = ViewStates.Visible;
                        vh.DistanceTime.Visibility = ViewStates.Visible;
                        vh.DistanceEnd.Visibility = ViewStates.Invisible;
                    }
                    else if (routeWay.ArrivalTime != "")
                    {
                        vh.DistanceTime.Text = SecondsAsTimeString(routeWay.DurationSeconds);
                        vh.DistanceEnd.Text = routeWay.ArrivalTime;
                        vh.DistanceStart.Visibility = ViewStates.Invisible;
                        vh.DistanceTime.Visibility = ViewStates.Visible;
                        vh.DistanceEnd.Visibility = ViewStates.Visible;
                    }
                    else
                    {
                        vh.DistanceTime.Text = SecondsAsTimeString(routeWay.DurationSeconds);
                        vh.DistanceStart.Visibility = ViewStates.Invisible;
                        vh.DistanceTime.Visibility = ViewStates.Visible;
                        vh.DistanceEnd.Visibility = ViewStates.Invisible;
                    }

                    vh.DescriptionDeparture.Visibility = ViewStates.Gone;
                    vh.DescriptionArrival.Visibility = ViewStates.Gone;
                    vh.DescriptionMain.SetMaxLines(3);
                }

                Android.Text.ISpanned? curInstruction;
                string curHTMLString = routeWay.InstructionHTML;
                curHTMLString = curHTMLString.Replace(" style=" + "\"" + "font-size:0.9em" + "\"", "");
                curHTMLString = curHTMLString.Replace("<div>", " ");
                curHTMLString = curHTMLString.Replace("</div>", "");
                curInstruction = Android.Text.Html.FromHtml(curHTMLString, Android.Text.FromHtmlOptions.ModeLegacy);

                if (curInstruction is not null)
                {
                    vh.DescriptionMain.TextFormatted = curInstruction;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override int ItemCount
        {
            get { try { if (myDataAlbum is not null) { return myDataAlbum.ItemsCount; } else { return 0; } } catch { return 0; } }
        }

        public override long GetItemId(int position)
        {
            try { return myDataAlbum?[position]?.NavigationRouteWayID ?? RecyclerView.NoId; } catch { return RecyclerView.NoId; }
        }

        private void OnClick(int position)
        {
            try
            {
                if (ItemClick != null) { ItemClick?.Invoke(this, position); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Refresh()
        {
            try
            {
                if (_recyclerView is not null)
                    _recyclerView.Post(() => NotifyDataSetChanged());
                else
                    NotifyDataSetChanged();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
    class NavigationRouteWayViewHolder : RecyclerView.ViewHolder
    {
        public CardView NavigationRouteWayCardView { get; private set; } = null!;
        public LinearLayout linearViewImage { get; private set; } = null!;
        public LinearLayout linearViewDistance { get; private set; } = null!;
        public ImageView Image { get; private set; } = null!;
        public TextView ImageDescription { get; private set; } = null!;
        public TextView DistanceStart { get; private set; } = null!;
        public TextView DistanceTime { get; private set; } = null!;
        public TextView DistanceEnd { get; private set; } = null!;
        public TextView DescriptionMain { get; private set; } = null!;
        public TextView DescriptionDeparture { get; private set; } = null!;
        public TextView DescriptionArrival { get; private set; } = null!;

        public NavigationRouteWayViewHolder(View itemView, Action<int> listener) : base(itemView)
        {
            try
            {
                NavigationRouteWayCardView = itemView.FindViewById<CardView>(Resource.Id.cardViewNavigationWay)!;
                linearViewImage = itemView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavigationWayImage)!;
                linearViewDistance = itemView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavigationWayDistance)!;
                Image = itemView.FindViewById<ImageView>(Resource.Id.imageViewNavigationWay)!;
                ImageDescription = itemView.FindViewById<TextView>(Resource.Id.textViewNavigationWayImageDescription)!;
                DistanceStart = itemView.FindViewById<TextView>(Resource.Id.textViewNavigationWayStart)!;
                DistanceTime = itemView.FindViewById<TextView>(Resource.Id.textViewNavigationWayTime)!;
                DistanceEnd = itemView.FindViewById<TextView>(Resource.Id.textViewNavigationWayEnd)!;
                DescriptionMain = itemView.FindViewById<TextView>(Resource.Id.textViewNavigationWayDescriptionMain)!;
                DescriptionDeparture = itemView.FindViewById<TextView>(Resource.Id.textViewNavigationWayDescriptionDeparture)!;
                DescriptionArrival = itemView.FindViewById<TextView>(Resource.Id.textViewNavigationWayDescriptionArrival)!;

                itemView.Click += (sender, e) => listener(base.LayoutPosition);

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}