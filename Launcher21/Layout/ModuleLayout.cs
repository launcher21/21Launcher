using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.Fragment.App;

namespace Launcher21;

internal sealed class ModuleLayout
{
    private const double OrientationThreshold = 1.1;

    public Android.Content.Res.Orientation SetModuleLayout(
        View mainLayout, 
        AppLayout.AppModuleFrameStyle frameStyle, 
        ModuleMargin innerMargin)
    {
        try
        {
            var retOrientation = DetermineOrientation(mainLayout);

            if (frameStyle != AppLayout.AppModuleFrameStyle.none)
            {
                ApplyMargins(mainLayout, innerMargin);
            }

            AppLayout.SetTileShadow(mainLayout, frameStyle);
            return retOrientation;
        }
        catch
        {
            return AppLayout.AppSize!.Orientation;
        }
    }

    public Android.Content.Res.Orientation SetModuleLayout(
        LinearLayout mainLayout, 
        LinearLayout topleftLayout, 
        LinearLayout bottomRightLayout, 
        AppLayout.AppModuleFrameStyle frameStyle, 
        ModuleMargin innerMargin) =>
        SetModuleLayoutInternal(mainLayout, topleftLayout, bottomRightLayout, frameStyle, innerMargin);

    public Android.Content.Res.Orientation SetModuleLayout(
        LinearLayout mainLayout, 
        LinearLayout topleftLayout, 
        FrameLayout bottomRightLayout, 
        AppLayout.AppModuleFrameStyle frameStyle, 
        ModuleMargin innerMargin) =>
        SetModuleLayoutInternal(mainLayout, topleftLayout, bottomRightLayout, frameStyle, innerMargin);

    public Android.Content.Res.Orientation SetModuleLayout(
        LinearLayout mainLayout, 
        FrameLayout topleftLayout, 
        LinearLayout bottomRightLayout, 
        AppLayout.AppModuleFrameStyle frameStyle, 
        ModuleMargin innerMargin) =>
        SetModuleLayoutInternal(mainLayout, topleftLayout, bottomRightLayout, frameStyle, innerMargin);

    public Android.Content.Res.Orientation SetModuleLayout(
        LinearLayout mainLayout, 
        FrameLayout topleftLayout, 
        FrameLayout bottomRightLayout, 
        AppLayout.AppModuleFrameStyle frameStyle, 
        ModuleMargin innerMargin) =>
        SetModuleLayoutInternal(mainLayout, topleftLayout, bottomRightLayout, frameStyle, innerMargin);

    public Android.Content.Res.Orientation SetModuleLayout(
        LinearLayout mainLayout, 
        FragmentContainerView topleftLayout, 
        CoordinatorLayout bottomRightLayout, 
        AppLayout.AppModuleFrameStyle frameStyle, 
        ModuleMargin innerMargin) =>
        SetModuleLayoutInternal(mainLayout, topleftLayout, bottomRightLayout, frameStyle, innerMargin);

    public Android.Content.Res.Orientation SetModuleLayout(
        ConstraintLayout mainLayout, 
        ConstraintLayout topleftLayout, 
        CoordinatorLayout bottomRightLayout, 
        AppLayout.AppModuleFrameStyle frameStyle, 
        ModuleMargin innerMargin, 
        bool bottomRightLayoutIsBottomSheet = false, 
        bool square = false) =>
        SetConstraintLayoutInternal(mainLayout, topleftLayout, bottomRightLayout, frameStyle, innerMargin, bottomRightLayoutIsBottomSheet, square);

    public Android.Content.Res.Orientation SetModuleLayout(
        ConstraintLayout mainLayout, 
        ConstraintLayout topleftLayout, 
        ConstraintLayout bottomRightLayout, 
        AppLayout.AppModuleFrameStyle frameStyle, 
        ModuleMargin innerMargin, 
        bool bottomRightLayoutIsBottomSheet = false, 
        bool square = false) =>
        SetConstraintLayoutInternal(mainLayout, topleftLayout, bottomRightLayout, frameStyle, innerMargin, bottomRightLayoutIsBottomSheet, square);

    public Android.Content.Res.Orientation SetModuleLayout(
        ConstraintLayout mainLayout, 
        FragmentContainerView topleftLayout, 
        FragmentContainerView bottomRightLayout, 
        AppLayout.AppModuleFrameStyle frameStyle, 
        ModuleMargin innerMargin) =>
        SetConstraintLayoutWithFragmentsInternal(mainLayout, topleftLayout, bottomRightLayout, frameStyle, innerMargin);

    public ModuleMargin GetModuleMargins(int pageStyle, int containerNumber) => 
        ModuleLayoutHelper.GetModuleMargins(pageStyle, containerNumber);

    private static Android.Content.Res.Orientation SetModuleLayoutInternal(
        LinearLayout mainLayout, 
        View topleftLayout, 
        View bottomRightLayout, 
        AppLayout.AppModuleFrameStyle frameStyle, 
        ModuleMargin innerMargin)
    {
        try
        {
            var retOrientation = DetermineOrientation(mainLayout);
            var (mainViewMargin, subViewMargin, subViewMarginBetween) = CalculateMargins(innerMargin, frameStyle);

            if (retOrientation == Android.Content.Res.Orientation.Portrait)
            {
                ConfigurePortraitLinearLayout(mainLayout, topleftLayout, bottomRightLayout, subViewMargin, subViewMarginBetween);
            }
            else
            {
                ConfigureLandscapeLinearLayout(mainLayout, topleftLayout, bottomRightLayout, subViewMargin, subViewMarginBetween);
            }

            ApplyMainLayoutMargins(mainLayout, mainViewMargin);
            AppLayout.SetTileShadow(mainLayout, topleftLayout, bottomRightLayout, frameStyle);
            return retOrientation;
        }
        catch
        {
            return AppLayout.AppSize!.Orientation;
        }
    }

    private static Android.Content.Res.Orientation SetConstraintLayoutInternal(
        ConstraintLayout mainLayout, 
        ConstraintLayout topleftLayout, 
        View bottomRightLayout, 
        AppLayout.AppModuleFrameStyle frameStyle, 
        ModuleMargin innerMargin, 
        bool bottomRightLayoutIsBottomSheet, 
        bool square)
    {
        try
        {
            var retOrientation = DetermineOrientation(mainLayout);
            var (mainViewMargin, subViewMargin, subViewMarginBetween) = CalculateMargins(innerMargin, frameStyle);

            retOrientation = (bottomRightLayoutIsBottomSheet || retOrientation == Android.Content.Res.Orientation.Portrait)
                ? ConfigurePortraitConstraintLayoutAndReturnOrientation(mainLayout, topleftLayout, bottomRightLayout, subViewMargin, subViewMarginBetween, bottomRightLayoutIsBottomSheet, square)
                : ConfigureLandscapeConstraintLayoutAndReturnOrientation(mainLayout, topleftLayout, bottomRightLayout, subViewMargin, subViewMarginBetween, square);

            ApplyMainLayoutMargins(mainLayout, mainViewMargin);
            AppLayout.SetTileShadow(mainLayout, topleftLayout, bottomRightLayout, frameStyle);
            return retOrientation;
        }
        catch
        {
            return AppLayout.AppSize!.Orientation;
        }
    }

    private static Android.Content.Res.Orientation DetermineOrientation(View layout) =>
        layout.MeasuredHeight > 0 && layout.MeasuredHeight * OrientationThreshold > layout.MeasuredWidth
            ? Android.Content.Res.Orientation.Portrait
            : AppLayout.AppSize!.Orientation;

    private static (ModuleMargin mainViewMargin, ModuleMargin subViewMargin, int subViewMarginBetween) CalculateMargins(
        ModuleMargin innerMargin, 
        AppLayout.AppModuleFrameStyle frameStyle)
    {
        var minMargin = new[] { innerMargin.Top, innerMargin.Right, innerMargin.Bottom, innerMargin.Left }.Min();
        var allMarginsEqual = innerMargin.Top == innerMargin.Right && 
                             innerMargin.Right == innerMargin.Bottom && 
                             innerMargin.Bottom == innerMargin.Left;
        
        var subViewMarginBetween = allMarginsEqual ? minMargin / 2 : minMargin;

        var (mainViewMargin, subViewMargin) = frameStyle switch
        {
            AppLayout.AppModuleFrameStyle.single => (innerMargin, new ModuleMargin(0, 0, 0, 0)),
            AppLayout.AppModuleFrameStyle.each => (new ModuleMargin(0, 0, 0, 0), innerMargin),
            _ => (new ModuleMargin(0, 0, 0, 0), new ModuleMargin(0, 0, 0, 0))
        };

        return (mainViewMargin, subViewMargin, subViewMarginBetween);
    }

    private static void ApplyMargins(View layout, ModuleMargin margin)
    {
        ViewGroup.MarginLayoutParams? layoutParams = layout.LayoutParameters switch
        {
            CoordinatorLayout.LayoutParams => CreateCoordinatorLayoutParams(margin),
            ConstraintLayout.LayoutParams => CreateConstraintLayoutParams(margin),
            LinearLayout.LayoutParams => CreateLinearLayoutParams(margin),
            FrameLayout.LayoutParams or FragmentContainerView.LayoutParams => CreateFrameLayoutParams(margin),
            _ => null
        };

        if (layoutParams is not null)
        {
            layout.LayoutParameters = layoutParams;
        }
    }

    private static CoordinatorLayout.LayoutParams CreateCoordinatorLayoutParams(ModuleMargin margin)
    {
        CoordinatorLayout.LayoutParams layoutParams = new(
            LinearLayout.LayoutParams.MatchParent, 
            LinearLayout.LayoutParams.MatchParent);
        SetMargins(layoutParams, margin);
        return layoutParams;
    }

    private static ConstraintLayout.LayoutParams CreateConstraintLayoutParams(ModuleMargin margin)
    {
        ConstraintLayout.LayoutParams layoutParams = new(
            LinearLayout.LayoutParams.MatchParent, 
            LinearLayout.LayoutParams.MatchParent);
        SetMargins(layoutParams, margin);
        return layoutParams;
    }

    private static LinearLayout.LayoutParams CreateLinearLayoutParams(ModuleMargin margin)
    {
        LinearLayout.LayoutParams layoutParams = new(
            LinearLayout.LayoutParams.MatchParent, 
            LinearLayout.LayoutParams.MatchParent);
        SetMargins(layoutParams, margin);
        return layoutParams;
    }

    private static FrameLayout.LayoutParams CreateFrameLayoutParams(ModuleMargin margin)
    {
        FrameLayout.LayoutParams layoutParams = new(
            LinearLayout.LayoutParams.MatchParent, 
            LinearLayout.LayoutParams.MatchParent);
        SetMargins(layoutParams, margin);
        return layoutParams;
    }

    private static void SetMargins(ViewGroup.MarginLayoutParams layoutParams, ModuleMargin margin)
    {
        layoutParams.TopMargin = margin.Top;
        layoutParams.BottomMargin = margin.Bottom;
        layoutParams.LeftMargin = margin.Left;
        layoutParams.RightMargin = margin.Right;
    }

    private static void ApplyMainLayoutMargins(View mainLayout, ModuleMargin mainViewMargin)
    {
        FrameLayout.LayoutParams tileLayoutParamsMain = new(
            LinearLayout.LayoutParams.MatchParent, 
            LinearLayout.LayoutParams.MatchParent);
        SetMargins(tileLayoutParamsMain, mainViewMargin);
        mainLayout.LayoutParameters = tileLayoutParamsMain;
    }

    private static void ConfigurePortraitLinearLayout(
        LinearLayout mainLayout, 
        View topleftLayout, 
        View bottomRightLayout, 
        ModuleMargin subViewMargin, 
        int subViewMarginBetween)
    {
        mainLayout.Orientation = Android.Widget.Orientation.Vertical;

        LinearLayout.LayoutParams tileLayoutParams1 = new(
            LinearLayout.LayoutParams.MatchParent, 
            LinearLayout.LayoutParams.WrapContent)
        {
            Height = 0,
            Weight = 1,
            TopMargin = subViewMargin.Top,
            BottomMargin = subViewMarginBetween,
            LeftMargin = subViewMargin.Left,
            RightMargin = subViewMargin.Right
        };

        LinearLayout.LayoutParams tileLayoutParams2 = new(
            LinearLayout.LayoutParams.MatchParent, 
            LinearLayout.LayoutParams.WrapContent)
        {
            Height = 0,
            Weight = 1,
            TopMargin = subViewMarginBetween,
            BottomMargin = subViewMargin.Bottom,
            LeftMargin = subViewMargin.Left,
            RightMargin = subViewMargin.Right
        };

        topleftLayout.LayoutParameters = tileLayoutParams1;
        bottomRightLayout.LayoutParameters = tileLayoutParams2;
    }

    private static void ConfigureLandscapeLinearLayout(
        LinearLayout mainLayout, 
        View topleftLayout, 
        View bottomRightLayout, 
        ModuleMargin subViewMargin, 
        int subViewMarginBetween)
    {
        mainLayout.Orientation = Android.Widget.Orientation.Horizontal;

        LinearLayout.LayoutParams tileLayoutParams1 = new(
            LinearLayout.LayoutParams.WrapContent, 
            LinearLayout.LayoutParams.MatchParent)
        {
            Width = 0,
            Weight = 1,
            TopMargin = subViewMargin.Top,
            BottomMargin = subViewMargin.Bottom,
            LeftMargin = subViewMargin.Left,
            RightMargin = subViewMarginBetween
        };

        LinearLayout.LayoutParams tileLayoutParams2 = new(
            LinearLayout.LayoutParams.WrapContent, 
            LinearLayout.LayoutParams.MatchParent)
        {
            Width = 0,
            Weight = 1,
            TopMargin = subViewMargin.Top,
            BottomMargin = subViewMargin.Bottom,
            LeftMargin = subViewMarginBetween,
            RightMargin = subViewMargin.Right
        };

        topleftLayout.LayoutParameters = tileLayoutParams1;
        bottomRightLayout.LayoutParameters = tileLayoutParams2;
    }

    private static Android.Content.Res.Orientation ConfigurePortraitConstraintLayoutAndReturnOrientation(
        ConstraintLayout mainLayout, 
        ConstraintLayout topleftLayout, 
        View bottomRightLayout, 
        ModuleMargin subViewMargin, 
        int subViewMarginBetween, 
        bool bottomRightLayoutIsBottomSheet, 
        bool square)
    {
        ConstraintLayout.LayoutParams tileLayoutParams1 = new(topleftLayout.LayoutParameters!)
        {
            BottomToBottom = ConstraintLayout.LayoutParams.Unset,
            BottomToTop = ConstraintLayout.LayoutParams.Unset,
            TopToTop = mainLayout.Id,
            LeftToLeft = mainLayout.Id,
            RightToRight = mainLayout.Id,
            TopMargin = subViewMargin.Top,
            LeftMargin = subViewMargin.Left,
            RightMargin = subViewMargin.Right
        };

        if (!bottomRightLayoutIsBottomSheet)
        {
            tileLayoutParams1.BottomToTop = bottomRightLayout.Id;
            tileLayoutParams1.BottomMargin = subViewMarginBetween;
        }
        else
        {
            tileLayoutParams1.BottomToBottom = mainLayout.Id;
            tileLayoutParams1.BottomMargin = subViewMargin.Bottom + 
                AppLayout.AppStyle!.BottomSheetPeekHeight + 
                AppLayout.AppSize!.LayoutBaseSize;
        }

        if (square) tileLayoutParams1.DimensionRatio = "1:1";

        ConstraintLayout.LayoutParams tileLayoutParams2 = new(bottomRightLayout.LayoutParameters!)
        {
            TopToTop = ConstraintLayout.LayoutParams.Unset,
            TopToBottom = ConstraintLayout.LayoutParams.Unset,
            LeftToLeft = mainLayout.Id,
            RightToRight = mainLayout.Id,
            BottomToBottom = mainLayout.Id,
            BottomMargin = subViewMargin.Bottom,
            LeftMargin = subViewMargin.Left,
            RightMargin = subViewMargin.Right
        };

        if (!bottomRightLayoutIsBottomSheet)
        {
            tileLayoutParams2.TopToBottom = topleftLayout.Id;
            tileLayoutParams2.TopMargin = subViewMarginBetween;
        }
        else
        {
            tileLayoutParams2.TopToTop = mainLayout.Id;
            tileLayoutParams2.TopMargin = subViewMargin.Top;
        }

        if (square) tileLayoutParams2.DimensionRatio = "1:1";

        topleftLayout.LayoutParameters = tileLayoutParams1;
        bottomRightLayout.LayoutParameters = tileLayoutParams2;

        return Android.Content.Res.Orientation.Portrait;
    }

    private static Android.Content.Res.Orientation ConfigureLandscapeConstraintLayoutAndReturnOrientation(
        ConstraintLayout mainLayout, 
        ConstraintLayout topleftLayout, 
        View bottomRightLayout, 
        ModuleMargin subViewMargin, 
        int subViewMarginBetween, 
        bool square)
    {
        ConstraintLayout.LayoutParams tileLayoutParams1 = new(topleftLayout.LayoutParameters!)
        {
            TopToTop = mainLayout.Id,
            LeftToLeft = mainLayout.Id,
            RightToRight = ConstraintLayout.LayoutParams.Unset,
            RightToLeft = bottomRightLayout.Id,
            BottomToBottom = mainLayout.Id,
            TopMargin = subViewMargin.Top,
            BottomMargin = subViewMargin.Bottom,
            LeftMargin = subViewMargin.Left,
            RightMargin = subViewMarginBetween
        };

        if (square) tileLayoutParams1.DimensionRatio = "1:1";

        ConstraintLayout.LayoutParams tileLayoutParams2 = new(bottomRightLayout.LayoutParameters!)
        {
            TopToTop = mainLayout.Id,
            LeftToLeft = ConstraintLayout.LayoutParams.Unset,
            LeftToRight = topleftLayout.Id,
            RightToRight = mainLayout.Id,
            BottomToBottom = mainLayout.Id,
            TopMargin = subViewMargin.Top,
            BottomMargin = subViewMargin.Bottom,
            LeftMargin = subViewMarginBetween,
            RightMargin = subViewMargin.Right
        };

        if (square) tileLayoutParams2.DimensionRatio = "1:1";

        topleftLayout.LayoutParameters = tileLayoutParams1;
        bottomRightLayout.LayoutParameters = tileLayoutParams2;

        return Android.Content.Res.Orientation.Landscape;
    }

    private static Android.Content.Res.Orientation SetConstraintLayoutWithFragmentsInternal(
        ConstraintLayout mainLayout,
        FragmentContainerView topleftLayout,
        FragmentContainerView bottomRightLayout,
        AppLayout.AppModuleFrameStyle frameStyle,
        ModuleMargin innerMargin)
    {
        try
        {
            var retOrientation = DetermineOrientation(mainLayout);
            var (mainViewMargin, subViewMargin, subViewMarginBetween) = CalculateMargins(innerMargin, frameStyle);

            if (retOrientation == Android.Content.Res.Orientation.Portrait)
            {
                ConfigurePortraitConstraintLayoutFragments(mainLayout, topleftLayout, bottomRightLayout, subViewMargin, subViewMarginBetween);
            }
            else
            {
                ConfigureLandscapeConstraintLayoutFragments(mainLayout, topleftLayout, bottomRightLayout, subViewMargin, subViewMarginBetween);
            }

            ApplyMainLayoutMargins(mainLayout, mainViewMargin);
            AppLayout.SetTileShadow(mainLayout, topleftLayout, bottomRightLayout, frameStyle);
            return retOrientation;
        }
        catch
        {
            return AppLayout.AppSize!.Orientation;
        }
    }

    private static void ConfigurePortraitConstraintLayoutFragments(
        ConstraintLayout mainLayout,
        FragmentContainerView topleftLayout,
        FragmentContainerView bottomRightLayout,
        ModuleMargin subViewMargin,
        int subViewMarginBetween)
    {
        ConstraintLayout.LayoutParams tileLayoutParams1 = new(0, 0)
        {
            TopToTop = mainLayout.Id,
            BottomToTop = bottomRightLayout.Id,
            LeftToLeft = mainLayout.Id,
            RightToRight = mainLayout.Id,
            TopMargin = subViewMargin.Top,
            BottomMargin = subViewMarginBetween,
            LeftMargin = subViewMargin.Left,
            RightMargin = subViewMargin.Right
        };

        ConstraintLayout.LayoutParams tileLayoutParams2 = new(0, 0)
        {
            TopToBottom = topleftLayout.Id,
            BottomToBottom = mainLayout.Id,
            LeftToLeft = mainLayout.Id,
            RightToRight = mainLayout.Id,
            TopMargin = subViewMarginBetween,
            BottomMargin = subViewMargin.Bottom,
            LeftMargin = subViewMargin.Left,
            RightMargin = subViewMargin.Right
        };

        topleftLayout.LayoutParameters = tileLayoutParams1;
        bottomRightLayout.LayoutParameters = tileLayoutParams2;
    }

    private static void ConfigureLandscapeConstraintLayoutFragments(
        ConstraintLayout mainLayout,
        FragmentContainerView topleftLayout,
        FragmentContainerView bottomRightLayout,
        ModuleMargin subViewMargin,
        int subViewMarginBetween)
    {
        ConstraintLayout.LayoutParams tileLayoutParams1 = new(0, 0)
        {
            TopToTop = mainLayout.Id,
            BottomToBottom = mainLayout.Id,
            LeftToLeft = mainLayout.Id,
            RightToLeft = bottomRightLayout.Id,
            TopMargin = subViewMargin.Top,
            BottomMargin = subViewMargin.Bottom,
            LeftMargin = subViewMargin.Left,
            RightMargin = subViewMarginBetween
        };

        ConstraintLayout.LayoutParams tileLayoutParams2 = new(0, 0)
        {
            TopToTop = mainLayout.Id,
            BottomToBottom = mainLayout.Id,
            LeftToRight = topleftLayout.Id,
            RightToRight = mainLayout.Id,
            TopMargin = subViewMargin.Top,
            BottomMargin = subViewMargin.Bottom,
            LeftMargin = subViewMarginBetween,
            RightMargin = subViewMargin.Right
        };

        topleftLayout.LayoutParameters = tileLayoutParams1;
        bottomRightLayout.LayoutParameters = tileLayoutParams2;
    }
}