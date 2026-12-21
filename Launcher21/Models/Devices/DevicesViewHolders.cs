using Android.Views;
using Android.Widget;
using AndroidX.CardView.Widget;
using AndroidX.RecyclerView.Widget;
using Launcher21;
using Launcher21.Models;
using Launcher21.Models.Devices;
using System;

namespace Launcher21.Models.Devices
{
    /// <summary>Small "press" scale effect for round tile buttons (does not consume touch events).</summary>
    public static class PressEffect
    {
        public static void Attach(View? touchView, View? scaleView = null)
        {
            if (touchView is null) return;
            var target = scaleView ?? touchView;
            touchView.Touch += (_, e) =>
            {
                e.Handled = false;
                Animate(target, e.Event?.Action);
            };
        }

        public static void Animate(View target, MotionEventActions? action)
        {
                switch (action)
                {
                    case MotionEventActions.Down:
                        target.Animate()?.Cancel();
                        target.Animate()!.ScaleX(0.85f).ScaleY(0.85f).SetDuration(80).Start();
                        break;
                    case MotionEventActions.Up:
                    case MotionEventActions.Cancel:
                        target.Animate()!.ScaleX(1f).ScaleY(1f).SetDuration(140).Start();
                        break;
                }
        }
    }

    public sealed class DeviceGroupViewHolder : RecyclerView.ViewHolder
    {
        public TextView Name { get; }
        public TextView? Temperature { get; }
        public ImageView Selected { get; }
        public bool IsGroupSelected { get; set; } // Track selection state for toggle
        public NeoCircleView PowerButton { get; }
        public ImageView PowerIcon { get; }
        public ImageView ExpandButton { get; }
        public ImageView StatusIcon { get; }
        public ImageView GroupIcon { get; }
        public NeoCircleView? BrightnessControl { get; }
        public NeoCircleView? ColorControl { get; }
        public NeoCircleView? EffectControl { get; }
        public NeoCircleView? TemperatureControl { get; }
        public CardView GroupCardView { get; }

        public bool IsOn { get; set; } // Track state
        public bool IsStyled { get; set; } // AppLayoutApply already applied
        public int StyledForMode { get; set; } = -1; // mode index when style was last applied

        public DeviceGroupViewHolder(View itemView, Action<int> expandListener, Action<int, bool> selectedListener, Action<int, bool> powerListener, Action<int>? brightnessListener = null, Action<int>? colorListener = null, Action<int>? effectListener = null, Action<int>? temperatureListener = null) : base(itemView)
        {
            GroupCardView = itemView.FindViewById<CardView>(Resource.Id.cardViewDevicesGroupHeader)!;
            Name = itemView.FindViewById<TextView>(Resource.Id.textViewDevicesGroupName)!;
            Temperature = itemView.FindViewById<TextView>(Resource.Id.textViewDevicesGroupTemperature);
            Selected = itemView.FindViewById<ImageView>(Resource.Id.imageViewDevicesGroupSelected)!;
            
            PowerButton = itemView.FindViewById<NeoCircleView>(Resource.Id.circleButtonDevicesGroupPower)!;
            PowerIcon = itemView.FindViewById<ImageView>(Resource.Id.imageViewDevicesGroupPower)!;
            
            ExpandButton = itemView.FindViewById<ImageView>(Resource.Id.imageViewDevicesGroupExpand)!;
            StatusIcon = itemView.FindViewById<ImageView>(Resource.Id.imageViewDevicesGroupStatus)!;
            GroupIcon = itemView.FindViewById<ImageView>(Resource.Id.imageViewDevicesGroupIcon)!;
            TemperatureControl = itemView.FindViewById<NeoCircleView>(Resource.Id.circleButtonDevicesGroupTemperature);
            if (TemperatureControl != null)
            {
                TemperatureControl.Click += (_, _) =>
                {
                    if (BindingAdapterPosition != RecyclerView.NoPosition)
                        temperatureListener?.Invoke(BindingAdapterPosition);
                };
            }
            EffectControl = itemView.FindViewById<NeoCircleView>(Resource.Id.circleButtonDevicesGroupEffect);
            if (EffectControl != null)
            {
                EffectControl.Click += (_, _) =>
                {
                    if (BindingAdapterPosition != RecyclerView.NoPosition)
                        effectListener?.Invoke(BindingAdapterPosition);
                };
            }
            ColorControl = itemView.FindViewById<NeoCircleView>(Resource.Id.circleButtonDevicesGroupColor);
            if (ColorControl != null)
            {
                ColorControl.Click += (_, _) =>
                {
                    if (BindingAdapterPosition != RecyclerView.NoPosition)
                        colorListener?.Invoke(BindingAdapterPosition);
                };
            }
            BrightnessControl = itemView.FindViewById<NeoCircleView>(Resource.Id.circleButtonDevicesGroupBrightness);
            if (BrightnessControl != null)
            {
                BrightnessControl.Click += (_, _) =>
                {
                    if (BindingAdapterPosition != RecyclerView.NoPosition)
                        brightnessListener?.Invoke(BindingAdapterPosition);
                };
            }

            // Bind click to the whole row AND explicitly the ExpandButton if needed, though expandListener usually on itemView handles it
            PressEffect.Attach(PowerButton);
            PressEffect.Attach(BrightnessControl);
            PressEffect.Attach(ColorControl);
            PressEffect.Attach(EffectControl);
            PressEffect.Attach(TemperatureControl);
            // However, since we set ExpandButton as not clickable in XML, itemView click should capture it.
             itemView.Click += (_, _) => 
            {
                if (BindingAdapterPosition != RecyclerView.NoPosition)
                    expandListener(BindingAdapterPosition);
            };
            
            Selected.Click += (_, _) => 
            {
                if (BindingAdapterPosition != RecyclerView.NoPosition)
                {
                    IsGroupSelected = !IsGroupSelected;
                    selectedListener(BindingAdapterPosition, IsGroupSelected);
                }
            };

            PowerButton.Click += (sender, _) => 
            {
                if (BindingAdapterPosition != RecyclerView.NoPosition)
                {
                     // Update local state for toggle logic
                     IsOn = !IsOn;

                     // Provide immediate visual feedback based on new state
                     PowerButton.Selected = IsOn;
                     if (AppLayout.AppStyle != null)
                     {
                          AppLayout.SetNeoShapeStyle(PowerButton, AppLayout.AppStyle.CardColorBackground);
                     }
                    
                    powerListener(BindingAdapterPosition, IsOn);
                }
            };
        }
    }

    public sealed class DeviceViewHolder : RecyclerView.ViewHolder
    {
        public FrameLayout DeviceCardView { get; }
        public NeoRectView DeviceShape { get; }
        public ImageView Selected { get; }
        public bool IsSelected { get; set; } // Track selection state for toggle
        // ? NEW: Status Icon
        public ImageView? StatusIcon { get; } // START NEW
        public ImageView Symbol { get; }
        public NeoCircleView? SymbolButton { get; }
        public GeofenceRadarView? Radar { get; private set; } // inflated on demand (EnsureRadar)
        public SolarFlowView? SolarFlow { get; private set; } // inflated on demand (EnsureSolarFlow)
        public EnergyFlowView? EnergyFlow { get; private set; } // inflated on demand (EnsureEnergyFlow)
        public ConsumptionView? Consumption { get; private set; } // inflated on demand (EnsureConsumption)
        public View? ContentLayout { get; }
        public List<(View View, ViewStates State)>? SolarHiddenViews { get; set; } // normal content hidden in solar mode
        public NeoCircleView? GeofenceModeCircle { get; private set; } // inflated on demand (EnsureGeofenceMode)
        public ImageButton? GeofenceModeButton { get; private set; }
        public TextView? SymbolValue { get; }
        public TextView Label { get; }
        public NeoCircleView? BrightnessContainer { get; }
        public ImageButton? BrightnessButton { get; }
        public ImageButton? EffectButton { get; }
        public NeoCircleView? EffectCircle { get; }
        public ImageButton FavoriteButton { get; }
        public NeoCircleView PowerButton { get; }
        public ImageView PowerIcon { get; }
        public TextView Value { get; }
        internal CameraTileSnapshot? CameraSnapshot { get; }
        public bool CameraChromeHidden { get; set; } // icon/name hidden behind the camera snapshot
        public bool WholeTileClick { get; set; } // taps in the button row also count as tile tap (camera tiles have no button row)
        
        public bool IsOn { get; set; } // Track state for toggle
        public bool PowerOpensLeftAction { get; set; } // Center button acts as the left (e.g. temperature) button
        public bool PowerDeletes { get; set; } // Device no longer exists at its source: center button deletes it
        public bool IsStyled { get; set; } // AppLayoutApply already applied
        public int StyledForMode { get; set; } = -1; // mode index when style was last applied

        // Last animated state (TileAnimator detects transitions on the same device)
        public string? AnimDeviceId { get; set; }
        public bool AnimOn { get; set; }
        public bool AnimWarning { get; set; }
        public int AnimCoverPos { get; set; }
        public bool AnimSensorActive { get; set; }

        // Set by the adapter while the hosting page is hidden: bind paths must not (re)start infinite animations
        public bool AnimationsPaused { get; set; }

        // Sensor Badges
        public SensorBadgesView? SensorsContainer { get; }
        public List<SensorItem>? OverflowSensors { get; set; } // badges hidden behind the "..." badge

        private readonly View _itemView;
        private readonly Action<int> _effectButtonListener;

        private T? InflateStub<T>(int stubId) where T : View =>
            _itemView.FindViewById<ViewStub>(stubId)?.Inflate() as T;

        public GeofenceRadarView? EnsureRadar() =>
            Radar ??= InflateStub<GeofenceRadarView>(Resource.Id.stubDeviceGeofenceRadar);

        public SolarFlowView? EnsureSolarFlow() =>
            SolarFlow ??= InflateStub<SolarFlowView>(Resource.Id.stubDeviceSolarFlow);

        public EnergyFlowView? EnsureEnergyFlow() =>
            EnergyFlow ??= InflateStub<EnergyFlowView>(Resource.Id.stubDeviceEnergyFlow);

        public ConsumptionView? EnsureConsumption() =>
            Consumption ??= InflateStub<ConsumptionView>(Resource.Id.stubDeviceConsumption);

        public NeoCircleView? EnsureGeofenceMode()
        {
            if (GeofenceModeCircle is not null) return GeofenceModeCircle;
            GeofenceModeCircle = InflateStub<NeoCircleView>(Resource.Id.stubDeviceGeofenceMode);
            if (GeofenceModeCircle is null) return null;
            GeofenceModeButton = GeofenceModeCircle.FindViewById<ImageButton>(Resource.Id.imageButtonDeviceGeofenceMode);
            GeofenceModeButton?.Click += (_, _) =>
            {
                if (BindingAdapterPosition != RecyclerView.NoPosition)
                    _effectButtonListener(BindingAdapterPosition);
            };
            PressEffect.Attach(GeofenceModeButton, GeofenceModeCircle);
            AppLayout.AppLayoutApply(GeofenceModeCircle);
            return GeofenceModeCircle;
        }

        public DeviceViewHolder(View itemView, Action<int> clickListener, Action<int, bool> onOffListener, 
            Action<int> brightnessButtonListener,
            Action<int> effectButtonListener,
            Action<int, bool> selectedListener, Action<ImageButton, int> favoriteListener,
            Action<int> labelClickListener) : base(itemView)
        {
            _itemView = itemView;
            _effectButtonListener = effectButtonListener;
            DeviceCardView = itemView.FindViewById<FrameLayout>(Resource.Id.cardViewDevice)!;
            DeviceShape = itemView.FindViewById<NeoRectView>(Resource.Id.neoRectDevice)!;
            Selected = itemView.FindViewById<ImageView>(Resource.Id.imageViewDeviceSelected)!;
            StatusIcon = itemView.FindViewById<ImageView>(Resource.Id.imageViewDeviceStatus); // START NEW
            Symbol = itemView.FindViewById<ImageView>(Resource.Id.imageViewDeviceIcon)!;
            SymbolButton = itemView.FindViewById<NeoCircleView>(Resource.Id.circleButtonDeviceIcon);
            SymbolValue = itemView.FindViewById<TextView>(Resource.Id.textViewDeviceSymbolValue);
            Label = itemView.FindViewById<TextView>(Resource.Id.textViewDeviceLabel)!;
            BrightnessContainer = itemView.FindViewById<NeoCircleView>(Resource.Id.circleButtonDeviceBrightness);
            BrightnessButton = itemView.FindViewById<ImageButton>(Resource.Id.imageButtonDeviceBrightness);

            // Using correct type and ID
            PowerButton = itemView.FindViewById<NeoCircleView>(Resource.Id.circleButtonDevicePower)!;
            PowerIcon = itemView.FindViewById<ImageView>(Resource.Id.imageViewDevicePower)!;

            FavoriteButton = itemView.FindViewById<ImageButton>(Resource.Id.imageButtonDeviceFavorite)!;
            // ? NEW
            Value = itemView.FindViewById<TextView>(Resource.Id.textViewDeviceValue)!;
            if (itemView.FindViewById<ImageView>(Resource.Id.imageViewCameraSnapshot) is { } snapshotView)
                CameraSnapshot = new CameraTileSnapshot(snapshotView);

            // Sensor Badges (max 4)
            SensorsContainer = itemView.FindViewById<SensorBadgesView>(Resource.Id.linearLayoutDeviceSensors);
            if (SensorsContainer is not null)
            {
                SensorsContainer.OverflowClick += (view, rect) =>
                {
                    if (OverflowSensors is { Count: > 0 } hidden)
                        DeviceAlbumAdapter.ShowSensorOverflowPopup(view, hidden, (int)rect.Left, (int)rect.Bottom - view.Height);
                };
            }

            BrightnessButton?.Click += (_, _) =>
            {
                if (BindingAdapterPosition != RecyclerView.NoPosition)
                    brightnessButtonListener(BindingAdapterPosition);
            };
            EffectButton = itemView.FindViewById<ImageButton>(Resource.Id.imageButtonDeviceEffect);
            EffectCircle = itemView.FindViewById<NeoCircleView>(Resource.Id.circleButtonDeviceEffect);
            EffectButton?.Click += (_, _) =>
            {
                if (BindingAdapterPosition != RecyclerView.NoPosition)
                    effectButtonListener(BindingAdapterPosition);
            };
            ContentLayout = itemView.FindViewById(Resource.Id.constraintDeviceContent);

            Selected.Click += (sender, _) => 
            {
                if (BindingAdapterPosition != RecyclerView.NoPosition)
                {
                    IsSelected = !IsSelected;
                    selectedListener(BindingAdapterPosition, IsSelected);
                }
            };

            PressEffect.Attach(BrightnessButton, BrightnessContainer);
            PressEffect.Attach(EffectButton, EffectCircle);

            PowerButton.Touch += (sender, args) =>
            {
                 PressEffect.Animate(PowerButton, args.Event?.Action);
                 if (args.Event?.Action == MotionEventActions.Up)
                 {
                      if (BindingAdapterPosition != RecyclerView.NoPosition && PowerDeletes)
                      {
                           onOffListener(BindingAdapterPosition, IsOn);
                      }
                      else if (BindingAdapterPosition != RecyclerView.NoPosition && PowerOpensLeftAction)
                      {
                           brightnessButtonListener(BindingAdapterPosition);
                      }
                      else if (BindingAdapterPosition != RecyclerView.NoPosition)
                      {
                           // Update local state for toggle logic
                           IsOn = !IsOn;
                           
                           // Provide immediate visual feedback by toggling Selected and reapplying style
                           PowerButton.Selected = IsOn;
                           if (AppLayout.AppStyle != null)
                           {
                                AppLayout.SetNeoShapeStyle(PowerButton, AppLayout.AppStyle.CardColorBackground);
                           }
                           
                           // Toggle action based on stored state
                           onOffListener(BindingAdapterPosition, IsOn);
                      }
                 }
            };

            if (SymbolButton is not null)
            {
                SymbolButton.Click += (_, _) =>
                {
                    if (BindingAdapterPosition != RecyclerView.NoPosition)
                        clickListener(BindingAdapterPosition);
                };
            }

            FavoriteButton.Click += (_, _) => 
            {
                if (BindingAdapterPosition != RecyclerView.NoPosition)
                    favoriteListener(FavoriteButton, BindingAdapterPosition);
            };

            Label.Click += (_, _) => 
            {
                if (BindingAdapterPosition != RecyclerView.NoPosition)
                    labelClickListener(BindingAdapterPosition);
            };

            // Only the upper rows open the settings; taps in the button row (below guidePower) are ignored
            var powerGuide = itemView.FindViewById<View>(Resource.Id.guidePower);
            float lastTouchRawY = 0;
            DeviceCardView.Touch += (_, args) =>
            {
                if (args.Event?.Action == MotionEventActions.Down)
                    lastTouchRawY = args.Event.RawY;
                TileAnimator.PressTile(DeviceCardView, args.Event?.Action);
                args.Handled = false;
            };

            DeviceCardView.Click += (_, _) =>
            {
                if (BindingAdapterPosition == RecyclerView.NoPosition)
                    return;
                if (powerGuide is not null && !WholeTileClick)
                {
                    int[] loc = new int[2];
                    powerGuide.GetLocationOnScreen(loc);
                    if (lastTouchRawY >= loc[1])
                        return;
                }
                labelClickListener(BindingAdapterPosition);
            };
        }
    }
}
