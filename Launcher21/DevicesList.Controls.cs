using Android.Views;

namespace Launcher21
{
    public partial class DevicesList
    {
        private void InitDeviceControl()
        {
            try
            {
                // Detach potential existing handlers first to avoid duplicates
                DetachControlHandlers();

                UpdateControllerButtonSizes();
                
                // Attach functional handlers
                BindTouch(Resource.Id.circleButtonDeviceControllerSelect, ButtonSelectAllClick);
                BindTouch(Resource.Id.rectButtonDeviceControllerColor, ButtonColorOrCTClick);
                BindTouch(Resource.Id.rectButtonDeviceControllerEffect, ButtonEffectsClick);
                BindTouch(Resource.Id.rectButtonDeviceControllerPresets, ButtonPresetsClick);
                BindTouch(Resource.Id.rectButtonDeviceControllerPresetsSwitch, ButtonPresetsClick);
                BindTouch(Resource.Id.circleButtonDeviceControllerPower, ButtonPowerClick);

                // Attach visual feedback handlers (NeoButtonTouchEvent)
                BindTouch(Resource.Id.circleButtonDeviceControllerSelect, NeoButtonTouchEvent);
                BindTouch(Resource.Id.rectButtonDeviceControllerColor, NeoButtonTouchEvent);
                BindTouch(Resource.Id.rectButtonDeviceControllerEffect, NeoButtonTouchEvent);
                BindTouch(Resource.Id.rectButtonDeviceControllerPresets, NeoButtonTouchEvent);
                BindTouch(Resource.Id.rectButtonDeviceControllerPresetsSwitch, NeoButtonTouchEvent);
                BindTouch(Resource.Id.circleButtonDeviceControllerPower, NeoButtonTouchEvent);
                BindTouch(Resource.Id.circleButtonDeviceControllerSliderToggle, NeoButtonTouchEvent);

                // Initialize Brightness Controls with TRV-like styling
                SeekBar? mySeekBar = myView?.FindViewById<SeekBar>(Resource.Id.seekBarDevicesControllerBrightness);
                if (mySeekBar != null)
                {
                    mySeekBar.Tag = "nostyle";

                    mySeekBar.Touch -= SeekBrightnessTouch;
                    mySeekBar.Touch += SeekBrightnessTouch;

                    mySeekBar.ProgressChanged -= SeekBrightnessProgressChanged;
                    mySeekBar.ProgressChanged += SeekBrightnessProgressChanged;


                    // Apply brightness-style to the SeekBar (similar to TRV style)
                    if (mySeekBar.Context != null)
                    {
                        mySeekBar.ProgressDrawable = AndroidX.Core.Content.ContextCompat.GetDrawable(
                            mySeekBar.Context, Resource.Drawable.seekbar_brightness_progress);

                        // Create initial thumb with brightness color - size based on actual SeekBar height
                        int initialBrightness = mySeekBar.Progress;
                        var thumbColor = GetBrightnessColor(initialBrightness, 1, 254);
                        var thumbDrawable = CreateBrightnessThumb(mySeekBar.Context, thumbColor);
                        if (thumbDrawable != null)
                        {
                            mySeekBar.SetThumb(thumbDrawable);
                        }

                        // Override ThumbOffset to 0 and force recalculation so the thumb stays within the bar
                        mySeekBar.ThumbOffset = 0;
                        mySeekBar.ThumbTintList = null;
                        ForceSeekBarThumbRecalculation(mySeekBar, initialBrightness);

                        // Defer thumb re-draw if height is 0 (view not yet laid out)
                        if (mySeekBar.Height == 0)
                        {
                            mySeekBar.Post(() =>
                            {
                                try
                                {
                                    if (mySeekBar.Height > 0 && mySeekBar.Context != null)
                                    {
                                        int progress = mySeekBar.Progress;
                                        var color = GetBrightnessColor(progress, 1, 254);
                                        var drawable = CreateBrightnessThumb(mySeekBar.Context, color);
                                        if (drawable != null)
                                        {
                                            mySeekBar.SetThumb(drawable);
                                            mySeekBar.ThumbOffset = 0;
                                            mySeekBar.ThumbTintList = null;
                                            ForceSeekBarThumbRecalculation(mySeekBar, progress);
                                        }
                                    }
                                }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            });
                        }
                    }
                }

                // Initialize TRV temperature SeekBar
                SeekBar? trvSeekBar = myView!.FindViewById<SeekBar>(Resource.Id.seekBarDeviceControllerTRV);
                if (trvSeekBar != null)
                {
                    trvSeekBar.Tag = "nostyle";

                    trvSeekBar.Touch -= SeekTRVTemperatureTouch;
                    trvSeekBar.Touch += SeekTRVTemperatureTouch;

                    trvSeekBar.ProgressChanged -= SeekTRVTemperatureChanged;
                    trvSeekBar.ProgressChanged += SeekTRVTemperatureChanged;
                    
                    // Apply TRV-style to the SeekBar (same as DeviceCards)
                    if (trvSeekBar.Context != null)
                    {
                        trvSeekBar.ProgressDrawable = AndroidX.Core.Content.ContextCompat.GetDrawable(
                            trvSeekBar.Context, Resource.Drawable.seekbar_trv_progress);

                        // Create initial thumb with temperature color
                        int initialTemp = trvSeekBar.Progress;
                        var thumbColor = GetTemperatureColor(initialTemp, 0, 30);
                        var thumbDrawable = CreateTemperatureThumb(trvSeekBar.Context, thumbColor);
                        if (thumbDrawable != null)
                        {
                            trvSeekBar.SetThumb(thumbDrawable);
                        }

                        trvSeekBar.ThumbOffset = 0;
                        trvSeekBar.ThumbTintList = null;
                        ForceSeekBarThumbRecalculation(trvSeekBar, initialTemp);
                    }
                }

                InitSwitchPresetButtons();

                if (mySeekBar != null && myView.FindViewById<FrameLayout>(Resource.Id.linearLayoutDevicesControllerBrightness) is { } brightFrame)
                    Launcher21.Helpers.SeekBarStepper.AttachHorizontal(brightFrame, mySeekBar, Launcher21.Helpers.SeekBarStepper.FivePercent, v =>
                    {
                        if (!CanApplyStep()) return;
                        myDataAdapter.SetBrightnessForSelected((byte)Math.Clamp(v, 1, 254), myDataAdapter.GetFavoritesMode());
                    });
                if (trvSeekBar != null && myView.FindViewById<FrameLayout>(Resource.Id.linearLayoutDeviceControllerTRV) is { } trvFrame)
                    Launcher21.Helpers.SeekBarStepper.AttachHorizontal(trvFrame, trvSeekBar, 1, v =>
                    {
                        if (!CanApplyStep()) return;
                        SetTRVTemperatureForSelected(v);
                    });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private bool CanApplyStep()
        {
            bool isFiltered = !string.IsNullOrEmpty(GroupFilter);
            if (isFiltered && !myDataAdapter.GetPageDevices().Exists(x => x.IsSelected))
            {
                ShowSelectDeviceHint();
                return false;
            }
            return true;
        }

        /// <summary>
        /// Applies computed button sizes to the controller buttons.
        /// </summary>
        private void UpdateControllerButtonSizes()
        {
            try
            {
                int btnSize = AppLayout.AppStyle?.ControllerButtonMaxSize ?? 0;
                if (btnSize <= 0) return;

                var selectBtn = myView?.FindViewById<View>(Resource.Id.circleButtonDeviceControllerSelect);
                var powerBtn = myView?.FindViewById<View>(Resource.Id.circleButtonDeviceControllerPower);

                int controllerWidth = AppLayout.AppSize?.Width ?? 0;
                bool isLandscape = AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape;

                // Side areas: landscape 4/22 of width (spaces visible), portrait 4/20 (spaces gone).
                // Buttons must never exceed their area, otherwise they overlap the center buttons.
                int sideAreaWidth = controllerWidth > 0 ? controllerWidth * 4 / (isLandscape ? 22 : 20) : 0;
                int maxSingleBtnSize = sideAreaWidth > 0 ? (int)(sideAreaWidth * 0.95) : btnSize;
                int sideBtnSize = Math.Min(btnSize, maxSingleBtnSize);

                int selectBtnSize = sideBtnSize;

                if (selectBtn?.LayoutParameters is { } selLp) { selLp.Height = selectBtnSize; selLp.Width = selectBtnSize; selectBtn.LayoutParameters = selLp; }
                if (powerBtn?.LayoutParameters is { } pwrLp) { pwrLp.Height = sideBtnSize; pwrLp.Width = sideBtnSize; powerBtn.LayoutParameters = pwrLp; }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void DetachControlHandlers()
        {
             UnbindTouch(Resource.Id.circleButtonDeviceControllerSelect, ButtonSelectAllClick);
             UnbindTouch(Resource.Id.rectButtonDeviceControllerColor, ButtonColorOrCTClick);
             UnbindTouch(Resource.Id.rectButtonDeviceControllerEffect, ButtonEffectsClick);
             UnbindTouch(Resource.Id.rectButtonDeviceControllerPresets, ButtonPresetsClick);
             UnbindTouch(Resource.Id.rectButtonDeviceControllerPresetsSwitch, ButtonPresetsClick);
             UnbindTouch(Resource.Id.circleButtonDeviceControllerPower, ButtonPowerClick);

             UnbindTouch(Resource.Id.circleButtonDeviceControllerSelect, NeoButtonTouchEvent);
             UnbindTouch(Resource.Id.rectButtonDeviceControllerColor, NeoButtonTouchEvent);
             UnbindTouch(Resource.Id.rectButtonDeviceControllerEffect, NeoButtonTouchEvent);
             UnbindTouch(Resource.Id.rectButtonDeviceControllerPresets, NeoButtonTouchEvent);
             UnbindTouch(Resource.Id.rectButtonDeviceControllerPresetsSwitch, NeoButtonTouchEvent);
             UnbindTouch(Resource.Id.circleButtonDeviceControllerPower, NeoButtonTouchEvent);
             UnbindTouch(Resource.Id.circleButtonDeviceControllerSliderToggle, NeoButtonTouchEvent);
             
             UnbindTouch(Resource.Id.rectButtonDeviceControllerSwitchPreset1, NeoButtonTouchEvent);
             UnbindTouch(Resource.Id.rectButtonDeviceControllerSwitchPreset2, NeoButtonTouchEvent);
             UnbindTouch(Resource.Id.rectButtonDeviceControllerSwitchPreset3, NeoButtonTouchEvent);
             
             DetachSwitchPresetHandlers();
        }

        private void BindTouch(int resourceId, EventHandler<View.TouchEventArgs> handler)
        {
            var view = myView.FindViewById<View>(resourceId);
            if (view != null) view.Touch += handler;
        }

        private void UnbindTouch(int resourceId, EventHandler<View.TouchEventArgs> handler)
        {
            var view = myView.FindViewById<View>(resourceId);
            if (view != null) view.Touch -= handler;
        }
    }
}
