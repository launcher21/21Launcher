using Android.Content.Res;
using Android.Graphics.Drawables;
using Android.Views;
using AndroidX.CardView.Widget;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using AndroidX.SwipeRefreshLayout.Widget;
using Microsoft.Maui.ApplicationModel;
using static Launcher21.AppDimension;
using AG = Android.Graphics;
using Space = Android.Widget.Space;

namespace Launcher21;

public static partial class AppLayout
{
    // Constants for tag values (only ones not defined in StandardViews.cs)
    private const string TagBackgroundColorAccentStyling = "backgroundcoloraccent";
    private const int AlertDialogButtonPositive = -1;
    private const int AlertDialogButtonNegative = -2;
    private const int AlertDialogButtonNeutral = -3;

    public static void AppLayoutApply(ViewGroup viewToLayout)
    {
        ArgumentNullException.ThrowIfNull(viewToLayout);

        try
        {
            Platform.CurrentActivity?.RunOnUiThread(() =>
            {
                try
                {
                    ApplyLayoutRecursively(viewToLayout);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void ApplyLayoutRecursively(ViewGroup viewGroup)
    {
        AppLayoutApplyToView(viewGroup);

        for (int i = 0; i < viewGroup.ChildCount; i++)
        {
            View? curView = viewGroup.GetChildAt(i);
            if (curView is null) continue;

            AppLayoutApplyToView(curView);

            if (curView is ViewGroup childViewGroup)
            {
                ApplyLayoutRecursively(childViewGroup);
            }
        }
    }

    private static void AppLayoutApplyToView(View curView)
    {
        ArgumentNullException.ThrowIfNull(curView);

        try
        {
            if (AppStyle is null) return;

            switch (curView)
            {
                case Google.Android.Material.BottomSheet.BottomSheetDragHandleView drag:
                    SetBottomSheetDragHandleStyle(drag);
                    break;

                case SearchView search:
                    SetSearchViewStyle(search);
                    break;

                case Google.Android.Material.Navigation.NavigationView navView:
                    SetNavigationViewStyle(navView);
                    break;

                case Google.Android.Material.BottomNavigation.BottomNavigationView bnv:
                    SetBottomNavigationStyle(bnv, AppStyle.ColorText, AppStyle.ColorAccent);
                    break;

                case NeoShapeView neoShape
                    when neoShape.Parent is not CardView
                        && !(neoShape.Parent is View neoParent && NullToString(neoParent.Tag) == TagNoAutoStyle):
                {
                    var neoShapeBgColor = GetNormalizedTag(neoShape) == TagCardColorBackgroundAlternative
                        ? AppStyle.CardColorBackgroundAlternative
                        : AppStyle.CardColorBackground;
                    SetNeoShapeStyle(neoShape, neoShapeBgColor, elementSize: GetViewSizeHint(neoShape));
                    break;
                }

                case Google.Android.Material.MaterialSwitch.MaterialSwitch materialSwitch:
                    SetMaterialSwitchStyle(materialSwitch, AppStyle.FontTypeFace, AppStyle.ColorText, AppStyle.ColorAccent);
                    break;

                case Switch switchView:
                    SetSwitchStyle(switchView, AppStyle.FontTypeFace, AppStyle.ColorText, AppStyle.ColorAccent);
                    break;

                case Google.Android.Material.Tabs.TabLayout tabLayout:
                    SetTabStyle(tabLayout);
                    break;

                case SeekBar seekBar:
                    SetSeekBarStyle(seekBar);
                    break;

                case ProgressBar progBar:
                    SetProgressBarStyle(progBar);
                    break;

                case CardView card:
                    SetCardViewStyle(card);
                    break;

                case RadioButton radioButton:
                    SetRadioButtonStyle(radioButton, AppStyle.FontTypeFace, AppStyle.ColorText, AppStyle.ColorAccent);
                    break;

                case CheckBox checkBox:
                    SetCheckBoxStyle(checkBox, AppStyle.FontTypeFace, AppStyle.ColorText, AppStyle.ColorAccent);
                    break;

                case Google.Android.Material.FloatingActionButton.FloatingActionButton fabButton:
                    SetFABStyle(fabButton);
                    break;

                case ImageButton imageButton:
                    SetImageButtonStyle(imageButton);
                    break;

                case Button button:
                    SetButtonStyle(button);
                    break;

                case NumberPicker numberView:
                    SetNumberPickerStyle(numberView);
                    break;

                case EditText editText:
                    SetTextViewStyle(editText);
                    SetEditTextAccent(editText);
                    break;

                case TextView textView:
                    SetTextViewStyle(textView);
                    break;

                case ImageView imageView:
                    SetImageViewStyle(imageView);
                    break;

                case Spinner spinner:
                    SetSpinnerStyle(spinner);
                    break;

                case SwipeRefreshLayout swipe:
                    SetSwipeColor(swipe);
                    break;

                case Space:
                    // Intentionally do nothing for Space views
                    break;

                case ScrollView scrollView:
                    SetScrollViewStyle(scrollView);
                    break;

                case LinearLayout linearLayout:
                    SetViewColor(linearLayout);
                    break;

                case ConstraintLayout constraintLayout:
                    SetBottomSheetStyle(constraintLayout);
                    break;

                case RecyclerView recyclerView:
                    SetRecyclerViewStyle(recyclerView);
                    break;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void SetEditTextAccent(EditText editText)
    {
        if (AppStyle is null)
            return;

        var accent = ColorStateList.ValueOf(AppStyle.ColorAccent);
        editText.BackgroundTintList = accent;
        editText.SetHighlightColor(AG.Color.Argb(80, AppStyle.ColorAccent.R, AppStyle.ColorAccent.G, AppStyle.ColorAccent.B));

        if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.Q)
        {
            editText.TextCursorDrawable?.SetTint(AppStyle.ColorAccent);
            editText.TextSelectHandle?.SetTint(AppStyle.ColorAccent);
            editText.TextSelectHandleLeft?.SetTint(AppStyle.ColorAccent);
            editText.TextSelectHandleRight?.SetTint(AppStyle.ColorAccent);
        }
    }

    private static void SetScrollViewStyle(ScrollView scrollView)
    {
        ArgumentNullException.ThrowIfNull(scrollView);

        try
        {
            if (AppStyle is null)
                return;

            if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.Q)
            {
                scrollView.VerticalScrollbarThumbDrawable = new ColorDrawable(AppStyle.ColorAccent);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public static void SetViewColor(View viewToSet)
    {
        ArgumentNullException.ThrowIfNull(viewToSet);

        try
        {
            if (viewToSet.Tag is null)
                return;

            string tag = NullToString(viewToSet.Tag).ToLower(System.Globalization.CultureInfo.InvariantCulture);
            
            if (string.IsNullOrEmpty(tag) || AppStyle is null)
                return;

            AG.Color? colorToApply = tag switch
            {
                TagColorAccent => AppStyle.ColorAccent,
                TagColorForeground => AppStyle.ColorText,
                TagBackgroundColorAccentStyling => AppStyle.ColorAccent,
                TagColorAlert => AppStyle.ColorAlert,
                TagColorWarning => AppStyle.ColorWarning,
                TagColorPerfect => AppStyle.ColorOk,
                _ => TryParseColor(tag)
            };

            if (colorToApply is null)
                return;

            ApplyColorToView(viewToSet, colorToApply.Value, tag);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static AG.Color? TryParseColor(string colorString)
    {
        try
        {
            return AG.Color.ParseColor(colorString);
        }
        catch
        {
            return null;
        }
    }

    private static void ApplyColorToView(View view, AG.Color color, string tag)
    {
        var colorStateList = ColorStateList.ValueOf(color);
        bool isBackgroundTag = tag == TagBackgroundColorAccentStyling;

        switch (view)
        {
            case LinearLayout linearLayout:
                linearLayout.BackgroundTintList = colorStateList;
                break;

            case FrameLayout frameLayout:
                frameLayout.BackgroundTintList = colorStateList;
                break;

            case ImageButton imageButton:
                if (isBackgroundTag)
                {
                    imageButton.BackgroundTintList = colorStateList;
                }
                else
                {
                    // ? FIX: Only use ImageTintList to color outline strokes (not filled)
                    // Removed SetColorFilter() as it fills the entire icon shape
                    imageButton.ImageTintList = colorStateList;
                }
                break;

            case ImageView imageView:
                if (isBackgroundTag)
                {
                    imageView.BackgroundTintList = colorStateList;
                }
                else
                {
                    // ? FIX: Only use ImageTintList to color outline strokes (not filled)
                    // Removed SetColorFilter() as it fills the entire icon shape
                    imageView.ImageTintList = colorStateList;
                }
                break;

            case RecyclerView recyclerView:
                recyclerView.BackgroundTintList = colorStateList;
                break;
        }
    }

    public static void SetPopUpLayout(Dialog popupDialog, PopUpDialogSize popUpSize = PopUpDialogSize.Large)
    {
        ArgumentNullException.ThrowIfNull(popupDialog);

        if (popupDialog.Window is null)
            return;

        DialogMinimizer.Register(popupDialog, popUpSize);

        try
        {
            ConfigurePopupWindow(popupDialog.Window, popUpSize);
            ConfigureAlertDialogButtons(popupDialog);
            
            if (popupDialog.Window.DecorView is ViewGroup decorView)
            {
                AppLayoutApply(decorView);
            }

            CompactAlertDialogButtons(popupDialog);

            // Message text of standard AlertDialogs (MessageBox/QuestionBox etc.) slightly larger for readability
            popupDialog.FindViewById<TextView>(Android.Resource.Id.Message)?.SetTextSize(Android.Util.ComplexUnitType.Sp, 16);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Best-effort styling of the system date/time pickers with the colors of the current layout
    /// (background, texts, buttons). Parts drawn from the static theme (calendar selection, clock face)
    /// keep the theme accent. Safe to call before <c>Show()</c>.
    /// </summary>
    public static void StylePickerDialog(Android.App.AlertDialog dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);

        dialog.ShowEvent += (_, _) =>
        {
            try
            {
                if (AppStyle is null || dialog.Window is null)
                    return;

                Drawable? background = GetRoundCornersDrawable(AppStyle.ModuleCorners);
                background?.SetTint(AppStyle.ColorBackgroundAlternativ);
                dialog.Window.SetBackgroundDrawable(background);

                var accentColor = AppStyle.ColorAccent;
                dialog.GetButton(AlertDialogButtonPositive)?.SetTextColor(accentColor);
                dialog.GetButton(AlertDialogButtonNegative)?.SetTextColor(accentColor);
                dialog.GetButton(AlertDialogButtonNeutral)?.SetTextColor(accentColor);

                if (dialog.Window.DecorView is ViewGroup decorView)
                {
                    AppLayoutApply(decorView);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        };
    }

    /// <summary>
    /// Shrinks a popup dialog to the height actually required by its content (call after
    /// <see cref="SetPopUpLayout"/>); the size set there remains the upper limit. ScrollViews
    /// directly below <paramref name="root"/> are measured by their content.
    /// </summary>
    public static void FitPopUpHeightToContent(Dialog dialog, View root)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(root);

        root.Post(() =>
        {
            try
            {
                var window = dialog.Window;
                if (window is null || root is not ViewGroup rootGroup || root.Width <= 0) return;

                int widthSpec = View.MeasureSpec.MakeMeasureSpec(root.Width, MeasureSpecMode.Exactly);
                int heightSpec = View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified);
                int contentHeight = root.PaddingTop + root.PaddingBottom;
                for (int i = 0; i < rootGroup.ChildCount; i++)
                {
                    var child = rootGroup.GetChildAt(i);
                    if (child is null || child.Visibility == ViewStates.Gone) continue;
                    var measured = child is ScrollView scroll && scroll.ChildCount > 0 ? scroll.GetChildAt(0)! : child;
                    measured.Measure(widthSpec, heightSpec);
                    contentHeight += measured.MeasuredHeight;
                    if (child.LayoutParameters is ViewGroup.MarginLayoutParams margins)
                    {
                        contentHeight += margins.TopMargin + margins.BottomMargin;
                    }
                }

                int required = contentHeight + Math.Max(0, window.DecorView.Height - root.Height);
                int current = window.Attributes?.Height ?? 0;
                if (current > 0 && required < current)
                {
                    window.SetLayout(window.Attributes!.Width, required);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        });
    }

    private static void ConfigurePopupWindow(Window window, PopUpDialogSize popUpSize)
    {
        if (AppStyle is null || AppSize is null)
            return;

        Drawable? background = GetRoundCornersDrawable(AppStyle.ModuleCorners);
        background?.SetTint(AppStyle.ColorBackgroundAlternativ);
        window.SetBackgroundDrawable(background);
        window.SetGravity(AppDimension.PopUpWindowGetGravity());
        window.SetSoftInputMode(SoftInput.AdjustResize);

        if (popUpSize != PopUpDialogSize.NoSize)
        {
            var popupSize = AppSize.PopUpWindowGetSize(popUpSize);
            window.SetLayout(popupSize.Width, popupSize.Height);
        }
    }

    private static void ConfigureAlertDialogButtons(Dialog dialog)
    {
        if (dialog is not AndroidX.AppCompat.App.AlertDialog alertDialog || AppStyle is null)
            return;

        var accentColor = AppStyle.ColorAccent;
        alertDialog.GetButton(AlertDialogButtonPositive)?.SetTextColor(accentColor);
        alertDialog.GetButton(AlertDialogButtonNegative)?.SetTextColor(accentColor);
        alertDialog.GetButton(AlertDialogButtonNeutral)?.SetTextColor(accentColor);
    }

    /// <summary>
    /// Reduces the height of the standard AlertDialog buttons (after the global styling has been applied).
    /// </summary>
    private static void CompactAlertDialogButtons(Dialog dialog)
    {
        if (dialog is not AndroidX.AppCompat.App.AlertDialog alertDialog)
            return;

        float density = dialog.Context.Resources?.DisplayMetrics?.Density ?? 1f;
        int vertical = (int)(4 * density);
        int horizontal = (int)(12 * density);
        int minHeight = (int)(36 * density);
        foreach (int which in new[] { AlertDialogButtonPositive, AlertDialogButtonNegative, AlertDialogButtonNeutral })
        {
            if (alertDialog.GetButton(which) is not { } button || button.Visibility != ViewStates.Visible)
                continue;
            button.SetMinHeight(minHeight);
            button.SetMinimumHeight(minHeight);
            button.SetPadding(horizontal, vertical, horizontal, vertical);
            if (button.Parent is ViewGroup bar)
            {
                bar.SetClipChildren(false);
                bar.SetClipToPadding(false);
                bar.SetPadding(bar.PaddingLeft, Math.Max(bar.PaddingTop, vertical), bar.PaddingRight, bar.PaddingBottom);
            }
        }
    }

    private static void SetMenuItemFont(IMenuItem mi)
    {
        // Reserved for future font customization logic
        try
        {
            // Implement font logic here if needed
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Returns the best size estimate for a Neo element.
    /// Prefers measured dimensions; falls back to LayoutParameters when the view
    /// has not been measured yet (e.g. because its parent container is still GONE).
    /// Positive LayoutParams values are explicit pixel sizes set programmatically —
    /// WRAP_CONTENT (-2) and MATCH_PARENT (-1) are filtered out.
    /// </summary>
    private static int GetViewSizeHint(View view)
    {
        if (view.MeasuredWidth > 0 && view.MeasuredHeight > 0)
            return Math.Min(view.MeasuredWidth, view.MeasuredHeight);

        if (view.LayoutParameters is { Width: > 0, Height: > 0 } lp)
            return Math.Min(lp.Width, lp.Height);

        return 0;
    }
}
