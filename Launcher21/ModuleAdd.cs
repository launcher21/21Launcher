using Android.Content.Res;
using Android.Views;

namespace Launcher21
{
    public class ModuleAdd : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler<ModuleAddRequest>? ModuleAddRequest;

        private ModuleParentPageInfo myParentPage = null!;

        private View myView = null!;
        private bool myViewIsDrawn = false;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public ModuleAdd() { myParentPage = new ModuleParentPageInfo(0, 0, 0, 0); }

        public ModuleAdd(ModuleParentPageInfo parentPage)
        {
            try
            {
                myParentPage = parentPage;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                //base.OnCreateView(inflater, container, savedInstanceState);
                myView = inflater.Inflate(Resource.Layout.ModuleAdd, null) ?? throw new InvalidOperationException("Failed to inflate ModuleAdd layout");
                try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.AddGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                Init();

                return myView;
            }
            catch (Exception) { return null; }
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
                if (!myViewIsDrawn)
                {
                    myViewIsDrawn = true;
                    SetLayout();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            try
            {
                base.OnConfigurationChanged(newConfig);

                myViewIsDrawn = false;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void Init()
        {
            try
            {
                var button = myView.FindViewById<ImageButton>(Resource.Id.imageButtonModuleAddPlus);
                if (button is not null)
                {
                button.Click += ButtonAddClick;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void SetLayout()
        {
            try
            {
                ModuleLayout myModuleLayout = new ModuleLayout();
                ModuleMargin myViewInnerMargin = myModuleLayout.GetModuleMargins(myParentPage.PageStyle, myParentPage.PageModuleNum);
                var mainFrame = myView.FindViewById<FrameLayout>(Resource.Id.frameLayoutModuleAddMain);
                if (mainFrame is not null)
                {
                myModuleLayout.SetModuleLayout(mainFrame, AppLayout.AppModuleFrameStyle.single, myViewInnerMargin);
                AppLayout.AppLayoutApply(mainFrame);
                mainFrame.SetBackgroundResource(Resource.Drawable.BackgroundSimpleFrame);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void ButtonAddClick(object? sender, EventArgs args)
        {
            try
            {
                if (Activity is null || Resources is null)
                    return;

                string myModuleType = "";
                string myOption1 = Resources.GetText(Resource.String.ModuleHome);
                string myOption2 = Resources.GetText(Resource.String.ModuleInfo);
                string myOption3 = Resources.GetText(Resource.String.ModuleMedia);
                string myOption4 = Resources.GetText(Resource.String.ModuleNavigation);
                string myOption5 = Resources.GetText(Resource.String.ModuleDevices);
                string myOption6 = Resources.GetText(Resource.String.ModuleApplications);

                string[] myOptions = { myOption1, myOption2, myOption3, myOption4, myOption5, myOption6 };

                Dialogs myDialogs = new Dialogs(Activity);
                string myResult = await myDialogs.SelectionBox(Resources.GetText(Resource.String.ModuleSelectionQuestion), Resources.GetText(Resource.String.Cancel), myOptions) ?? string.Empty;

                if (myResult == myOption1) { myModuleType = "home"; }
                else if (myResult == myOption2) { myModuleType = "info"; }
                else if (myResult == myOption3) { myModuleType = "media"; }
                else if (myResult == myOption4) { myModuleType = "navigation"; }
                else if (myResult == myOption5) { myModuleType = "devices"; }
                else if (myResult == myOption6) { myModuleType = "application"; }

                if (myModuleType != "")
                {
                    ModuleAddRequest?.Invoke(this, new ModuleAddRequest(myParentPage.ModuleID, myModuleType));
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
    public class ModuleAddRequest
    {
        public int ModuleID { get; set; }
        public string ModuleType { get; set; }

        public ModuleAddRequest(int moduleID, string moduleType)
        {
            ModuleID = moduleID;
            ModuleType = moduleType;
        }
    }

}