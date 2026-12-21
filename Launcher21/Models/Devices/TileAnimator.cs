using Android.Animation;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Launcher21.Models.Devices
{
    /// <summary>Subtle device tile animations (press, state change, pending, value count-up, type specifics, alarm).</summary>
    public static class TileAnimator
    {
        private static readonly ConditionalWeakTable<View, ObjectAnimator> _pulseAnimators = new();
        private static readonly ConditionalWeakTable<View, ObjectAnimator> _rotateAnimators = new();
        private static readonly ConditionalWeakTable<TextView, ValueAnimator> _countAnimators = new();
        private static readonly Regex _numberRegex = new(@"^(-?\d+(?:[.,]\d+)?)(\D.*)?$", RegexOptions.Singleline | RegexOptions.Compiled);

        public static bool Enabled => ValueAnimator.AreAnimatorsEnabled();

        /// <summary>Press scale for the whole tile (does not consume touch events).</summary>
        public static void PressTile(View target, MotionEventActions? action)
        {
            if (!Enabled) return;
            switch (action)
            {
                case MotionEventActions.Down:
                    target.Animate()?.Cancel();
                    target.Animate()!.ScaleX(0.97f).ScaleY(0.97f).SetDuration(90).SetInterpolator(new DecelerateInterpolator()).Start();
                    break;
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    target.Animate()!.ScaleX(1f).ScaleY(1f).SetDuration(220).SetInterpolator(new OvershootInterpolator(2.5f)).Start();
                    break;
            }
        }

        /// <summary>Stops all running tile animations of a holder (recycling, page hidden).</summary>
        public static void Stop(DeviceViewHolder vh)
        {
            SetRotating(vh.Symbol, false, 0);
            SetIdle(vh.Symbol, IdleKind.None);
            float restAlpha = vh.Symbol.Enabled ? 1f : 0.5f;
            SetPulsing(vh.Symbol, false, restAlpha);
            SetBlinking(vh.Symbol, false, restAlpha);
        }

        /// <summary>Applies state dependent animations after the tile has been bound.</summary>
        public static void Apply(DeviceViewHolder vh, DeviceItem device, bool hasWarning)
        {
            bool sameDevice = vh.AnimDeviceId == device.ID;
            bool turnedOn = sameDevice && !vh.AnimOn && device.On;
            bool turnedOff = sameDevice && vh.AnimOn && !device.On;
            bool warningStarted = sameDevice && !vh.AnimWarning && hasWarning;
            int coverDelta = sameDevice && device.Type == DeviceType.Cover ? device.CoverPosition - vh.AnimCoverPos : 0;
            var sensorKind = GetActivitySensorKind(device);
            bool sensorActive = sensorKind is not null && IsSensorActive(device, sensorKind);
            bool sensorTriggered = sameDevice && sensorActive && !vh.AnimSensorActive;
            bool commandFailed = DataPoolDevices.ConsumeCommandFailed(device.ID);

            vh.AnimDeviceId = device.ID;
            vh.AnimOn = device.On;
            vh.AnimWarning = hasWarning;
            vh.AnimCoverPos = device.CoverPosition;
            vh.AnimSensorActive = sensorActive;

            // Hidden page: keep the state bookkeeping above, but never (re)start infinite animators
            if (vh.AnimationsPaused) { Stop(vh); return; }

            var function = DataPoolDevices.GetDeviceFunction(device);

            // Type specific: fan icon rotates while running (speed follows level)
            bool fan = IsFan(device, function);
            bool active = Enabled && device.IsOnline && device.On;
            SetRotating(vh.Symbol, active && fan, fan ? FanDuration(device, function) : 2400);

            // Type specific idle animations
            var idle = !active ? IdleKind.None
                : DataPoolDevices.IsRobot(function) ? IdleKind.Vacuum
                : function == DeviceFunction.MediaPlayer ? IdleKind.Media
                : IsCooling(device, function) ? IdleKind.Cool
                : IsHeating(device, function) ? IdleKind.Heat
                : IsHumidifier(device, function) ? IdleKind.Humid
                : IsPump(device) ? IdleKind.Pump
                : HasRunningEffect(device) ? IdleKind.Effect
                : IdleKind.None;
            SetIdle(vh.Symbol, idle);

            // Pending command: icon pulses until the device confirmed it
            bool pending = Enabled && device.IsOnline && DataPoolDevices.HasPendingCommand(device.ID);
            SetPulsing(vh.Symbol, pending, device.IsOnline ? 1f : 0.5f);

            if (!Enabled) return;

            if (turnedOn || turnedOff)
                AnimateStateChange(vh, device, function, turnedOn);

            if (coverDelta != 0)
                AnimateCoverMoving(vh.Symbol, coverDelta > 0);

            if (sensorTriggered)
            {
                if (sensorKind == "Motion")
                {
                    Ripple(vh, AppLayout.AppStyle.ColorAccent, 0);
                    Ripple(vh, AppLayout.AppStyle.ColorAccent, 250);
                }
                else
                    SwingOpen(vh.Symbol);
            }

            if (commandFailed)
                FailFeedback(vh);

            if (warningStarted)
                Shake(vh.DeviceCardView);
        }

        private static void AnimateStateChange(DeviceViewHolder vh, DeviceItem device, DeviceFunction function, bool turnedOn)
        {
            var symbol = vh.Symbol;
            symbol.Animate()?.Cancel();

            if (device.Type == DeviceType.Cover)
            {
                // Shutter: icon slides in moving direction
                float baseY = symbol.TranslationY;
                float offset = (turnedOn ? -1 : 1) * 4 * Density(symbol);
                symbol.TranslationY = baseY - offset;
                symbol.Animate()!.TranslationY(baseY).SetDuration(320).SetInterpolator(new OvershootInterpolator(1.5f)).Start();
            }
            else if (function is DeviceFunction.Lock or DeviceFunction.AlarmPanel)
            {
                // Lock: short wiggle
                var wiggle = ObjectAnimator.OfFloat(symbol, "rotation", 0f, -12f, 10f, -6f, 3f, 0f);
                wiggle!.SetDuration(420);
                wiggle.Start();
            }
            else if (function == DeviceFunction.Valve)
            {
                // Valve: quarter turn like a handle
                var turn = ObjectAnimator.OfFloat(symbol, "rotation", turnedOn ? -90f : 90f, 0f);
                turn!.SetDuration(450);
                turn.SetInterpolator(new OvershootInterpolator(1.2f));
                turn.Start();
            }
            else if (!IsFan(device, function) && function != DeviceFunction.MediaPlayer)
            {
                // Icon morph: shrink and grow back to normal size (never above 100%)
                const float baseScale = 1f;
                symbol.ScaleX = symbol.ScaleY = turnedOn ? 0.75f : 0.88f;
                if (turnedOn && IsLight(device.Type))
                {
                    float alpha = symbol.Alpha;
                    symbol.Alpha = alpha * 0.3f;
                    symbol.Animate()!.Alpha(alpha).SetDuration(350);
                }
                symbol.Animate()!.ScaleX(baseScale).ScaleY(baseScale).SetDuration(320).SetInterpolator(new DecelerateInterpolator()).Start();
            }

            // Glow: tile briefly "lights up" when switched on
            if (turnedOn)
            {
                var card = vh.DeviceCardView;
                var glow = ObjectAnimator.OfPropertyValuesHolder(card,
                    PropertyValuesHolder.OfFloat("scaleX", 1f, 1.03f, 1f),
                    PropertyValuesHolder.OfFloat("scaleY", 1f, 1.03f, 1f),
                    PropertyValuesHolder.OfFloat("translationZ", 0f, 6 * Density(card), 0f));
                glow!.SetDuration(380);
                glow.SetInterpolator(new DecelerateInterpolator());
                glow.Start();
            }
        }

        private static bool HasRunningEffect(DeviceItem device) =>
            !device.IsAlternativeUsage
            && IsLight(device.Type)
            && (device.HasActiveEffect || LightEffectEngine.IsEffectActiveFor(device));

        private static bool IsLight(DeviceType type) => type is DeviceType.Light or DeviceType.LightWhite or DeviceType.LightCT
            or DeviceType.LightRGB or DeviceType.LightRGBW or DeviceType.LightRGBCT or DeviceType.Dimmer or DeviceType.Bulb;

        private static void Shake(View view)
        {
            float d = Density(view);
            var shake = ObjectAnimator.OfFloat(view, "translationX", 0f, -4 * d, 4 * d, -3 * d, 3 * d, -1 * d, 0f);
            shake!.SetDuration(450);
            shake.Start();
        }

        private enum IdleKind { None, Vacuum, Media, Heat, Cool, Humid, Pump, Effect }

        private sealed class IdleState(ObjectAnimator animator, IdleKind kind)
        {
            public ObjectAnimator Animator { get; } = animator;
            public IdleKind Kind { get; } = kind;
        }

        private static readonly ConditionalWeakTable<View, IdleState> _idleAnimators = new();

        private static bool IsFan(DeviceItem device, DeviceFunction function) =>
            function == DeviceFunction.Fan || (device.IsAlternativeUsage && device.Usage == DeviceUsage.Fan);

        private static bool IsHeating(DeviceItem device, DeviceFunction function) =>
            device.Type == DeviceType.TRV || function is DeviceFunction.Climate or DeviceFunction.WaterHeater
            || (device.IsAlternativeUsage && device.Usage == DeviceUsage.Heater);

        private static bool IsCooling(DeviceItem device, DeviceFunction function) =>
            function == DeviceFunction.Climate
            && DataPoolDevices.GetDeviceModes(device.ID)?.Current is { } mode
            && mode.Equals("cool", StringComparison.OrdinalIgnoreCase);

        private static bool IsHumidifier(DeviceItem device, DeviceFunction function) => function == DeviceFunction.Humidifier;

        private static bool IsPump(DeviceItem device) => device.IsAlternativeUsage && device.Usage == DeviceUsage.Pump;

        /// <summary>Returns "Motion" or "Opening" for activity sensors, otherwise null.</summary>
        private static string? GetActivitySensorKind(DeviceItem device) => device.Type switch
        {
            DeviceType.MotionSensor or DeviceType.PresenceSensor => "Motion",
            DeviceType.DoorWindowSensor or DeviceType.OpeningSensor => "Opening",
            _ => null
        };

        private static bool IsSensorActive(DeviceItem device, string kind)
        {
            int icon = DeviceAlbumAdapter.GetDynamicSensorIcon(kind, device.SensorValue);
            return kind == "Motion" ? icon == Resource.Drawable.devicemotionon : icon == Resource.Drawable.devicewindowopen;
        }

        public static bool IsLowBattery(SensorItem sensor) =>
            sensor.Type == SensorTypes.Battery
            && int.TryParse((sensor.Value ?? string.Empty).Replace("%", string.Empty).Trim(), out int level)
            && level <= 15;

        private static readonly ConditionalWeakTable<View, ObjectAnimator> _blinkAnimators = new();

        /// <summary>Slow blinking (e.g. low battery badge).</summary>
        public static void SetBlinking(View view, bool blink, float restAlpha)
        {
            _blinkAnimators.TryGetValue(view, out var running);
            if (blink && Enabled)
            {
                if (running is { IsRunning: true }) return;
                var animator = ObjectAnimator.OfFloat(view, "alpha", restAlpha, restAlpha * 0.3f);
                animator!.SetDuration(900);
                animator.RepeatCount = ValueAnimator.Infinite;
                animator.RepeatMode = ValueAnimatorRepeatMode.Reverse;
                animator.Start();
                _blinkAnimators.AddOrUpdate(view, animator);
            }
            else if (running is not null)
            {
                _blinkAnimators.Remove(view);
                running.Cancel();
                running.Dispose();
                view.Alpha = restAlpha;
            }
        }

        /// <summary>Scene/script/push button triggered: ripple and short lift of the icon.</summary>
        public static void Trigger(DeviceViewHolder vh)
        {
            if (!Enabled) return;
            Ripple(vh, AppLayout.AppStyle.ColorAccent, 0);
            float d = Density(vh.Symbol);
            var lift = ObjectAnimator.OfPropertyValuesHolder(vh.Symbol,
                PropertyValuesHolder.OfFloat("translationY", 0f, -5 * d, 0f),
                PropertyValuesHolder.OfFloat("scaleX", 1f, 0.85f, 1f),
                PropertyValuesHolder.OfFloat("scaleY", 1f, 0.85f, 1f));
            lift!.SetDuration(420);
            lift.SetInterpolator(new DecelerateInterpolator());
            lift.Start();
        }

        private static void AnimateCoverMoving(View symbol, bool opening)
        {
            float d = Density(symbol);
            var move = ObjectAnimator.OfFloat(symbol, "translationY", 0f, (opening ? -3 : 3) * d);
            move!.SetDuration(500);
            move.RepeatCount = 5;
            move.RepeatMode = ValueAnimatorRepeatMode.Restart;
            move.SetInterpolator(new AccelerateDecelerateInterpolator());
            move.AnimationEnd += (_, _) => symbol.TranslationY = 0f;
            move.Start();
        }

        private static void SwingOpen(View symbol)
        {
            symbol.SetCameraDistance(8000 * Density(symbol));
            var swing = ObjectAnimator.OfFloat(symbol, "rotationY", 0f, -40f, 10f, 0f);
            swing!.SetDuration(650);
            swing.SetInterpolator(new DecelerateInterpolator());
            swing.Start();
        }

        private static void FailFeedback(DeviceViewHolder vh)
        {
            Ripple(vh, AppLayout.AppStyle.ColorAlert, 0, filled: true);
            Shake(vh.Symbol);
        }

        /// <summary>Expanding circle around the icon (overlay, no layout change).</summary>
        private static void Ripple(DeviceViewHolder vh, Android.Graphics.Color color, long delay, bool filled = false)
        {
            var card = vh.DeviceCardView;
            var symbol = vh.Symbol;
            if (symbol.Width == 0 || card.Context is null) return;
            var rect = new Android.Graphics.Rect(0, 0, symbol.Width, symbol.Height);
            try { card.OffsetDescendantRectToMyCoords(symbol, rect); }
            catch (Exception) { return; }

            int size = Math.Max(symbol.Width, symbol.Height);
            var shape = new Android.Graphics.Drawables.GradientDrawable();
            shape.SetShape(Android.Graphics.Drawables.ShapeType.Oval);
            if (filled) shape.SetColor(color);
            else shape.SetStroke((int)(2 * Density(card)), color);

            var ring = new View(card.Context) { Background = shape, Alpha = 0f, Tag = "nostyle" };
            ring.LayoutParameters = new FrameLayout.LayoutParams(size, size);
            ring.TranslationX = rect.CenterX() - size / 2f;
            ring.TranslationY = rect.CenterY() - size / 2f;
            card.AddView(ring);

            var anim = ObjectAnimator.OfPropertyValuesHolder(ring,
                PropertyValuesHolder.OfFloat("scaleX", 0.8f, 1.8f),
                PropertyValuesHolder.OfFloat("scaleY", 0.8f, 1.8f),
                PropertyValuesHolder.OfFloat("alpha", filled ? 0.45f : 0.9f, 0f));
            anim!.SetDuration(700);
            anim.StartDelay = delay;
            anim.SetInterpolator(new DecelerateInterpolator());
            anim.AnimationEnd += (_, _) => card.Post(() => card.RemoveView(ring));
            anim.Start();
        }

        /// <summary>Rotation duration: faster with higher fan level / dimmer brightness.</summary>
        private static long FanDuration(DeviceItem device, DeviceFunction function)
        {
            int percent = 50;
            if (function == DeviceFunction.Fan && DataPoolDevices.GetDeviceLevel(device.ID) is { } level && level.Max > level.Min)
                percent = (level.Value - level.Min) * 100 / (level.Max - level.Min);
            else if (device.IsAlternativeUsage)
                percent = device.LightBrightness;
            percent = Math.Clamp(percent, 0, 100);
            // Quantize to avoid restarts on tiny level changes
            return 3000 - (percent / 10) * 220;
        }

        private static void SetIdle(View view, IdleKind kind)
        {
            _idleAnimators.TryGetValue(view, out var running);
            if (running is not null && running.Kind == kind && running.Animator.IsRunning) return;
            if (running is not null)
            {
                _idleAnimators.Remove(view);
                running.Animator.Cancel();
                running.Animator.Dispose();
                switch (running.Kind)
                {
                    case IdleKind.Vacuum: view.TranslationX = 0f; view.Rotation = 0f; break;
                    case IdleKind.Heat or IdleKind.Humid or IdleKind.Pump: view.TranslationY = 0f; break;
                    case IdleKind.Cool: view.Alpha = 1f; break;
                    case IdleKind.Media or IdleKind.Effect: view.ScaleX = view.ScaleY = 1f; view.Rotation = 0f; break;
                }
            }
            if (kind == IdleKind.None) return;

            float d = Density(view);
            ObjectAnimator animator;
            switch (kind)
            {
                case IdleKind.Vacuum:
                    // Robot drives a little back and forth
                    animator = ObjectAnimator.OfPropertyValuesHolder(view,
                        PropertyValuesHolder.OfFloat("translationX", 0f, 3 * d, 0f, -3 * d, 0f),
                        PropertyValuesHolder.OfFloat("rotation", 0f, 6f, 0f, -6f, 0f))!;
                    animator.SetDuration(2600);
                    animator.SetInterpolator(new LinearInterpolator());
                    break;
                case IdleKind.Heat:
                    // Heating wave: gentle rising float
                    animator = ObjectAnimator.OfFloat(view, "translationY", 0f, -2.5f * d)!;
                    animator.SetDuration(1400);
                    animator.RepeatMode = ValueAnimatorRepeatMode.Reverse;
                    animator.SetInterpolator(new AccelerateDecelerateInterpolator());
                    break;
                case IdleKind.Cool:
                    // Cooling: slow shimmer
                    animator = ObjectAnimator.OfFloat(view, "alpha", 1f, 0.55f)!;
                    animator.SetDuration(1800);
                    animator.RepeatMode = ValueAnimatorRepeatMode.Reverse;
                    animator.SetInterpolator(new AccelerateDecelerateInterpolator());
                    break;
                case IdleKind.Humid:
                    // Humidifier: calm rising mist
                    animator = ObjectAnimator.OfFloat(view, "translationY", 0f, -1.5f * d)!;
                    animator.SetDuration(2400);
                    animator.RepeatMode = ValueAnimatorRepeatMode.Reverse;
                    animator.SetInterpolator(new AccelerateDecelerateInterpolator());
                    break;
                case IdleKind.Pump:
                    // Pump/irrigation: dripping bounce
                    animator = ObjectAnimator.OfFloat(view, "translationY", 0f, 2.5f * d, 0f, 1f * d, 0f)!;
                    animator.SetDuration(1100);
                    animator.SetInterpolator(new LinearInterpolator());
                    break;
                case IdleKind.Effect:
                    // Light effect: pulsing glow
                    animator = ObjectAnimator.OfPropertyValuesHolder(view,
                        PropertyValuesHolder.OfFloat("scaleX", 1f, 0.88f),
                        PropertyValuesHolder.OfFloat("scaleY", 1f, 0.88f))!;
                    animator.SetDuration(750);
                    animator.RepeatMode = ValueAnimatorRepeatMode.Reverse;
                    animator.SetInterpolator(new AccelerateDecelerateInterpolator());
                    break;
                default:
                    // Media playing: breathing
                    animator = ObjectAnimator.OfPropertyValuesHolder(view,
                        PropertyValuesHolder.OfFloat("scaleX", 1f, 0.88f),
                        PropertyValuesHolder.OfFloat("scaleY", 1f, 0.88f),
                        PropertyValuesHolder.OfFloat("rotation", -4f, 4f))!;
                    animator.SetDuration(1000);
                    animator.RepeatMode = ValueAnimatorRepeatMode.Reverse;
                    animator.SetInterpolator(new AccelerateDecelerateInterpolator());
                    break;
            }
            animator.RepeatCount = ValueAnimator.Infinite;
            animator.Start();
            _idleAnimators.AddOrUpdate(view, new IdleState(animator, kind));
        }

        private static void SetRotating(View view, bool rotate, long duration)
        {
            _rotateAnimators.TryGetValue(view, out var running);
            if (rotate)
            {
                if (running is { IsRunning: true } && running.Duration == duration) return;
                float start = 0f;
                if (running is not null)
                {
                    start = view.Rotation % 360f;
                    _rotateAnimators.Remove(view);
                    running.Cancel();
                    running.Dispose();
                }
                var animator = ObjectAnimator.OfFloat(view, "rotation", start, start + 360f);
                animator!.SetDuration(duration);
                animator.RepeatCount = ValueAnimator.Infinite;
                animator.SetInterpolator(new LinearInterpolator());
                animator.Start();
                _rotateAnimators.AddOrUpdate(view, animator);
            }
            else if (running is not null)
            {
                _rotateAnimators.Remove(view);
                running.Cancel();
                running.Dispose();
                view.Rotation = 0f;
            }
        }

        private static void SetPulsing(View view, bool pulse, float restAlpha)
        {
            _pulseAnimators.TryGetValue(view, out var running);
            if (pulse)
            {
                if (running is { IsRunning: true }) return;
                var animator = ObjectAnimator.OfFloat(view, "alpha", restAlpha, restAlpha * 0.35f);
                animator!.SetDuration(700);
                animator.RepeatCount = ValueAnimator.Infinite;
                animator.RepeatMode = ValueAnimatorRepeatMode.Reverse;
                animator.Start();
                _pulseAnimators.AddOrUpdate(view, animator);
            }
            else if (running is not null)
            {
                _pulseAnimators.Remove(view);
                running.Cancel();
                running.Dispose();
                view.Alpha = restAlpha;
            }
        }

        /// <summary>Sets a value text; numeric changes on the same device count up/down smoothly.</summary>
        public static void SetValueText(TextView view, string? text, bool animate)
        {
            if (_countAnimators.TryGetValue(view, out var running))
            {
                _countAnimators.Remove(view);
                running.Cancel();
                running.Dispose();
            }

            string oldText = view.Text ?? string.Empty;
            string newText = text ?? string.Empty;
            if (!animate || !Enabled || oldText == newText
                || _numberRegex.Match(oldText) is not { Success: true } oldMatch
                || _numberRegex.Match(newText) is not { Success: true } newMatch
                || oldMatch.Groups[2].Value != newMatch.Groups[2].Value)
            {
                view.Text = newText;
                return;
            }

            string newNumber = newMatch.Groups[1].Value;
            char separator = newNumber.Contains(',') ? ',' : '.';
            int decimals = newNumber.Contains(separator) ? newNumber.Length - newNumber.IndexOf(separator) - 1 : 0;
            if (!double.TryParse(oldMatch.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double from)
                || !double.TryParse(newNumber.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double to))
            {
                view.Text = newText;
                return;
            }

            string suffix = newMatch.Groups[2].Value;
            var animator = ValueAnimator.OfFloat((float)from, (float)to);
            animator!.SetDuration(500);
            animator.SetInterpolator(new DecelerateInterpolator());
            animator.Update += (_, e) =>
            {
                if (e.Animation?.AnimatedValue is Java.Lang.Float value)
                {
                    string number = Math.Round(value.DoubleValue(), decimals).ToString("F" + decimals, CultureInfo.InvariantCulture);
                    if (separator == ',') number = number.Replace('.', ',');
                    view.Text = number + suffix;
                }
            };
            animator.AnimationEnd += (_, _) => view.Text = newText;
            _countAnimators.AddOrUpdate(view, animator);
            animator.Start();
        }

        private static float Density(View view) => view.Context?.Resources?.DisplayMetrics?.Density ?? 1f;
    }
}
