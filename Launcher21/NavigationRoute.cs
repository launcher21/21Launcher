using Android.Content.Res;
using Android.OS;
using Android.Views;
using Android.Views.Animations;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.Core.App;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.BottomSheet;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices.Sensors;
using Newtonsoft.Json;
#if !WITHOUT_GOOGLE
using Android.Content;
using Android.Gms.Maps.Model;
using AndroidX.Activity.Result;
using AndroidX.Activity.Result.Contract;
using Xamarin.GoogleAndroid.Libraries.Places.Api.Model;
using Xamarin.GoogleAndroid.Libraries.Places.Widget;
using Xamarin.GoogleAndroid.Libraries.Places.Widget.Model;
#endif

namespace Launcher21
{
    public class NavigationRoute : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler<MapRouteInformations>? NavigationMapShowRoute;

        private ModuleParentPageInfo myParentPage = null!;
        private SimpleStorage mySettings = null!;
        private bool ModuleHasMap = false;
        private bool hasLocationAccess = false;

        private View myView = null!;
        private System.Drawing.Size myViewSize;
        private bool myViewIsDrawn = false;
        private AppLayout.AppModuleFrameStyle myViewFrameStyle = AppLayout.AppModuleFrameStyle.single;

        private DateTime directionBaseDate = new DateTime(1970, 1, 1);
        private MapRouteInformations? lastRouteResult = null;

        private NavigationRouteWayAlbumAdapter myAlbumAdapter = null!;

        private bool VisibleToUser = false;

        private ButtomSheetBehaviorCallback myButtomSheetCallback = null!;
        private bool myButtomSheetHidden = false;
        private bool isSquare = false;

        #if !WITHOUT_GOOGLE
        private ActivityResultLauncher? startLocationLauncher;
        private ActivityResultLauncher? destinationLocationLauncher;
#endif
        private SimpleStorage? _navTargetSettings;
        private bool _navTargetSearchActive = false;
        private string? _pendingDestinationAddress = null;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public NavigationRoute() { myParentPage = new ModuleParentPageInfo(0, 0, 0, 0); myViewFrameStyle = AppLayout.AppModuleFrameStyle.single; }

        public NavigationRoute(ModuleParentPageInfo parentPage, bool moduleHasMap, AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.single)
        {
            try
            {
                myParentPage = parentPage;
                myViewFrameStyle = frameStyle;
                ModuleHasMap = moduleHasMap;
                if (ActivityCompat.CheckSelfPermission(Android.App.Application.Context, Android.Manifest.Permission.AccessFineLocation) == Android.Content.PM.Permission.Granted)
                {
                    hasLocationAccess = true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public override void OnCreate(Bundle? savedInstanceState)
        {
            try
            {
                base.OnCreate(savedInstanceState);

                myViewIsDrawn = false;
                VisibleToUser = false;

                directionBaseDate = new DateTime(1970, 1, 1);
                lastRouteResult = null;
                myButtomSheetHidden = false;
                isSquare = false;

                // Initialize Activity Result Launchers
                InitializeActivityResultLaunchers();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                //base.OnCreateView(inflater, container, savedInstanceState);

                myView = inflater.Inflate(Resource.Layout.NavigationRoute, null)!;
                if (myView is not null)
                {
                    try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { myView.AddGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                Init();

                return myView;
            }
            catch (Exception) { return null; }
        }
        public override void OnConfigurationChanged(Configuration newConfig)
        {
            try
            {
                base.OnConfigurationChanged(newConfig);
                if (!AppLayout.VideoShowingFullScreen) { myViewSize = new System.Drawing.Size(0, 0); } //force reload in ViewTreeObserver_GlobalLayout
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnDestroyView()
        {
            try { myView?.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            base.OnDestroyView();
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            try
            {
                if (myView is null)
                    return;

                if (!myViewIsDrawn)
                {
                    myViewIsDrawn = true;
                    myViewSize = new System.Drawing.Size(myView.Width, myView.Height);
                    SetLayout();
                }
                else if (myViewSize.Width != myView.Width || myViewSize.Height != myView.Height)
                {
                    if (!AppLayout.VideoShowingFullScreen)
                    {
                        myViewSize = new System.Drawing.Size(myView.Width, myView.Height);
                        SetLayout();
                        InitCardsViewSmooth();
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void Init()
        {
            try
            {
                mySettings = new SimpleStorage("SettingsNavigation" + myParentPage.ModuleID);
                _navTargetSettings = new SimpleStorage("NavigationRouteDefaultDestinations");

                try { myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationRoute)?.Touch -= DragHandleTouch; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationRoute)?.Touch += DragHandleTouch; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                if (myButtomSheetCallback == null)
                {
                    ConstraintLayout? bottomSheet = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationRoute);
                    if (bottomSheet is not null)
                    {
                    BottomSheetBehavior bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
                    myButtomSheetCallback = new ButtomSheetBehaviorCallback();
                    myButtomSheetCallback.StateChange += BottomSheetStateChanged;
                    bottomSheetBehavior.AddBottomSheetCallback(myButtomSheetCallback);
                    }
                }


                // remove events
                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteStartLabel)!.Click -= TextViewRouteStartSelect; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteStart)!.Click -= TextViewRouteStartSelect; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteStart)!.LongClick -= TextViewRouteStartLongClickEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteDestinationLabel)!.Click -= TextViewRouteDestinationSelect; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteDestination)!.Click -= TextViewRouteDestinationSelect; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteDestination)!.LongClick -= TextViewRouteDestinationLongClickEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { myView.FindViewById<NeoCircleView>(Resource.Id.circleButtonNavigationRouteStartSearch)!.Touch -= ButtonNavigationRouteStartSearch; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<NeoCircleView>(Resource.Id.circleButtonNavigationRouteDestinationSearch)!.Touch -= ButtonNavigationRouteDestinationSearch; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { myView.FindViewById<NeoRectView>(Resource.Id.rectButtonNavigationRouteTimeSwitch)!.Click -= ButtonTimeSwitch; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteTime)!.Click -= TextViewRouteTimeSelect; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<NeoCircleView>(Resource.Id.circleButtonNavigationRouteTimePicker)!.Touch -= ButtonNavigationRouteTimePicker; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { myView.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteCar)!.Touch -= ButtonRouteTouchedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteTransit)!.Touch -= ButtonRouteTouchedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteBike)!.Touch -= ButtonRouteTouchedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteWalk)!.Touch -= ButtonRouteTouchedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { myView.FindViewById<NeoCircleView>(Resource.Id.circleButtonNavigationRouteReset)!.Touch -= ButtonRouteResetClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { myView.FindViewById<NeoRectView>(Resource.Id.rectButtonNavigationRouteShowMap)!.Click -= ShowRouteOnMap; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<NeoRectView>(Resource.Id.rectButtonNavigationStartNav)!.Click -= ButtonNavigationStartClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }


                // add events
                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteStartLabel)!.Click += TextViewRouteStartSelect; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteStart)!.Click += TextViewRouteStartSelect; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteStart)!.LongClick += TextViewRouteStartLongClickEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteDestinationLabel)!.Click += TextViewRouteDestinationSelect; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteDestination)!.Click += TextViewRouteDestinationSelect; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteDestination)!.LongClick += TextViewRouteDestinationLongClickEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { myView.FindViewById<NeoCircleView>(Resource.Id.circleButtonNavigationRouteStartSearch)!.Touch += ButtonNavigationRouteStartSearch; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<NeoCircleView>(Resource.Id.circleButtonNavigationRouteDestinationSearch)!.Touch += ButtonNavigationRouteDestinationSearch; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { myView.FindViewById<NeoRectView>(Resource.Id.rectButtonNavigationRouteTimeSwitch)!.Click += ButtonTimeSwitch; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteTime)!.Click += TextViewRouteTimeSelect; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<NeoCircleView>(Resource.Id.circleButtonNavigationRouteTimePicker)!.Touch += ButtonNavigationRouteTimePicker; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { myView.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteCar)!.Touch += ButtonRouteTouchedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteTransit)!.Touch += ButtonRouteTouchedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteBike)!.Touch += ButtonRouteTouchedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteWalk)!.Touch += ButtonRouteTouchedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { myView.FindViewById<NeoCircleView>(Resource.Id.circleButtonNavigationRouteReset)!.Touch += ButtonRouteResetClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { myView.FindViewById<NeoRectView>(Resource.Id.rectButtonNavigationRouteShowMap)!.Click += ShowRouteOnMap; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.FindViewById<NeoRectView>(Resource.Id.rectButtonNavigationStartNav)!.Click += ButtonNavigationStartClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                CheckButtonEnable();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TextViewRouteStartSelect(object? sender, EventArgs args)
        {
            try
            {
                SelectButtonClick(0);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TextViewRouteDestinationSelect(object? sender, EventArgs args)
        {
            try
            {
                SelectButtonClick(1);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ButtonNavigationRouteStartSearch(object? sender, View.TouchEventArgs args)
        {
            try
            {
                switch (args.Event?.Action)
                {
                    case MotionEventActions.Down:
                        NeoCircleView? mybtn1 = sender as NeoCircleView;
                        if (mybtn1 is null) break;
                        mybtn1.Inset = true;
                        View? firstChild1 = mybtn1.GetChildAt(0) as View;
                        if (firstChild1 != null) { firstChild1.ScaleX = 0.9f; firstChild1.ScaleY = 0.9f; }
                        SearchButtonClick(0);
                        break;

                    case MotionEventActions.Up:
                        NeoCircleView? mybtn2 = sender as NeoCircleView;
                        if (mybtn2 is null) break;
                        mybtn2.Inset = false;
                        View? firstChild2 = mybtn2.GetChildAt(0) as View;
                        if (firstChild2 != null) { firstChild2.ScaleX = 1f; firstChild2.ScaleY = 1f; }
                        break;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ButtonNavigationRouteDestinationSearch(object? sender, View.TouchEventArgs args)
        {
            try
            {
                switch (args.Event?.Action)
                {
                    case MotionEventActions.Down:
                        NeoCircleView? mybtn1 = sender as NeoCircleView;
                        if (mybtn1 is null) break;
                        mybtn1.Inset = true;
                        View? firstChild1 = mybtn1.GetChildAt(0) as View;
                        if (firstChild1 != null) { firstChild1.ScaleX = 0.9f; firstChild1.ScaleY = 0.9f; }
                        SearchButtonClick(1);
                        break;

                    case MotionEventActions.Up:
                        NeoCircleView? mybtn2 = sender as NeoCircleView;
                        if (mybtn2 is null) break;
                        mybtn2.Inset = false;
                        View? firstChild2 = mybtn2.GetChildAt(0) as View;
                        if (firstChild2 != null) { firstChild2.ScaleX = 1f; firstChild2.ScaleY = 1f; }
                        break;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TextViewRouteTimeSelect(object? sender, EventArgs args)
        {
            try
            {
                TimeSelectButtonClick();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ButtonNavigationRouteTimePicker(object? sender, View.TouchEventArgs args)
        {
            try
            {
                switch (args.Event?.Action)
                {
                    case MotionEventActions.Down:
                        NeoCircleView? mybtn1 = sender as NeoCircleView;
                        if (mybtn1 is null) break;
                        mybtn1.Inset = true;
                        View? firstChild1 = mybtn1.GetChildAt(0) as View;
                        if (firstChild1 != null) { firstChild1.ScaleX = 0.9f; firstChild1.ScaleY = 0.9f; }

                        TimePickerFragment? frag = TimePickerFragment.NewInstance(
                        (Action<DateTime>)delegate (DateTime time)
                        {
                            DateTime mySelectedTime = DateTime.MinValue.AddHours(time.Hour).AddMinutes(time.Minute);
                            SetTimeTextValue(true, mySelectedTime.ToShortTimeString());
                        });
                        if (frag is not null && Activity?.SupportFragmentManager is not null)
                        {
                            frag.DefaultDate = DateTime.MinValue.AddHours(DateTime.Now.AddHours(1).Hour);
                            frag.Show(Activity.SupportFragmentManager, TimePickerFragment.TAG);
                        }
                        break;

                    case MotionEventActions.Up:
                        NeoCircleView? mybtn2 = sender as NeoCircleView;
                        if (mybtn2 is null) break;
                        mybtn2.Inset = false;
                        View? firstChild2 = mybtn2.GetChildAt(0) as View;
                        if (firstChild2 != null) { firstChild2.ScaleX = 1f; firstChild2.ScaleY = 1f; }
                        break;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ButtonNavigationStartClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                NavigationStart();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void ButtonRouteResetClickedEvent(object? sender, View.TouchEventArgs args)
        {
            try
            {
                switch (args.Event?.Action)
                {
                    case MotionEventActions.Down:
                        NeoCircleView? mybtn1 = sender as NeoCircleView;
                        if (mybtn1 is null) break;
                        mybtn1.Inset = true;
                        View? firstChild1 = mybtn1.GetChildAt(0) as View;
                        if (firstChild1 != null) { firstChild1.ScaleX = 0.9f; firstChild1.ScaleY = 0.9f; }

                        ResetForm();
                        break;

                    case MotionEventActions.Up:
                        NeoCircleView? mybtn2 = sender as NeoCircleView;
                        if (mybtn2 is null) break;
                        mybtn2.Inset = false;
                        View? firstChild2 = mybtn2.GetChildAt(0) as View;
                        if (firstChild2 != null) { firstChild2.ScaleX = 1f; firstChild2.ScaleY = 1f; }
                        break;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TextViewRouteStartLongClickEvent(object? sender, Spinner.LongClickEventArgs args)
        {
            try
            {
                SavedLocationsRemove(0);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TextViewRouteDestinationLongClickEvent(object? sender, Spinner.LongClickEventArgs args)
        {
            try
            {
                SavedLocationsRemove(1);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ButtonRouteTouchedEvent(object? sender, View.TouchEventArgs args)
        {
            try
            {
                if (args.Event?.Action == MotionEventActions.Up)
                {
                    NeoRectView? myButton = sender as NeoRectView;
                    if (myButton is not null)
                    {
                    switch (myButton.Id)
                    {
                        case Resource.Id.rectViewNavigationNavigationRouteCar: SearchRoute("driving"); break;
                        case Resource.Id.rectViewNavigationNavigationRouteTransit:
                            SearchRoute("transit");
                            break;
                        case Resource.Id.rectViewNavigationNavigationRouteBike: SearchRoute("bicycling"); break;
                        case Resource.Id.rectViewNavigationNavigationRouteWalk: SearchRoute("walking"); break;
                    }
                    }
                    args.Handled = true;
                }
                else
                {
                    args.Handled = false;
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Reload()
        {
            try
            {
                if (myView != null)
                {

                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public void Redraw(bool SettingsChange = false)
        {
            try
            {
                if (myView != null)
                {
                    if (SettingsChange)
                    {
                        VisibleToUser = false;
                        InitStartLocation();
                        InitDestinationLocation();
                        SetTimeTextValue();
                    }
                    SetLayout();
                    InitCardsViewSmooth();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetLayout()
        {
            try
            {
                if (AppLayout.AppStyle is null || AppLayout.AppSize is null)
                    return;

                isSquare = AppLayout.IsViewNearlySquare((double)myView.Width, (double)myView.Height) || AppLayout.AppStyle.ModuleFixedSquareFormat;
                Android.Content.Res.Orientation myOrientation = AppLayout.AppSize.Orientation;
                ModuleLayout myModuleLayout = new ModuleLayout();
                ModuleMargin myViewInnerMargin = myModuleLayout.GetModuleMargins(myParentPage.PageStyle, myParentPage.PageModuleNum);

                ConstraintLayout? mainView = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutNavigationRouteMain);
                if (mainView is not null)
                {
                AppLayout.AppLayoutApply(mainView);
                }
                else
                    return;

                ConstraintLayout? myBottomSheet = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationRoute);
                if (myBottomSheet is null)
                    return;

                BottomSheetBehavior bottomSheetBehavior = BottomSheetBehavior.From(myBottomSheet);

                ConstraintLayout? myBottomSheetDrag = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintlayoutBottomSheetNavigationRouteHeader);
                if (myBottomSheetDrag is null)
                    return;

                if (isSquare)
                {
                    bottomSheetBehavior.Draggable = true;
                    myBottomSheetDrag.Visibility = ViewStates.Visible;
                    if (myBottomSheetDrag.LayoutParameters is not null && AppLayout.AppStyle is not null)
                    {
                        myBottomSheetDrag.LayoutParameters.Height = AppLayout.AppStyle.BottomSheetPeekHeight;
                    }
                    if (AppLayout.AppSize is not null)
                    {
                        myBottomSheetDrag.SetPadding(AppLayout.AppSize.LayoutBaseSize, 0, AppLayout.AppSize.LayoutBaseSize, 0);
                    }
                    BottomSheetCollapse(true);
                    //myViewInnerMargin.Bottom = AppLayout.AppStyle.BottomSheetPeekHeight;

                    var searchLayout = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutNavigationRouteSearch);
                    var bottomContainer = myView.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerNavigationRoute);
                    if (searchLayout is not null && bottomContainer is not null)
                    {
                    myOrientation = myModuleLayout.SetModuleLayout(mainView, searchLayout, bottomContainer, myViewFrameStyle, myViewInnerMargin, isSquare);
                    }
                    if (myBottomSheet.LayoutParameters is not null)
                    {
                        myBottomSheet.LayoutParameters.Height = (int)(mainView.Height * 0.9);
                    }
                    myBottomSheet.Tag = "bottomsheet";
                    AppLayout.SetBottomSheetStyle(myBottomSheet);
                }
                else
                {
                    myBottomSheet.Tag = "bottomsheetoptional";
                    AppLayout.SetBottomSheetStyle(myBottomSheet);
                    bottomSheetBehavior.Draggable = false;
                    myBottomSheetDrag.Visibility = ViewStates.Gone;

                    BottomSheetCollapse(false);

                    var searchLayout = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutNavigationRouteSearch);
                    var bottomContainer = myView.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerNavigationRoute);
                    if (searchLayout is not null && bottomContainer is not null)
                    {
                    myOrientation = myModuleLayout.SetModuleLayout(mainView, searchLayout, bottomContainer, myViewFrameStyle, myViewInnerMargin, isSquare);
                    }
                }

                InitStartLocation();
                InitDestinationLocation();
                SetTimeTextValue();

                if (mainView is not null)
                {
                AppLayout.AppLayoutApply(mainView);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void DragHandleTouch(object? sender, View.TouchEventArgs args)
        {
            try
            {
                if (isSquare && args.Event?.Action == MotionEventActions.Down)
                {
                    ConstraintLayout? bottomSheet = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationRoute);
                    if (bottomSheet is not null)
                    {
                    BottomSheetBehavior bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
                    if (bottomSheetBehavior.State != BottomSheetBehavior.StateExpanded)
                    {
                        BottomSheetCollapse(false);
                    }
                    else if (bottomSheetBehavior.State != BottomSheetBehavior.StateCollapsed)
                    {
                        BottomSheetCollapse(true);
                    }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void BottomSheetStateChanged(object? sender, int state)
        {
            try
            {
                ImageView? myImageView = myView.FindViewById<ImageView>(Resource.Id.imageViewBottomSheetSwitchNavigationRoute);
                if (myImageView is not null)
                {
                if (state == BottomSheetBehavior.StateExpanded)
                {
                    myImageView.Animate()?.Rotation(180f)?.SetDuration(500)?.Start();
                }
                else
                {
                    myImageView.Animate()?.Rotation(0f)?.SetDuration(500)?.Start();
                }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void BottomSheetCollapse(bool collapse)
        {
            try
            {
                ConstraintLayout? bottomSheet = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationRoute);
                if (bottomSheet is not null)
                {
                BottomSheetBehavior bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
                if (collapse)
                {
                    bottomSheetBehavior.State = BottomSheetBehavior.StateCollapsed;
                }
                else
                {
                    bottomSheetBehavior.State = BottomSheetBehavior.StateExpanded;
                }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitCardsViewSmooth()
        {
            try
            {
                var looper = Looper.MainLooper;
                if (looper is null)
                    return;

                new Handler(looper).PostDelayed(delegate { try { InitCardsView(myAlbumAdapter, Resource.Id.recyclerViewNavigationRouteSearch); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } }, 500);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitCardsView(NavigationRouteWayAlbumAdapter AlbumAdapter, int RecyclerViewResourceID)
        {
            try
            {
                if (AlbumAdapter is not null)
                {
                    RecyclerView? myRecyclerView = myView.FindViewById<RecyclerView>(RecyclerViewResourceID);
                    if (myRecyclerView is null)
                        return;

                    //Get Card Hight and Width
                    CardSize myCardSize = new CardSize(new Android.Util.Size(myRecyclerView.Width, myRecyclerView.Height), AlbumAdapter.ItemCount, mySettings.Get("NavigationRouteCardsItemSize", 3), false, 1, 1, 1);
                    myCardSize.CardHeight = (int)(myCardSize.CardHeight * 0.75);

                    //Set Recyclerview and LayoutManager
                    myRecyclerView.HasFixedSize = true;
                    myRecyclerView.SetItemViewCacheSize(32);
                    AlbumAdapter.CardHeight = myCardSize.CardHeight;

                    myRecyclerView.SetLayoutManager(new LinearLayoutManager(Android.App.Application.Context, LinearLayoutManager.Vertical, false));
                    AppLayout.RecyclerViewRemoveItemDecorations(myRecyclerView);
                    myRecyclerView.AddItemDecoration(new RecyclerViewRowItemDecoration(1));

                    if (myRecyclerView.GetAdapter() != AlbumAdapter)
                    {
                        myRecyclerView.SetAdapter(AlbumAdapter);
                        if (myRecyclerView.GetItemAnimator() is DefaultItemAnimator routeAnimator)
                            routeAnimator.SupportsChangeAnimations = false;
                    }

                    AlbumAdapter.Refresh();
                    myRecyclerView.ScrollBy(0, 0);

                    //try //SnapHelper already attached?
                    //{
                    //    //recyclerView.SetOnFlingListener(null);
                    //    if (recyclerView.GetOnFlingListener() is null)
                    //    {
                    //        SnapHelper mySnapHelper = new LinearSnapHelper();
                    //        mySnapHelper.AttachToRecyclerView(recyclerView);
                    //    }
                    //}
                    //catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }


        private async void ShowRouteOnMap(object? sender, EventArgs args)
        {
            try
            {
                if (lastRouteResult is null)
                    return;

                if (ModuleHasMap)
                {
                    NavigationMapShowRoute?.Invoke(this, lastRouteResult);
                }
                else
                {
                    await Map.OpenAsync(lastRouteResult.Destination.LocationLat, lastRouteResult.Destination.LocationLng);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void NavigationStart()
        {
            try
            {
                if (lastRouteResult is not null)
                {
                    var routeOptions = new MapLaunchOptions();
                    switch (lastRouteResult.TravelMode)
                    {
                        case "driving": routeOptions.NavigationMode = NavigationMode.Driving; break;
                        case "transit": routeOptions.NavigationMode = NavigationMode.Transit; break;
                        case "bicycling": routeOptions.NavigationMode = NavigationMode.Bicycling; break;
                        case "walking": routeOptions.NavigationMode = NavigationMode.Walking; break;
                    }
                    await Map.OpenAsync(lastRouteResult.Destination.LocationLat, lastRouteResult.Destination.LocationLng, routeOptions);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        internal void InitStartLocation(string toSelect = "")
        {
            try
            {
                ResultListClear();
                if (toSelect == "" && hasLocationAccess) { toSelect = "<" + Resources.GetString(Resource.String.MapMyLocation) + ">"; }
                var textView = myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteStart);
                if (textView is not null)
                {
                textView.Text = toSelect;
                textView.PaintFlags = Android.Graphics.PaintFlags.UnderlineText;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        internal void InitDestinationLocation(string toSelect = "")
        {
            try
            {
                ResultListClear();
                if (toSelect == "")
                {
                    SimpleStorage storageLocations = new SimpleStorage("Locations");
                    toSelect = storageLocations.Get("LastDestinationLocation", "");
                }
                var destinationTextView = myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteDestination);
                if (destinationTextView is not null)
                {
                destinationTextView.Text = toSelect;
                destinationTextView.PaintFlags = Android.Graphics.PaintFlags.UnderlineText;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetTimeTextValue(bool forStart = true, string selectedTime = "")
        {
            try
            {
                ResultListClear();
                var timeTextView = myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteTime);
                if (timeTextView is null)
                    return;

                if (selectedTime != "")
                {
                    timeTextView.Text = selectedTime;
                }
                else if (!forStart)
                {
                    timeTextView.Text = Resources.GetString(Resource.String.MapTime30);
                }
                else
                {
                    timeTextView.Text = Resources.GetString(Resource.String.MapTime0);
                }
                timeTextView.PaintFlags = Android.Graphics.PaintFlags.UnderlineText;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private List<string>? SavedLocationsGet(bool inclLatLng = false)
        {
            try
            {
                SimpleStorage storageLocations = new SimpleStorage("Locations");
                int myLocCount = storageLocations.Get("count", 0);

                List<string> myLocList = new List<string>();

                for (int i = 0; i < myLocCount; i++)
                {
                    string curLoc = storageLocations.Get("location" + i.ToString(), "");
                    if (curLoc != "")
                    {
                        if (inclLatLng)
                        {
                            myLocList.Add(curLoc);
                        }
                        else
                        {
                            if (curLoc.IndexOf("|") > 0)
                            {
                                myLocList.Add(curLoc.Substring(0, curLoc.IndexOf("|")));
                            }
                            else
                            {
                                myLocList.Add(curLoc);
                            }

                        }
                    }
                }

                if (mySettings.Get("NavigationRouteSortAlphabetical", false))
                {
                    myLocList = myLocList.OrderBy(q => q).ToList();
                }
                return myLocList;
            }
            catch (Exception) { return null; }
        }

        private void SavedLocationsDeleteAtName(string locationName)
        {
            try
            {
                List<string>? myLocList = SavedLocationsGet(true);
                if (myLocList is null)
                    return;

                int savedIndex = myLocList.FindIndex(item =>
                    item.Split('|')[0].Equals(locationName, StringComparison.Ordinal));
                if (savedIndex < 0)
                    return;

                myLocList.RemoveAt(savedIndex);
                SimpleStorage storageLocations = new SimpleStorage("Locations");
                for (int i = 0; i < myLocList.Count; i++)
                    storageLocations.Put("location" + i.ToString(), myLocList[i]);
                storageLocations.Put("count", myLocList.Count);
                SavedLocationsClear(myLocList.Count);
                InitStartLocation();
                InitDestinationLocation();
                CheckButtonEnable();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        internal void SavedLocationsAdd(string location, LatLng Coordinates)
        {
            try
            {
                SimpleStorage storageLocations = new SimpleStorage("Locations");

                //Allways clear list
                List<string>? myLocList = SavedLocationsGet(true);
                if (myLocList is null)
                    return;

                myLocList.Insert(0, string.Join('|', location.Replace("|", ""),
                    Coordinates.Latitude.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Coordinates.Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture)));


                if (mySettings.Get("NavigationRouteSortAlphabetical", false))
                {
                    myLocList = myLocList.OrderBy(q => q).Distinct().ToList();
                }
                else
                {
                    myLocList = myLocList.Distinct().ToList();
                }

                for (int i = 0; i < myLocList.Count; i++)
                {
                    storageLocations.Put("location" + i.ToString(), myLocList[i]);
                }
                storageLocations.Put("count", myLocList.Count);
                SavedLocationsClear(myLocList.Count + 1);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private LatLng? SavedLocationsGetCoordinates(string location)
        {
            try
            {
                SimpleStorage storageLocations = new SimpleStorage("Locations");

                //Allways clear list
                List<string>? myLocList = SavedLocationsGet(true);
                if (myLocList is null)
                    return null;

                for (int i = 0; i < myLocList.Count; i++)
                {
                    if (myLocList[i].IndexOf(location) == 0)
                    {
                        var myValues = myLocList[i].Split("|");
                        // Older entries may contain a decimal comma
                        LatLng myLocation = new LatLng(
                            Convert.ToDouble(myValues[1].Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture),
                            Convert.ToDouble(myValues[2].Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture));
                        return myLocation;
                    }
                }
                storageLocations.Put("count", myLocList.Count);
                SavedLocationsClear(myLocList.Count + 1);
                return null;
            }
            catch (Exception) { return null; }
        }

        private void SavedLocationsClear(int startFrom = 0)
        {
            try
            {
                SimpleStorage storageLocations = new SimpleStorage("Locations");
                int myLocMaxCount = storageLocations.Get("count", 0) + 100;

                for (int i = startFrom; i < myLocMaxCount; i++)
                {
                    storageLocations.Delete("location" + i.ToString());
                }
                storageLocations.Put("count", startFrom);

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void SavedLocationsRemove(int fromList, int itemPosition = -1) //0 = StartConnection 1 = Destination
        {
            try
            {
                if (Activity is null || Resources is null)
                    return;

                SimpleStorage storageLocations = new SimpleStorage("Locations");
                Dialogs myDialogs = new Dialogs(Activity);
                string actualText = Resources.GetString(Resource.String.MapDeleteActual) ?? "";
                string deleteAllText = Resources.GetString(Resource.String.MapDeleteAll) ?? "";
                string cancelText = Resources.GetString(Resource.String.Cancel) ?? "";
                string? response = await myDialogs.QuestionBox(
                    Resources.GetString(Resource.String.Navigation) ?? "",
                    Resources.GetString(Resource.String.MapDeleteQuestion) ?? "",
                    actualText,
                    deleteAllText,
                    cancelText);

                if (response is null)
                    return;

                if (!string.IsNullOrEmpty(actualText) && response.Equals(actualText, StringComparison.OrdinalIgnoreCase))
                {
                    string mySearchStr = "";
                    if (fromList == 0)
                    {
                        var startTextView = myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteStart);
                        mySearchStr = startTextView?.Text ?? "";
                    }
                    else
                    {
                        var destTextView = myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteDestination);
                        mySearchStr = destTextView?.Text ?? "";
                    }

                    List<string>? myLocList = SavedLocationsGet(true);
                    if (myLocList is null)
                        return;

                    for (int i = myLocList.Count - 1; i >= 0; i--)
                    {
                        if (mySearchStr.Length > 0 && myLocList[i].IndexOf(mySearchStr, StringComparison.Ordinal) == 0) { myLocList.RemoveAt(i); }
                    }

                    for (int i = 0; i < myLocList.Count; i++)
                    {
                        storageLocations.Put("location" + i.ToString(), myLocList[i]);
                    }
                    storageLocations.Put("count", myLocList.Count);
                    SavedLocationsClear(myLocList.Count);

                    InitStartLocation();
                    InitDestinationLocation();

                    CheckButtonEnable();
                }
                else if (!string.IsNullOrEmpty(deleteAllText) && response.Equals(deleteAllText, StringComparison.OrdinalIgnoreCase))
                {
                    SavedLocationsClear();
                    InitStartLocation();
                    InitDestinationLocation();

                    storageLocations.Delete("RouteLastStart");
                    storageLocations.Delete("RouteLastDestination");

                    CheckButtonEnable();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ButtonTimeSwitch(object? sender, EventArgs args)
        {
            try
            {
                TextView? myButtonText = myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteTimeSwitch);
                if (myButtonText is not null)
                {
                if (myButtonText.Text == Resources?.GetString(Resource.String.MapStartTime))
                {
                    myButtonText.Text = Resources?.GetString(Resource.String.MapDestinationTime);
                    SetTimeTextValue(false);
                }
                else
                {
                    myButtonText.Text = Resources?.GetString(Resource.String.MapStartTime);
                    SetTimeTextValue(true);
                }
                }
                ResultListClear();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void SelectButtonClick(int searchType) //0 = StartConnection 1=Destination
        {
            try
            {
                List<string> myLocList = new List<string>();

                if (searchType == 0 && hasLocationAccess) { myLocList.Add("<" + Resources!.GetString(Resource.String.MapMyLocation) + ">"); }

                if (_navTargetSettings?.Get("NavRouteDestination1", "") != "")
                {
                    myLocList.Add("<" + (_navTargetSettings?.Get("NavRouteDestination1Name", Resources!.GetString(Resource.String.Destination1) ?? "") ?? "") + ">");
                }
                if (_navTargetSettings?.Get("NavRouteDestination2", "") != "")
                {
                    myLocList.Add("<" + (_navTargetSettings?.Get("NavRouteDestination2Name", Resources!.GetString(Resource.String.Destination2) ?? "") ?? "") + ">");
                }
                if (_navTargetSettings?.Get("NavRouteDestination3", "") != "")
                {
                    myLocList.Add("<" + (_navTargetSettings?.Get("NavRouteDestination3Name", Resources!.GetString(Resource.String.Destination3) ?? "") ?? "") + ">");
                }

                var savedLocs = SavedLocationsGet();
                if (savedLocs is not null)
                {
                    myLocList.AddRange(savedLocs);
                }
                string[] myOptions = myLocList.ToArray();
                int fixedCount = myOptions.Length - (savedLocs?.Count ?? 0);

                if (myOptions.Length == 0 || (searchType == 0 && myOptions.Length == 1))
                {
                    SearchButtonClick(searchType);
                }
                else
                {
                    if (Activity is null || Resources is null)
                        return;

                    string msgHeader;
                    string? mapStartSelectMsg = Resources.GetText(Resource.String.MapStartSelectMsg);
                    string? mapDestSelectMsg = Resources.GetText(Resource.String.MapDestinationSelectMsg);
                    if (searchType == 0) { msgHeader = mapStartSelectMsg ?? "Select Start"; }
                    else { msgHeader = mapDestSelectMsg ?? "Select Destination"; }
                    Dialogs myDialogs = new Dialogs(Activity);
                    string cancelText = Resources.GetText(Resource.String.Cancel) ?? "Cancel";
                    string? myResult = await myDialogs.SelectionBoxWithDelete(msgHeader, cancelText, myOptions, fixedCount, deletedIndex =>
                    {
                        if (deletedIndex >= 0 && deletedIndex < myOptions.Length)
                            SavedLocationsDeleteAtName(myOptions[deletedIndex]);
                    });

                    if (!string.IsNullOrEmpty(myResult) && myResult != cancelText)
                    {
                        if (searchType == 0) { InitStartLocation(myResult); }
                        else { InitDestinationLocation(myResult); }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        #if !WITHOUT_GOOGLE
        private void EnsurePlacesInitialized()
        {
            try
            {
                var apiKey = NavigationSettingsDialog.GetGoogleMapsApiKey();
                if (!Xamarin.GoogleAndroid.Libraries.Places.Api.Places.IsInitialized
                    && Activity is not null
                    && !string.IsNullOrEmpty(apiKey))
                {
#pragma warning disable CS0618
                    Xamarin.GoogleAndroid.Libraries.Places.Api.Places.Initialize(Activity, apiKey);
#pragma warning restore CS0618
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
#endif

        private void SearchButtonClick(int searchType)
        {
            try
            {
                if (Activity is null) return;

#if !WITHOUT_GOOGLE
                if (NavigationServiceFactory.PoiTier == PoiServiceTier.Premium)
                {
                    EnsurePlacesInitialized();

                    List<Place.Field> fields = new List<Place.Field>
                    {
                        Place.Field.Id,
                        Place.Field.DisplayName,
                        Place.Field.Location,
                        Place.Field.FormattedAddress
                    };

#pragma warning disable CS0618
                    Intent intent = new Autocomplete.IntentBuilder(AutocompleteActivityMode.Overlay, fields)
                        .Build(Activity);
#pragma warning restore CS0618

                    if (searchType == 0)
                        startLocationLauncher?.Launch(intent);
                    else
                        destinationLocationLauncher?.Launch(intent);

                    return;
                }
#endif

                ShowOpenSourceSearchDialog(searchType);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void ShowOpenSourceSearchDialog(int searchType)
        {
            try
            {
                if (Activity is null) return;
                string hint = Resources?.GetString(Resource.String.MapSearch) ?? "Ort suchen";
                var selected = await LocationSearchHelper.ShowAsync(Activity, hint);
                if (selected is null) return;
                var (name, _, location) = selected.Value;
                SavedLocationsAdd(name, location);
                if (searchType == 0)
                    InitStartLocation(name);
                else
                    InitDestinationLocation(name);
                ResultListClear();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitializeActivityResultLaunchers()
        {
#if !WITHOUT_GOOGLE
            try
            {
                startLocationLauncher = RegisterForActivityResult(
                    new ActivityResultContracts.StartActivityForResult(),
                    new PlaceSelectionCallback(this, 0));

                destinationLocationLauncher = RegisterForActivityResult(
                    new ActivityResultContracts.StartActivityForResult(),
                    new PlaceSelectionCallback(this, 1));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
#endif
        }

#if !WITHOUT_GOOGLE
        private class PlaceSelectionCallback : Java.Lang.Object, IActivityResultCallback
        {
            private readonly NavigationRoute parent;
            private readonly int searchType;

            public PlaceSelectionCallback(NavigationRoute parent, int searchType)
            {
                this.parent = parent;
                this.searchType = searchType;
            }

            public void OnActivityResult(Java.Lang.Object? result)
            {
                try
                {
                    if (result is not ActivityResult activityResult)
                        return;

                    if (activityResult.ResultCode == -1 && activityResult.Data is not null)
                    {
#pragma warning disable CS0618
                        var place = Autocomplete.GetPlaceFromIntent(activityResult.Data);
#pragma warning restore CS0618
                        string? myLocName = place.DisplayName;
                        if (myLocName is not null && place.FormattedAddress is not null &&
                            place.FormattedAddress.IndexOf(myLocName, StringComparison.Ordinal) == 0)
                        {
                            myLocName = place.FormattedAddress;
                        }
                        if (myLocName is not null && place.Location is not null)
                        {
                            parent.SavedLocationsAdd(myLocName, new LatLng(place.Location.Latitude, place.Location.Longitude));
                            if (searchType == 0)
                            {
                                parent.InitStartLocation(myLocName);
                            }
                            else
                            {
                                parent.InitDestinationLocation(myLocName);
                            }
                        }
                        parent.ResultListClear();
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }
#endif

        private async void TimeSelectButtonClick()
        {
            try
            {
                if (Resources is null || Activity is null)
                    return;

                bool forStart = false;
                List<string> myTimesList = new List<string>();
                var timeSwitchView = myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteTimeSwitch);
                if (timeSwitchView?.Text == Resources.GetString(Resource.String.MapStartTime))
                {
                    forStart = true;
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime0));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime15));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime30));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime60));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime90));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime120));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime180));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime240));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime300));
                }
                else
                {
                    forStart = false;
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime30));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime60));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime90));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime120));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime180));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime240));
                    myTimesList.Add(Resources.GetString(Resource.String.MapTime300));
                }
                string[] myOptions = myTimesList.ToArray();

                Dialogs myDialogs = new Dialogs(Activity);
                string myMsg = Resources.GetText(Resource.String.MapStartTimeMsg) ?? "Start Time";
                if (!forStart) { myMsg = Resources.GetText(Resource.String.MapDestinationTimeMsg) ?? "Destination Time"; }
                string? cancelText = Resources.GetText(Resource.String.Cancel);
                string? myResult = await myDialogs.SelectionBox(myMsg, cancelText ?? "Cancel", myOptions);

                if (!string.IsNullOrEmpty(myResult) && !string.IsNullOrEmpty(cancelText) && myResult != cancelText)
                {
                    SetTimeTextValue(forStart, myResult);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void CheckButtonEnable()
        {
            try
            {
                var startTextView = myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteStart);
                var destTextView = myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteDestination);
                var recyclerView = myView.FindViewById<RecyclerView>(Resource.Id.recyclerViewNavigationRouteSearch);
                var showMapButton = myView.FindViewById<NeoRectView>(Resource.Id.rectButtonNavigationRouteShowMap);
                var startNavButton = myView.FindViewById<NeoRectView>(Resource.Id.rectButtonNavigationStartNav);

                if (startTextView is null || destTextView is null || recyclerView is null || 
                    showMapButton is null || startNavButton is null)
                    return;

                if (recyclerView.GetAdapter() is not null && recyclerView.GetAdapter()!.ItemCount > 0)
                {
                    showMapButton.Visibility = ViewStates.Visible;
                    startNavButton.Visibility = ViewStates.Visible;
                }
                else
                {
                    showMapButton.Visibility = ViewStates.Invisible;
                    startNavButton.Visibility = ViewStates.Invisible;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetUsedSearchButton(string travelMode = "")
        {
            try
            {
                var carButton = myView?.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteCar);
                var transitButton = myView?.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteTransit);
                var bikeButton = myView?.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteBike);
                var walkButton = myView?.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteWalk);

                if (carButton is not null) carButton.Tag = "0";
                if (transitButton is not null) transitButton.Tag = "0";
                if (bikeButton is not null) bikeButton.Tag = "0";
                if (walkButton is not null) walkButton.Tag = "0";

                switch (travelMode)
                {
                    case "driving": if (carButton is not null) carButton.Tag = "1"; break;
                    case "transit":
                        if (transitButton is not null) transitButton.Tag = "1";
                        break;
                    case "bicycling": if (bikeButton is not null) bikeButton.Tag = "1"; break;
                    case "walking": if (walkButton is not null) walkButton.Tag = "1"; break;
                }

                if (carButton is not null) AppLayout.SetNeoShapeStyle(carButton, AppLayout.AppStyle?.CardColorBackground ?? Android.Graphics.Color.Gray);
                if (transitButton is not null) AppLayout.SetNeoShapeStyle(transitButton, AppLayout.AppStyle?.CardColorBackground ?? Android.Graphics.Color.Gray);
                if (bikeButton is not null) AppLayout.SetNeoShapeStyle(bikeButton, AppLayout.AppStyle?.CardColorBackground ?? Android.Graphics.Color.Gray);
                if (walkButton is not null) AppLayout.SetNeoShapeStyle(walkButton, AppLayout.AppStyle?.CardColorBackground ?? Android.Graphics.Color.Gray);

                // Transit button: visible for all tiers (Free uses Transitous/OTP2)
                if (transitButton is not null)
                {
                    transitButton.Visibility = ViewStates.Visible;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SearchRoute(string travelMode)
        {
            try
            {
                ResultListClear();

                var startTextView = myView?.FindViewById<TextView>(Resource.Id.textViewNavigationRouteStart);
                var destinationTextView = myView?.FindViewById<TextView>(Resource.Id.textViewNavigationRouteDestination);
                var infoTextView = myView?.FindViewById<TextView>(Resource.Id.textViewNavigationRouteInfo);
                var timeTextView = myView?.FindViewById<TextView>(Resource.Id.textViewNavigationRouteTime);
                var timeSwitchTextView = myView?.FindViewById<TextView>(Resource.Id.textViewNavigationRouteTimeSwitch);

                string? startDescription = startTextView?.Text;
                string? destinationDescription = !string.IsNullOrEmpty(_pendingDestinationAddress)
                    ? _pendingDestinationAddress
                    : destinationTextView?.Text;
                _pendingDestinationAddress = null;

                if (!string.IsNullOrWhiteSpace(startDescription) && !string.IsNullOrWhiteSpace(destinationDescription))
                {
                    LatLng? startCoordinates = SavedLocationsGetCoordinates(startDescription);
                    LatLng? destinationCoordinates = SavedLocationsGetCoordinates(destinationDescription);

                    _navTargetSearchActive = true;
                    myView?.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavRouteTargetsCards)?.Visibility = ViewStates.Gone;
                    myView?.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavRouteTargetsLoading)?.Visibility = ViewStates.Visible;

                    if (infoTextView is not null)
                        infoTextView.Text = Resources?.GetString(Resource.String.MapSearchStarted) ?? "";

                    SetUsedSearchButton(travelMode);

                    SimpleStorage storageLocations = new SimpleStorage("Locations");
                    storageLocations.Put("LastStartLocation", startDescription);
                    storageLocations.Put("LastDestinationLocation", destinationDescription);

                    // Allow null coordinates - DoSearchRoute will handle geocoding
                    //Now or departure or arrival time?
                    if (timeTextView?.Text == Resources?.GetString(Resource.String.MapTime0))
                    {
                        DoSearchRoute(startCoordinates, destinationCoordinates, startDescription, destinationDescription, travelMode);
                    }
                    else
                    {
                        if (timeSwitchTextView?.Text == Resources?.GetString(Resource.String.MapStartTime))
                        {
                            DoSearchRoute(startCoordinates, destinationCoordinates, startDescription, destinationDescription, travelMode, GetSelectedTime(DateTime.Now));
                        }
                        else
                        {
                            DoSearchRoute(startCoordinates, destinationCoordinates, startDescription, destinationDescription, travelMode, default, GetSelectedTime(DateTime.Now));
                        }
                    }
                }
                else { Toast.MakeText(Activity, Resources?.GetString(Resource.String.MapRouteSelectMsg) ?? "", ToastLength.Short)?.Show(); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SetRouteAndSearch(MapRouteInformations destination)
        {
            try
            {
                ResetForm();
                var destinationTextView = myView?.FindViewById<TextView>(Resource.Id.textViewNavigationRouteDestination);
                if (destinationTextView is not null)
                {
                    string displayName = !string.IsNullOrEmpty(destination.Destination.LocationName)
                        ? destination.Destination.LocationName
                        : destination.Destination.LocationAddress;
                    destinationTextView.Text = displayName;
                    _pendingDestinationAddress = destination.Destination.LocationAddress;
                }

                SearchRoute(destination.TravelMode);

                NeoRectView? rectButton = null;
                switch (destination.TravelMode)
                {
                    case "driving": rectButton = myView?.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteCar); break;
                    case "transit":
                        rectButton = myView?.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteTransit);
                        break;
                    case "bicycling": rectButton = myView?.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteBike); break;
                    case "walking": rectButton = myView?.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteWalk); break;
                }
                if (rectButton is not null)
                {
                    rectButton.Tag = "1";
                    AppLayout.SetNeoShapeStyle(rectButton, AppLayout.AppStyle?.CardColorBackground ?? Android.Graphics.Color.Gray);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void DoSearchRoute(LatLng? startLocationLatLng, LatLng? destinationLocationLatLng, string startLocation, string destinationLocation, string travelMode = "driving", DateTime departureTime = default, DateTime arrivalTime = default)
        {
            try
            {

                INavigationFunctions myNavSearch = NavigationServiceFactory.Create();
                SimpleStorage myNavDefaultSettings = _navTargetSettings ?? new SimpleStorage("NavigationRouteDefaultDestinations");

                Location? myStartLocationX = null;
                Location? myDestinationLocationX = null;

                LatLng myStartLocation;
                LatLng myDestinationLocation;

                //get start location
                if (startLocationLatLng is not null)
                {
                    myStartLocation = startLocationLatLng;
                }
                else
                {
                    if (startLocation == "<" + Resources.GetString(Resource.String.MapMyLocation) + ">")
                    {
                        myStartLocationX = await NavigationServiceFactory.Create().GetLastKnownLocation();
                    }
                    else if (startLocation == "<" + myNavDefaultSettings.Get("NavRouteDestination1Name", Resources.GetString(Resource.String.Destination1)) + ">")
                    {
                        myStartLocationX = await GeocodeWithFallbackAsync(myNavDefaultSettings.Get("NavRouteDestination1", ""));
                    }
                    else if (startLocation == "<" + myNavDefaultSettings.Get("NavRouteDestination2Name", Resources.GetString(Resource.String.Destination2)) + ">")
                    {
                        myStartLocationX = await GeocodeWithFallbackAsync(myNavDefaultSettings.Get("NavRouteDestination2", ""));
                    }
                    else if (startLocation == "<" + myNavDefaultSettings.Get("NavRouteDestination3Name", Resources.GetString(Resource.String.Destination3)) + ">")
                    {
                        myStartLocationX = await GeocodeWithFallbackAsync(myNavDefaultSettings.Get("NavRouteDestination3", ""));
                    }
                    else
                    {
                        myStartLocationX = await GeocodeWithFallbackAsync(startLocation);
                    }

                    if (myStartLocationX is null)
                    {
                        SetRouteInfoText(Resources?.GetString(Resource.String.MapRouteSearchNoResult) ?? "Startort konnte nicht ermittelt werden");
                        return;
                    }

                    myStartLocation = new LatLng(myStartLocationX.Latitude, myStartLocationX.Longitude);
                }

                //get Destination location
                if (destinationLocationLatLng is not null)
                {
                    myDestinationLocation = destinationLocationLatLng;
                }
                else
                {
                    if (destinationLocation == "<" + myNavDefaultSettings.Get("NavRouteDestination1Name", Resources.GetString(Resource.String.Destination1)) + ">")
                    {
                        myDestinationLocationX = await GeocodeWithFallbackAsync(myNavDefaultSettings.Get("NavRouteDestination1", ""));
                    }
                    else if (destinationLocation == "<" + myNavDefaultSettings.Get("NavRouteDestination2Name", Resources.GetString(Resource.String.Destination2)) + ">")
                    {
                        myDestinationLocationX = await GeocodeWithFallbackAsync(myNavDefaultSettings.Get("NavRouteDestination2", ""));
                    }
                    else if (destinationLocation == "<" + myNavDefaultSettings.Get("NavRouteDestination3Name", Resources.GetString(Resource.String.Destination3)) + ">")
                    {
                        myDestinationLocationX = await GeocodeWithFallbackAsync(myNavDefaultSettings.Get("NavRouteDestination3", ""));
                    }
                    else
                    {
                        myDestinationLocationX = await GeocodeWithFallbackAsync(destinationLocation);
                    }

                    if (myDestinationLocationX is null)
                    {
                        SetRouteInfoText(Resources?.GetString(Resource.String.MapRouteSearchNoResult) ?? "Keine Route gefunden");
                        return;
                    }

                    myDestinationLocation = new LatLng(myDestinationLocationX.Latitude, myDestinationLocationX.Longitude);
                }

                string mySearchResult = await myNavSearch.GetRoute(myStartLocation, myDestinationLocation, travelMode, departureTime, arrivalTime);

                if (string.IsNullOrEmpty(mySearchResult))
                {
                    SetRouteInfoText(Resources?.GetString(Resource.String.MapRouteSearchNoResult) ?? "Keine Route gefunden");
                    return;
                }

                MapPlaceInformations myStart = new MapPlaceInformations(startLocation, "", "", myStartLocation.Latitude, myStartLocation.Longitude);
                MapPlaceInformations myDestination = new MapPlaceInformations(destinationLocation, "", "", myDestinationLocation.Latitude, myDestinationLocation.Longitude);

                lastRouteResult = new MapRouteInformations(myStart, myDestination, travelMode, mySearchResult);

                ShowRouteWay(lastRouteResult);

                CheckButtonEnable();
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                SetRouteInfoText(Resources?.GetString(Resource.String.MapRouteSearchNoResult) ?? "Fehler bei der Routensuche");
            }
            finally
            {
                _navTargetSearchActive = false;
                Activity?.RunOnUiThread(() =>
                {
                    myView?.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavRouteTargetsLoading)?.Visibility = ViewStates.Gone;
                    myView?.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavRouteTargetsCards)?.Visibility = ViewStates.Visible;
                });
            }
        }

        /// <summary>
        /// Geocodes an address text to coordinates.
        /// Tries MAUI Essentials first; falls back to Nominatim when the result is null
        /// (e.g. on devices without Google Play Services in the WITHOUT_GOOGLE build).
        /// </summary>
        private static async Task<Location?> GeocodeWithFallbackAsync(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) return null;
            try
            {
                var results = await Geocoding.GetLocationsAsync(address);
                var loc = results?.FirstOrDefault();
                if (loc is not null) return loc;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // Fallback: Nominatim (no Google Play Services required)
            try
            {
                string lang = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                var nominatimResults = await NominatimGeocodingService.SearchAsync(address, lang);
                if (nominatimResults.Count > 0)
                    return new Location(nominatimResults[0].location.Latitude, nominatimResults[0].location.Longitude);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return null;
        }

        private DateTime GetSelectedTime(DateTime baseTime, int minutesToAdd = 0, int secondsToAdd = 0)
        {
            try
            {
                string? mySelectedValue = myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteTime)?.Text;
                if (string.IsNullOrEmpty(mySelectedValue))
                    return baseTime.AddMinutes(minutesToAdd).AddSeconds(secondsToAdd);

                if (mySelectedValue == Resources.GetString(Resource.String.MapTime0)) { return baseTime.AddMinutes(minutesToAdd).AddSeconds(secondsToAdd); }
                else if (mySelectedValue == Resources.GetString(Resource.String.MapTime15)) { return baseTime.AddMinutes(minutesToAdd + 15).AddSeconds(secondsToAdd); }
                else if (mySelectedValue == Resources.GetString(Resource.String.MapTime30)) { return baseTime.AddMinutes(minutesToAdd + 30).AddSeconds(secondsToAdd); }
                else if (mySelectedValue == Resources.GetString(Resource.String.MapTime60)) { return baseTime.AddMinutes(minutesToAdd + 60).AddSeconds(secondsToAdd); }
                else if (mySelectedValue == Resources.GetString(Resource.String.MapTime90)) { return baseTime.AddMinutes(minutesToAdd + 90).AddSeconds(secondsToAdd); }
                else if (mySelectedValue == Resources.GetString(Resource.String.MapTime120)) { return baseTime.AddMinutes(minutesToAdd + 120).AddSeconds(secondsToAdd); }
                else if (mySelectedValue == Resources.GetString(Resource.String.MapTime180)) { return baseTime.AddMinutes(minutesToAdd + 180).AddSeconds(secondsToAdd); }
                else if (mySelectedValue == Resources.GetString(Resource.String.MapTime240)) { return baseTime.AddMinutes(minutesToAdd + 240).AddSeconds(secondsToAdd); }
                else if (mySelectedValue == Resources.GetString(Resource.String.MapTime300)) { return baseTime.AddMinutes(minutesToAdd + 300).AddSeconds(secondsToAdd); }
                else if (DateTime.TryParse(mySelectedValue, out DateTime mySelectedTime))
                {
                    if (mySelectedTime >= DateTime.Now) //today
                    {
                        return baseTime.Date.AddHours(mySelectedTime.Hour).AddMinutes(mySelectedTime.Minute).AddMinutes(minutesToAdd).AddSeconds(secondsToAdd);
                    }
                    else //tommorow
                    {
                        return baseTime.Date.AddDays(1).AddHours(mySelectedTime.Hour).AddMinutes(mySelectedTime.Minute).AddMinutes(minutesToAdd).AddSeconds(secondsToAdd);
                    }
                }

                // Fallback if no match
                return baseTime.AddMinutes(minutesToAdd).AddSeconds(secondsToAdd);
            }
            catch (Exception) { return baseTime.AddMinutes(minutesToAdd).AddSeconds(secondsToAdd); }
        }

        private static double CalcHaversineDistance(double lat1, double lon1, double lat2, double lon2)
        {
            const double R = 6371000; // Earth radius in meters
            double dLat = (lat2 - lat1) * Math.PI / 180;
            double dLon = (lon2 - lon1) * Math.PI / 180;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                       Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) *
                       Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }

        private bool ShowRouteWay(MapRouteInformations routeInfo)
        {
            try
            {
                // Check if RouteData is empty or null
                if (string.IsNullOrEmpty(routeInfo.RouteData))
                {
                    SetRouteInfoText(Resources.GetString(Resource.String.MapRouteSearchNoResult) ?? "Keine Route gefunden");
                    return false;
                }

                var directionData = JsonConvert.DeserializeObject<ParserDirection>(routeInfo.RouteData);

                if (directionData?.routes is null || directionData.routes.Count < 1 || directionData.routes[0] is null)
                {
                    SetRouteInfoText(Resources.GetString(Resource.String.MapRouteSearchNoResult) ?? "Keine Route gefunden");
                    return false;
                }

                // Additional checks
                if (directionData.routes[0].legs is null || directionData.routes[0].legs.Count < 1 || 
                    directionData.routes[0].legs[0] is null ||
                    directionData.routes[0].legs[0].distance is null ||
                    directionData.routes[0].legs[0].duration is null)
                {
                    SetRouteInfoText(Resources.GetString(Resource.String.MapRouteSearchNoResult) ?? "Incomplete route data");
                    return false;
                }

                //Calculate departure and arrival time
                DateTime DepartureTime;
                DateTime ArrivalTime;
                if (directionData.routes[0].legs[0].departure_time is not null & directionData.routes[0].legs[0].arrival_time is not null) // only Transit
                {
                    DepartureTime = (directionBaseDate).AddSeconds(directionData.routes[0].legs[0].departure_time.value).ToLocalTime();
                    ArrivalTime = (directionBaseDate).AddSeconds(directionData.routes[0].legs[0].arrival_time.value).ToLocalTime();
                }
                else
                {
                    string? timeSwitchText = myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteTimeSwitch)?.Text;
                    string? startTimeText = Resources.GetString(Resource.String.MapStartTime);
                    if (timeSwitchText == startTimeText)
                    {
                        DepartureTime = GetSelectedTime(DateTime.Now, 0, 0);
                        ArrivalTime = GetSelectedTime(DateTime.Now, 0, directionData.routes[0].legs[0].duration.value);
                    }
                    else
                    {
                        ArrivalTime = GetSelectedTime(DateTime.Now, 0, 0);
                        DepartureTime = ArrivalTime.AddSeconds(directionData.routes[0].legs[0].duration.value * -1);
                    }
                }
                if (Activity is not null && DepartureTime < DateTime.Now.AddMinutes(-1)) { Toast.MakeText(Activity, Resources.GetString(Resource.String.MapStartInPast), ToastLength.Long)?.Show(); }

                //route description
                var leg0 = directionData.routes[0].legs[0];
                string durationText = leg0.duration_in_traffic is not null ? leg0.duration_in_traffic.text : leg0.duration.text;
                bool isTransit = leg0.departure_time is not null && leg0.arrival_time is not null
                    && (leg0.steps?.Any(s => s.transit_details is not null && s.transit_details.line is not null) ?? false);
                string distanceText;
                if (isTransit && leg0.start_location is not null && leg0.end_location is not null)
                {
                    double distM = CalcHaversineDistance(leg0.start_location.lat, leg0.start_location.lng, leg0.end_location.lat, leg0.end_location.lng);
                    distanceText = UnitsService.FormatNavigationDistance(distM);
                }
                else
                {
                    distanceText = UnitsService.FormatNavigationDistance(leg0.distance.value);
                }
                string myRouteDescription = distanceText + "\n" + durationText + "\n" + Resources.GetString(Resource.String.MapArrival) + ": " + ArrivalTime.ToShortTimeString();
                SetRouteInfoText(myRouteDescription);
                //check warnings
                //bool warningShown = false;
                //foreach (string myWarning in directionData.routes[0].warnings)
                //{
                //    foreach (string lastWarning in lastWarnings)
                //    {
                //        if (myWarning == lastWarning)
                //        {
                //            warningShown = true;
                //        }
                //    }
                //    if (!warningShown)
                //    {
                //        Toast.MakeText(Activity, "? " + myWarning, ToastLength.Long).Show();
                //        lastWarnings.Add(myWarning);
                //    }
                //    if (lastWarnings.Count > 2)
                //    {
                //        lastWarnings.RemoveAt(0);
                //    }
                //}

                //Longer duration for traffic situation?
                if (Activity is not null && directionData.routes[0].legs[0].duration_in_traffic is not null)
                {
                    if (directionData.routes[0].legs[0].duration_in_traffic.value > directionData.routes[0].legs[0].duration.value)
                    {
                        string? trafficMsg = Resources.GetString(Resource.String.MapRouteSearchTakeLonger);
                        if (!string.IsNullOrEmpty(trafficMsg))
                        {
                            string myTraffic = trafficMsg.Replace("#1", SecondsAsTimeString(directionData.routes[0].legs[0].duration_in_traffic.value - directionData.routes[0].legs[0].duration.value));
                            Toast.MakeText(Activity, "🚦 " + myTraffic, ToastLength.Long)?.Show();
                        }
                    }
                    else if (directionData.routes[0].legs[0].duration_in_traffic.value < directionData.routes[0].legs[0].duration.value)
                    {
                        string? trafficMsg = Resources.GetString(Resource.String.MapRouteSearchTakeLess);
                        if (!string.IsNullOrEmpty(trafficMsg))
                        {
                            string myTraffic = trafficMsg.Replace("#1", SecondsAsTimeString(directionData.routes[0].legs[0].duration.value - directionData.routes[0].legs[0].duration_in_traffic.value));
                            Toast.MakeText(Activity, "🟢 " + myTraffic, ToastLength.Long)?.Show();
                        }
                    }
                }

                //fill list
                NavigationRouteWayAlbum myDataAlbum = new NavigationRouteWayAlbum();

                int i = 0;
                foreach (var myStep in directionData.routes[0].legs[0].steps)
                {
                    string stepDistance = UnitsService.FormatNavigationDistance(myStep.distance.value);
                    string stepInstruction = NavigationDistanceFormatter.FormatWalkingInstruction(myStep.html_instructions, myStep.distance.text, stepDistance);
                    string departureTime = NavigationTimeFormatter.Format(myStep.transit_details?.departure_time?.value, myStep.transit_details?.departure_time?.text, System.Globalization.CultureInfo.CurrentCulture, TimeZoneInfo.Local);
                    string arrivalTime = NavigationTimeFormatter.Format(myStep.transit_details?.arrival_time?.value, myStep.transit_details?.arrival_time?.text, System.Globalization.CultureInfo.CurrentCulture, TimeZoneInfo.Local);
                    if (myStep.transit_details is null)
                    {
                        if (i == 0)
                        {
                            myDataAlbum.ListItemsAdd(i, NullToString(myStep.travel_mode), stepInstruction, NullToString(myStep.maneuver), stepDistance, NullToString(myStep.duration.text), (int)myStep.duration.value,
                                "", "", "", "", "", "", "", DepartureTime.ToShortTimeString());
                        }
                        else if (i == directionData.routes[0].legs[0].steps.Count - 1)
                        {
                            myDataAlbum.ListItemsAdd(i, NullToString(myStep.travel_mode), stepInstruction, NullToString(myStep.maneuver), stepDistance, NullToString(myStep.duration.text), (int)myStep.duration.value,
                                "", "", "", "", "", "", "", "", ArrivalTime.ToShortTimeString());
                        }
                        else
                        {
                            myDataAlbum.ListItemsAdd(i, NullToString(myStep.travel_mode), stepInstruction, NullToString(myStep.maneuver), stepDistance, NullToString(myStep.duration.text), (int)myStep.duration.value);
                        }

                    }
                    else if (myStep.transit_details.line is null & (myStep.transit_details.departure_stop is null | myStep.transit_details.arrival_stop is null))
                    {
                        myDataAlbum.ListItemsAdd(i, NullToString(myStep.travel_mode), stepInstruction, NullToString(myStep.maneuver), stepDistance, NullToString(myStep.duration.text), (int)myStep.duration.value,
                            NullToString(myStep.transit_details.trip_short_name), NullToString(myStep.transit_details.headsign), "", "", "",
                            NullToString(myStep.transit_details.trip_short_name), NullToString(myStep.transit_details.num_stops),
                            departureTime, "",
                            arrivalTime, "",
                            "");
                    }
                    else if (myStep.transit_details.line is null)
                    {
                        myDataAlbum.ListItemsAdd(i, NullToString(myStep.travel_mode), stepInstruction, NullToString(myStep.maneuver), stepDistance, NullToString(myStep.duration.text), (int)myStep.duration.value,
                            NullToString(myStep.transit_details.trip_short_name), NullToString(myStep.transit_details.headsign), "", "", "",
                            NullToString(myStep.transit_details.trip_short_name), NullToString(myStep.transit_details.num_stops),
                            departureTime, NullToString(myStep.transit_details.departure_stop?.name),
                            arrivalTime, NullToString(myStep.transit_details.arrival_stop?.name),
                            "");
                    }
                    else
                    {
                        string transitLineName = NullToString(myStep.transit_details.line.short_name);
                        if (transitLineName == "") { transitLineName = NullToString(myStep.transit_details.line.name); }
                        if (transitLineName == "") { transitLineName = NullToString(myStep.transit_details.trip_short_name); }

                        myDataAlbum.ListItemsAdd(i, NullToString(myStep.travel_mode), stepInstruction, NullToString(myStep.maneuver), stepDistance, NullToString(myStep.duration.text), (int)myStep.duration.value,
                            NullToString(myStep.transit_details.trip_short_name), NullToString(myStep.transit_details.headsign), NullToString(myStep.transit_details.line.vehicle.type), NullToString(myStep.transit_details.line.vehicle.name), NullToString(myStep.transit_details.line.vehicle.icon),
                            transitLineName, NullToString(myStep.transit_details.num_stops),
                            departureTime, NullToString(myStep.transit_details.departure_stop?.name),
                            arrivalTime, NullToString(myStep.transit_details.arrival_stop?.name),
                            NullToString(myStep.transit_details.line.color));
                    }
                    i += 1;
                }
                myAlbumAdapter = new NavigationRouteWayAlbumAdapter(myDataAlbum, Activity!);
                //myAlbumAdapter.ItemClick += RouteOnItemClick;

                InitCardsView(myAlbumAdapter, Resource.Id.recyclerViewNavigationRouteSearch);
                myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavigationRouteSearchResult)!.Visibility = ViewStates.Visible;
                myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutNavigationRoutePlaceholder)!.Visibility = ViewStates.Gone;
                if (myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavRouteTargets) is { } llNavTargets)
                    llNavTargets.Visibility = ViewStates.Gone;

                if (AppLayout.AppStyle is not null && (isSquare || AppLayout.AppStyle.ModuleFixedSquareFormat))
                {
                    CoordinatorLayout? myBottomSheetContainer = myView.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerNavigationRoute);
                    Animation? myloadingAnimationFadeIn = AnimationUtils.LoadAnimation(Android.App.Application.Context, Resource.Animation.fade_in);
                    if (myBottomSheetContainer is not null && myloadingAnimationFadeIn is not null)
                    {
                        if (myBottomSheetContainer.Animation is not null) { try { myBottomSheetContainer.Animation.Reset(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } }
                        myBottomSheetContainer.StartAnimation(myloadingAnimationFadeIn);
                        myButtomSheetHidden = false;
                    }
                }

                return true;
            }
            catch (Exception) { return false; }
        }

        private string SecondsAsTimeString(int seconds)
        {
            try
            {
                DateTime myValue = DateTime.MinValue.AddSeconds(seconds);
                string retVal = "";
                if (myValue.Day > 1)
                {
                    retVal = myValue.Day + " " + (Resources.GetString(Resource.String.Days) ?? "") + " " + myValue.Hour + " " + (Resources.GetString(Resource.String.Hours) ?? "") + " " + myValue.Minute + " " + (Resources.GetString(Resource.String.Minutes) ?? "");
                }
                else if (myValue.Hour > 0)
                {
                    retVal = myValue.Hour + " " + (Resources.GetString(Resource.String.Hours) ?? "") + " " + myValue.Minute + " " + (Resources.GetString(Resource.String.Minutes) ?? "");
                }
                else if (myValue.Minute > 0)
                {
                    retVal = myValue.Minute + " " + (Resources.GetString(Resource.String.Minutes) ?? "");
                }
                else
                {
                    retVal = "1 " + (Resources.GetString(Resource.String.Minute) ?? "");
                }
                return retVal;
            }
            catch (Exception) { return ""; }
        }

        private void ResetForm()
        {
            try
            {
                myView.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteCar)!.Tag = "";
                myView.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteTransit)!.Tag = "";
                myView.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteBike)!.Tag = "";
                myView.FindViewById<NeoRectView>(Resource.Id.rectViewNavigationNavigationRouteWalk)!.Tag = "";

                if (hasLocationAccess)
                {
                    myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteStart)!.Text = "<" + (Resources.GetString(Resource.String.MapMyLocation) ?? "") + ">";
                }
                else
                {
                    myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteStart)!.Text = "";
                }
                myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteDestination)!.Text = "";
                _pendingDestinationAddress = null;
                InitDestinationLocation();
                myView.FindViewById<TextView>(Resource.Id.textViewNavigationRouteTimeSwitch)!.Text = Resources.GetString(Resource.String.MapStartTime) ?? "";
                SetTimeTextValue(true);

                ResultListClear();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetRouteInfoText(string text)
        {
            try
            {
                var infoTextView = myView?.FindViewById<TextView>(Resource.Id.textViewNavigationRouteInfo);
                if (infoTextView is null) return;
                infoTextView.Text = text;

                // Match height of rectButtonNavigationRouteShowMap when text is present
                var refButton = myView?.FindViewById<Android.Views.View>(Resource.Id.rectButtonNavigationRouteShowMap);
                if (refButton is not null)
                {
                    var lp = infoTextView.LayoutParameters;
                    if (lp is not null)
                    {
                        lp.Height = string.IsNullOrEmpty(text)
                            ? ViewGroup.LayoutParams.MatchParent
                            : refButton.Height > 0 ? refButton.Height : ViewGroup.LayoutParams.MatchParent;
                        infoTextView.LayoutParameters = lp;
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        internal void ResultListClear()
        {
            try
            {
                lastRouteResult = null;
                SetRouteInfoText("");
                myView.FindViewById<RecyclerView>(Resource.Id.recyclerViewNavigationRouteSearch)!.SetAdapter(null);
                myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavigationRouteSearchResult)!.Visibility = ViewStates.Invisible;
                ShowNavTargetCardsIfNeeded();

                if (isSquare & !myButtomSheetHidden)
                {
                    CoordinatorLayout? myBottomSheetContainer = myView.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerNavigationRoute);
                    Animation? myloadingAnimationFadeOut = AnimationUtils.LoadAnimation(Android.App.Application.Context, Resource.Animation.fade_out);
                    if (myBottomSheetContainer is not null && myloadingAnimationFadeOut is not null)
                    {
                        if (myBottomSheetContainer.Animation is not null) { try { myBottomSheetContainer.Animation.Reset(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } }
                        myBottomSheetContainer.StartAnimation(myloadingAnimationFadeOut);
                        myButtomSheetHidden = true;
                    }
                }
                else
                {
                }

                SetUsedSearchButton();
                CheckButtonEnable();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private string NullToString(object? Value)
        {
            try
            {
                return Value?.ToString()?.Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Trim() ?? "";
            }
            catch (Exception) { return ""; }
        }
        public void SetVisibleToUser(bool visible)
        {
            try
            {
                if (Activity != null && myView != null)
                {
                    VisibleToUser = visible;
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            //nothing to do?
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public bool BackButtonHandle()
        {
            try
            {
                return false;
            }
            catch (Exception) { return false; }
        }

        public bool SwitchRequest(bool reverse = false)
        {
            try
            {
                bool retVal = false;
                return retVal;
            }
            catch (Exception) { return false; }
        }
        public void TimerSwitchTick()
        {
            try
            {
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private bool HasNavTargetDestinations()
        {
            try
            {
                if (_navTargetSettings is null) return false;
                for (int i = 1; i <= 3; i++)
                {
                    if (_navTargetSettings.Get("NavRouteDestination" + i, "") != "")
                        return true;
                }
                return false;
            }
            catch (Exception) { return false; }
        }

        private void ShowNavTargetCardsIfNeeded()
        {
            try
            {
                _navTargetSearchActive = false;
                if (HasNavTargetDestinations())
                {
                    myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavRouteTargets)!.Visibility = ViewStates.Visible;
                    myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutNavigationRoutePlaceholder)!.Visibility = ViewStates.Gone;
                    LoadNavTargetCards();
                }
                else
                {
                    myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutNavigationRoutePlaceholder)!.Visibility = ViewStates.Visible;
                    if (myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavRouteTargets) is { } navTargets)
                        navTargets.Visibility = ViewStates.Gone;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void LoadNavTargetCards()
        {
            try
            {
                if (Activity is not null && myView is not null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavRouteTargetsLoading)!.Visibility = ViewStates.Visible;
                            myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavRouteTargetsCards)!.Visibility = ViewStates.Gone;
                            LoadNavTargetCard(1);
                            LoadNavTargetCard(2);
                            LoadNavTargetCard(3);
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void LoadNavTargetCard(int routeNum)
        {
            try
            {
                if (Activity is null || myView is null || _navTargetSettings is null) return;
                string targetAddress = _navTargetSettings.Get("NavRouteDestination" + routeNum, "");
                string targetName = _navTargetSettings.Get("NavRouteDestination" + routeNum + "Name", "");
                string targetTravelMode = _navTargetSettings.Get("NavRouteDestination" + routeNum + "TravelMode", "");
                if (targetTravelMode == "") targetTravelMode = "driving";

                RouteInformation myRouteInfo = await GetNavTargetRouteInformation(targetAddress, targetName, targetTravelMode);

                Activity.RunOnUiThread(() =>
                {
                    try
                    {
                        int cardId = routeNum switch { 1 => Resource.Id.rectButtonNavRouteTarget1, 2 => Resource.Id.rectButtonNavRouteTarget2, _ => Resource.Id.rectButtonNavRouteTarget3 };
                        int nameId = routeNum switch { 1 => Resource.Id.textViewNavRouteTarget1Name, 2 => Resource.Id.textViewNavRouteTarget2Name, _ => Resource.Id.textViewNavRouteTarget3Name };
                        int iconId = routeNum switch { 1 => Resource.Id.imageViewNavRouteTarget1, 2 => Resource.Id.imageViewNavRouteTarget2, _ => Resource.Id.imageViewNavRouteTarget3 };
                        int distId = routeNum switch { 1 => Resource.Id.textViewNavRouteTarget1Distance, 2 => Resource.Id.textViewNavRouteTarget2Distance, _ => Resource.Id.textViewNavRouteTarget3Distance };
                        int durId = routeNum switch { 1 => Resource.Id.textViewNavRouteTarget1Duration, 2 => Resource.Id.textViewNavRouteTarget2Duration, _ => Resource.Id.textViewNavRouteTarget3Duration };

                        var card = myView.FindViewById<NeoRectView>(cardId);
                        if (card is null) return;

                        if (!myRouteInfo.Valid || targetAddress == "")
                        {
                            card.Visibility = ViewStates.Invisible;
                        }
                        else
                        {
                            card.Visibility = ViewStates.Visible;
                            AppLayout.AppLayoutApply(card);
                            myView.FindViewById<TextView>(nameId)!.Text = targetName;
                            myView.FindViewById<ImageView>(iconId)!.SetImageResource(myRouteInfo.IconId);

                            if (myRouteInfo.Distance == "")
                            {
                                myView.FindViewById<TextView>(durId)!.Visibility = ViewStates.Invisible;
                                myView.FindViewById<TextView>(distId)!.Text = Resources!.GetString(Resource.String.MapOnSite);
                            }
                            else
                            {
                                myView.FindViewById<TextView>(durId)!.Visibility = ViewStates.Visible;
                                myView.FindViewById<TextView>(distId)!.Text = myRouteInfo.Distance;
                                myView.FindViewById<TextView>(durId)!.Text = myRouteInfo.Duration;
                                if (myRouteInfo.DurationWorse) myView.FindViewById<TextView>(durId)!.SetTextColor(Android.Graphics.Color.ParseColor("#C00000"));
                                if (myRouteInfo.DurationBetter) myView.FindViewById<TextView>(durId)!.SetTextColor(Android.Graphics.Color.ParseColor("#00B050"));
                            }

                            try { card.Click -= NavTargetCardClicked; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            try { card.Click += NavTargetCardClicked; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }

                        if (routeNum == 3 && !_navTargetSearchActive)
                        {
                            myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavRouteTargetsLoading)!.Visibility = ViewStates.Gone;
                            myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavRouteTargetsCards)!.Visibility = ViewStates.Visible;
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async Task<RouteInformation> GetNavTargetRouteInformation(string targetAddress, string targetName, string travelMode)
        {
            RouteInformation myRetInfo = new RouteInformation();
            try
            {
                if (targetAddress == "") { myRetInfo.Valid = false; return myRetInfo; }

                switch (travelMode)
                {
                    case "driving": myRetInfo.IconId = Resource.Drawable.FABCar; break;
                    case "transit": myRetInfo.IconId = Resource.Drawable.FABTransit; break;
                    case "bicycling": myRetInfo.IconId = Resource.Drawable.FABBike; break;
                    case "walking": myRetInfo.IconId = Resource.Drawable.FABWalk; break;
                }

                INavigationFunctions myNavSearch = NavigationServiceFactory.Create();
                var myStartLocationX = await NavigationServiceFactory.Create().GetLastKnownLocation();
                if (myStartLocationX is null) return myRetInfo;
                LatLng myStartLocation = new LatLng(myStartLocationX.Latitude, myStartLocationX.Longitude);

                var myDestinationLocationsX = await Geocoding.GetLocationsAsync(targetAddress);
                var myDestinationLocationX = myDestinationLocationsX?.FirstOrDefault();
                if (myDestinationLocationX is null) return myRetInfo;
                LatLng myDestinationLocation = new LatLng(myDestinationLocationX.Latitude, myDestinationLocationX.Longitude);

                string mySearchResult = await myNavSearch.GetRoute(myStartLocation, myDestinationLocation, travelMode, default, default);
                var myRouteResult = new MapRouteInformations(
                    new MapPlaceInformations("actual position", "", "", myStartLocation.Latitude, myStartLocation.Longitude),
                    new MapPlaceInformations(targetName, "", "", myDestinationLocation.Latitude, myDestinationLocation.Longitude),
                    travelMode, mySearchResult);

                var directionData = JsonConvert.DeserializeObject<ParserDirection>(myRouteResult.RouteData);
                if (directionData is null) return myRetInfo;

                if (travelMode == "transit")
                {
                    DateTime DepartureTime;
                    DateTime ArrivalTime;
                    if (directionData.routes[0].legs[0].departure_time is not null && directionData.routes[0].legs[0].arrival_time is not null)
                    {
                        DepartureTime = directionBaseDate.AddSeconds(directionData.routes[0].legs[0].departure_time.value).ToLocalTime();
                        ArrivalTime = directionBaseDate.AddSeconds(directionData.routes[0].legs[0].arrival_time.value).ToLocalTime();
                    }
                    else
                    {
                        DepartureTime = DateTime.Now;
                        ArrivalTime = DateTime.Now.AddSeconds(directionData.routes[0].legs[0].duration.value);
                    }
                    myRetInfo.Distance = DepartureTime.ToShortTimeString() + " - " + ArrivalTime.ToShortTimeString();
                    TimeSpan myDuration = ArrivalTime - DepartureTime;
                    if (myDuration.Hours > 0)
                        myRetInfo.Duration = myDuration.Hours.ToString("00") + ":" + myDuration.Minutes.ToString("00");
                    else
                        myRetInfo.Duration = myDuration.Minutes.ToString() + " " + Resources!.GetString(Resource.String.Minutes);
                }
                else
                {
                    myRetInfo.Distance = UnitsService.FormatNavigationDistance(directionData.routes[0].legs[0].distance.value);
                    myRetInfo.Duration = directionData.routes[0].legs[0].duration.text;
                }

                if (directionData.routes[0].legs[0].duration.value <= 60)
                {
                    myRetInfo.IconId = Resource.Drawable.FABMapPosition;
                    myRetInfo.Distance = "";
                    myRetInfo.Duration = "";
                }
                else if (directionData.routes[0].legs[0].duration_in_traffic is not null)
                {
                    if (directionData.routes[0].legs[0].duration_in_traffic.value > directionData.routes[0].legs[0].duration.value)
                        myRetInfo.DurationWorse = true;
                    else if (directionData.routes[0].legs[0].duration_in_traffic.value < directionData.routes[0].legs[0].duration.value)
                        myRetInfo.DurationBetter = true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return myRetInfo;
        }

        private void NavTargetCardClicked(object? sender, EventArgs args)
        {
            try
            {
                if (sender is not View view || _navTargetSettings is null) return;
                int routeNum = view.Id switch
                {
                    Resource.Id.rectButtonNavRouteTarget1 => 1,
                    Resource.Id.rectButtonNavRouteTarget2 => 2,
                    Resource.Id.rectButtonNavRouteTarget3 => 3,
                    _ => 0
                };
                if (routeNum == 0) return;

                string destinationAddress = _navTargetSettings.Get("NavRouteDestination" + routeNum, "");
                string travelMode = _navTargetSettings.Get("NavRouteDestination" + routeNum + "TravelMode", "driving");
                if (travelMode == "") travelMode = "driving";

                var destination = new MapRouteInformations(
                    new MapPlaceInformations("", "", "", 0, 0),
                    new MapPlaceInformations("", destinationAddress, "", 0, 0),
                    travelMode, "");
                SetRouteAndSearch(destination);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

            }

        }