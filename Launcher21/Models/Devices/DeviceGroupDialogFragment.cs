using Android.Views;

namespace Launcher21.Models.Devices
{
    public class DeviceGroupDialogFragment : AndroidX.Fragment.App.DialogFragment
    {
        private DeviceMapPoint _point = new();
        private Action<DeviceMapPoint>? _deleteAction;
        private DevicesList? _devicesFragment;

        public DeviceGroupDialogFragment() { }

        public DeviceGroupDialogFragment(DeviceMapPoint point, Action<DeviceMapPoint>? deleteAction)
        {
            _point = point;
            _deleteAction = deleteAction;
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            return inflater.Inflate(Resource.Layout.DevicesOverviewDialog, container, false);
        }

        public override void OnViewCreated(View view, Bundle? savedInstanceState)
        {
            base.OnViewCreated(view, savedInstanceState);

            if (_point == null)
            {
                Dismiss();
                return;
            }

            // Setup Header
            var header = view.FindViewById<AndroidX.ConstraintLayout.Widget.ConstraintLayout>(Resource.Id.constraintLayoutDialogGroupHeader);
            var title = view.FindViewById<TextView>(Resource.Id.textViewDialogGroupTitle);
            var btnDelete = view.FindViewById<ImageButton>(Resource.Id.imageButtonDialogGroupDelete);
            var btnClose = view.FindViewById<ImageButton>(Resource.Id.imageButtonDialogGroupClose);

            // ? Apply header background color
            if (header != null)
            {
                header.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);
            }

            // ? FIX: Use localized group name instead of enum.ToString()
            if (title != null) title.Text = DevicesOverview.GetPointRoomName(_point);

            if (btnClose != null)
            {
                btnClose.Click += (s, e) => Dismiss();
            }

            if (btnDelete != null)
            {
                btnDelete.Click += (s, e) =>
                {
                    _deleteAction?.Invoke(_point);
                    Dismiss();
                };
            }

            // ? Apply AppLayout styling to the entire view
            if (view is ViewGroup viewGroup)
            {
                AppLayout.AppLayoutApply(viewGroup);
            }

            // Without a delete action (e.g. opened from a home tile) there is no map point to remove
            if (btnDelete != null && _deleteAction == null) btnDelete.Visibility = ViewStates.Gone;

            // Init DevicesList Fragment
            // Use the hosting overview's module info so the list reads the same card-size settings
            var parentInfo = (ParentFragment as DevicesOverview)?.ParentPage ?? new ModuleParentPageInfo(0, 0, 0, 0);
            _devicesFragment = new DevicesList(parentInfo, DevicesView.Lights, false, AppLayout.AppModuleFrameStyle.single) 
            {
                GroupFilter = DevicesOverview.GetPointRoomName(_point), // Set filter
                CompactMode = true, // ? NEW: Skip module margins for dialog
                ShowFavoritesFab = true,
                FavoritesFabOnly = true
            };

            ChildFragmentManager.BeginTransaction()
                .Replace(Resource.Id.fragmentContainerDeviceGroup, _devicesFragment)
                .Commit();
        }

        public override void OnStart()
        {
            base.OnStart();
            if (Dialog != null)
            {
                AppLayout.SetPopUpLayout(Dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? AppDimension.PopUpDialogSize.MediumSquare : AppDimension.PopUpDialogSize.Medium);
            }
        }
        
        /// <summary>
        /// Get localized group name for display
        /// </summary>
        private string GetLocalizedGroupName(DeviceGroup group)
        {
            return group switch
            {
                DeviceGroup.None => Resources?.GetString(Resource.String.DeviceGroupNone) ?? "-",
                DeviceGroup.LivingRoom => Resources?.GetString(Resource.String.DeviceGroupLivingRoom) ?? "Wohnzimmer",
                DeviceGroup.Kitchen => Resources?.GetString(Resource.String.DeviceGroupKitchen) ?? "Küche",
                DeviceGroup.DiningRoom => Resources?.GetString(Resource.String.DeviceGroupDiningRoom) ?? "Esszimmer",
                DeviceGroup.Bedroom => Resources?.GetString(Resource.String.DeviceGroupBedroom) ?? "Schlafzimmer",
                DeviceGroup.Bathroom => Resources?.GetString(Resource.String.DeviceGroupBathroom) ?? "Badezimmer",
                DeviceGroup.Bath => Resources?.GetString(Resource.String.DeviceGroupBath) ?? "Bad",
                DeviceGroup.Toilet => Resources?.GetString(Resource.String.DeviceGroupToilet) ?? "WC",
                DeviceGroup.Hallway => Resources?.GetString(Resource.String.DeviceGroupHallway) ?? "Flur",
                DeviceGroup.Stairway => Resources?.GetString(Resource.String.DeviceGroupStairway) ?? "Treppenhaus",
                DeviceGroup.Office => Resources?.GetString(Resource.String.DeviceGroupOffice) ?? "Büro",
                DeviceGroup.Workroom => Resources?.GetString(Resource.String.DeviceGroupWorkroom) ?? "Arbeitszimmer",
                DeviceGroup.Childroom => Resources?.GetString(Resource.String.DeviceGroupChildroom) ?? "Kinderzimmer",
                DeviceGroup.Guestroom => Resources?.GetString(Resource.String.DeviceGroupGuestroom) ?? "Gästezimmer",
                DeviceGroup.Basement => Resources?.GetString(Resource.String.DeviceGroupBasement) ?? "Keller",
                DeviceGroup.Laundry => Resources?.GetString(Resource.String.DeviceGroupLaundry) ?? "Waschküche",
                DeviceGroup.Heating => Resources?.GetString(Resource.String.DeviceGroupHeating) ?? "Heizung",
                DeviceGroup.Storage => Resources?.GetString(Resource.String.DeviceGroupStorage) ?? "Vorratsraum",
                DeviceGroup.Workshop => Resources?.GetString(Resource.String.DeviceGroupWorkshop) ?? "Werkstatt",
                DeviceGroup.Outdoor => Resources?.GetString(Resource.String.DeviceGroupOutdoor) ?? "Außenbereich",
                DeviceGroup.Terrace => Resources?.GetString(Resource.String.DeviceGroupTerrace) ?? "Terrasse",
                DeviceGroup.Garden => Resources?.GetString(Resource.String.DeviceGroupGarden) ?? "Garten",
                DeviceGroup.Conservatory => Resources?.GetString(Resource.String.DeviceGroupConservatory) ?? "Wintergarten",
                DeviceGroup.Garage => Resources?.GetString(Resource.String.DeviceGroupGarage) ?? "Garage",
                DeviceGroup.Carport => Resources?.GetString(Resource.String.DeviceGroupCarport) ?? "Carport",
                DeviceGroup.GardenHouse => Resources?.GetString(Resource.String.DeviceGroupGardenHouse) ?? "Gartenhaus",
                DeviceGroup.Car => Resources?.GetString(Resource.String.DeviceGroupCar) ?? "Auto",
                DeviceGroup.Van => Resources?.GetString(Resource.String.DeviceGroupVan) ?? "Van",
                DeviceGroup.Camper => Resources?.GetString(Resource.String.DeviceGroupCamper) ?? "Camper",
                DeviceGroup.RV => Resources?.GetString(Resource.String.DeviceGroupRV) ?? "Wohnmobil",
                DeviceGroup.Caravan => Resources?.GetString(Resource.String.DeviceGroupCaravan) ?? "Wohnwagen",
                DeviceGroup.Vehicle => Resources?.GetString(Resource.String.DeviceGroupVehicle) ?? "Fahrzeug",
                DeviceGroup.System => Resources?.GetString(Resource.String.DeviceGroupSystem) ?? "System",
                DeviceGroup.Technology => Resources?.GetString(Resource.String.DeviceGroupTechnology) ?? "Technik",
                DeviceGroup.Security => Resources?.GetString(Resource.String.DeviceGroupSecurity) ?? "Sicherheit",
                DeviceGroup.Climate => Resources?.GetString(Resource.String.DeviceGroupClimate) ?? "Klima",
                DeviceGroup.Water => Resources?.GetString(Resource.String.DeviceGroupWater) ?? "Wasser",
                DeviceGroup.Gas => Resources?.GetString(Resource.String.DeviceGroupGas) ?? "Gas",
                DeviceGroup.Electricity => Resources?.GetString(Resource.String.DeviceGroupElectricity) ?? "Strom",
                DeviceGroup.Battery => Resources?.GetString(Resource.String.DeviceGroupBattery) ?? "Batterie",
                DeviceGroup.Solar => Resources?.GetString(Resource.String.DeviceGroupSolar) ?? "Solar",
                DeviceGroup.Light => Resources?.GetString(Resource.String.DeviceGroupLight) ?? "Licht",
                DeviceGroup.Indoor => Resources?.GetString(Resource.String.DeviceGroupIndoor) ?? "Innen",
                DeviceGroup.Outside => Resources?.GetString(Resource.String.DeviceGroupOutside) ?? "Außen",
                DeviceGroup.Other => Resources?.GetString(Resource.String.DeviceGroupOther) ?? "Sonstiges",
                _ => group.ToString()
            };
        }

        private void UpdateFavoritesButton(ImageButton button, bool favoritesMode)
        {
            button.SetImageResource(favoritesMode ? Resource.Drawable.devicefavoriteon : Resource.Drawable.devicefavoriteoff);
            if (AppLayout.AppStyle is not null)
            {
                button.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(
                    favoritesMode ? AppLayout.AppStyle.ColorAccent : AppLayout.AppStyle.ColorText);
            }
        }
        
        /// <summary>
        /// Show selection dialog to add devices to this group
        /// </summary>
        private void ShowAddDeviceSelection()
        {
            try
            {
                if (Activity == null || _point == null) return;
                
                // Get devices NOT in this group
                var availableDevices = DataPoolDevices.GetDevices()
                    .Where(d => d.Group != _point.Group)
                    .OrderBy(d => d.Group)
                    .ThenBy(d => d.Label)
                    .ToList();
                
                if (availableDevices.Count == 0)
                {
                    Toast.MakeText(Activity, Resources?.GetString(Resource.String.AllDevicesAlreadyInGroup) ?? "All devices are already in this group", ToastLength.Short)?.Show();
                    return;
                }
                
                // Build selection list
                var items = new System.Collections.Generic.List<SimpleSelectionBoxItem>();
                int id = 0;
                foreach (var device in availableDevices)
                {
                    string groupInfo = device.Group != DeviceGroup.None 
                        ? $" ({GetLocalizedGroupName(device.Group)})" 
                        : "";
                    
                    string displayName = $"{device.Label}{groupInfo}";
                    items.Add(new SimpleSelectionBoxItem(id++, displayName, device.ID, false));
                }
                
                var selectionBox = new SimpleSelectionBox(
                    Activity,
                    Resources?.GetString(Resource.String.SelectDevicesForThisGroup) ?? "Select devices for this group:",
                    items,
                    AppLayout.AppModeValue.dark,
                    true);
                
                selectionBox.ItemSelected += (_, item) =>
                {
                    try
                    {
                        var device = availableDevices.FirstOrDefault(d => d.ID == item.Key);
                        if (device != null)
                        {
                            device.Group = _point.Group;
                            _ = DataPoolDevices.ForceSave();
                            DataPoolDevices.NotifyItemsBulkUpdated();
                            
                            Toast.MakeText(Activity, string.Format(Resources?.GetString(Resource.String.DeviceAddedToGroup) ?? "{0} added to group", device.Label), ToastLength.Short)?.Show();
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
