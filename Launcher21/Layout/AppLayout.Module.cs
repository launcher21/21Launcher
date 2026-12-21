using Android.Content.Res;
using Android.Graphics.Drawables;
using Android.Views;
using AndroidX.CardView.Widget;
using AndroidX.Fragment.App;
using AndroidX.ViewPager2.Widget;
using AG = Android.Graphics;


namespace Launcher21
{
    public static partial class AppLayout
    {
        private const int AnimationFadeDuration = 1500;
        private const string TagNoAutoStyle = "noautostyle";
        private const string TagNoPadding = "nopadding";
        private const int TagValuePressed = 1;
        private const int TagValueNoMargin = 2;

        public static void SetTileShadow(View mainView, AppModuleFrameStyle frameStyle = AppModuleFrameStyle.single)
        {
            ArgumentNullException.ThrowIfNull(mainView);

            try
            {
                if (AppStyle!.ModuleColoredBackground && frameStyle != AppModuleFrameStyle.none)
                {
                    mainView.SetBackgroundResource(GetTileBackgroundResource());
                    mainView.BackgroundTintList = ColorStateList.ValueOf(GetNextModuleBackgroundColor());
                    mainView.SetPadding(0, 0, 0, 0);
                }
                else if (AppStyle.ModuleShadow && frameStyle != AppModuleFrameStyle.none)
                {
                    mainView.SetBackgroundResource(GetTileShadowResource());
                    mainView.BackgroundTintList = null;
                    mainView.SetPadding(AppStyle.ModulePadding, AppStyle.ModulePadding, AppStyle.ModulePadding, AppStyle.ModulePadding);
                }
                else
                {
                    mainView.SetBackgroundResource(0);
                    mainView.BackgroundTintList = null;
                    mainView.SetPadding(0, 0, 0, 0);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetTileShadow(View mainView, View subView1, View subView2, AppModuleFrameStyle frameStyle = AppModuleFrameStyle.single)
        {
            ArgumentNullException.ThrowIfNull(mainView);
            ArgumentNullException.ThrowIfNull(subView1);
            ArgumentNullException.ThrowIfNull(subView2);

            try
            {
                switch (frameStyle)
                {
                    case AppModuleFrameStyle.single when AppStyle!.ModuleColoredBackground:
                        ApplyColoredBackground(mainView, subView1, subView2);
                        break;

                    case AppModuleFrameStyle.each when AppStyle!.ModuleColoredBackground:
                        ApplyColoredBackgroundToEach(mainView, subView1, subView2);
                        break;

                    case AppModuleFrameStyle.single when AppStyle!.ModuleShadow:
                        ApplyShadowBackground(mainView, subView1, subView2);
                        break;

                    case AppModuleFrameStyle.each when AppStyle!.ModuleShadow:
                        ApplyShadowBackgroundToEach(mainView, subView1, subView2);
                        break;
                    
                    default:
                        ResetViewBackground(mainView);
                        ResetViewBackground(subView1);
                        ResetViewBackground(subView2);
                        break;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ApplyColoredBackground(View mainView, View subView1, View subView2)
        {
            mainView.SetBackgroundResource(GetTileBackgroundResource());
            mainView.BackgroundTintList = ColorStateList.ValueOf(GetNextModuleBackgroundColor());
            mainView.SetPadding(0, 0, 0, 0);
            ResetViewBackground(subView1);
            ResetViewBackground(subView2);
        }

        private static void ApplyColoredBackgroundToEach(View mainView, View subView1, View subView2)
        {
            int resourceId = GetTileBackgroundResource();
            AG.Color backColor = GetNextModuleBackgroundColor();

            subView1.SetBackgroundResource(resourceId);
            subView2.SetBackgroundResource(resourceId);
            ResetViewBackground(mainView);

            subView1.BackgroundTintList = ColorStateList.ValueOf(backColor);
            subView1.SetPadding(0, 0, 0, 0);
            subView2.BackgroundTintList = ColorStateList.ValueOf(backColor);
            subView2.SetPadding(0, 0, 0, 0);
        }

        private static void ApplyShadowBackground(View mainView, View subView1, View subView2)
        {
            mainView.SetBackgroundResource(GetTileShadowResource());
            mainView.BackgroundTintList = null;
            mainView.SetPadding(AppStyle!.ModulePadding, AppStyle!.ModulePadding, AppStyle!.ModulePadding, AppStyle!.ModulePadding);
            ResetViewBackground(subView1);
            ResetViewBackground(subView2);
        }

        private static void ApplyShadowBackgroundToEach(View mainView, View subView1, View subView2)
        {
            int resourceId = GetTileShadowResource();
            int padding = AppStyle!.ModulePadding;

            subView1.SetBackgroundResource(resourceId);
            subView2.SetBackgroundResource(resourceId);
            ResetViewBackground(mainView);

            subView1.BackgroundTintList = null;
            subView1.SetPadding(padding, padding, padding, padding);
            subView2.BackgroundTintList = null;
            subView2.SetPadding(padding, padding, padding, padding);
        }

        private static void ResetViewBackground(View view)
        {
            view.SetBackgroundResource(0);
            view.BackgroundTintList = null;
            view.SetPadding(0, 0, 0, 0);
        }

        private static int GetTileBackgroundResource() => AppStyle!.ModuleCorners switch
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

        private static int GetTileShadowResource() => AppStyle!.ModuleCorners switch
        {
            0 => Resource.Drawable.tileshadow00,
            1 => Resource.Drawable.tileshadow01,
            2 => Resource.Drawable.tileshadow02,
            3 => Resource.Drawable.tileshadow03,
            4 => Resource.Drawable.tileshadow04,
            5 => Resource.Drawable.tileshadow05,
            6 => Resource.Drawable.tileshadow06,
            7 => Resource.Drawable.tileshadow07,
            8 => Resource.Drawable.tileshadow08,
            9 => Resource.Drawable.tileshadow09,
            10 => Resource.Drawable.tileshadow10,
            _ => Resource.Drawable.tileshadow,
        };

        private static AG.Color GetNextModuleBackgroundColor()
        {
            NextColorNumber = (NextColorNumber % 10) + 1;
            return AppModeCurrent == AppModeValue.light ? GetLightModeColor() : GetDarkModeColor();
        }

        private static AG.Color GetLightModeColor() => NextColorNumber switch
        {
            1 => AG.Color.ParseColor("#CCF6C8"),
            2 => AG.Color.ParseColor("#CCF3EE"),
            3 => AG.Color.ParseColor("#BDF2D5"),
            4 => AG.Color.ParseColor("#FAFCC2"),
            5 => AG.Color.ParseColor("#93B5C6"),
            6 => AG.Color.ParseColor("#F6C6EA"),
            7 => AG.Color.ParseColor("#FAF4B7"),
            8 => AG.Color.ParseColor("#E4E9BE"),
            9 => AG.Color.ParseColor("#E6BA95"),
            10 => AG.Color.ParseColor("#C2DED1"),
            _ => AG.Color.ParseColor("#EFEAD8"),
        };

        private static AG.Color GetDarkModeColor() => NextColorNumber switch
        {
            1 => AG.Color.ParseColor("#1A2F4B"),
            2 => AG.Color.ParseColor("#28475C"),
            3 => AG.Color.ParseColor("#446A46"),
            4 => AG.Color.ParseColor("#064635"),
            5 => AG.Color.ParseColor("#112B3C"),
            6 => AG.Color.ParseColor("#205375"),
            7 => AG.Color.ParseColor("#04293A"),
            8 => AG.Color.ParseColor("#005555"),
            9 => AG.Color.ParseColor("#1D5C63"),
            10 => AG.Color.ParseColor("#1A3C40"),
            _ => AG.Color.ParseColor("#22577A"),
        };

        public static void SetAppBackgroundStyle(View viewToSet, AppModeValue appMode, bool withCorners = true, bool isInitilize = false, bool skipAnimation = false)
        {
            ArgumentNullException.ThrowIfNull(viewToSet);

            try
            {
                if (AppSize is null)
                    return;

                var backgroundSize = new Android.Util.Size(AppSize.Width, AppSize.Height);
                var oppositeMode = appMode == AppModeValue.light ? AppModeValue.dark : AppModeValue.light;

                var myGradient2 = GetGradient(appMode, backgroundSize, AG.Color.Transparent, AG.Color.Transparent, AppBackgroundStyle.undefined, withCorners);

                if (skipAnimation)
                {
                    // During a mode switch the cover screen already provides the visual transition,
                    // so set the target gradient directly without an AnimationDrawable.
                    viewToSet.Background = myGradient2;
                    return;
                }

                var myGradient1 = isInitilize
                    ? GetGradient(oppositeMode, backgroundSize, AG.Color.Black, AG.Color.Black, AppBackgroundStyle.singlecolor, withCorners)
                    : GetGradient(oppositeMode, backgroundSize, AG.Color.Transparent, AG.Color.Transparent, AppBackgroundStyle.undefined, withCorners);

                var myAnimation = new AnimationDrawable();
                myAnimation.SetEnterFadeDuration(AnimationFadeDuration);
                myAnimation.SetExitFadeDuration(AnimationFadeDuration);
                myAnimation.AddFrame(myGradient1!, 0);
                myAnimation.AddFrame(myGradient2!, 0);
                myAnimation.OneShot = true;
                viewToSet.Background = myAnimation;
                myAnimation.Start();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetBackgroundStyle(View viewToSet, AppModeValue appMode, AG.Color backgroundColor, AG.Color gradientColor, AppBackgroundStyle backgroundStyle = AppBackgroundStyle.singlecolor, bool withCorners = true, Android.Util.Size? backgroundSize = null)
        {
            ArgumentNullException.ThrowIfNull(viewToSet);

            try
            {
                backgroundSize ??= (viewToSet.Width <= 0 || viewToSet.Height <= 0)
                    ? new Android.Util.Size(AppSize!.Width, AppSize!.Height)
                    : new Android.Util.Size(viewToSet.Width, viewToSet.Height);

                if (backgroundSize.Width == 0 || backgroundSize.Height == 0)
                {
                    backgroundSize = new Android.Util.Size(AppSize!.Width, AppSize!.Height);
                }

                viewToSet.Background = GetGradient(appMode, backgroundSize, backgroundColor, gradientColor, backgroundStyle, withCorners);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static GradientDrawable? GetGradient(AppModeValue appMode, Android.Util.Size backgroundSize, AG.Color backgroundColor, AG.Color gradientColor, AppBackgroundStyle backgroundStyle = AppBackgroundStyle.undefined, bool withCorners = false)
        {
            try
            {
                if (backgroundStyle == AppBackgroundStyle.undefined)
                {
                    var styleKey = appMode == AppModeValue.light ? "LayoutBackgroundStyleLight" : "LayoutBackgroundStyleDark";
                    backgroundStyle = StyleData.GetBackgroundStyle(storageUserSettings!.Get(styleKey, "radialtopleftdark"));
                }

                if (backgroundColor == AG.Color.Transparent && gradientColor == AG.Color.Transparent)
                {
                    var styleIdKey = appMode == AppModeValue.light ? "LayoutStyleLight" : "LayoutStyleDark";
                    var defaultStyleId = appMode == AppModeValue.light ? DefaultStyleIDLight : DefaultStyleIDDark;
                    int styleID = storageUserSettings!.Get(styleIdKey, defaultStyleId);
                    backgroundColor = StyleData.GetBackgroundColor(styleID);
                    gradientColor = StyleData.GetGradientColor(appMode, backgroundStyle, backgroundColor);
                }

                var gradientColors = GetGradientColors(backgroundStyle, backgroundColor, gradientColor);
                var myGradient = CreateGradient(backgroundStyle, gradientColors);

                if (myGradient is not null)
                {
                    string styleName = backgroundStyle.ToString();
                    if (styleName.StartsWith("radial", StringComparison.Ordinal))
                    {
                        var (radialX, radialY) = GetRadialCenter(backgroundStyle);
                        myGradient.SetGradientType(GradientType.RadialGradient);
                        myGradient.SetGradientRadius(Math.Max(backgroundSize.Width, backgroundSize.Height));
                        myGradient.SetGradientCenter(radialX, radialY);
                    }

                    if (withCorners)
                    {
                        myGradient.SetCornerRadius(AppStyle!.ModuleCorners);
                    }
                    myGradient.SetSize(backgroundSize.Width, backgroundSize.Height);
                }

                return myGradient;
            }
            catch (Exception) { return null; }
        }

        private static int[] GetGradientColors(AppBackgroundStyle style, AG.Color primary, AG.Color secondary) => style switch
        {
            AppBackgroundStyle.singlecolor => [primary],
            AppBackgroundStyle.linearcenterlight or AppBackgroundStyle.linearcenterdark => [primary, secondary, primary],
            AppBackgroundStyle.linearcenteroutlight or AppBackgroundStyle.linearcenteroutdark => [secondary, primary, secondary],
            AppBackgroundStyle.lineartopbottomlight or AppBackgroundStyle.lineartopbottomdark => [secondary, primary],
            AppBackgroundStyle.linearbottomtoplight or AppBackgroundStyle.linearbottomtopdark => [primary, secondary],
            AppBackgroundStyle.radialcenterlight or AppBackgroundStyle.radialcenterdark => [secondary, primary],
            AppBackgroundStyle.radialcenteroutlight or AppBackgroundStyle.radialcenteroutdark => [primary, secondary],
            AppBackgroundStyle.radialtopbottomlight or AppBackgroundStyle.radialtopbottomdark => [secondary, primary],
            AppBackgroundStyle.radialbottomtoplight or AppBackgroundStyle.radialbottomtopdark => [secondary, primary],
            AppBackgroundStyle.radialtopleftlight => [secondary, primary],
            AppBackgroundStyle.radialtopleftdark => [primary, secondary],
            _ => [primary],
        };

        private static GradientDrawable CreateGradient(AppBackgroundStyle style, int[] colors)
        {
            if (style == AppBackgroundStyle.singlecolor)
            {
                var drawable = new GradientDrawable();
                drawable.SetColor(new AG.Color(colors[0]));
                return drawable;
            }

            string styleName = style.ToString();
            var orientation = styleName.Contains("linear", StringComparison.Ordinal) 
                ? GradientDrawable.Orientation.TopBottom 
                : default;
            
            var gradient = new GradientDrawable(orientation, colors);

            if (styleName.Contains("radial", StringComparison.Ordinal))
            {
                gradient.SetGradientType(GradientType.RadialGradient);
            }

            return gradient;
        }

        private static (float, float) GetRadialCenter(AppBackgroundStyle style) => style switch
        {
            AppBackgroundStyle.radialcenterlight or AppBackgroundStyle.radialcenterdark or AppBackgroundStyle.radialcenteroutlight or AppBackgroundStyle.radialcenteroutdark => (0.5f, 0.5f),
            AppBackgroundStyle.radialtopbottomlight or AppBackgroundStyle.radialtopbottomdark => (0.5f, 0.0f),
            AppBackgroundStyle.radialbottomtoplight or AppBackgroundStyle.radialbottomtopdark => (0.5f, 1.0f),
            AppBackgroundStyle.radialtopleftlight or AppBackgroundStyle.radialtopleftdark => (0.0f, 0.0f),
            _ => (0.5f, 0.5f),
        };

        public static void AppLayoutApplyToFixedElements(ViewGroup view)
        {
            ArgumentNullException.ThrowIfNull(view);

            try
            {
                SetMainViewAppContainerLayout(view.FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerMainForApps)!);
                SetMainViewMargin(view.FindViewById<ViewGroup>(Resource.Id.constraintLayoutMainInner)!);
                SetMainViewPagerMargin(view.FindViewById<ViewPager2>(Resource.Id.viewpagerMain)!);
                SetHeaderRowMargin(view.FindViewById<FrameLayout>(Resource.Id.topHeaderRow)!);
                SetQuickLaunchButtonStyle(view.FindViewById<LinearLayout>(Resource.Id.linearLayoutBottomNavigation)!);
                SetImageButtonMenuStyle(view);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void MenuLayoutApply(ViewGroup view, bool isMainView = true)
        {
            ArgumentNullException.ThrowIfNull(view);

            try
            {
                for (int i = 0; i < view.ChildCount; i++)
                {
                    View? curView = view.GetChildAt(i);

                    switch (curView)
                    {
                        case TextView textView:
                            SetTextViewStyle(textView);
                            break;
                        case ImageView imageView when imageView.Id != Resource.Id.imageViewMainMenuApp:
                            imageView.ImageTintList = ColorStateList.ValueOf(AppStyle!.ColorText);
                            break;
                        case LinearLayout linearLayout:
                            SetViewColor(linearLayout);
                            break;
                    }
                    
                    if (curView is ViewGroup viewGroup)
                    {
                        MenuLayoutApply(viewGroup, false);
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetCardViewStyle(CardView cardViewToSet, bool setMargin = true, bool MinMargins = false, AG.Color? backColor = null, int tileSize = 0)
        {
            ArgumentNullException.ThrowIfNull(cardViewToSet);

            try
            {
                if (NullToString(cardViewToSet.Tag) == TagNoAutoStyle)
                    return;

                bool pressed = false;
                if (cardViewToSet.Tag is not null && IsNumeric(cardViewToSet.Tag.ToString()))
                {
                    int tagValue = (int)cardViewToSet.Tag;
                    pressed = tagValue == TagValuePressed;

                    if (tagValue == TagValueNoMargin)
                    {
                        setMargin = false;
                        MinMargins = false;
                    }
                }

                AG.Color backgroundColor = backColor ?? AppStyle!.CardColorBackground;
                View? firstChildView = cardViewToSet.GetChildAt(0);

                // Check if the first child has the alternative background tag
                if (backColor is null && firstChildView is not null 
                    && GetNormalizedTag(firstChildView) == TagCardColorBackgroundAlternative)
                {
                    backgroundColor = AppStyle!.CardColorBackgroundAlternative;
                }

                int fallbackSize = cardViewToSet.MeasuredWidth > 0 && cardViewToSet.MeasuredHeight > 0
                    ? Math.Min(cardViewToSet.MeasuredWidth, cardViewToSet.MeasuredHeight)
                    : tileSize;
                bool childIsNeoShape = ApplyNeoStyleIfNeeded(firstChildView!, backgroundColor, pressed, fallbackSize);

                if (NullToString(cardViewToSet.Tag) != TagNoPadding && cardViewToSet.Visibility != ViewStates.Gone)
                {
                    int myMargin = setMargin ? AppStyle!.CardMargin : (MinMargins ? AppSize!.LayoutBaseSize / 2 : 0);
                    cardViewToSet.SetContentPadding(myMargin, myMargin, myMargin, myMargin);
                    cardViewToSet.Radius = AppStyle!.CardCorners;
                }

                if (firstChildView is not null)
                    SetCardViewBackgroundColor(cardViewToSet, firstChildView, childIsNeoShape, backgroundColor);

                SetCardViewElevation(cardViewToSet, childIsNeoShape || firstChildView is CardView ? firstChildView : null);


                cardViewToSet.RequestLayout();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static bool ApplyNeoStyleIfNeeded(View childView, AG.Color backgroundColor, bool pressed, int fallbackSize = 0) => childView switch
        {
            NeoShapeView neoShape =>
                ApplyNeoStyle(neoShape, backgroundColor, pressed, SetNeoShapeStyle, fallbackSize),
            _ => false
        };

        private static bool ApplyNeoStyle<T>(T neoView, AG.Color backgroundColor, bool pressed, Action<T, AG.Color, bool, int> styleAction, int fallbackSize = 0) where T : View
        {
            styleAction(neoView, backgroundColor, pressed, fallbackSize);
            return true;
        }

        private const int CardElevationDp = 4;
        private const int ShadowUnclipLevels = 3;

        private static void SetCardViewElevation(CardView cardView, View? neoChild = null)
        {
            if (AppStyle is null)
                return;

            // Neo children draw the tile themselves (the CardView padding is the gap between tiles),
            // so the shadow has to be cast by the child, not by the CardView
            View shadowView = cardView;
            if (neoChild is not null)
                cardView.CardElevation = 0;

            if (AppStyle.CardBorder || !AppStyle.CardElevation)
            {
                if (neoChild is not null)
                    ApplyChildElevation(neoChild);
                else
                {
                    cardView.CardElevation = 0;
                    SetTileBorder(cardView, AppStyle.CardBorder);
                }
                return;
            }

            // Fade the shadow with the card opacity, otherwise it shines through translucent cards
            float elevation = DpToPixel(CardElevationDp) * AppStyle.CardOpacity;
            if (neoChild is not null)
            {
                ApplyChildElevation(neoChild);
                return;
            }

            cardView.CardElevation = elevation;
            var shadowColor = AG.Color.Argb(ShadowAlpha(AppStyle.CardOpacity), 0, 0, 0);
            shadowView.SetOutlineAmbientShadowColor(shadowColor);
            shadowView.SetOutlineSpotShadowColor(shadowColor);
        }

        /// <summary>
        /// Lets a tile element cast the Android shadow itself (used when "Kachelschatten" is active)
        /// and keeps the parent from clipping it.
        /// </summary>
        internal static void ApplyChildElevation(View child)
        {
            if (AppStyle is null)
                return;

            if (AppStyle.CardBorder || !AppStyle.CardElevation)
            {
                if (child is CardView childCard)
                    childCard.CardElevation = 0;
                else
                    child.Elevation = 0;
                SetTileBorder(child, AppStyle.CardBorder);
                return;
            }

            float elevation = DpToPixel(CardElevationDp) * AppStyle.CardOpacity;
            if (child is CardView innerCard)
            {
                innerCard.CardElevation = elevation;
            }
            else
            {
                child.OutlineProvider = child is NeoCircleView
                    ? (ViewOutlineProvider)new CircleOutlineProvider()
                    : new RoundRectOutlineProvider(AppStyle.CardCorners);
                child.Elevation = elevation;
            }

            // Content drawn on top of the shape (e.g. clock text) is a sibling; raise it to the same Z,
            // otherwise the elevated shape covers it
            if (child is not CardView && child.Parent is ViewGroup siblings)
            {
                for (int i = siblings.IndexOfChild(child) + 1; i < siblings.ChildCount; i++)
                {
                    View? sibling = siblings.GetChildAt(i);
                    if (sibling is not null && sibling.Elevation < elevation)
                        sibling.Elevation = elevation;
                }
            }

            // The shadow is drawn outside the child bounds, so the parents must not clip it
            // (nested controller rows clip at the grandparent level as well)
            var ancestor = child.Parent as ViewGroup;
            for (int level = 0; ancestor is not null && level < ShadowUnclipLevels; level++)
            {
                ancestor.ClipToOutline = false;
                ancestor.SetClipChildren(false);
                ancestor.SetClipToPadding(false);
                if (ancestor is CardView parentCard)
                    parentCard.PreventCornerOverlap = false;
                if (ancestor is AndroidX.RecyclerView.Widget.RecyclerView)
                    break;
                ancestor = ancestor.Parent as ViewGroup;
            }

            var childShadowColor = AG.Color.Argb(ShadowAlpha(AppStyle.CardOpacity), 0, 0, 0);
            child.SetOutlineAmbientShadowColor(childShadowColor);
            child.SetOutlineSpotShadowColor(childShadowColor);
        }

        // Thin tile border ("Rahmen"), alternative to the Android shadow for translucent tiles
        internal const int TileBorderAlpha = 90;

        internal static int TileBorderWidth => Math.Max(1, DpToPixel(1));

        internal static AG.Color TileBorderColor => AG.Color.Argb(TileBorderAlpha, 0, 0, 0);

        internal static void SetTileBorder(View view, bool on)
        {
            if (AppStyle is null)
                return;

            // Neo shapes draw the border themselves (SetNeoShapeStyle, keeps the pressed border)
            if (view is NeoShapeView neo)
            {
                neo.Shape.InvalidateSelf();
                return;
            }

            if (!on)
            {
                if (view.Foreground is TileBorderDrawable)
                    view.Foreground = null;
                return;
            }

            var border = new TileBorderDrawable();
            border.SetShape(ShapeType.Rectangle);
            border.SetCornerRadius(view is CardView card ? card.Radius : AppStyle.CardCorners);
            border.SetColor(AG.Color.Transparent);
            border.SetStroke(TileBorderWidth, TileBorderColor);
            view.Foreground = border;
        }

        private sealed class TileBorderDrawable : GradientDrawable { }

        /// <summary>
        /// Android draws the shadow below the whole outline, so it shines through translucent tiles.
        /// Fade it over-proportionally with the card opacity to keep low-opacity tiles clean.
        /// </summary>
        internal static int ShadowAlpha(float cardOpacity)
        {
            float opacity = Math.Clamp(cardOpacity, 0f, 1f);
            return (int)Math.Round(255 * opacity * opacity * opacity);
        }

        private sealed class RoundRectOutlineProvider(int radius) : ViewOutlineProvider
        {
            public override void GetOutline(View? view, AG.Outline? outline)
            {
                if (view is null || outline is null)
                    return;
                outline.SetRoundRect(0, 0, view.Width, view.Height, radius);
            }
        }

        private sealed class CircleOutlineProvider : ViewOutlineProvider
        {
            public override void GetOutline(View? view, AG.Outline? outline)
            {
                if (view is null || outline is null)
                    return;
                int left = view.PaddingLeft, top = view.PaddingTop;
                int width = view.Width - left - view.PaddingRight;
                int height = view.Height - top - view.PaddingBottom;
                int size = Math.Min(width, height);
                if (size <= 0)
                    return;
                int x = left + (width - size) / 2, y = top + (height - size) / 2;
                outline.SetOval(x, y, x + size, y + size);
            }
        }

        private static void SetCardViewBackgroundColor(CardView cardView, View firstChild, bool childIsNeoShape, AG.Color backgroundColor)
        {
            if (childIsNeoShape)
            {
                cardView.SetCardBackgroundColor(AG.Color.Transparent);
            }
            else if (firstChild is CardView childCardView)
            {
                if (AppStyle is null)
                    return;

                childCardView.Radius = AppStyle.CardCorners;
                childCardView.SetCardBackgroundColor(backgroundColor);
            }
            else
            {
                if (AppStyle is null)
                    return;

                cardView.SetCardBackgroundColor(AppStyle.CardShadow ? backgroundColor : AG.Color.Transparent);
            }
        }
    }
}
