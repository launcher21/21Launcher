using Android.Content.Res;
using Android.Views;
using AndroidX.DrawerLayout.Widget;
using AndroidX.Fragment.App;
using AndroidX.ViewPager2.Widget;

namespace Launcher21;

public static partial class AppLayout
{
    public static void SetMainViewAppContainerLayout(FragmentContainerView viewAppContainer)
    {
        try
        {
            if (viewAppContainer is null || AppSize is null || AppStyle is null)
                return;

            if (AppsLaunchMode == AppsLaunchModes.Inside)
            {
                if (viewAppContainer.LayoutParameters is not ViewGroup.MarginLayoutParams myParams)
                    return;

                int myMargin = GetOuterMargin() + AppStyle.ModuleMargin;

                if (AppSize.Orientation == Android.Content.Res.Orientation.Portrait)
                {
                    myParams.TopMargin = (AppSize.Height / 2) + AppStyle.ModuleMargin;
                    myParams.BottomMargin = GetNavigationBarHeight();
                    myParams.LeftMargin = myMargin;
                    myParams.RightMargin = myMargin;
                }
                else
                {
                    myParams.TopMargin = myMargin + AppStyle.AppTopTabBarHeight + AppStyle.PageMarginTop;
                    myParams.BottomMargin = myMargin + AppStyle.AppBottomNavBarHeight + AppStyle.PageMarginBottom;
                    myParams.LeftMargin = (AppSize.Width / 2) + AppStyle.ModuleMargin;
                    myParams.RightMargin = myMargin;
                }
                
                viewAppContainer.LayoutParameters = myParams;
                viewAppContainer.Visibility = ViewStates.Visible;
            }
            else
            {
                viewAppContainer.Visibility = ViewStates.Gone;
            }
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    public static void SetMainViewMargin(ViewGroup viewMainLayout)
    {
        try
        {
            if (viewMainLayout is null)
                    return;

                if (viewMainLayout.LayoutParameters is not ViewGroup.MarginLayoutParams myParams)
                    return;

                int myMargin = GetOuterMargin();

                myParams.TopMargin = myMargin;
                myParams.BottomMargin = myMargin;
                myParams.LeftMargin = myMargin;
                myParams.RightMargin = myMargin;

                viewMainLayout.LayoutParameters = myParams;
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    public static int GetOuterMargin()
    {
        try
        {
            if (AppStyle is null || AppSize is null)
                return 0;

            return AppStyle.AppOuterMargin switch
            {
                0 => 0,
                1 => AppSize.LayoutBaseSize,
                2 => AppSize.LayoutBaseSize * 2,
                3 => AppSize.LayoutBaseSize * 3,
                _ => 0
            };
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public static void SetMainViewCoverSheetStyle(LinearLayout linearLayoutCoverSheet, bool isInitilize = false)
    {
        try
        {
            if (linearLayoutCoverSheet is null || AppStyle is null)
                return;

            var myParams = new DrawerLayout.LayoutParams(linearLayoutCoverSheet.LayoutParameters!);
            myParams.LeftMargin = AppStyle.PageMarginLeft;
            myParams.TopMargin = AppStyle.PageMarginTop;
            myParams.RightMargin = AppStyle.PageMarginRight;
            myParams.BottomMargin = AppStyle.PageMarginBottom;

            linearLayoutCoverSheet.LayoutParameters = myParams;
            SetAppBackgroundStyle(linearLayoutCoverSheet, AppModeCurrent, false, isInitilize);
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    public static void SetMainViewPagerMargin(ViewPager2 viewPager)
    {
        try
        {
            if (viewPager is null || AppSize is null || AppStyle is null)
                return;

            bool withMargin = true;
            if (viewPager.Tag is not null && viewPager.Tag is Java.Lang.Integer javaInt)
            {
                withMargin = javaInt.IntValue() == 0;
            }

            if (viewPager.LayoutParameters is not ViewGroup.MarginLayoutParams myParams)
                return;

            myParams.LeftMargin = 0;
            myParams.TopMargin = 0;
            myParams.RightMargin = 0;
            myParams.BottomMargin = 0;

            if (withMargin)
            {
                if (AppSize.Orientation == Android.Content.Res.Orientation.Portrait)
                {
                    viewPager.SetPadding(
                        AppStyle.PageMarginLeft, 
                        AppStyle.PageMarginTop, 
                        AppStyle.PageMarginRight, 
                        0);
                    myParams.BottomMargin = AppStyle.PageMarginBottom + AppStyle.AppBottomNavBarHeight;
                }
                else
                {
                    viewPager.SetPadding(
                        AppStyle.PageMarginLeft, 
                        AppStyle.PageMarginTop, 
                        0, 
                        0);
                    myParams.RightMargin = AppStyle.PageMarginRight;
                    myParams.BottomMargin = AppStyle.PageMarginBottom + AppStyle.AppBottomNavBarHeight;
                }
            }
            else
            {
                viewPager.SetPadding(0, 0, 0, 0);
            }
            
            viewPager.LayoutParameters = myParams;
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    public static void SetHeaderRowMargin(FrameLayout frameLayout)
    {
        try
        {
            if (frameLayout is null || AppStyle is null)
                return;

            if (frameLayout.LayoutParameters is not ViewGroup.MarginLayoutParams myParams)
                return;

            myParams.TopMargin = AppStyle.PageMarginTop;

            // Keep the header row (and the clock it contains) aligned with the
            // same horizontal bounds as constraintLayoutMainInner, which is
            // inset by GetOuterMargin(). Otherwise the outer margin difference
            // between light/dark mode can make tabs extend under the clock.
            int myMargin = GetOuterMargin();
            myParams.LeftMargin = myMargin;
            myParams.RightMargin = myMargin;

            frameLayout.LayoutParameters = myParams;
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    private static void SetImageButtonMenuStyle(View mainView)
    {
        try
        {
            if (mainView is null || AppStyle is null)
                return;

            var buttonToSet = mainView.FindViewById<ImageButton>(Resource.Id.imageButtonMenu);
            if (buttonToSet is null)
                return;

            // Use a larger touch target while keeping the icon visually the same size.
            // Extra space is added below the icon so it stays top-aligned.
            int iconSize = AppStyle.AppTopTabBarHeight;
            int touchPadding = iconSize / 3;
            int touchSize = iconSize + touchPadding * 2;

            var myParams = new FrameLayout.LayoutParams(touchSize, touchSize)
            {
                TopMargin = 0,
                LeftMargin = Math.Max(0, AppStyle.AppBarsSideMargin - touchPadding),
                RightMargin = AppStyle.AppBarsSideMargin,
                BottomMargin = 0
            };

            buttonToSet.LayoutParameters = myParams;
            buttonToSet.SetPadding(touchPadding, 0, touchPadding, touchPadding * 2);
            buttonToSet.ImageTintList = ColorStateList.ValueOf(AppStyle.ColorText);
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    private static void SetQuickLaunchButtonStyle(LinearLayout extraButtons)
    {
        try
        {
            if (extraButtons is null || AppStyle is null || AppSize is null)
                return;

            if (extraButtons.LayoutParameters is not ViewGroup.MarginLayoutParams myParams)
                return;

            myParams.SetMargins(
                GetOuterMargin(), 
                0, 
                GetOuterMargin(), 
                AppStyle.PageMarginBottom);
            myParams.Height = AppStyle.AppBottomNavBarHeight;

            extraButtons.LayoutParameters = myParams;

            for (int i = 0; i < extraButtons.ChildCount; i++)
            {
                var curView = extraButtons.GetChildAt(i);
                if (curView is null)
                    continue;

                if (curView is ImageView)
                {
                    curView.LayoutParameters!.Height = (int)(AppStyle.AppBottomNavBarHeight * 0.8);
                }
            }
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }
}
