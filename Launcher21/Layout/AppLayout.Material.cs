using Android.Content.Res;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.CoordinatorLayout.Widget;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.Tabs;
using Google.Android.Material.TextField;
using AG = Android.Graphics;

namespace Launcher21;

public static partial class AppLayout
{
    public static void SetBottomSheetStyle(ConstraintLayout bottomSheet, int maxHeight = -1)
    {
        try
        {
            if (bottomSheet is null || AppStyle is null)
                return;

            var tag = NullToString(bottomSheet.Tag).ToLowerInvariant();
            
            if (!tag.StartsWith("bottom"))
                return;

            ConfigureBottomSheetAppearance(bottomSheet, tag);
            ConfigureBottomSheetBehavior(bottomSheet, tag, maxHeight);
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    private static void ConfigureBottomSheetAppearance(ConstraintLayout bottomSheet, string tag)
    {
        if (tag == "bottomsheetoptional" && AppsLaunchMode != AppsLaunchModes.Inside)
        {
            bottomSheet.SetBackgroundColor(AG.Color.Transparent);
            bottomSheet.SetBackgroundResource(Resource.Drawable.Blank);
        }
        else
        {
            float radius = DpToPixel(AppStyle!.CardCorners);
            var background = new GradientDrawable();
            background.SetShape(ShapeType.Rectangle);
            background.SetColor(AppStyle.ColorBackgroundAlternativ);
            background.SetCornerRadii(
            [
                radius, radius,
                radius, radius,
                0f, 0f,
                0f, 0f
            ]);

            bottomSheet.BackgroundTintList = null;
            bottomSheet.Background = background;
        }
    }

    private static void ConfigureBottomSheetBehavior(ConstraintLayout bottomSheet, string tag, int maxHeight)
    {
        var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
        bottomSheetBehavior.GestureInsetBottomIgnored = true;

        int peekHeight = tag == "bottomcontrol" 
            ? AppStyle!.ButtomControlHeight 
            : AppStyle!.BottomSheetPeekHeight;
        
        bottomSheetBehavior.SetPeekHeight(peekHeight, false);

        if (maxHeight > 0)
        {
            bottomSheetBehavior.MaxHeight = maxHeight;
        }
    }

    public static void SetTextInputEditTextStyle(TextInputEditText textInputEditView)
    {
        try
        {
            if (textInputEditView is null || AppStyle is null)
                return;

            textInputEditView.SetTextColor(AppStyle.ColorText);
            textInputEditView.SetHintTextColor(AppStyle.ColorText);
            textInputEditView.SetHighlightColor(AppStyle.ColorAccent);
            textInputEditView.BackgroundTintList = ColorStateList.ValueOf(AppStyle.ColorAccent);

            if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
            {
                textInputEditView.TextCursorDrawable?.SetTint(AppStyle.ColorAccent);
            }
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    public static void SetBottomSheetDragHandleStyle(BottomSheetDragHandleView dragHandle)
    {
        try
        {
            if (dragHandle is null || AppStyle is null)
                return;

            dragHandle.SetColorFilter(AppStyle.ColorAccent);
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    private static void SetNavigationViewStyle(Google.Android.Material.Navigation.NavigationView nv)
    {
        try
        {
            if (nv is null || AppStyle is null)
                return;

            nv.SetBackgroundColor(AppStyle.ColorBackground);
            nv.ItemVerticalPadding = 0;
            nv.ItemIconPadding = 0;
            nv.SubheaderInsetEnd = 0;
            nv.SubheaderInsetStart = 0;

            var foregroundColorStates = new ColorStateList(
                [
                    [-Android.Resource.Attribute.StateEnabled],
                    [Android.Resource.Attribute.StateEnabled],
                    [Android.Resource.Attribute.StateChecked],
                    [Android.Resource.Attribute.StatePressed],
                    []
                ],
                [
                    AppStyle.ColorButton,
                    AppStyle.ColorText,
                    AppStyle.ColorAccent,
                    AppStyle.ColorAccent,
                    AppStyle.ColorText
                ]);

            nv.ItemIconTintList = foregroundColorStates;
            nv.ItemTextColor = foregroundColorStates;

            ApplyMenuItemStyles(nv.Menu);
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    private static void ApplyMenuItemStyles(IMenu menu)
    {
        if (menu is null)
            return;

        for (int i = 0; i < menu.Size(); i++)
        {
            try
            {
                var menuItem = menu.GetItem(i);
                if (menuItem is null)
                    continue;

                SetMenuItemFont(menuItem);

                var subMenu = menuItem.SubMenu;
                if (subMenu is not null && subMenu.Size() > 0)
                {
                    for (int j = 0; j < subMenu.Size(); j++)
                    {
                        var subMenuItem = subMenu.GetItem(j);
                        if (subMenuItem is not null)
                        {
                            SetMenuItemFont(subMenuItem);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Consider logging the exception
            }
        }
    }

    private static void SetBottomNavigationStyle(
        Google.Android.Material.BottomNavigation.BottomNavigationView bnv, 
        AG.Color textColor, 
        AG.Color accentColor)
    {
        try
        {
            if (bnv is null || AppStyle is null)
                return;

            bnv.SetPaddingRelative(0, 0, 0, 0);

            var iconColorStates = new ColorStateList(
                [
                    [-Android.Resource.Attribute.StateChecked],
                    [Android.Resource.Attribute.StateSelected]
                ],
                [textColor, accentColor]);

            bnv.ItemIconTintList = iconColorStates;
            bnv.ItemTextColor = iconColorStates;
            bnv.ItemIconSize = (int)(AppStyle.AppBottomNavBarHeight * 0.7);
            bnv.BackgroundTintList = ColorStateList.ValueOf(AppStyle.ColorAccent);

            var layoutParams = new LinearLayout.LayoutParams(bnv.LayoutParameters)
            {
                Height = AppStyle.AppBottomNavBarHeight,
                Width = 0,
                Weight = 5
            };
            bnv.LayoutParameters = layoutParams;
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    public static void SetFABStyle(Google.Android.Material.FloatingActionButton.FloatingActionButton fabButton)
    {
        try
        {
            if (fabButton is null || AppStyle is null || AppSize is null)
                return;

            ConfigureFABAppearance(fabButton);
            ConfigureFABMargins(fabButton);
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    private static void ConfigureFABAppearance(Google.Android.Material.FloatingActionButton.FloatingActionButton fabButton)
    {
        float[] hsv = new float[3];
        AG.Color.ColorToHSV(AppStyle!.ColorBackground, hsv);
        hsv[2] = hsv[2] == 0 ? 0.15f : hsv[2] * 0.95f;

        fabButton.BackgroundTintList = ColorStateList.ValueOf(AG.Color.HSVToColor(hsv));
        fabButton.ImageTintList = ColorStateList.ValueOf(AppStyle.ColorText);

        int fabSize = Math.Clamp(
            AppStyle.FAButtonSize,
            DpToPixel(32),   // minimum: always tappable
            DpToPixel(56));  // maximum: standard normal FAB

        fabButton.Elevation = fabSize / 5;
        fabButton.CustomSize = fabSize;
        fabButton.SetMaxImageSize(fabSize / 2);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<View, System.Runtime.CompilerServices.StrongBox<int>> FabOuterInsets = new();

    /// <summary>
    /// Pages embedded in a framed container (e.g. the Home slideshow) get an extra frame around their content.
    /// FABs inside <paramref name="container"/> move that far towards the right edge so they line up with the FABs of other pages.
    /// </summary>
    public static void SetFabOuterInsetRight(View container, int insetPx)
    {
        FabOuterInsets.AddOrUpdate(container, new System.Runtime.CompilerServices.StrongBox<int>(Math.Max(0, insetPx)));
    }

    private static int GetFabOuterInsetRight(View fabButton)
    {
        IViewParent? parent = fabButton.Parent;
        while (parent is not null)
        {
            if (parent is View parentView && FabOuterInsets.TryGetValue(parentView, out var inset))
                return inset.Value;
            parent = parent.Parent;
        }
        return 0;
    }

    private static void ConfigureFABMargins(Google.Android.Material.FloatingActionButton.FloatingActionButton fabButton)
    {
        var tag = NullToString(fabButton.Tag).ToLowerInvariant();
        bool isCompact = tag == "bottomcontrolcompact";
        
        // ? Reduce all margins in CompactMode (same principle as skipping ModuleMargins in DevicesList)
        int marginAll = isCompact 
            ? AppSize!.LayoutBaseSize / 2 
            : AppSize!.LayoutBaseSize;
        
        int marginBottom = CalculateFABBottomMargin(fabButton);
        int outerInset = GetFabOuterInsetRight(fabButton);

        switch (fabButton.LayoutParameters)
        {
            case FrameLayout.LayoutParams frameParams:
                SetMargins(frameParams, marginAll, marginBottom, outerInset);
                fabButton.LayoutParameters = frameParams;
                break;
            case LinearLayout.LayoutParams linearParams:
                SetMargins(linearParams, marginAll, marginBottom, outerInset);
                fabButton.LayoutParameters = linearParams;
                break;
            case ConstraintLayout.LayoutParams constraintParams:
                SetMargins(constraintParams, marginAll, marginBottom, outerInset);
                fabButton.LayoutParameters = constraintParams;
                break;
            case CoordinatorLayout.LayoutParams coordinatorParams:
                // FABs positioned via layout_gravity in a CoordinatorLayout (e.g. fabNotesAdd)
                // sit inside a root whose content already carries the module margin. A larger
                // margin here moves the FAB further away from the edge (up/left); increase it
                // slightly so its position matches the other pages' FAB more closely.
                int coordinatorMargin = marginAll + DpToPixel(2);
                int coordinatorMarginBottom = marginBottom + DpToPixel(2);
                SetMargins(coordinatorParams, coordinatorMargin, coordinatorMarginBottom, outerInset);
                fabButton.LayoutParameters = coordinatorParams;
                break;
        }
    }

    private static int CalculateFABBottomMargin(Google.Android.Material.FloatingActionButton.FloatingActionButton fabButton)
    {
        int marginBottom = AppSize!.LayoutBaseSize;
        var tag = NullToString(fabButton.Tag).ToLowerInvariant();

        // The drop shadow extends downward by roughly the elevation value.
        // Adding it to the bottom margin ensures the shadow clears the bottom navigation bar,
        // which is drawn as a sibling view on top of the fragment's FrameLayout.
        int shadowOffset = (int)fabButton.Elevation;

        return tag switch
        {
            "bottomsheet" => marginBottom + AppStyle!.BottomSheetPeekHeight + shadowOffset,
            "bottomcontrol" => marginBottom + AppStyle!.ButtomControlHeight + shadowOffset,
            "bottomcontrolcompact" => (marginBottom / 2) + AppStyle!.ButtomControlCompactHeight + shadowOffset,
            "buttonrow2" => marginBottom + (int)(AppStyle!.FAButtonSize * 1.25) + shadowOffset,
            _ => marginBottom + shadowOffset
        };
    }

    private static void SetMargins(ViewGroup.MarginLayoutParams layoutParams, int marginAll, int marginBottom, int rightInset = 0)
    {
        layoutParams.TopMargin = marginAll;
        layoutParams.BottomMargin = marginBottom;
        layoutParams.LeftMargin = marginAll;
        layoutParams.RightMargin = Math.Max(0, marginAll - rightInset);
    }

    public static void SetTabStyle(TabLayout tabToSet)
    {
        try
        {
            if (tabToSet is null || AppStyle is null || AppSize is null)
                return;

            int sideMargin = CalculateTabSideMargin(tabToSet);
            ConfigureTabLayoutParams(tabToSet, sideMargin);
            ConfigureTabAppearance(tabToSet, sideMargin);

            SetTabItemsStyle(tabToSet);
            tabToSet.SelectTab(tabToSet.GetTabAt(tabToSet.SelectedTabPosition));

            // AutoSize caches its computed text size and only recomputes it when
            // the TextView's text or dimensions actually change. On a mode switch
            // the tab labels keep their exact same text, so AutoSize reuses the
            // stale (larger) size from the previous pass instead of recomputing
            // against the current width. Briefly forcing the label text to
            // change and back triggers a real AutoSize re-measure - but the
            // LayoutParams we just assigned above have not been measured/laid
            // out yet at this point, so the TextViews still report their old
            // width. Defer the recalculation until after the pending layout
            // pass has applied the new margins/width, so AutoSize measures
            // against the final, correct width.
            tabToSet.Post(() => ForceTabTextAutoSizeRecalculation(tabToSet));
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    private static void ForceTabTextAutoSizeRecalculation(TabLayout tabToSet)
    {
        try
        {
            if (tabToSet.Handle == IntPtr.Zero || !tabToSet.IsAttachedToWindow)
                return;

            var labels = new List<TextView>();
            CollectTabLabelTextViews(tabToSet, labels);

            foreach (var tv in labels)
            {
                var originalText = tv.Text;
                tv.Text = "XYZ";
                tv.Text = originalText;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static int CalculateTabSideMargin(TabLayout tabToSet)
    {
        var tag = NullToString(tabToSet.Tag).ToLowerInvariant();
        if (tag == "nosidemargin")
            return 0;

        // The tab bar shares its row with the overlaid header (menu button on the
        // left, clock on the right, see topHeaderRow/textViewTopClock). That header
        // row is inset horizontally by GetOuterMargin(), which can differ between
        // light and dark mode (user-configurable). The tab margin must include the
        // same outer margin, otherwise a smaller outer margin in one mode moves the
        // clock closer to the edge than the reserved tab margin accounts for,
        // causing the last tab label to render under the clock after a mode switch.
        return (AppStyle!.AppBarsSideMargin + AppStyle!.AppTopTabBarHeight) * 2 + GetOuterMargin();
    }

    private static void ConfigureTabLayoutParams(TabLayout tabToSet, int sideMargin)
    {
        var myParams = new LinearLayout.LayoutParams(
            LinearLayout.LayoutParams.MatchParent, 
            LinearLayout.LayoutParams.WrapContent)
        {
            TopMargin = 0,
            LeftMargin = sideMargin,
            RightMargin = sideMargin,
            BottomMargin = 0,
            Height = AppStyle!.AppTopTabBarHeight
        };
        
        tabToSet.LayoutParameters = myParams;
        tabToSet.SetPadding(0, 0, 0, 0);
    }

    private static void ConfigureTabAppearance(TabLayout tabToSet, int sideMargin)
    {
        tabToSet.SetBackgroundColor(AG.Color.Transparent);
#pragma warning disable CS0618 // SetSelectedTabIndicatorHeight is deprecated but has no direct replacement
        tabToSet.SetSelectedTabIndicatorHeight(DpToPixel(1));
#pragma warning restore CS0618
        tabToSet.SetSelectedTabIndicatorColor(AppStyle!.ColorAccent);
        tabToSet.SetTabTextColors(AppStyle!.ColorText, AppStyle!.ColorText);

        bool isPortraitOrNoMargin = AppSize!.Orientation == Android.Content.Res.Orientation.Portrait || sideMargin == 0;
        int maxFixedTabs = AppSize!.Orientation == Android.Content.Res.Orientation.Landscape ? 10 : 5;

        if (tabToSet.TabCount > maxFixedTabs)
        {
            tabToSet.TabGravity = TabLayout.GravityStart;
            tabToSet.TabMode = TabLayout.ModeScrollable;
        }
        else if (isPortraitOrNoMargin)
        {
            tabToSet.TabGravity = TabLayout.GravityFill;
            // Always use ModeFixed here: it distributes tabs to exactly fill the
            // TabLayout's own width, which is constrained by the sideMargin we
            // just applied. ModeScrollable would size tabs by content width
            // instead, so a slightly wider AutoSize font after a mode switch
            // could make the tab strip overflow past the reserved margin and
            // render under the header row's clock (textViewTopClock).
            tabToSet.TabMode = TabLayout.ModeFixed;
        }
        else
        {
            tabToSet.TabGravity = TabLayout.GravityCenter;
            tabToSet.TabMode = TabLayout.ModeAuto;
        }
    }

    public static void SetTabItemsStyle(ViewGroup viewGroup)
    {
        try
        {
            if (viewGroup is null || AppStyle is null || AppSize is null)
                return;

            for (int i = 0; i < viewGroup.ChildCount; i++)
            {
                var curView = viewGroup.GetChildAt(i);
                if (curView is null)
                    continue;

                if (curView is TextView textView)
                {
                    ConfigureTextViewStyle(textView);
                }
                else if (curView is ImageView imageView && imageView.Id == Android.Resource.Id.Icon)
                {
                    if (AppStyle is not null)
                        imageView.SetColorFilter(new AG.PorterDuffColorFilter(
                            AppStyle.ColorText, AG.PorterDuff.Mode.SrcIn!));
                }
                else if (curView is ViewGroup curViewGroup)
                {
                    SetTabItemsStyle(curViewGroup);
                }
            }
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    // Tag prefix used to remember the uniform text size (in px) applied to a
    // TabLayout's tab labels. Once set, re-styling (mode switch) re-applies the
    // same fixed size to every tab label, so the tabs remain visually identical
    // across theme changes and no AutoSize re-run can grow the text.
    private const string TabTextSizeTagPrefix = "tabtextsize:";

    private static void ConfigureTextViewStyle(TextView textView)
    {
        try
        {
            if (AppStyle is null || AppSize is null)
                return;

            textView.SetAllCaps(true);
            textView.Typeface = AppStyle.FontTypeFace;
            textView.SetTextColor(AppStyle.ColorText);
            textView.SetPadding(0, 0, 0, 0);
            textView.SetMaxLines(1);

            if (textView.LayoutParameters is not null)
            {
                var myParams = new LinearLayout.LayoutParams(
                    textView.LayoutParameters.Width,
                    textView.LayoutParameters.Height);
                myParams.SetMargins(0, 0, 0, 0);
                textView.LayoutParameters = myParams;
            }

            var context = Android.App.Application.Context;
            if (context?.Resources is null)
                return;

            int fontMaxSizeInPx = AppSize.IsTablet
                ? context.Resources.GetDimensionPixelSize(Resource.Dimension.fontSizeSmall)
                : context.Resources.GetDimensionPixelSize(Resource.Dimension.fontSizeVerySmall);

            textView.SetAutoSizeTextTypeUniformWithConfiguration(
                3,
                fontMaxSizeInPx,
                1,
                (int)Android.Util.ComplexUnitType.Px);
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    private static void CollectTabLabelTextViews(ViewGroup viewGroup, List<TextView> result)
    {
        for (int i = 0; i < viewGroup.ChildCount; i++)
        {
            var child = viewGroup.GetChildAt(i);
            if (child is null) continue;

            if (child is TextView tv)
                result.Add(tv);
            else if (child is ViewGroup vg)
                CollectTabLabelTextViews(vg, result);
        }
    }
}
