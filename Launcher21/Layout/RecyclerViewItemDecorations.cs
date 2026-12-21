using Android.Graphics;
using Android.Views;
using AndroidX.RecyclerView.Widget;

namespace Launcher21;

/// <summary>
/// Provides uniform spacing around RecyclerView items in a row layout.
/// </summary>
public sealed class RecyclerViewRowItemDecoration : RecyclerView.ItemDecoration
{
    private readonly int _spaceHeight;

    public RecyclerViewRowItemDecoration(int spaceHeight)
    {
        if (spaceHeight < 0)
            throw new ArgumentOutOfRangeException(nameof(spaceHeight), "Space height cannot be negative.");

        _spaceHeight = spaceHeight;
    }

    public override void GetItemOffsets(Rect outRect, View view, RecyclerView parent, RecyclerView.State state)
    {
        ArgumentNullException.ThrowIfNull(outRect);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(parent);

        try
        {
            outRect.Set(_spaceHeight, _spaceHeight, _spaceHeight, _spaceHeight);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}

/// <summary>
/// Provides spacing for RecyclerView items in a grid/matrix layout.
/// Handles both vertical and horizontal orientations.
/// </summary>
public sealed class RecyclerViewMatrixItemDecoration : RecyclerView.ItemDecoration
{
    private const int DefaultSpanCount = 1;
    private const int DefaultOrientation = GridLayoutManager.Vertical;

    private readonly int _spaceSize;
    private readonly int _spanCount;
    private readonly int _orientation;

    public RecyclerViewMatrixItemDecoration(int spaceSize)
        : this(spaceSize, DefaultSpanCount, DefaultOrientation)
    {
    }

    public RecyclerViewMatrixItemDecoration(int spaceSize, int spanCount, int orientation)
    {
        if (spaceSize < 0)
            throw new ArgumentOutOfRangeException(nameof(spaceSize), "Space size cannot be negative.");

        if (spanCount < 1)
            throw new ArgumentOutOfRangeException(nameof(spanCount), "Span count must be at least 1.");

        _spaceSize = spaceSize;
        _spanCount = spanCount;
        _orientation = orientation;
    }

    public override void GetItemOffsets(Rect outRect, View view, RecyclerView parent, RecyclerView.State state)
    {
        ArgumentNullException.ThrowIfNull(outRect);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(parent);

        try
        {
            int position = parent.GetChildAdapterPosition(view);

            if (position == RecyclerView.NoPosition)
                return;

            if (_orientation == GridLayoutManager.Vertical)
            {
                ApplyVerticalOffsets(outRect, position);
            }
            else
            {
                ApplyHorizontalOffsets(outRect, position);
            }

            // Always apply right and bottom spacing
            outRect.Right = _spaceSize;
            outRect.Bottom = _spaceSize;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void ApplyVerticalOffsets(Rect outRect, int position)
    {
        // Apply top spacing for first row
        if (position < _spanCount)
        {
            outRect.Top = _spaceSize;
        }

        // Apply left spacing for first column
        if (position % _spanCount == 0)
        {
            outRect.Left = _spaceSize;
        }
    }

    private void ApplyHorizontalOffsets(Rect outRect, int position)
    {
        // Apply left spacing for first column
        if (position < _spanCount)
        {
            outRect.Left = _spaceSize;
        }

        // Apply top spacing for first row
        if (position % _spanCount == 0)
        {
            outRect.Top = _spaceSize;
        }
    }
}
