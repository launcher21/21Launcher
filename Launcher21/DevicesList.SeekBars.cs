using Android.Views;
using Launcher21.Models.Devices;

namespace Launcher21
{
    public partial class DevicesList
    {
        private void SeekBrightnessTouch(object? sender, View.TouchEventArgs args)
        {
            try
            {
                if (args.Event!.Action == MotionEventActions.Down)
                {
                    _isDraggingBrightness = true;
                    DataPoolDevices.UserIsInteracting = true;
                    DisableViewPager?.Invoke(this, 1);

                    if (sender is View view)
                    {
                        view.Parent?.RequestDisallowInterceptTouchEvent(true);
                    }
                    
                    args.Handled = false;
                }
                else if (args.Event.Action == MotionEventActions.Up)
                {
                    _isDraggingBrightness = false;
                    DataPoolDevices.UserIsInteracting = false;

                    if (sender is View view)
                    {
                        view.Parent?.RequestDisallowInterceptTouchEvent(false);
                    }

                    // Check if any device is selected in filtered mode
                    var visible = myDataAdapter.GetPageDevices();
                    bool isFiltered = !string.IsNullOrEmpty(GroupFilter);
                    if (isFiltered && !visible.Exists(x => x.IsSelected))
                    {
                        ShowSelectDeviceHint();
                        args.Handled = true;
                        return;
                    }

                    SeekBar mySeekBar = (SeekBar)sender!;
                    // Brightness uses range 1-254 (Hue standard, WLED compatible)
                    byte brightness = (byte)System.Math.Clamp(mySeekBar.Progress, 1, 254);
                    myDataAdapter.SetBrightnessForSelected(brightness, myDataAdapter.GetFavoritesMode());
                    args.Handled = true;
                }
                else if (args.Event.Action == MotionEventActions.Cancel)
                {
                    _isDraggingBrightness = false;
                    DataPoolDevices.UserIsInteracting = false;

                    if (sender is View view)
                    {
                        view.Parent?.RequestDisallowInterceptTouchEvent(false);
                    }
                    
                    args.Handled = false;
                }
                else if (args.Event.Action == MotionEventActions.Move)
                {
                    if (sender is View view)
                    {
                        view.Parent?.RequestDisallowInterceptTouchEvent(true);
                    }
                    args.Handled = false;
                }
                else
                {
                    args.Handled = false;
                }
            }
            catch (Exception)
            {
                _isDraggingBrightness = false; // Safety reset
                DataPoolDevices.UserIsInteracting = false; // Safety reset
            }
        }

        /// <summary>
        /// Update brightness thumb color while dragging.
        /// </summary>
        private void SeekBrightnessProgressChanged(object? sender, SeekBar.ProgressChangedEventArgs args)
        {
            if (_isRecalculatingThumbPosition) return;
            try
            {
                // Update thumb color based on brightness - size based on actual SeekBar height
                if (sender is SeekBar seekBar && seekBar.Context != null)
                {
                    var thumbColor = GetBrightnessColor(args.Progress, 1, 254);
                    var thumbDrawable = CreateBrightnessThumb(seekBar.Context, thumbColor);
                    if (thumbDrawable != null)
                    {
                        seekBar.SetThumb(thumbDrawable);
                        seekBar.ThumbTintList = null;
                        seekBar.ThumbOffset = 0;
                        ForceSeekBarThumbRecalculation(seekBar, args.Progress);
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Gets a color for the brightness value (dark gray to yellow/white).
        /// </summary>
        internal static Android.Graphics.Color GetBrightnessColor(int value, int min, int max)
        {
            float ratio = (float)(value - min) / (max - min);
            ratio = System.Math.Clamp(ratio, 0f, 1f);

            // Interpolate from dark gray (#1A1A1A) to yellow (#FFEB3B) based on brightness
            // Range: 1-254 (Hue standard)
            int r = (int)(0x1A + ratio * (0xFF - 0x1A));
            int g = (int)(0x1A + ratio * (0xEB - 0x1A));
            int b = (int)(0x1A + ratio * (0x3B - 0x1A));

            return new Android.Graphics.Color(r, g, b);
        }
        
        /// <summary>
        /// Creates a circular thumb drawable for brightness with specified fill color and dynamic border.
        /// Thumb size automatically matches the SeekBar track height.
        /// Uses InsetDrawable to prevent clipping at min/max positions.
        /// Uses LayerDrawable instead of Bitmap to prevent disposal issues.
        /// </summary>
        /// <param name="context">Android context for resource access</param>
        /// <param name="fillColor">The fill color for the thumb</param>
        internal static Android.Graphics.Drawables.Drawable? CreateBrightnessThumb(Android.Content.Context context, Android.Graphics.Color fillColor)
        {
            if (context?.Resources == null) return null;

            int borderWidthPx = (int)Android.Util.TypedValue.ApplyDimension(
                Android.Util.ComplexUnitType.Dip, 2, context.Resources.DisplayMetrics);

            int sizeDp = 20;
            int actualThumbSize = (int)Android.Util.TypedValue.ApplyDimension(
                Android.Util.ComplexUnitType.Dip, sizeDp, context.Resources.DisplayMetrics);

            // Constant white border (same as the temperature thumb) so the visible size never changes with brightness;
            // a thin dark outline keeps it visible on the light end of the track
            var borderCircle = new Android.Graphics.Drawables.GradientDrawable();
            borderCircle.SetShape(Android.Graphics.Drawables.ShapeType.Oval);
            borderCircle.SetColor(Android.Graphics.Color.White);
            borderCircle.SetStroke(Math.Max(1, borderWidthPx / 2), Android.Graphics.Color.Argb(110, 0, 0, 0));
            borderCircle.SetSize(actualThumbSize, actualThumbSize);

            var innerCircle = new Android.Graphics.Drawables.GradientDrawable();
            innerCircle.SetShape(Android.Graphics.Drawables.ShapeType.Oval);
            innerCircle.SetColor(fillColor);
            innerCircle.SetSize(actualThumbSize - borderWidthPx * 2, actualThumbSize - borderWidthPx * 2);

            var layerDrawable = new Android.Graphics.Drawables.LayerDrawable([borderCircle, innerCircle]);
            layerDrawable.SetLayerInset(1, borderWidthPx, borderWidthPx, borderWidthPx, borderWidthPx);

            return layerDrawable.Mutate();
        }

        /// <summary>
        /// Forces the SeekBar to recalculate thumb position with the current ThumbOffset.
        /// Android's SetThumb() internally calculates thumb bounds using ThumbOffset = intrinsicWidth/2,
        /// but we override ThumbOffset to 0. The bounds are not automatically recalculated.
        /// Toggling progress forces onProgressRefresh ? setThumbPos with the correct ThumbOffset.
        /// Uses a guard flag to prevent recursive ProgressChanged calls.
        /// </summary>
        private void ForceSeekBarThumbRecalculation(SeekBar seekBar, int targetProgress)
        {
            _isRecalculatingThumbPosition = true;
            try
            {
                if (seekBar.Progress == targetProgress)
                {
                    seekBar.Progress = targetProgress > seekBar.Min
                        ? targetProgress - 1
                        : targetProgress + 1;
                }
                seekBar.Progress = targetProgress;
            }
            finally
            {
                _isRecalculatingThumbPosition = false;
            }
        }

        /// <summary>
        /// Handle TRV temperature SeekBar touch events.
        /// </summary>
        private void SeekTRVTemperatureTouch(object? sender, View.TouchEventArgs args)
        {
            try
            {
                if (args.Event?.Action == MotionEventActions.Down)
                {
                    _isDraggingTRVTemperature = true;
                    DataPoolDevices.UserIsInteracting = true;
                    DisableViewPager?.Invoke(this, 1);

                    if (sender is View view)
                    {
                        view.Parent?.RequestDisallowInterceptTouchEvent(true);
                    }
                    
                    args.Handled = false;
                }
                else if (args.Event?.Action == MotionEventActions.Up)
                {
                    _isDraggingTRVTemperature = false;
                    DataPoolDevices.UserIsInteracting = false;

                    if (sender is View view)
                    {
                        view.Parent?.RequestDisallowInterceptTouchEvent(false);
                    }

                    // Check if any device is selected in filtered mode
                    var visible = myDataAdapter.GetPageDevices();
                    bool isFiltered = !string.IsNullOrEmpty(GroupFilter);
                    if (isFiltered && !visible.Exists(x => x.IsSelected))
                    {
                        ShowSelectDeviceHint();
                        args.Handled = true;
                        return;
                    }

                    if (sender is SeekBar seekBar)
                    {
                        float targetTemp = seekBar.Progress;
                        SetTRVTemperatureForSelected(targetTemp);
                    }
                    args.Handled = true;
                }
                else if (args.Event?.Action == MotionEventActions.Cancel)
                {
                    _isDraggingTRVTemperature = false;
                    DataPoolDevices.UserIsInteracting = false;

                    if (sender is View view)
                    {
                        view.Parent?.RequestDisallowInterceptTouchEvent(false);
                    }
                    
                    args.Handled = false;
                }
                else if (args.Event?.Action == MotionEventActions.Move)
                {
                    if (sender is View view)
                    {
                        view.Parent?.RequestDisallowInterceptTouchEvent(true);
                    }
                    args.Handled = false;
                }
                else
                {
                    args.Handled = false;
                }
            }
            catch (Exception)
            {
                _isDraggingTRVTemperature = false; // Safety reset
                DataPoolDevices.UserIsInteracting = false; // Safety reset
            }
        }

        /// <summary>
        /// Updates temperature display and thumb color while dragging.
        /// </summary>
        private void SeekTRVTemperatureChanged(object? sender, SeekBar.ProgressChangedEventArgs args)
        {
            if (_isRecalculatingThumbPosition) return;
            try
            {
                if (myView != null)
                {
                    // Update temperature text overlay
                    var textView = myView.FindViewById<TextView>(Resource.Id.textViewDeviceControllerTRVTemp);
                    if (textView != null)
                    {
                        textView.Text = $"{UnitsService.ToDisplayTemp(args.Progress)}{UnitsService.GetTempUnit()}";
                    }
                    
                    // Update thumb color based on temperature
                    if (sender is SeekBar seekBar && seekBar.Context != null)
                    {
                        var thumbColor = GetTemperatureColor(args.Progress, 0, 30);
                        var thumbDrawable = CreateTemperatureThumb(seekBar.Context, thumbColor);
                        if (thumbDrawable != null)
                        {
                            seekBar.SetThumb(thumbDrawable);
                            seekBar.ThumbTintList = null;
                            seekBar.ThumbOffset = 0;
                            ForceSeekBarThumbRecalculation(seekBar, args.Progress);
                        }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Sets target temperature for all selected TRV devices.
        /// </summary>
        private void SetTRVTemperatureForSelected(float temperature)
        {
            try
            {
                myDataAdapter.SetTargetTemperatureForSelected(temperature, myDataAdapter.GetFavoritesMode());
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Creates a circular thumb drawable with the specified fill color and white border
        /// </summary>
        internal static Android.Graphics.Drawables.Drawable? CreateTemperatureThumb(Android.Content.Context context, Android.Graphics.Color fillColor)
        {
            if (context?.Resources == null) return null;

            int sizeDp = 20; // Smaller thumb to match SeekBar track height
            int sizePx = (int)Android.Util.TypedValue.ApplyDimension(
                Android.Util.ComplexUnitType.Dip, sizeDp, context.Resources.DisplayMetrics);
            int borderWidthPx = (int)Android.Util.TypedValue.ApplyDimension(
                Android.Util.ComplexUnitType.Dip, 2, context.Resources.DisplayMetrics);
            
            // Create layered drawable: white border circle + colored inner circle
            var borderCircle = new Android.Graphics.Drawables.GradientDrawable();
            borderCircle.SetShape(Android.Graphics.Drawables.ShapeType.Oval);
            borderCircle.SetColor(Android.Graphics.Color.White);
            borderCircle.SetSize(sizePx, sizePx);
            
            var innerCircle = new Android.Graphics.Drawables.GradientDrawable();
            innerCircle.SetShape(Android.Graphics.Drawables.ShapeType.Oval);
            innerCircle.SetColor(fillColor);
            innerCircle.SetSize(sizePx - borderWidthPx * 2, sizePx - borderWidthPx * 2);
            
            var layerDrawable = new Android.Graphics.Drawables.LayerDrawable([borderCircle, innerCircle]);
            layerDrawable.SetLayerInset(1, borderWidthPx, borderWidthPx, borderWidthPx, borderWidthPx);

            return layerDrawable.Mutate();
        }

        /// <summary>
        /// Interpolates between blue (cold) and red (hot) based on temperature position.
        /// </summary>
        internal static Android.Graphics.Color GetTemperatureColor(int value, int min, int max)
        {
            // Clamp value to range
            float position = (float)(value - min) / (max - min);
            position = System.Math.Clamp(position, 0f, 1f);
            
            // Blue: #2196F3 (cold) -> Red: #F44336 (hot)
            int blueR = 0x21, blueG = 0x96, blueB = 0xF3;
            int redR = 0xF4, redG = 0x43, redB = 0x36;
            
            int r = (int)(blueR + (redR - blueR) * position);
            int g = (int)(blueG + (redG - blueG) * position);
            int b = (int)(blueB + (redB - blueB) * position);
            
            return Android.Graphics.Color.Rgb(r, g, b);
        }
    }
}
