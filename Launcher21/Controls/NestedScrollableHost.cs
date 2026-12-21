using Android.Content;
using Android.Util;
using Android.Views;
using AndroidX.ViewPager2.Widget;

//{
/// <summary>
/// Layout to wrap a scrollable component inside a ViewPager2. 
/// Provided as a solution to nested scrollable elements that scroll in the same direction as ViewPager2.
/// The scrollable element needs to be the immediate and only child of this host layout.
/// </summary>
/// <remarks>
/// This solution has limitations when using multiple levels of nested scrollable elements.
/// </remarks>
public class NestedScrollableHost : FrameLayout
{
    private readonly int _touchSlop;
    private float _initialX;
    private float _initialY;
    private readonly object _lockObject = new();

    public NestedScrollableHost(Context context) : base(context)
    {
        _touchSlop = InitializeTouchSlop(context);
    }

    public NestedScrollableHost(Context context, IAttributeSet? attrs) : base(context, attrs)
    {
        _touchSlop = InitializeTouchSlop(context);
    }

    private static int InitializeTouchSlop(Context context)
    {
        try
        {
            var config = ViewConfiguration.Get(context);
            return config?.ScaledTouchSlop ?? 0;
        }
        catch (System.Exception)
        {
            return 0;
        }
    }

    private ViewPager2? ParentViewPager
    {
        get
        {
            try
            {
                View? v = Parent as View;
                while (v is not null && v is not ViewPager2)
                {
                    v = v.Parent as View;
                }

                return v as ViewPager2;
            }
            catch (System.Exception)
            {
                return null;
            }
        }
    }

    private View? Child
    {
        get
        {
            try
            {
                return ChildCount > 0 ? GetChildAt(0) : null;
            }
            catch (System.Exception)
            {
                return null;
            }
        }
    }

    private bool CanChildScroll(int orientation, float delta)
    {
        try
        {
            var child = Child;
            if (child is null) return false;

            int direction = -System.Math.Sign(delta);

            return orientation switch
            {
                0 => child.CanScrollHorizontally(direction),
                1 => child.CanScrollVertically(direction),
                _ => false
            };
        }
        catch (System.Exception)
        {
            return false;
        }
    }

    public override bool OnInterceptTouchEvent(MotionEvent? e)
    {
        if (e is null) return base.OnInterceptTouchEvent(e);

        try
        {
            HandleInterceptTouchEvent(e);
            return base.OnInterceptTouchEvent(e);
        }
        catch (System.Exception)
        {
            return base.OnInterceptTouchEvent(e);
        }
    }

    private void HandleInterceptTouchEvent(MotionEvent e)
    {
        try
        {
            var parentViewPager = ParentViewPager;
            if (parentViewPager is null) return;

            int orientation = parentViewPager.Orientation;

            // If child cannot scroll in any direction, allow ViewPager to handle
            if (!CanChildScroll(orientation, -1f) && !CanChildScroll(orientation, 1f))
            {
                return;
            }

            switch (e.Action)
            {
                case MotionEventActions.Down:
                    HandleTouchDown(e);
                    break;

                case MotionEventActions.Move:
                    HandleTouchMove(e, orientation);
                    break;
            }
        }
        catch (System.Exception)
        {
        }
    }

    private void HandleTouchDown(MotionEvent e)
    {
        lock (_lockObject)
        {
            _initialX = e.GetX();
            _initialY = e.GetY();
        }
        Parent?.RequestDisallowInterceptTouchEvent(true);
    }

    private void HandleTouchMove(MotionEvent e, int orientation)
    {
        float dx, dy;
        lock (_lockObject)
        {
            dx = e.GetX() - _initialX;
            dy = e.GetY() - _initialY;
        }

        bool isVpHorizontal = orientation == (int)Android.Widget.Orientation.Horizontal;

        float scaledDx = System.Math.Abs(dx) * (isVpHorizontal ? 0.5f : 1f);
        float scaledDy = System.Math.Abs(dy) * (isVpHorizontal ? 1f : 0.5f);

        if (scaledDx > _touchSlop || scaledDy > _touchSlop)
        {
            // Check if scroll direction conflicts with ViewPager orientation
            if (isVpHorizontal == (scaledDy > scaledDx))
            {
                // Scrolling perpendicular to ViewPager, allow parent to intercept
                Parent?.RequestDisallowInterceptTouchEvent(false);
            }
            else
            {
                // Scrolling parallel to ViewPager, check if child can scroll
                float delta = isVpHorizontal ? dx : dy;
                bool allowChild = CanChildScroll(orientation, delta);
                Parent?.RequestDisallowInterceptTouchEvent(allowChild);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing)
            {
                // Cleanup if needed
            }
        }
        finally
        {
            base.Dispose(disposing);
        }
    }
}
