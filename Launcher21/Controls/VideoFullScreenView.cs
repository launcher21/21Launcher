using Android.Content;
using Android.Runtime;
using Android.Views;
using AndroidX.Media3.UI;

namespace Launcher21
{
    /// <summary>
    /// Fullscreen video on top of the launcher window. In portrait the player itself is turned by 90°
    /// instead of rotating the screen, so the launcher below neither rotates nor has to be laid out again.
    /// </summary>
    public sealed class VideoFullScreenView : FrameLayout
    {
        private const int RotationTolerance = 30;

        private readonly bool _allowRotation;
        private readonly SensorListener? _sensorListener;
        private int _angle = 90;

        public PlayerView? PlayerView { get; }

        /// <summary>True while the player is turned against the launcher.</summary>
        public bool IsRotated { get; private set; }

        private VideoFullScreenView(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer) { }

        public VideoFullScreenView(Context context, bool allowRotation) : base(context)
        {
            _allowRotation = allowRotation;
            SetBackgroundColor(Android.Graphics.Color.Black);
            KeepScreenOn = true;
            Clickable = true; // keeps touches away from the launcher below

            PlayerView = LayoutInflater.From(context)?.Inflate(Resource.Layout.VideoFullScreen, this, false) as PlayerView;
            if (PlayerView is null) return;

            AddView(PlayerView);
            PlayerView.FindViewById(Resource.Id.exo_progress)?.SetOnTouchListener(new TimeBarTouchListener());

            if (allowRotation) _sensorListener = new SensorListener(context, this);
        }

        /// <summary>Releases the player and removes the view from the window.</summary>
        public void Close()
        {
            try { if (PlayerView is not null) PlayerView.Player = null; }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            try { (Parent as ViewGroup)?.RemoveView(this); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        protected override void OnAttachedToWindow()
        {
            base.OnAttachedToWindow();
            if (_sensorListener?.CanDetectOrientation() == true) _sensorListener.Enable();
        }

        protected override void OnDetachedFromWindow()
        {
            _sensorListener?.Disable();
            base.OnDetachedFromWindow();
        }

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            int width = MeasureSpec.GetSize(widthMeasureSpec);
            int height = MeasureSpec.GetSize(heightMeasureSpec);
            SetMeasuredDimension(width, height);

            IsRotated = _allowRotation && height > width;
            ApplyRotation();

            PlayerView?.Measure(
                MeasureSpec.MakeMeasureSpec(IsRotated ? height : width, MeasureSpecMode.Exactly),
                MeasureSpec.MakeMeasureSpec(IsRotated ? width : height, MeasureSpecMode.Exactly));
        }

        protected override void OnLayout(bool changed, int left, int top, int right, int bottom)
        {
            if (PlayerView is null) return;

            int childWidth = PlayerView.MeasuredWidth;
            int childHeight = PlayerView.MeasuredHeight;
            int childLeft = (right - left - childWidth) / 2;
            int childTop = (bottom - top - childHeight) / 2;
            PlayerView.Layout(childLeft, childTop, childLeft + childWidth, childTop + childHeight);
        }

        private void ApplyRotation()
        {
            float rotation = IsRotated ? _angle : 0;
            if (PlayerView is not null && PlayerView.Rotation != rotation) PlayerView.Rotation = rotation;
        }

        private void OnDeviceTurned(int sensorDegrees)
        {
            if (!IsRotated || sensorDegrees < 0) return;

            int displayDegrees = (int)(Display?.Rotation ?? SurfaceOrientation.Rotation0) * 90;
            int degrees = (sensorDegrees + displayDegrees) % 360;

            int angle = Math.Abs(degrees - 270) <= RotationTolerance ? 90
                : Math.Abs(degrees - 90) <= RotationTolerance ? -90
                : _angle;
            if (angle == _angle) return;

            _angle = angle;
            ApplyRotation();
        }

        private sealed class SensorListener(Context context, VideoFullScreenView owner) : OrientationEventListener(context)
        {
            public override void OnOrientationChanged(int orientation) => owner.OnDeviceTurned(orientation);
        }

        /// <summary>
        /// The time bar calculates its position from the raw screen coordinates, which is wrong in a rotated
        /// view. It therefore gets events whose raw position matches the position inside the view.
        /// </summary>
        private sealed class TimeBarTouchListener : Java.Lang.Object, IOnTouchListener
        {
            public bool OnTouch(View? view, MotionEvent? motionEvent)
            {
                if (view is null || motionEvent is null) return false;

                var location = new int[2];
                view.GetLocationOnScreen(location);

                var mapped = MotionEvent.Obtain(motionEvent.DownTime, motionEvent.EventTime, motionEvent.ActionMasked,
                    location[0] + motionEvent.GetX(), location[1] + motionEvent.GetY(), motionEvent.MetaState);
                if (mapped is null) return false;

                try
                {
                    mapped.OffsetLocation(-location[0], -location[1]);
                    view.OnTouchEvent(mapped);
                    return true;
                }
                finally
                {
                    mapped.Recycle();
                }
            }
        }
    }
}
