using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using AndroidX.CardView.Widget;
using AndroidX.RecyclerView.Widget;
using AndroidX.SwipeRefreshLayout.Widget;
using Android.Widget;
using AG = Android.Graphics;

namespace Launcher21
{
    public static partial class AppLayout
    {
        private const int DefaultRounding = 5;
        private const int AutoSizeMinTextSize = 3;
        private const int AutoSizeGranularity = 1;
        private const int SearchViewTextSizeMultiplier = 3;
        private const int SearchIconSizeMultiplier = 2;
        private const double SearchTextSizeFactor = 1.5;
        private const int NumberPickerHeightMultiplier = 5;
        private const int SeekBarMinMaxHeight = 7;
        private const int GradientCornerRadius = 3;
        private const int StrokeWidthDp = 1;
        private const float LayoutWeightEqual = 1f;
        private const int MarginDivisor = 2;
        private const int RadioButtonMargin = 1;
        private const string TagNoStyle = "nostyle";
        private const string TagOnlyTextAutoSize = "onlytextautosize";
        private const string TagCardColorBackgroundAlternative = "cardcolorbackgroundalternative";
        private const string TagColorAccent = "coloraccent";
        private const string TagColorText = "colortext";
        private const string TagColorForeground = "colorforeground";
        private const string TagBottomSheetHeader = "bottomsheetheader";
        private const string TagColorAlert = "coloralert";
        private const string TagColorWarning = "colorwarning";
        private const string TagColorPerfect = "colorperfect";
        private const string TagButton = "button";
        private const string TagBlackWhite = "blackwhite";
        private const string PlayerControlViewTypeName = "StyledPlayerControlView";

        private static string GetNormalizedTag(View view)
        {
            return NullToString(view?.Tag).ToLower(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static ColorStateList CreateCheckedUncheckedColorStateList(AG.Color checkedColor, AG.Color uncheckedColor)
        {
            return new ColorStateList(
                [
                    [Android.Resource.Attribute.StateChecked],
                    [-Android.Resource.Attribute.StateChecked]
                ],
                [checkedColor, uncheckedColor]
            );
        }

        public static void SetRoundCornersStyle(View viewToSet)
        {
            ArgumentNullException.ThrowIfNull(viewToSet);

            try
            {
                if (AppStyle is null)
                    return;

                var styleKey = AppStyle.StyleMode == AppModeValue.light 
                    ? "LayoutRoundingLight" 
                    : "LayoutRoundingDark";

                if (storageUserSettings is null)
                    return;

                int rounding = storageUserSettings.Get(styleKey, DefaultRounding);
                var drawable = GetRoundCornersDrawable(rounding);
                if (drawable is not null)
                    viewToSet.Background = drawable;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static Drawable? GetRoundCornersDrawable(int rounding)
        {
            try
            {
                var context = Android.App.Application.Context;
                if (context?.Resources is null)
                    return null;

                int resourceId = rounding switch
                {
                    0 => Resource.Drawable.tilebackground00,
                    1 => Resource.Drawable.tilebackground01,
                    2 => Resource.Drawable.tilebackground02,
                    3 => Resource.Drawable.tilebackground03,
                    4 => Resource.Drawable.tilebackground04,
                    5 => Resource.Drawable.tilebackground05,
                    6 => Resource.Drawable.tilebackground06,
                    7 => Resource.Drawable.tilebackground07,
                    8 => Resource.Drawable.tilebackground08,
                    9 => Resource.Drawable.tilebackground09,
                    10 => Resource.Drawable.tilebackground10,
                    _ => Resource.Drawable.tilebackground00,
                };

                return context.GetDrawable(resourceId);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static void SetCardViewRoundCornersStyle(CardView viewToSet)
        {
            ArgumentNullException.ThrowIfNull(viewToSet);

            try
            {
                if (AppStyle is null)
                    return;

                viewToSet.Radius = AppStyle.CardCorners;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetSpinnerStyle(Spinner viewToSet)
        {
            ArgumentNullException.ThrowIfNull(viewToSet);

            try
            {
                if (AppSize is null)
                    return;

                for (int i = 0; i < viewToSet.ChildCount; i++)
                {
                    if (viewToSet.GetChildAt(i) is TextView textView)
                    {
                        int padding = AppSize.LayoutBaseSize;
                        textView.SetPadding(0, padding, 0, padding);
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetSearchViewStyle(SearchView searchView)
        {
            ArgumentNullException.ThrowIfNull(searchView);

            try
            {
                if (AppStyle is null)
                    return;

                if (searchView.LayoutParameters is { })
                {
                    searchView.LayoutParameters.Height = AppStyle.BottomSheetPeekHeight;
                }
                searchView.SetPadding(0, 0, AppStyle.FAButtonSize / 2, 0);

                ConfigureSearchViewText(searchView);
                ConfigureSearchViewIcons(searchView);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ConfigureSearchViewText(SearchView searchView)
        {
            if (AppSize is null || AppStyle is null || searchView.Context?.Resources is null)
                return;

            int textId = searchView.Context.Resources.GetIdentifier("android:id/search_src_text", null, null);
            if (searchView.FindViewById(textId) is not TextView textView)
                return;

            if (textView.LayoutParameters is { })
            {
                textView.LayoutParameters.Height = AppSize.LayoutBaseSize * SearchViewTextSizeMultiplier;
            }
            textView.SetTextColor(AppStyle.ColorText);
            textView.SetHintTextColor(AppStyle.ColorText);
            textView.SetTextSize(Android.Util.ComplexUnitType.Px, (float)(AppSize.LayoutBaseSize * SearchTextSizeFactor));

            if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
            {
                textView.TextCursorDrawable?.SetTint(AppStyle.ColorAccent);
            }
        }

        private static void ConfigureSearchViewIcons(SearchView searchView)
        {
            if (AppSize is null || AppStyle is null || searchView.Context?.Resources is null)
                return;

            int iconHeight = AppSize.LayoutBaseSize * SearchViewTextSizeMultiplier;
            int iconWidth = AppSize.LayoutBaseSize * SearchIconSizeMultiplier;

            // Search icon
            int searchIconId = searchView.Context.Resources.GetIdentifier("android:id/search_mag_icon", null, null);
            if (searchView.FindViewById(searchIconId) is ImageView searchIcon && searchIcon.LayoutParameters is { })
            {
                searchIcon.LayoutParameters.Height = iconHeight;
                searchIcon.LayoutParameters.Width = iconWidth;
                searchIcon.SetColorFilter(AppStyle.ColorText);
            }

            // Close icon
            int closeIconId = searchView.Context.Resources.GetIdentifier("android:id/search_close_btn", null, null);
            if (searchView.FindViewById(closeIconId) is ImageView closeIcon && closeIcon.LayoutParameters is { })
            {
                //closeIcon.LayoutParameters.Height = iconHeight;
                //closeIcon.LayoutParameters.Width = iconWidth;
                closeIcon.SetColorFilter(AppStyle.ColorText);
            }
        }

        public static void SetTextViewAutoSize(ViewGroup view, int fontMaxSizeInPx, int paddingInDP = 0)
        {
            ArgumentNullException.ThrowIfNull(view);

            try
            {
                int padding = DpToPixel(paddingInDP);

                for (int i = 0; i < view.ChildCount; i++)
                {
                    View? curView = view.GetChildAt(i);

                    switch (curView)
                    {
                        case TextView textView:
                            textView.SetPadding(padding, padding, padding, padding);
                            textView.SetAutoSizeTextTypeUniformWithConfiguration(
                                AutoSizeMinTextSize, 
                                fontMaxSizeInPx, 
                                AutoSizeGranularity, 
                                (int)Android.Util.ComplexUnitType.Px);
                            break;

                        case ViewGroup viewGroup:
                            SetTextViewAutoSize(viewGroup, fontMaxSizeInPx, paddingInDP);
                            break;
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void SetDraweeViewStyle(Android.Widget.ImageView imageView)
        {
            ArgumentNullException.ThrowIfNull(imageView);

            try
            {
                if (AppStyle is null)
                    return;

                if (imageView.Id == Resource.Id.imageViewNavigationWay)
                {
                    imageView.SetColorFilter(AppStyle.ColorAccent);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetNumberPickerStyle(NumberPicker pickerView, AG.Color? textColor = null)
        {
            ArgumentNullException.ThrowIfNull(pickerView);

            try
            {
                if (AppSize is null || AppStyle is null)
                    return;

                if (pickerView.LayoutParameters is { })
                {
                    pickerView.LayoutParameters.Height = AppSize.LayoutBaseSize * NumberPickerHeightMultiplier;
                }

                if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
                {
                    pickerView.SetTextColor(textColor ?? AppStyle.ColorText);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetTextViewStyle(TextView textView, AG.Color? textColor = null)
        {
            ArgumentNullException.ThrowIfNull(textView);

            try
            {
                if (AppStyle is null)
                    return;

                string tag = GetNormalizedTag(textView);

                if (tag == TagNoStyle)
                    return;

                textView.SetIncludeFontPadding(false);

                if (tag == TagOnlyTextAutoSize)
                {
                    ReapplyTextViewAutoSize(textView);
                    return;
                }

                // Preserve XML textStyle (bold/italic) when applying custom font
                var originalStyle = textView.Typeface?.Style ?? AG.TypefaceStyle.Normal;
                textView.Typeface = originalStyle != AG.TypefaceStyle.Normal
                    ? AG.Typeface.Create(AppStyle.FontTypeFace, originalStyle)
                    : AppStyle.FontTypeFace;
                AG.Color myTextColor = textColor ?? AppStyle.ColorText;

                if (textColor is null)
                {
                    ApplyTextViewColorByIdOrTag(textView);
                }
                else
                {
                    textView.SetTextColor(myTextColor);
                    textView.SetHintTextColor(AppStyle.ColorText);
                }

                ApplyTextViewSpecialFormatting(textView);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ApplyTextViewColorByIdOrTag(TextView textView)
        {
            if (AppStyle is null)
                return;

            switch (textView.Id)
            {
                case Resource.Id.textViewTopClock:
                    ConfigureTopClockTextView(textView);
                    break;

                case Resource.Id.textViewTimeCalendarCount:
                    textView.SetTextColor(AppStyle.ColorAccent);
                    break;

                case Resource.Id.CalendarDateHint:
                case Resource.Id.textViewWeatherTempMin:
                case Resource.Id.textViewWeatherCardDayTempMin:
                    textView.SetTextColor(textView.Id == Resource.Id.CalendarDateHint 
                        ? AppStyle.ColorAccent 
                        : AppStyle.ColorSubText);
                    break;

                case Resource.Id.textViewNewsHeader:
                case Resource.Id.NavigationPlaceInfoName:
                    textView.SetTextColor(AppStyle.ColorNewsHeaderText);
                    break;

                case Resource.Id.textViewNewsInfo:
                    textView.SetTextColor(AppStyle.ColorSubText);
                    break;

                case Resource.Id.textViewAppNotifications:
                    textView.BackgroundTintList = ColorStateList.ValueOf(AppStyle.ColorAccent);
                    textView.SetTextColor(AppStyle.ColorAccentText);
                    break;

                default:
                    ApplyTextViewColorByTag(textView);
                    break;
            }
        }

        private const double MinTextContrast = 4.5;

        /// <summary>
        /// ColorAccentText, lightened or darkened against the popup background until WCAG contrast (4.5:1) is reached.
        /// </summary>
        private static AG.Color GetReadableAccentTextColor()
        {
            if (AppStyle is null)
                return AG.Color.White;

            int background = AG.Color.Argb(255, AppStyle.ColorBackgroundAlternativ.R, AppStyle.ColorBackgroundAlternativ.G, AppStyle.ColorBackgroundAlternativ.B);
            int text = AG.Color.Argb(255, AppStyle.ColorAccentText.R, AppStyle.ColorAccentText.G, AppStyle.ColorAccentText.B);

            if (AndroidX.Core.Graphics.ColorUtils.CalculateContrast(text, background) >= MinTextContrast)
                return new AG.Color(text);

            int target = AndroidX.Core.Graphics.ColorUtils.CalculateLuminance(background) < 0.5 ? AG.Color.White : AG.Color.Black;
            for (int step = 1; step <= 20; step++)
            {
                int blended = AndroidX.Core.Graphics.ColorUtils.BlendARGB(text, target, step / 20f);
                if (AndroidX.Core.Graphics.ColorUtils.CalculateContrast(blended, background) >= MinTextContrast)
                    return new AG.Color(blended);
            }

            return new AG.Color(target);
        }

        private static void ApplyTextViewColorByTag(TextView textView)
        {
            if (AppStyle is null)
                return;

            string tag = GetNormalizedTag(textView);

            if (tag == TagColorAccent)
            {
                AG.Color headerColor = GetReadableAccentTextColor();
                textView.SetTextColor(headerColor);
                textView.SetHintTextColor(headerColor);
            }
            else if (tag == TagColorAlert)
            {
                textView.SetTextColor(AppStyle.ColorAlert);
                textView.SetHintTextColor(AppStyle.ColorAlert);
            }
            else if (tag == TagColorWarning)
            {
                textView.SetTextColor(AppStyle.ColorWarning);
                textView.SetHintTextColor(AppStyle.ColorWarning);
            }
            else if (tag == "colorperfect")
            {
                textView.SetTextColor(AppStyle.ColorOk);
                textView.SetHintTextColor(AppStyle.ColorOk);
            }
            else if (tag == TagColorText)
            {
                textView.SetTextColor(AppStyle.ColorText);
                textView.SetHintTextColor(AppStyle.ColorText);
            }
            else if (tag.StartsWith('#') && AG.Color.ParseColor(tag) is { } hexColor)
            {
                textView.SetTextColor(hexColor);
                textView.SetHintTextColor(hexColor);
            }
            else if (tag.Length >= 2 && tag[1] == '|' && (tag[0] == '0' || tag[0] == '1'))
            {
                // Calendar day tag format: "1|yyyy-MM-dd" (has event) / "0|yyyy-MM-dd" (no event)
                textView.SetTextColor(tag[0] == '1' ? AppStyle.ColorText : AppStyle.ColorSubText);
            }
            else
            {
                textView.SetTextColor(AppStyle.ColorText);
                textView.SetHintTextColor(AppStyle.ColorText);
            }
        }

        private static void ConfigureTopClockTextView(TextView textView)
        {
            if (AppStyle is null || AppSize is null)
                return;

            var layoutParams = new FrameLayout.LayoutParams(
                LinearLayout.LayoutParams.WrapContent,
                LinearLayout.LayoutParams.WrapContent)
            {
                TopMargin = 0,
                LeftMargin = AppStyle.AppBarsSideMargin,
                RightMargin = AppStyle.AppBarsSideMargin,
                BottomMargin = 0,
                Gravity = GravityFlags.Top | GravityFlags.End,
                Height = AppStyle.AppTopTabBarHeight,
                Width = AppStyle.AppTopTabBarHeight * 2
            };

            textView.LayoutParameters = layoutParams;
            textView.SetPadding(0, 0, 0, 0);
            textView.SetTextColor(AppStyle.ColorText);
        }

        private static void ApplyTextViewSpecialFormatting(TextView textView)
        {
            if (AppSize is null)
                return;

            string tag = GetNormalizedTag(textView);

            if (tag == TagBottomSheetHeader)
            {
                textView.SetPadding(AppSize.LayoutBaseSize, 0, 0, 0);
            }
        }

        /// <summary>
        /// Re-applies the autosize configuration (min/max text size, granularity) already declared
        /// in XML for this TextView. RecyclerView item views are rebound with new text on reuse,
        /// and the autosize engine does not always recompute the effective size on its own in that
        /// case, so callers with the "onlytextautosize" tag can invoke this after setting the text
        /// to force a recalculation while skipping all other AppLayout styling (color/font).
        /// </summary>
        private static void ReapplyTextViewAutoSize(TextView textView)
        {
            try
            {
                int autoSizeType = AndroidX.Core.Widget.TextViewCompat.GetAutoSizeTextType(textView);
                if (autoSizeType != (int)Android.Widget.AutoSizeTextType.Uniform)
                    return;

                int minSize = AndroidX.Core.Widget.TextViewCompat.GetAutoSizeMinTextSize(textView);
                int maxSize = AndroidX.Core.Widget.TextViewCompat.GetAutoSizeMaxTextSize(textView);
                int granularity = AndroidX.Core.Widget.TextViewCompat.GetAutoSizeStepGranularity(textView);

                if (minSize <= 0 || maxSize <= 0)
                    return;

                AndroidX.Core.Widget.TextViewCompat.SetAutoSizeTextTypeUniformWithConfiguration(
                    textView,
                    minSize,
                    maxSize,
                    granularity > 0 ? granularity : AutoSizeGranularity,
                    (int)Android.Util.ComplexUnitType.Px);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void SetSwitchStyle(Switch switchToSet, Typeface textFont, AG.Color textColor, AG.Color accentColor)
        {
            ArgumentNullException.ThrowIfNull(switchToSet);

            try
            {
                var thumbStates = new ColorStateList(
                    [
                        [-Android.Resource.Attribute.StateChecked],
                        [Android.Resource.Attribute.StateChecked],
                        []
                    ],
                    [textColor, accentColor, textColor]
                );

                switchToSet.ThumbTintList = thumbStates;
                switchToSet.TrackTintList = thumbStates;
                switchToSet.Typeface = textFont;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void SetMaterialSwitchStyle(Google.Android.Material.MaterialSwitch.MaterialSwitch switchToSet, Typeface textFont, AG.Color textColor, AG.Color accentColor)
        {
            ArgumentNullException.ThrowIfNull(switchToSet);

            try
            {
                int[][] states =
                [
                    [Android.Resource.Attribute.StateChecked],
                    []
                ];
                var dimmed = AG.Color.Argb(110, textColor.R, textColor.G, textColor.B);

                switchToSet.ThumbTintList = new ColorStateList(states, [(int)accentColor, (int)textColor]);
                switchToSet.TrackTintList = new ColorStateList(states, [(int)AG.Color.Argb(110, accentColor.R, accentColor.G, accentColor.B), (int)dimmed]);
                switchToSet.SetTextColor(textColor);
                switchToSet.Typeface = textFont;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetProgressBarStyle(ProgressBar pbToSet)
        {
            ArgumentNullException.ThrowIfNull(pbToSet);

            if (AppStyle is null)
                return;

            try
            {
                pbToSet.IndeterminateTintList = ColorStateList.ValueOf(AppStyle.ColorAccent);
                pbToSet.ProgressTintList = ColorStateList.ValueOf(AppStyle.ColorAccent);

                bool isTimeProgressBar = pbToSet.Id == Resource.Id.progressBarTimeSeconds1 || 
                                        pbToSet.Id == Resource.Id.progressBarTimeSeconds2;

                pbToSet.ProgressBackgroundTintList = ColorStateList.ValueOf(
                    isTimeProgressBar ? AG.Color.Transparent : AppStyle.ColorText);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetSwipeColor(SwipeRefreshLayout srlToSet)
        {
            ArgumentNullException.ThrowIfNull(srlToSet);

            if (AppStyle is null)
                return;

            try
            {
                srlToSet.SetColorSchemeColors(AppStyle.ColorText);
                srlToSet.SetProgressBackgroundColorSchemeColor(AppStyle.ColorAccent);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void SetSeekBarStyle(SeekBar sbToSet)
        {
            ArgumentNullException.ThrowIfNull(sbToSet);

            try
            {
                string tag = GetNormalizedTag(sbToSet);

                if (tag == TagBlackWhite)
                {
                    ConfigureBlackWhiteSeekBar(sbToSet);
                }
                else if (tag != TagNoStyle)
                {
                    ConfigureStandardSeekBar(sbToSet);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ConfigureBlackWhiteSeekBar(SeekBar seekBar)
        {
            if (AppStyle is null)
                return;

            var gradient = new GradientDrawable(
                GradientDrawable.Orientation.LeftRight, 
                [AG.Color.Black, AG.Color.White]);
            gradient.SetCornerRadius(DpToPixel(GradientCornerRadius));

            seekBar.ProgressDrawable = gradient;
            seekBar.ThumbTintList = ColorStateList.ValueOf(AppStyle.ColorAccent);

            if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
            {
                seekBar.MinHeight = DpToPixel(SeekBarMinMaxHeight);
                seekBar.MaxHeight = DpToPixel(SeekBarMinMaxHeight);
            }
        }

        private static void ConfigureStandardSeekBar(SeekBar seekBar)
        {
            if (AppStyle is null)
                return;

            seekBar.ProgressTintList = ColorStateList.ValueOf(AppStyle.ColorAccent);
            seekBar.ProgressBackgroundTintList = ColorStateList.ValueOf(AppStyle.ColorText);
            seekBar.IndeterminateTintList = ColorStateList.ValueOf(AppStyle.ColorText);
            seekBar.ThumbTintList = ColorStateList.ValueOf(AppStyle.ColorAccent);
        }

        private static void SetRadioButtonStyle(RadioButton rbToSet, Typeface textFont, AG.Color textColor, AG.Color accentColor)
        {
            ArgumentNullException.ThrowIfNull(rbToSet);

            try
            {
                string tag = GetNormalizedTag(rbToSet);
                
                if (tag == TagButton)
                {
                    SetRadioButtonAsToggleStyle(rbToSet);
                }

                rbToSet.ButtonTintList = ColorStateList.ValueOf(accentColor);
                rbToSet.SetTextColor(textColor);
                rbToSet.Typeface = textFont;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetRadioButtonAsToggleStyle(RadioButton radioButton)
        {
            ArgumentNullException.ThrowIfNull(radioButton);

            if (AppStyle is null)
                return;

            try
            {
                radioButton.SetButtonDrawable(null);

                var backgroundSelector = CreateRadioButtonBackgroundSelector();
                radioButton.Background = backgroundSelector;

                var textColorSelector = CreateRadioButtonTextColorSelector();
                radioButton.SetTextColor(textColorSelector);

                radioButton.Gravity = GravityFlags.Center;
                radioButton.Typeface = AppStyle.FontTypeFace;

                if (radioButton.LayoutParameters is not null)
                {
                    var layoutParams = new LinearLayout.LayoutParams(
                        radioButton.LayoutParameters.Width,
                        radioButton.LayoutParameters.Height,
                        LayoutWeightEqual);
                    layoutParams.SetMargins(RadioButtonMargin, RadioButtonMargin, RadioButtonMargin, RadioButtonMargin);
                    radioButton.LayoutParameters = layoutParams;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static StateListDrawable CreateRadioButtonBackgroundSelector()
        {
            var selector = new StateListDrawable();

            if (AppStyle is not null)
            {
                var selectedBackground = new GradientDrawable();
                selectedBackground.SetColor(AppStyle.ColorAccent);
                selector.AddState([Android.Resource.Attribute.StateChecked], selectedBackground);

                var unselectedBackground = new GradientDrawable();
                unselectedBackground.SetColor(AG.Color.Transparent);
                unselectedBackground.SetStroke(DpToPixel(StrokeWidthDp), AppStyle.ColorAccent);
                selector.AddState([-Android.Resource.Attribute.StateChecked], unselectedBackground);
            }

            return selector;
        }

        private static ColorStateList CreateRadioButtonTextColorSelector()
        {
            if (AppStyle is null)
                return new ColorStateList([[]], [AG.Color.White]);

            return CreateCheckedUncheckedColorStateList(AppStyle.ColorAccentText, AppStyle.ColorText);
        }

        public static void SetButtonStyle(Button buttonToSet, bool setMargin = true)
        {
            ArgumentNullException.ThrowIfNull(buttonToSet);

            if (AppStyle is null)
                return;

            try
            {
                if (!ShouldApplyButtonStyle(buttonToSet))
                    return;

                buttonToSet.SetIncludeFontPadding(false);
                var buttonBackground = new GradientDrawable();
                buttonBackground.SetColor(AppStyle.ColorAccentAlternativ);
                buttonBackground.SetCornerRadius(AppStyle.CardCorners);
                buttonToSet.Background = buttonBackground;
                buttonToSet.BackgroundTintList = null;
                buttonToSet.SetTextColor(AppStyle.ColorText);
                buttonToSet.Typeface = AppStyle.FontTypeFace;

                buttonToSet.GetCompoundDrawables()[0]?.SetTint(AppStyle.ColorText);
                if (buttonToSet is Google.Android.Material.Button.MaterialButton materialButton && materialButton.Icon is not null)
                    materialButton.IconTint = Android.Content.Res.ColorStateList.ValueOf(AppStyle.ColorText);

                if (setMargin)
                {
                    ApplyButtonMargins(buttonToSet);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static bool ShouldApplyButtonStyle(Button button)
        {
            string tag = GetNormalizedTag(button);
            if (tag == TagNoStyle)
                return false;

            if (button.Parent?.Parent?.GetType().Name == PlayerControlViewTypeName)
                return false;

            return true;
        }

        private static void ApplyButtonMargins(Button button)
        {
            if (button.LayoutParameters is null || AppSize is null)
                return;

            if (button.Parent is not null and not LinearLayout)
                return;

            int myMargin = AppSize.LayoutBaseSize / MarginDivisor;
            int xmlTop = button.LayoutParameters is ViewGroup.MarginLayoutParams xmlParams ? xmlParams.TopMargin : 0;
            var layoutParams = new LinearLayout.LayoutParams(
                button.LayoutParameters.Width,
                button.LayoutParameters.Height,
                LayoutWeightEqual);
            layoutParams.SetMargins(myMargin, Math.Max(myMargin / MarginDivisor, xmlTop), myMargin, myMargin / MarginDivisor);
            button.LayoutParameters = layoutParams;
        }

        public static void SetImageButtonStyle(ImageButton buttonToSet)
        {
            ArgumentNullException.ThrowIfNull(buttonToSet);

            if (AppStyle is null)
                return;

            try
            {
                string tag = GetNormalizedTag(buttonToSet);

                if (tag == TagColorAccent)
                {
                    buttonToSet.ImageTintList = ColorStateList.ValueOf(AppStyle.ColorAccent);
                }
                else if (tag == TagColorForeground)
                {
                    buttonToSet.ImageTintList = ColorStateList.ValueOf(AppStyle.ColorText);
                }

                SetViewColor(buttonToSet);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void SetCheckBoxStyle(CheckBox cbToSet, Typeface textFont, AG.Color textColor, AG.Color accentColor)
        {
            ArgumentNullException.ThrowIfNull(cbToSet);

            try
            {
                string tag = GetNormalizedTag(cbToSet);

                if (tag == TagColorForeground)
                {
                    cbToSet.ButtonTintList = ColorStateList.ValueOf(textColor);
                }
                else
                {
                    cbToSet.ButtonTintList = ColorStateList.ValueOf(accentColor);
                }
                cbToSet.SetTextColor(textColor);
                cbToSet.Typeface = textFont;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetImageViewStyle(ImageView viewToSet)
        {
            ArgumentNullException.ThrowIfNull(viewToSet);

            try
            {
                SetViewColor(viewToSet);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetRecyclerViewStyle(RecyclerView recyclerViewToSet)
        {
            ArgumentNullException.ThrowIfNull(recyclerViewToSet);

            try
            {
                // ? CRITICAL: Clear recycled view pool to force re-styling of cached views
                // This ensures that when switching between light/dark mode, all cached views
                // in the RecyclerView are re-created with the new AppStyle
                recyclerViewToSet.GetRecycledViewPool().Clear();
                
                SetViewColor(recyclerViewToSet);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
