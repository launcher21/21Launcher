using Android.Graphics;
using Android.OS;
using Android.Views;
using AndroidX.RecyclerView.Widget;

namespace Launcher21.Models.Apps;

public sealed class AppsDragCallback(AppsAlbumAdapter adapter) : ItemTouchHelper.Callback
{
    private const long HoverDelayMs = 600;
    private readonly AppsAlbumAdapter _adapter = adapter;
    private View? _target;
    private long _hoverStart;
    private bool _ready;
    private float _x;
    private float _y;

    public override bool IsLongPressDragEnabled => true;
    public override bool IsItemViewSwipeEnabled => false;

    public override int GetMovementFlags(RecyclerView recyclerView, RecyclerView.ViewHolder viewHolder) =>
        MakeMovementFlags(ItemTouchHelper.Up | ItemTouchHelper.Down | ItemTouchHelper.Left | ItemTouchHelper.Right, 0);

    public override bool OnMove(RecyclerView recyclerView, RecyclerView.ViewHolder viewHolder, RecyclerView.ViewHolder target)
    {
        if (_adapter.CanDropOn(viewHolder.BindingAdapterPosition, target.BindingAdapterPosition) &&
            !HasPassedTarget(viewHolder.ItemView, target.ItemView, _x, _y)) return false;
        ClearTarget();
        _adapter.OnItemMove(viewHolder.BindingAdapterPosition, target.BindingAdapterPosition);
        return true;
    }

    public override void OnSwiped(RecyclerView.ViewHolder viewHolder, int direction) { }

    public override void OnSelectedChanged(RecyclerView.ViewHolder? viewHolder, int actionState)
    {
        base.OnSelectedChanged(viewHolder, actionState);
        if (viewHolder is not null && actionState == ItemTouchHelper.ActionStateDrag)
        {
            _x = viewHolder.ItemView.Left + viewHolder.ItemView.Width / 2f;
            _y = viewHolder.ItemView.Top + viewHolder.ItemView.Height / 2f;
            _adapter.OnLongClick(viewHolder.BindingAdapterPosition);
            viewHolder.ItemView.Parent?.Parent?.RequestDisallowInterceptTouchEvent(true);
        }
    }

    public override void OnChildDraw(Canvas canvas, RecyclerView recyclerView, RecyclerView.ViewHolder viewHolder,
        float dX, float dY, int actionState, bool isCurrentlyActive)
    {
        base.OnChildDraw(canvas, recyclerView, viewHolder, dX, dY, actionState, isCurrentlyActive);
        if (actionState != ItemTouchHelper.ActionStateDrag || !isCurrentlyActive) return;
        _x = viewHolder.ItemView.Left + dX + viewHolder.ItemView.Width / 2f;
        _y = viewHolder.ItemView.Top + dY + viewHolder.ItemView.Height / 2f;
        View? candidate = null;
        for (int i = 0; i < recyclerView.ChildCount; i++)
        {
            var child = recyclerView.GetChildAt(i);
            if (child is null || child == viewHolder.ItemView || !IsInsideCenter(child, _x, _y)) continue;
            if (_adapter.CanDropOn(viewHolder.BindingAdapterPosition, recyclerView.GetChildAdapterPosition(child)))
                candidate = child;
            break;
        }
        if (candidate != _target)
        {
            ClearTarget();
            _target = candidate;
            if (candidate is not null)
            {
                _hoverStart = SystemClock.UptimeMillis();
                recyclerView.PostDelayed(() => recyclerView.Invalidate(), HoverDelayMs);
            }
        }
        if (_target is not null && !_ready && SystemClock.UptimeMillis() - _hoverStart >= HoverDelayMs)
        {
            _ready = true;
            _target.Animate()?.ScaleX(1.08f)?.ScaleY(1.08f)?.SetDuration(150)?.Start();
        }
    }

    public override void ClearView(RecyclerView recyclerView, RecyclerView.ViewHolder viewHolder)
    {
        base.ClearView(recyclerView, viewHolder);
        var target = _ready ? _target : null;
        int targetPosition = target is null ? RecyclerView.NoPosition : recyclerView.GetChildAdapterPosition(target);
        int sourcePosition = viewHolder.BindingAdapterPosition;
        ClearTarget();
        recyclerView.Parent?.RequestDisallowInterceptTouchEvent(false);
        _adapter.FinishDrag(sourcePosition, targetPosition);
    }

    private static bool HasPassedTarget(View source, View target, float x, float y)
    {
        float sourceX = source.Left + source.Width / 2f;
        float sourceY = source.Top + source.Height / 2f;
        float targetX = target.Left + target.TranslationX + target.Width / 2f;
        float targetY = target.Top + target.TranslationY + target.Height / 2f;
        if (Math.Abs(targetX - sourceX) > Math.Abs(targetY - sourceY))
            return targetX > sourceX ? x > targetX + target.Width * .35f : x < targetX - target.Width * .35f;
        return targetY > sourceY ? y > targetY + target.Height * .35f : y < targetY - target.Height * .35f;
    }

    private static bool IsInsideCenter(View view, float x, float y)
    {
        float left = view.Left + view.TranslationX;
        float top = view.Top + view.TranslationY;
        return x >= left + view.Width * .25f && x <= left + view.Width * .75f &&
            y >= top + view.Height * .25f && y <= top + view.Height * .75f;
    }

    private void ClearTarget()
    {
        if (_target is not null)
        {
            _target.Animate()?.Cancel();
            _target.ScaleX = 1f;
            _target.ScaleY = 1f;
        }
        _target = null;
        _ready = false;
    }
}
