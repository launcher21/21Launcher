using Android.Content.Res;
using Android.Flexbox;
using Android.OS;
using Android.Views;
using AndroidX.Fragment.App;
using AndroidX.RecyclerView.Widget;
using System.Drawing;

namespace Launcher21;

public class PageContainer : AndroidX.Fragment.App.Fragment
{
    public event EventHandler<VideoFullScreenRequestData>? VideoFullScreenRequest;
    public event EventHandler<int>? JumpToWeather;
    public event EventHandler<DateTime>? JumpToCalendar;
    public event EventHandler<string>? JumpToAppsWithNotifications;
    public event EventHandler<string>? AppStart;
    public event EventHandler<double>? DisableViewPager;

    public enum JunpToTargets { weather, calendar, navigationroutes, apps }

    private int myPageID = 100;
    private int myPageStyle = 1;
    private SimpleStorage mySettings = null!;

    private View myView = null!;
    private Size myViewSize;
    private bool myViewIsDrawn = false;

    public List<ModuleInfo> ModuleList { get; private set; } = null!;
    private List<Home> myHomeModules = null!;
    private List<Info> myInfoModules = null!;
    private List<Media> myMediaModules = null!;
    private List<Navigation> myNavigationModules = null!;
    private List<Application> myApplicationModules = null!;
    private List<Devices> myDevicesModules = null!;

    private int myFragContainer1Id = -1;
    private int myFragContainer2Id = -1;
    private int myFragContainer3Id = -1;
    private int myFragContainer4Id = -1;
    private int myFragContainer5Id = -1;

#pragma warning disable CS0414 // Field is assigned but never used
    private bool myFragContainer1TabMarginLeft = false;
    private bool myFragContainer1TabMarginRight = false;
    private bool myFragContainer2TabMarginRight = false;
#pragma warning restore CS0414

    private bool VisibleToUser = false;

    private readonly object _reloadLock = new();
    private bool _isReloading;
    private DateTime _lastReloadTime = DateTime.MinValue;
    
    // ? FIX: Store Handler for proper callback cleanup
    private Handler? _mainHandler;
    private bool _isRedrawPending;

    /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
    public PageContainer() { }

    public PageContainer(int pageID)
    {
        try
        {
            myPageID = pageID;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
    public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
    {
        try
        {
            //base.OnCreateView(inflater, container, savedInstanceState);
            myView = inflater.Inflate(Resource.Layout.PageContainer, null)!;
            try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            try { myView.AddGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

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
            if (!AppLayout.VideoShowingFullScreen) { myViewSize = new Size(0, 0); } //force reload in ViewTreeObserver_GlobalLayout
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    // ? FIX: Add OnDestroyView to clean up ViewTreeObserver and pending handlers
    public override void OnDestroyView()
    {
        try
        {
            // Cancel any pending handler callbacks
            _mainHandler?.RemoveCallbacksAndMessages(null);
            _isRedrawPending = false;

            // Remove ViewTreeObserver listener.
            // ViewTreeObserver.IsAlive must be checked: Android replaces the VTO instance
            // when the view is detached, so unsubscribing via the new instance silently fails.
            try { myView?.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // ? FIX: Reset container IDs to force regeneration on next OnCreateView
            // This prevents "No view found for id" crash when fragment is restored
            // after configuration change, because dynamically generated IDs don't survive rotation
            myFragContainer1Id = -1;
            myFragContainer2Id = -1;
            myFragContainer3Id = -1;
            myFragContainer4Id = -1;
            myFragContainer5Id = -1;
            myViewIsDrawn = false;

            // Remove all child fragments from ChildFragmentManager before the view is destroyed.
            // This prevents Android from trying to restore them via the parameterless default
            // constructor (which they don't have), causing InstantiationException on recreation.
            try
            {
                var fm = ChildFragmentManager;
                var tx = fm.BeginTransaction();
                foreach (var f in fm.Fragments)
                {
                    tx.Remove(f);
                }
                tx.CommitAllowingStateLoss();
                fm.ExecutePendingTransactions();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            ClearModuleLists();

            myView = null!;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        base.OnDestroyView();
    }

    // ? FIX: Add OnDestroy to clean up resources
    public override void OnDestroy()
    {
        try
        {
            _mainHandler?.RemoveCallbacksAndMessages(null);
            _mainHandler = null;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        base.OnDestroy();
    }

    /// <summary>
    /// Clears all module fragment lists, dropping C# references.
    /// Does NOT call Dispose - fragments are still managed by the FragmentManager
    /// and will be disposed later in RemoveAllFragmentsAndDisposeOldResources.
    /// </summary>
    private void ClearModuleLists()
    {
        myHomeModules?.Clear();
        myInfoModules?.Clear();
        myMediaModules?.Clear();
        myNavigationModules?.Clear();
        myApplicationModules?.Clear();
        myDevicesModules?.Clear();
    }

    private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
    {
        try
        {
            // Guard: View was already destroyed (OnDestroyView ran), ignore stale VTO callbacks
            if (myView == null) return;

            if (!myViewIsDrawn)
            {
                myViewIsDrawn = true;
                myViewSize = new Size(myView.Width, myView.Height);
                SetLayout();
                InitModules();
            }
            else if (myViewSize.Width != myView.Width || myViewSize.Height != myView.Height)
            {
                if (!AppLayout.VideoShowingFullScreen)
                {
                    myViewSize = new Size(myView.Width, myView.Height);
                    SetLayout();
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
   
    private void SetLayout()
    {
        try
        {
            FragmentContainerView myFragContainer1;
            FragmentContainerView myFragContainer2;
            FragmentContainerView myFragContainer3;
            FragmentContainerView myFragContainer4;
            FragmentContainerView myFragContainer5;
            
            FlexboxLayout myFlexboxLayout = myView.FindViewById<FlexboxLayout>(Resource.Id.flexBoxContainerMain)!;
            if (AppLayout.AppSize!.Height > AppLayout.AppSize.Width)
            {
                myFlexboxLayout.FlexDirection = 0; //row
            }
            else
            {
                myFlexboxLayout!.FlexDirection = 2; //column
            }

            if (myFragContainer1Id == -1)
            {
                myFragContainer1Id = View.GenerateViewId();
                myFragContainer2Id = View.GenerateViewId();
                myFragContainer3Id = View.GenerateViewId();
                myFragContainer4Id = View.GenerateViewId();
                myFragContainer5Id = View.GenerateViewId();

                myFragContainer1 = myView.FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerContent1)!;
                myFragContainer2 = myView.FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerContent2)!;
                myFragContainer3 = myView.FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerContent3)!;
                myFragContainer4 = myView.FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerContent4)!;
                myFragContainer5 = myView.FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerContent5)!;

                myFragContainer1.Id = myFragContainer1Id;
                myFragContainer2.Id = myFragContainer2Id;
                myFragContainer3.Id = myFragContainer3Id;
                myFragContainer4.Id = myFragContainer4Id;
                myFragContainer5.Id = myFragContainer5Id;
            }
            else
            {
                myFragContainer1 = myView.FindViewById<FragmentContainerView>(myFragContainer1Id)!;
                myFragContainer2 = myView.FindViewById<FragmentContainerView>(myFragContainer2Id)!;
                myFragContainer3 = myView.FindViewById<FragmentContainerView>(myFragContainer3Id)!;
                myFragContainer4 = myView.FindViewById<FragmentContainerView>(myFragContainer4Id)!;
                myFragContainer5 = myView.FindViewById<FragmentContainerView>(myFragContainer5Id)!;
            }

            FlexboxLayout.LayoutParams layoutContainer1 = new FlexboxLayout.LayoutParams(100, 100);
            FlexboxLayout.LayoutParams layoutContainer2 = new FlexboxLayout.LayoutParams(100, 100);
            FlexboxLayout.LayoutParams layoutContainer3 = new FlexboxLayout.LayoutParams(100, 100);
            FlexboxLayout.LayoutParams layoutContainer4 = new FlexboxLayout.LayoutParams(100, 100);
            FlexboxLayout.LayoutParams layoutContainer5 = new FlexboxLayout.LayoutParams(100, 100);

            switch (myPageStyle)
            {
                case 1:
                    layoutContainer1.FlexGrow = 100;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    myFragContainer2.Visibility = ViewStates.Gone;
                    myFragContainer3.Visibility = ViewStates.Gone;
                    myFragContainer4.Visibility = ViewStates.Gone;
                    myFragContainer5.Visibility = ViewStates.Gone;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = true;
                    myFragContainer2TabMarginRight = false;
                    break;
                case 2:
                    layoutContainer1.FlexBasisPercent = 1f;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 1f;
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    myFragContainer3.Visibility = ViewStates.Gone;
                    myFragContainer4.Visibility = ViewStates.Gone;
                    myFragContainer5.Visibility = ViewStates.Gone;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = true;
                    myFragContainer2TabMarginRight = false;
                    break;
                case 3:
                    layoutContainer1.FlexBasisPercent = 1f;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 1f;
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 1f;
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    myFragContainer4.Visibility = ViewStates.Gone;
                    myFragContainer5.Visibility = ViewStates.Gone;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = true;
                    myFragContainer2TabMarginRight = false;
                    break;
                case 4:                        
                    layoutContainer1.FlexBasisPercent = 1f;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 0.5f;
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 0.5f;
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    myFragContainer4.Visibility = ViewStates.Gone;
                    myFragContainer5.Visibility = ViewStates.Gone;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = true;
                    myFragContainer2TabMarginRight = false;
                    break;
                case 5:
                    layoutContainer1.FlexBasisPercent = 0.5f;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 0.5f;
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 1f;
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    myFragContainer4.Visibility = ViewStates.Gone;
                    myFragContainer5.Visibility = ViewStates.Gone;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = false;
                    myFragContainer2TabMarginRight = true;
                    break;
                case 6:
                    layoutContainer1.FlexBasisPercent = 1f;
                    layoutContainer1.Height = myFlexboxLayout.Height / 4;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 1f;
                    layoutContainer2.Height = myFlexboxLayout.Height / 4;
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 1f;
                    layoutContainer3.Height = myFlexboxLayout.Height / 2;
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    myFragContainer4.Visibility = ViewStates.Gone;
                    myFragContainer5.Visibility = ViewStates.Gone;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = true;
                    myFragContainer2TabMarginRight = false;
                    break;
                case 7:
                    layoutContainer1.FlexBasisPercent = 1f;
                    layoutContainer1.Height = myFlexboxLayout.Height / 2;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 1f;
                    layoutContainer2.Height = myFlexboxLayout.Height / 4;
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 1f;
                    layoutContainer3.Height = myFlexboxLayout.Height / 4;
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    myFragContainer4.Visibility = ViewStates.Gone;
                    myFragContainer5.Visibility = ViewStates.Gone;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = true;
                    myFragContainer2TabMarginRight = false;
                    break;
                case 8:
                    layoutContainer1.FlexBasisPercent = 0.5f;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 0.5f;
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 0.5f;
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    layoutContainer4.FlexBasisPercent = 0.5f;
                    myFragContainer4.LayoutParameters = layoutContainer4;
                    myFragContainer4.Visibility = ViewStates.Visible;
                    myFragContainer5.Visibility = ViewStates.Gone;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = false;
                    myFragContainer2TabMarginRight = true;
                    break;
                case 9:
                    layoutContainer1.FlexBasisPercent = 1f;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 1f;
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 1f;
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    layoutContainer4.FlexBasisPercent = 1f;
                    myFragContainer4.LayoutParameters = layoutContainer4;
                    myFragContainer4.Visibility = ViewStates.Visible;
                    myFragContainer5.Visibility = ViewStates.Gone;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = true;
                    myFragContainer2TabMarginRight = false;
                    break;
                case 10:
                    layoutContainer1.FlexBasisPercent = 1f;
                    layoutContainer1.Height = myFlexboxLayout.Height / 4;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 0.5f;
                    layoutContainer2.Height = myFlexboxLayout.Height / 2;
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 0.5f;
                    layoutContainer3.Height = myFlexboxLayout.Height / 2;
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    layoutContainer4.FlexBasisPercent = 1f;
                    layoutContainer4.Height = myFlexboxLayout.Height / 4;
                    myFragContainer4.LayoutParameters = layoutContainer4;
                    myFragContainer4.Visibility = ViewStates.Visible;
                    myFragContainer5.Visibility = ViewStates.Gone;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = true;
                    myFragContainer2TabMarginRight = false;
                    break;
                case 11:
                    layoutContainer1.FlexBasisPercent = 0.5f;
                    layoutContainer1.Height = myFlexboxLayout.Height / 2;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 0.5f;
                    layoutContainer2.Height = myFlexboxLayout.Height / 2;
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 1f;
                    layoutContainer3.Height = myFlexboxLayout.Height / 4;
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    layoutContainer4.FlexBasisPercent = 1f;
                    layoutContainer4.Height = myFlexboxLayout.Height / 4;
                    myFragContainer4.LayoutParameters = layoutContainer4;
                    myFragContainer4.Visibility = ViewStates.Visible;
                    myFragContainer5.Visibility = ViewStates.Gone;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = false;
                    myFragContainer2TabMarginRight = true;
                    break;
                case 12:
                    layoutContainer1.FlexBasisPercent = 1f;
                    layoutContainer1.Height = myFlexboxLayout.Height / 4;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 1f;
                    layoutContainer2.Height = myFlexboxLayout.Height / 4;
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 0.5f;
                    layoutContainer3.Height = myFlexboxLayout.Height / 2;
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    layoutContainer4.FlexBasisPercent = 0.5f;
                    layoutContainer4.Height = myFlexboxLayout.Height / 2;
                    myFragContainer4.LayoutParameters = layoutContainer4;
                    myFragContainer4.Visibility = ViewStates.Visible;
                    myFragContainer5.Visibility = ViewStates.Gone;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = true;
                    myFragContainer2TabMarginRight = false;
                    break;
                case 13:
                    layoutContainer1.FlexBasisPercent = 1f;
                    layoutContainer1.Height = myFlexboxLayout.Height / 5;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 0.5f;
                    layoutContainer2.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 0.5f;
                    layoutContainer3.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    layoutContainer4.FlexBasisPercent = 1f;
                    layoutContainer4.Height = myFlexboxLayout.Height / 5;
                    myFragContainer4.LayoutParameters = layoutContainer4;
                    myFragContainer4.Visibility = ViewStates.Visible;
                    layoutContainer5.FlexBasisPercent = 1f;
                    layoutContainer5.Height = myFlexboxLayout.Height / 5;
                    myFragContainer5.LayoutParameters = layoutContainer5;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = true;
                    myFragContainer2TabMarginRight = false;
                    break;
                case 14:
                    layoutContainer1.FlexBasisPercent = 1f;
                    layoutContainer1.Height = myFlexboxLayout.Height / 5;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 1f;
                    layoutContainer2.Height = myFlexboxLayout.Height / 5;
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 0.5f;
                    layoutContainer3.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    layoutContainer4.FlexBasisPercent = 0.5f;
                    layoutContainer4.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer4.LayoutParameters = layoutContainer4;
                    myFragContainer4.Visibility = ViewStates.Visible;
                    layoutContainer5.FlexBasisPercent = 1f;
                    layoutContainer5.Height = myFlexboxLayout.Height / 5;
                    myFragContainer5.LayoutParameters = layoutContainer5;
                    myFragContainer5.Visibility = ViewStates.Visible;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = true;
                    myFragContainer2TabMarginRight = false;
                    break;
                case 15:
                    layoutContainer1.FlexBasisPercent = 1f;
                    layoutContainer1.Height = myFlexboxLayout.Height / 5;
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 0.5f;
                    layoutContainer2.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 0.5f;
                    layoutContainer3.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    layoutContainer4.FlexBasisPercent = 0.5f;
                    layoutContainer4.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer4.LayoutParameters = layoutContainer4;
                    myFragContainer4.Visibility = ViewStates.Visible;
                    layoutContainer5.FlexBasisPercent = 0.5f;
                    layoutContainer5.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer5.LayoutParameters = layoutContainer5;
                    myFragContainer5.Visibility = ViewStates.Visible;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = true;
                    myFragContainer2TabMarginRight = false;
                    break;
                case 16:
                    layoutContainer1.FlexBasisPercent = 0.5f;
                    layoutContainer1.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 0.5f;
                    layoutContainer2.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 0.5f;
                    layoutContainer3.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    layoutContainer4.FlexBasisPercent = 0.5f;
                    layoutContainer4.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer4.LayoutParameters = layoutContainer4;
                    myFragContainer4.Visibility = ViewStates.Visible;
                    layoutContainer5.FlexBasisPercent = 1f;
                    layoutContainer5.Height = (int)(myFlexboxLayout.Height / 5);
                    myFragContainer5.LayoutParameters = layoutContainer5;
                    myFragContainer5.Visibility = ViewStates.Visible;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = false;
                    myFragContainer2TabMarginRight = true;
                    break;
                case 17:
                    layoutContainer1.FlexBasisPercent = 0.5f;
                    layoutContainer1.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer1.LayoutParameters = layoutContainer1;
                    myFragContainer1.Visibility = ViewStates.Visible;
                    layoutContainer2.FlexBasisPercent = 0.5f;
                    layoutContainer2.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer2.LayoutParameters = layoutContainer2;
                    myFragContainer2.Visibility = ViewStates.Visible;
                    layoutContainer3.FlexBasisPercent = 1f;
                    layoutContainer3.Height = (int)(myFlexboxLayout.Height / 5);
                    myFragContainer3.LayoutParameters = layoutContainer3;
                    myFragContainer3.Visibility = ViewStates.Visible;
                    layoutContainer4.FlexBasisPercent = 0.5f;
                    layoutContainer4.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer4.LayoutParameters = layoutContainer4;
                    myFragContainer4.Visibility = ViewStates.Visible;
                    layoutContainer5.FlexBasisPercent = 0.5f;
                    layoutContainer5.Height = (int)(myFlexboxLayout.Height / 2.5);
                    myFragContainer5.LayoutParameters = layoutContainer5;
                    myFragContainer5.Visibility = ViewStates.Visible;
                    myFragContainer1TabMarginLeft = true;
                    myFragContainer1TabMarginRight = false;
                    myFragContainer2TabMarginRight = true;
                    break;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void Init()
    {
        try
        {
            mySettings = new SimpleStorage($"SettingsPage{myPageID}");
            myPageStyle = mySettings.Get("Style", 1);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void InitModules()
    {
        try
        {
            ModuleList = [];
            myHomeModules = [];
            myInfoModules = [];
            myMediaModules = [];
            myNavigationModules = [];
            myApplicationModules = [];
            myDevicesModules = [];

            //myNavTargetSettings.Put("ModulesInitilized", false);
            //myNavTargetSettings.Put("Module110Type", "");

            int modCount = 0;
            string curModuleType = "";

            int maxModules = 1;
            if (myPageStyle == 2) { maxModules = 2; }
            else if (myPageStyle > 2 & myPageStyle < 8) { maxModules = 3; }
            else if (myPageStyle > 7 & myPageStyle < 13) { maxModules = 4; }
            else if (myPageStyle > 12 & myPageStyle < 18) { maxModules = 5; }

            for (int i = 1; i <= maxModules; i++)
            {
                int modID = myPageID + (i * 10);
                if (mySettings.Get($"Module{modID}Visible", false))
                {
                    curModuleType = mySettings.Get($"Module{modID}Type", "");
                    if (curModuleType != "")
                    {
                        modCount += 1;
                        SetModule(curModuleType, i);
                    }
                }
            }
            if (modCount == 0 && !mySettings.Get("ModulesInitilized", false)) //no modules loaded -> load default
            {
                modCount += 1;
                switch (myPageID)
                {
                    case 100: mySettings.Put("Module110Visible", true); mySettings.Put("Module110Type", "home"); SetModule("home", modCount); break;
                    case 200: mySettings.Put("Module210Visible", true); mySettings.Put("Module210Type", "info"); SetModule("info", modCount); break;
                    case 300: mySettings.Put("Module310Visible", true); mySettings.Put("Module310Type", "media"); SetModule("media", modCount); break;
                    case 400: mySettings.Put("Module410Visible", true); mySettings.Put("Module410Type", "navigation"); SetModule("navigation", modCount); break;
                    case 500: mySettings.Put("Module510Visible", true); mySettings.Put("Module510Type", "application"); SetModule("application", modCount); break;
                    case 600: mySettings.Put("Module610Visible", true); mySettings.Put("Module610Type", "devices"); SetModule("devices", modCount); break;
                    default: SetModule("home", modCount); break;
                }
                mySettings.Put("ModulesInitilized", true);
            }

            if (modCount < maxModules) //fill empty modules with a plus button
            {
                for (int i = 1; i <= maxModules; i++)
                {
                    int modID = myPageID + (i * 10);
                    if (!mySettings.Get($"Module{modID}Visible", false) || mySettings.Get($"Module{modID}Type", "") == "")
                    {
                                        int moduleNum = myPageID + (i * 10);
                                        ModuleAdd myAddModule = new ModuleAdd(new ModuleParentPageInfo(myPageID, moduleNum, myPageStyle, i));
                                        myAddModule.ModuleAddRequest += AddModule;
                                        ChildFragmentManager.BeginTransaction()
                                        .Replace(GetNextContainerId(i), myAddModule, $"ModuleAdd{moduleNum}")
                                        .Commit();
                                    }
                                }
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        NotifyNewModulesVisible();
    }

    // A settings redraw recreates the page fragments, which stay paused/hidden until told they are
    // visible. Delayed so the pager has laid out the new pages first.
    private void NotifyRedrawnModulesVisible()
    {
        myView?.PostDelayed(() =>
        {
            if (VisibleToUser) SetVisibleToUser(true);
        }, 300);
    }

    // Posted behind the pending fragment commits, so the new modules already exist when they are notified
    private void NotifyNewModulesVisible()
    {
        myView?.Post(() =>
        {
            if (VisibleToUser) SetVisibleToUser(true);
        });
    }

    private void RemoveAllModules()
    {
        try
        {
            for (int i = myHomeModules.Count - 1; i >= 0; i--)
            {
                    try { myHomeModules[i].JumpToWeather -= WeatherItemClicked; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { myHomeModules[i].JumpToCalendar -= JumpToCalendarDated; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { myHomeModules[i].JumpToAppsWithNotifications -= JumpToAppsWithNotifications; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { myHomeModules[i].AppStart -= AppStart; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    ChildFragmentManager.BeginTransaction()
                    .Remove(myHomeModules[i])
                    .CommitAllowingStateLoss();
                }
                myHomeModules.Clear();

                for (int i = myInfoModules.Count - 1; i >= 0; i--)
                {
                    try { myInfoModules[i].DisableViewPager -= DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    ChildFragmentManager.BeginTransaction()
                    .Remove(myInfoModules[i])
                    .CommitAllowingStateLoss();
                }
                myInfoModules.Clear();

                for (int i = myMediaModules.Count - 1; i >= 0; i--)
                {
                    try { myMediaModules[i].VideoFullScreenRequest -= VideoFullScreenRequest; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { myMediaModules[i].DisableViewPager -= DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    ChildFragmentManager.BeginTransaction()
                    .Remove(myMediaModules[i])
                    .CommitAllowingStateLoss();
                }
                myMediaModules.Clear();

                for (int i = myNavigationModules.Count - 1; i >= 0; i--)
                {
                    try { myNavigationModules[i].DisableViewPager -= DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    ChildFragmentManager.BeginTransaction()
                    .Remove(myNavigationModules[i])
                    .CommitAllowingStateLoss();
                }
                myNavigationModules.Clear();

                for (int i = myApplicationModules.Count - 1; i >= 0; i--)
                {
                    try { myApplicationModules[i].AppStart -= AppStart; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { myApplicationModules[i].DisableViewPager -= DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    ChildFragmentManager.BeginTransaction()
                    .Remove(myApplicationModules[i])
                    .CommitAllowingStateLoss();
                }
                myApplicationModules.Clear();

                for (int i = myDevicesModules.Count - 1; i >= 0; i--)
                {
                    try { myDevicesModules[i].DisableViewPager -= DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    ChildFragmentManager.BeginTransaction()
                    .Remove(myDevicesModules[i])
                    .CommitAllowingStateLoss();
                }
                myDevicesModules.Clear();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
    private void SetModule(string moduleType, int moduleItemNumber)
    {
        try
        {
            int moduleNum = myPageID + (moduleItemNumber * 10);
            
            switch (moduleType.ToLower())
            {
                case "home":
                        Home myHomeModule = Home.NewInstance(new ModuleParentPageInfo(myPageID, myPageID + (moduleItemNumber * 10), myPageStyle, moduleItemNumber));
                        myHomeModules.Add(myHomeModule);
                        ChildFragmentManager.BeginTransaction()
                        .Replace(GetNextContainerId(moduleItemNumber), myHomeModules[myHomeModules.Count - 1], $"ModuleHome{moduleNum}")
                        .Commit();

                        try { myHomeModule.JumpToWeather -= WeatherItemClicked; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myHomeModule.JumpToWeather += WeatherItemClicked; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myHomeModule.JumpToCalendar -= JumpToCalendarDated; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myHomeModule.JumpToCalendar += JumpToCalendarDated; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myHomeModule.JumpToAppsWithNotifications -= JumpToAppsWithNotifications; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myHomeModule.JumpToAppsWithNotifications += JumpToAppsWithNotifications; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myHomeModule.AppStart -= AppStart; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myHomeModule.AppStart += AppStart; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                        break;
                    case "info":
                        Info myInfoModule = Info.NewInstance(new ModuleParentPageInfo(myPageID, myPageID + (moduleItemNumber * 10), myPageStyle, moduleItemNumber));
                        myInfoModules.Add(myInfoModule);
                        ChildFragmentManager.BeginTransaction()
                        .Replace(GetNextContainerId(moduleItemNumber), myInfoModules[myInfoModules.Count - 1], $"ModuleInfo{moduleNum}")
                        .Commit();

                        try { myInfoModule.DisableViewPager -= DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myInfoModule.DisableViewPager += DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                        break;
                    case "media":
                        Media myMediaModule = Media.NewInstance(new ModuleParentPageInfo(myPageID, myPageID + (moduleItemNumber * 10), myPageStyle, moduleItemNumber));
                        myMediaModules.Add(myMediaModule);
                        ChildFragmentManager.BeginTransaction()
                        .Replace(GetNextContainerId(moduleItemNumber), myMediaModules[myMediaModules.Count - 1], $"ModuleMedia{moduleNum}")
                        .Commit();

                        try { myMediaModule.VideoFullScreenRequest -= VideoFullScreenRequest; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myMediaModule.VideoFullScreenRequest += VideoFullScreenRequest; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myMediaModule.DisableViewPager -= DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myMediaModule.DisableViewPager += DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                        break;
                    case "navigation":
                        Navigation myNavigationModule = Navigation.NewInstance(new ModuleParentPageInfo(myPageID, myPageID + (moduleItemNumber * 10), myPageStyle, moduleItemNumber));
                        myNavigationModules.Add(myNavigationModule);
                        ChildFragmentManager.BeginTransaction()
                        .Replace(GetNextContainerId(moduleItemNumber), myNavigationModules[myNavigationModules.Count - 1], $"ModuleNavigation{moduleNum}")
                        .Commit();

                        try { myNavigationModule.DisableViewPager -= DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myNavigationModule.DisableViewPager += DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                        break;
                    case "application":
                        Application myApplicationModule = Application.NewInstance(new ModuleParentPageInfo(myPageID, myPageID + (moduleItemNumber * 10), myPageStyle, moduleItemNumber));
                        myApplicationModules.Add(myApplicationModule);
                        ChildFragmentManager.BeginTransaction()
                        .Replace(GetNextContainerId(moduleItemNumber), myApplicationModules[myApplicationModules.Count - 1], $"ModuleApplication{moduleNum}")
                        .Commit();

                        try { myApplicationModule.AppStart -= AppStart; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myApplicationModule.AppStart += AppStart; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myApplicationModule.DisableViewPager -= DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myApplicationModule.DisableViewPager += DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                        break;
                    case "devices":
                        Devices myDevicesModule = Devices.NewInstance(new ModuleParentPageInfo(myPageID, myPageID + (moduleItemNumber * 10), myPageStyle, moduleItemNumber));
                        myDevicesModules.Add(myDevicesModule);
                        ChildFragmentManager.BeginTransaction()
                        .Replace(GetNextContainerId(moduleItemNumber), myDevicesModules[myDevicesModules.Count - 1], $"ModuleDevices{moduleNum}")
                        .Commit();

                    try { myDevicesModule.DisableViewPager -= DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { myDevicesModule.DisableViewPager += DisableViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                    break;
            }
            ModuleList.Add(new ModuleInfo(moduleNum, moduleType));
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public void RemoveModule(int moduleID)
    {
        try
        {
            mySettings.Put($"Module{moduleID}Visible", false);
            InitModules();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void AddModule(object? sender, ModuleAddRequest args)
    {
        try
        {
            if (args.ModuleType != "")
            {
                mySettings.Put($"Module{args.ModuleID}Visible", true);
                mySettings.Put($"Module{args.ModuleID}Type", args.ModuleType);
                InitModules();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private int GetNextContainerId(int containerCount)
    {
        try
        {
            switch (containerCount)
            {
                case 1: return myFragContainer1Id;
                case 2: return myFragContainer2Id;
                case 3: return myFragContainer3Id;
                case 4: return myFragContainer4Id;
                case 5: return myFragContainer5Id;
                default: return myFragContainer1Id;
            }
        }
        catch (Exception) { return 1; }
    }

    public void Redraw(bool SettingsChange = false)
    {
        try
        {
            if (SettingsChange)
            {
                // ? FIX: Prevent multiple concurrent redraws
                if (_isRedrawPending)
                {
                    return;
                }
                _isRedrawPending = true;
                
                // ? FIX: Cancel any pending callbacks before starting new ones
                _mainHandler?.RemoveCallbacksAndMessages(null);
                _mainHandler = new Handler(Looper.MainLooper!);
                
                RemoveAllModules();
                
                _mainHandler.PostDelayed(() => 
                { 
                    try 
                    { 
                        if (Activity is not null && !Activity.IsFinishing && !Activity.IsDestroyed)
                        {
                            InitModules(); 
                        }
                    } 
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } 
                }, 250);
                
                _mainHandler.PostDelayed(() => 
                { 
                    try 
                    { 
                        myViewSize = new Size(0, 0);
                        _isRedrawPending = false;
                    } 
                    catch (Exception) 
                    { 
                        _isRedrawPending = false;
                    }
                }, 500);
            }
            else
            {
                if (myHomeModules is not null) { foreach (Home myHomeModule in myHomeModules) { myHomeModule.Redraw(SettingsChange); } }
                if (myInfoModules is not null) { foreach (Info myInfoModule in myInfoModules) { myInfoModule.Redraw(SettingsChange); } }
                if (myMediaModules is not null) { foreach (Media myMediaModule in myMediaModules) { myMediaModule.Redraw(SettingsChange); } }
                if (myNavigationModules is not null) { foreach (Navigation myNavigationModule in myNavigationModules) { myNavigationModule.Redraw(SettingsChange); } }
                if (myApplicationModules is not null) { foreach (Application myApplicationModule in myApplicationModules) { myApplicationModule.Redraw(SettingsChange); } }
                if (myDevicesModules is not null) { foreach (Devices myDevicesModule in myDevicesModules) { myDevicesModule.Redraw(SettingsChange); } }
                if (SettingsChange) NotifyRedrawnModulesVisible();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Redraws only modules of the specified type with settingsChange=true.
    /// Much lighter than a full Redraw(true) which tears down and rebuilds ALL modules.
    /// </summary>
    public void RedrawModuleType(string moduleType)
    {
        try
        {
            switch (moduleType)
            {
                case "home":
                    if (myHomeModules is not null) { foreach (var m in myHomeModules) m.Redraw(true); }
                    break;
                case "info":
                    if (myInfoModules is not null) { foreach (var m in myInfoModules) m.Redraw(true); }
                    break;
                case "media":
                    if (myMediaModules is not null) { foreach (var m in myMediaModules) m.Redraw(true); }
                    break;
                case "navigation":
                    if (myNavigationModules is not null) { foreach (var m in myNavigationModules) m.Redraw(true); }
                    break;
                case "application":
                    if (myApplicationModules is not null) { foreach (var m in myApplicationModules) m.Redraw(true); }
                    break;
                case "devices":
                    if (myDevicesModules is not null) { foreach (var m in myDevicesModules) m.Redraw(true); }
                    break;
            }
            NotifyRedrawnModulesVisible();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public async Task Reload()
    {
        // ? FIX: Debouncing + Lock protection to prevent concurrent reloads
        lock (_reloadLock)
        {
            // ? Throttling: Minimum 3 seconds between reloads
            var timeSinceLastReload = DateTime.Now - _lastReloadTime;
            if (timeSinceLastReload.TotalSeconds < 3)
            {
                return;
            }
            
            // ? Check if already reloading
            if (_isReloading)
            {
                return;
            }
            
            _isReloading = true;
            _lastReloadTime = DateTime.Now;
        }

        try
        {
            
            // ? FIX: Run all reloads in PARALLEL (not sequential) with timeout
            var tasks = new List<Task>();
            
            if (myHomeModules is not null && myHomeModules.Count > 0) 
            { 
                foreach (Home myHomeModule in myHomeModules) 
                { 
                    tasks.Add(Task.Run(async () =>
                    {
                        try 
                        { 
                            await myHomeModule.Reload();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }));
                } 
            }
            
            if (myInfoModules is not null && myInfoModules.Count > 0) 
            { 
                foreach (Info myInfoModule in myInfoModules) 
                { 
                    tasks.Add(Task.Run(() =>
                    {
                        try 
                        { 
                            myInfoModule.Reload();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }));
                } 
            }
            
            if (myMediaModules is not null && myMediaModules.Count > 0) 
            { 
                foreach (Media myMediaModule in myMediaModules) 
                { 
                    tasks.Add(Task.Run(() =>
                    {
                        try 
                        { 
                            myMediaModule.Reload();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }));
                } 
            }
            
            if (myNavigationModules is not null && myNavigationModules.Count > 0) 
            { 
                foreach (Navigation myNavigationModule in myNavigationModules) 
                { 
                    tasks.Add(Task.Run(() =>
                    {
                        try 
                        { 
                            myNavigationModule.Reload();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }));
                } 
            }
            
            if (myApplicationModules is not null && myApplicationModules.Count > 0) 
            { 
                foreach (Application myApplicationModule in myApplicationModules) 
                { 
                    tasks.Add(Task.Run(() =>
                    {
                        try 
                        { 
                            myApplicationModule.Reload();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }));
                } 
            }
            
            if (myDevicesModules is not null && myDevicesModules.Count > 0) 
            { 
                foreach (Devices myDevicesModule in myDevicesModules) 
                { 
                    tasks.Add(Task.Run(() =>
                    {
                        try 
                        { 
                            myDevicesModule.Reload();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }));
                } 
            }
            
            // ? Wait for ALL tasks in PARALLEL with 5 second timeout
            if (tasks.Count > 0)
            {
                var timeoutTask = Task.Delay(5000); // 5 second timeout
                var completedTask = await Task.WhenAny(Task.WhenAll(tasks), timeoutTask);
                
                if (completedTask == timeoutTask)
                {
                }
                else
                {
                }
            }
            
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        finally
        {
            // ? FIX: Verzögerte Freigabe - gib DataPools Zeit zum Abschluss
            await Task.Delay(200); // 200ms cooldown
            
            lock (_reloadLock)
            {
                _isReloading = false;
            }
        }
    }

    private void WeatherItemClicked(object? sender, int itemId)
    {
        try
        {
            JumpToWeather?.Invoke(this, itemId);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
    private void JumpToCalendarDated(object? sender, DateTime jumpDate)
    {
        try
        {
            JumpToCalendar?.Invoke(this, jumpDate);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void JumpToNotificationApps(object? sender, string noteCategory)
    {
        try
        {
            JumpToAppsWithNotifications?.Invoke(this, noteCategory);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public bool JumpTo(JunpToTargets target, object itemVal)
    {
        try
        {
            switch (target)
            {
                case JunpToTargets.weather:
                    if (myInfoModules is not null) 
                    { 
                        foreach (Info myInfoModule in myInfoModules) 
                        { 
                            if (myInfoModule.WeatherTab >= 0) 
                            {
                                myInfoModule.SetVisibleFragment(myInfoModule.WeatherTab);
                                myInfoModule.SetVisibleToUser(true);
                                myInfoModule.WeatherJumpToDay((int)itemVal);
                                return true;
                            } 
                        } 
                    }
                    break;
                case JunpToTargets.calendar:
                    if (myInfoModules is not null)
                    {
                        foreach (Info myInfoModule in myInfoModules)
                        {
                            if (myInfoModule.CalendarTab >= 0)
                            {
                                myInfoModule.SetVisibleFragment(myInfoModule.CalendarTab);
                                myInfoModule.SetVisibleToUser(true);
                                myInfoModule.CalendarJumpToDate((DateTime)itemVal);
                                return true;
                            }
                        }
                    }
                    break;
                case JunpToTargets.navigationroutes:
                    if (myInfoModules is not null)
                    {
                        foreach (Navigation myNavigationModule in myNavigationModules)
                        {
                            if (myNavigationModule.NavigationRouteTab >= 0)
                            {
                                myNavigationModule.SetVisibleFragment(myNavigationModule.NavigationRouteTab);
                                myNavigationModule.SetVisibleToUser(true);
                                myNavigationModule.NavigationJumpToRoute((MapRouteInformations)itemVal);
                                return true;
                            }
                        }
                    }
                    break;
                case JunpToTargets.apps:
                    if (myApplicationModules is not null)
                    {
                        foreach (Application myAppModule in myApplicationModules)
                        {
                            if (myAppModule.AppsTab >= 0)
                            {
                                myAppModule.SetVisibleFragment(myAppModule.AppsTab);
                                myAppModule.SetVisibleToUser(true);
                                myAppModule.AppsJumpToNotifications((string)itemVal);
                                return true;
                            }
                        }
                    }
                    break;
            }
            return false;
        }
        catch (Exception) { return false; }
    }

    public bool MediaTryPlay(bool tryRadioStartAnyway = false)
    {
        try
        {
            bool isHandled = false;
            foreach (Media myMediaModule in myMediaModules)
            {
                isHandled = myMediaModule.MediaTryPlay(tryRadioStartAnyway);
                if (isHandled) { break; }
            }
            return isHandled;
        }
        catch (Exception) { return false; }
    }
    public bool MediaItemSkip(bool reverse = false)
    {
        try
        {
            bool isHandled = false;
            if (myMediaModules is not null)
            {
                foreach (Media myMediaModule in myMediaModules)
                {
                    if (!reverse) 
                    {
                        isHandled = myMediaModule.SkipNext();
                    }
                    else
                    {
                        isHandled = myMediaModule.SkipPrevious();
                    }
                    if (isHandled) { break; }
                }
            }
            return isHandled;
        }
        catch (Exception) { return false; }
    }
    public bool MediaSwitchFullscreen()
    {
        try
        {
            bool isHandled = false;
            if (myMediaModules is not null)
            {
                foreach (Media myMediaModule in myMediaModules)
                {
                    isHandled = myMediaModule.MediaSwitchFullscreen();
                    if (isHandled) { break; }
                }
            }
            return isHandled;
        }
        catch (Exception) { return false; }
    }
    
    public void MediaExitFullScreen()
    {
        try
        {
            if (myMediaModules is not null)
            {
                foreach (Media myMediaModule in myMediaModules)
                {
                    myMediaModule.StopFullScreen();
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
    
    public bool SetVisibleToUser(bool visible)
    {
        try
        {
            VisibleToUser = visible;
            if (Activity != null && myView != null)
            {
                Activity.RunOnUiThread(() =>
                {
                    try
                    {
                        if (myHomeModules is not null) { foreach (Home myHomeModule in myHomeModules) { myHomeModule.SetVisibleToUser(visible); } }
                        if (myInfoModules is not null) { foreach (Info myInfoModule in myInfoModules) { myInfoModule.SetVisibleToUser(visible); } }
                        if (myMediaModules is not null) { foreach (Media myMediaModule in myMediaModules) { myMediaModule.SetVisibleToUser(visible); } }
                        if (myNavigationModules is not null) { foreach (Navigation myNavigationModule in myNavigationModules) { myNavigationModule.SetVisibleToUser(visible); } }
                        if (myApplicationModules is not null) { foreach (Application myApplicationModule in myApplicationModules) { myApplicationModule.SetVisibleToUser(visible); } }
                        if (myDevicesModules is not null) { foreach (Devices myDevicesModule in myDevicesModules) { myDevicesModule.SetVisibleToUser(visible); } }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
                return true;
            }
            else { return false; }
        }
        catch (Exception) { return false; }
    }

    public bool BackButtonHandle()
    {
        try
        {
            bool handled = false;
            if (myHomeModules is not null) { foreach (Home myHomeModule in myHomeModules) { handled = myHomeModule.BackButtonHandle(); } }
            if (!handled) { if (myInfoModules is not null) { foreach (Info myInfoModule in myInfoModules) { handled = myInfoModule.BackButtonHandle(); } } }
            if (!handled) { if (myMediaModules is not null) { foreach (Media myMediaModule in myMediaModules) { handled = myMediaModule.BackButtonHandle(); } } }
            if (!handled) { if (myNavigationModules is not null) { foreach (Navigation myNavigationModule in myNavigationModules) { handled = myNavigationModule.BackButtonHandle(); } } }
            if (!handled) { if (myApplicationModules is not null) { foreach (Application myApplicationModule in myApplicationModules) { handled = myApplicationModule.BackButtonHandle(); } }}
            if (!handled) { if (myDevicesModules is not null) { foreach (Devices myDevicesModule in myDevicesModules) { handled = myDevicesModule.BackButtonHandle(); } } }
            return handled;
        }
        catch (Exception) { return false; }
    }

    public void TimerSwitchTick()
    {
        try
        {
            if (Activity is not null && myView is not null && VisibleToUser)
            {
                Activity.RunOnUiThread(() =>
                {
                    try
                    {
                        if (myHomeModules is not null) { foreach (Home myHomeModule in myHomeModules) { myHomeModule.TimerSwitchTick(); } }
                        if (myInfoModules is not null) { foreach (Info myInfoModule in myInfoModules) { myInfoModule.TimerSwitchTick(); } }
                        if (myMediaModules is not null) { foreach (Media myMediaModule in myMediaModules) { myMediaModule.TimerSwitchTick(); } }
                        if (myNavigationModules is not null) { foreach (Navigation myNavigationModule in myNavigationModules) { myNavigationModule.TimerSwitchTick(); } }
                        if (myApplicationModules is not null) { foreach (Application myApplicationModule in myApplicationModules) { myApplicationModule.TimerSwitchTick(); } }
                        if (myDevicesModules is not null) { foreach (Devices myDevicesModule in myDevicesModules) { myDevicesModule.TimerSwitchTick(); } }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public void SwitchToFirstModule()
    {
        try
        {
            if (Activity is null || myView is null) return;
            Activity.RunOnUiThread(() =>
            {
                try
                {
                    if (myHomeModules is not null) { foreach (Home myHomeModule in myHomeModules) { myHomeModule.SwitchToFirstModule(); } }
                    if (myInfoModules is not null) { foreach (Info myInfoModule in myInfoModules) { myInfoModule.SwitchToFirstModule(); } }
                    if (myMediaModules is not null) { foreach (Media myMediaModule in myMediaModules) { myMediaModule.SwitchToFirstModule(); } }
                    if (myNavigationModules is not null) { foreach (Navigation myNavigationModule in myNavigationModules) { myNavigationModule.SwitchToFirstModule(); } }
                    if (myApplicationModules is not null) { foreach (Application myApplicationModule in myApplicationModules) { myApplicationModule.SwitchToFirstModule(); } }
                    if (myDevicesModules is not null) { foreach (Devices myDevicesModule in myDevicesModules) { myDevicesModule.SwitchToFirstModule(); } }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public bool SwitchModule(bool reverse = false)
    {
        try
        {
            bool isHandled = false;
            if (Activity is not null && myView is not null && VisibleToUser)
            {
                Activity.RunOnUiThread(() =>
                {
                    try
                    {
                        if (myHomeModules is not null) { foreach (Home myHomeModule in myHomeModules) { isHandled = myHomeModule.SwitchModule(reverse); } }
                        if (myInfoModules is not null) { foreach (Info myInfoModule in myInfoModules) { isHandled = myInfoModule.SwitchModule(reverse); } }
                        if (myMediaModules is not null) { foreach (Media myMediaModule in myMediaModules) { isHandled = myMediaModule.SwitchModule(reverse); } }
                        if (myNavigationModules is not null) { foreach (Navigation myNavigationModule in myNavigationModules) { isHandled = myNavigationModule.SwitchModule(reverse); } }
                        if (myApplicationModules is not null) { foreach (Application myApplicationModule in myApplicationModules) { isHandled = myApplicationModule.SwitchModule(reverse); } }
                        if (myDevicesModules is not null) { foreach (Devices myDevicesModule in myDevicesModules) { isHandled = myDevicesModule.SwitchModule(reverse); } }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            return isHandled;
        }
        catch (Exception) { return false; }
    }
    public bool SwitchRequest(bool reverse = false)
    {
        try
        {
            bool isHandled = false;
            if (Activity is not null && myView is not null && VisibleToUser)
            {
                Activity.RunOnUiThread(() =>
                {
                    try
                    {
                        if (myHomeModules is not null) { foreach (Home myHomeModule in myHomeModules) { isHandled = myHomeModule.SwitchRequest(reverse); } }
                        if (myInfoModules is not null) { foreach (Info myInfoModule in myInfoModules) { isHandled = myInfoModule.SwitchRequest(reverse); } }
                        if (myMediaModules is not null) { foreach (Media myMediaModule in myMediaModules) { isHandled = myMediaModule.SwitchRequest(reverse); } }
                        if (myNavigationModules is not null) { foreach (Navigation myNavigationModule in myNavigationModules) { isHandled = myNavigationModule.SwitchRequest(reverse); } }
                        if (myApplicationModules is not null) { foreach (Application myApplicationModule in myApplicationModules) { isHandled = myApplicationModule.SwitchRequest(reverse); } }
                        if (myDevicesModules is not null) { foreach (Devices myDevicesModule in myDevicesModules) { isHandled = myDevicesModule.SwitchRequest(reverse); } }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            return isHandled;
        }
        catch (Exception) { return false; }
    }

    public void AppsCheckNotifications()
    {
        try
        {
            if (myHomeModules != null) { foreach (Home myHomeModule in myHomeModules) { myHomeModule.AppsCheckNotifications(); } }
            if (myApplicationModules != null) { foreach (Application myApplicationModule in myApplicationModules) { myApplicationModule.AppsCheckNotifications(); } }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public bool ClockIsVisisble()
    {
        try
        {
            if (myHomeModules is not null)
            {
                foreach (Home myHomeModule in myHomeModules) { if (myHomeModule.IsClockVisible()) { return true; } }
            }
            return false;
        }
        catch (Exception) {return false; }
    }}
