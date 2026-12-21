using System.Runtime.CompilerServices;
using Android.Views;
using AndroidX.RecyclerView.Widget;
using AndroidX.ViewPager2.Widget;

namespace Launcher21.Helpers;

/// <summary>
/// Verhindert, dass ViewPager2 eine überwiegend vertikale Wischgeste (z.B. Überscrollen
/// einer RecyclerView am oberen/unteren Ende) als horizontalen Seitenwechsel interpretiert.
/// ViewPager2 startet das Paging, sobald |dx| den Touch-Slop überschreitet – unabhängig von dy.
/// Der Guard entscheidet frühzeitig anhand der Richtung und sperrt bei vertikaler Geste das
/// Abfangen durch den Pager (und dessen Eltern) für den Rest der Geste.
/// </summary>
public sealed class ViewPagerTouchGuard : Java.Lang.Object, RecyclerView.IOnItemTouchListener
{
    private static readonly ConditionalWeakTable<ViewPager2, ViewPagerTouchGuard> _attached = new();

    private readonly int _decisionSlop;
    private float _downX;
    private float _downY;
    private bool _decided;

    private ViewPagerTouchGuard(int touchSlop)
    {
        _decisionSlop = Math.Max(1, touchSlop / 2);
    }

    public static void Attach(ViewPager2? viewPager)
    {
        try
        {
            if (viewPager is null || viewPager.ChildCount == 0) return;
            if (viewPager.GetChildAt(0) is not RecyclerView pagerRecycler) return;
            if (_attached.TryGetValue(viewPager, out _)) return;

            var slop = ViewConfiguration.Get(viewPager.Context)?.ScaledTouchSlop ?? 16;
            var guard = new ViewPagerTouchGuard(slop);
            pagerRecycler.AddOnItemTouchListener(guard);
            _attached.Add(viewPager, guard);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public bool OnInterceptTouchEvent(RecyclerView rv, MotionEvent e)
    {
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                _downX = e.GetX();
                _downY = e.GetY();
                _decided = false;
                break;

            case MotionEventActions.Move:
                if (_decided || rv.ScrollState != RecyclerView.ScrollStateIdle) break;

                var dx = Math.Abs(e.GetX() - _downX);
                var dy = Math.Abs(e.GetY() - _downY);
                if (dx < _decisionSlop && dy < _decisionSlop) break;

                _decided = true;
                if (dy > dx)
                    ((ViewGroup)rv).RequestDisallowInterceptTouchEvent(true);
                break;
        }
        return false;
    }

    public void OnTouchEvent(RecyclerView rv, MotionEvent e) { }

    public void OnRequestDisallowInterceptTouchEvent(bool disallowIntercept) { }
}
