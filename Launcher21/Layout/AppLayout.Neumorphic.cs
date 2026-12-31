using Android.Content.Res;
using Android.Views;
using AG = Android.Graphics;

namespace Launcher21
{
    public static partial class AppLayout
    {
        private const double ShadowPositionMultiplier = 0.70;
        private const int ShadowReferenceSizeDp = 56;
        private const float ShadowMinScale = 0.5f;
        private const float PressedScaleFactor = 0.9f;
        private const float NormalScaleFactor = 1.0f;
        private const double PaddingAdjustmentFactor = 1.4;
        private const int QuarterDivisor = 4;
        private const byte TransparentAlpha = 25;
        private const int BorderWidthDp = 2;
        private const int ColorLimitThreshold = 15;
        private const int MaxColorValue = 255;
        private const string TagPressed = "1";
        private const string TagNeverPressed = "nopressed";

        /// <summary>
        /// Styles the own neumorphic shapes (<see cref="NeoRectView"/>, <see cref="NeoCircleView"/>).
        /// The shadow is drawn inside the view bounds, so only the padding has to reserve it.
        /// </summary>
        public static void SetNeoShapeStyle(NeoShapeView elementToSet, AG.Color backColor, bool pressed = false, int elementSize = 0)
        {
            ArgumentNullException.ThrowIfNull(elementToSet);
            if (AppStyle is null) return;

            try
            {
                string tag = NullToString(elementToSet.Tag).ToLower();
                bool isPressed = (pressed || elementToSet.Selected || tag == TagPressed
                    || elementToSet.HoldPressedUntil > Environment.TickCount64) && tag != TagNeverPressed;
                var shape = elementToSet.Shape;
                shape.CornerRadius = AppStyle.CardCorners;
                shape.BorderWidth = 0;
                shape.BorderColor = AG.Color.Transparent;
                shape.ShadowSize = 0;
                shape.ShapeInset = 0;

                if (AppStyle.CardShadow && AppStyle.CardShadow3D)
                {
                    shape.ShadowSize = Math.Max(1, (int)Math.Round(AppStyle.CardShadow3DSize * GetNeoShadowScale(elementToSet, elementSize)));
                    // Shape inset = blur radius + offset, so the full shadow fits inside the view
                    shape.ShapeInset = (int)Math.Round(shape.ShadowSize * (1f + (float)ShadowPositionMultiplier));
                    shape.BackgroundColor = backColor;
                    shape.DarkColor = WithAlpha(GetNeoShadeColor(backColor, darkShadow: true), backColor.A);
                    shape.LightColor = WithAlpha(GetNeoShadeColor(backColor, darkShadow: false), backColor.A);
                }
                else if (AppStyle.CardShadow)
                {
                    if (isPressed && AppStyle.CardElevation)
                    {
                        AG.Color accent = AppStyle.ColorAccent, page = AppStyle.ColorBackground;
                        float share = TransparentAlpha / 255f;
                        static int Mix(int a, int b, float s) => (int)Math.Round(a + ((b - a) * s));
                        backColor = AG.Color.Argb(AppStyle.CardColorBackground.A,
                            Mix(page.R, accent.R, share), Mix(page.G, accent.G, share), Mix(page.B, accent.B, share));
                    }
                    else if (isPressed)
                    {
                        backColor = AppStyle.ColorAccent;
                        backColor.A = TransparentAlpha;
                    }
                    shape.BackgroundColor = backColor;
                    if (AppStyle.CardBorder)
                    {
                        shape.BorderWidth = TileBorderWidth;
                        shape.BorderColor = TileBorderColor;
                    }
                }
                else
                {
                    shape.BackgroundColor = AG.Color.Transparent;
                    if (isPressed)
                    {
                        shape.BorderColor = AppStyle.ColorAccent;
                        shape.BorderWidth = DpToPixel(BorderWidthDp);
                    }
                    else if (AppStyle.CardBorder)
                    {
                        shape.BorderWidth = TileBorderWidth;
                        shape.BorderColor = TileBorderColor;
                    }
                }

                elementToSet.Inset = isPressed;
                if (isPressed) ApplyPressedStyleToChild(elementToSet);
                else ApplyNormalStyleToChild(elementToSet);

                // The shadow lies inside the view: reserve only the shape inset plus a small minimum.
                // "nopadding": the content positions itself (e.g. guidelines), only the shadow is reserved.
                if (elementToSet is NeoCircleView circle && tag != TagNoPadding)
                {
                    // Circle buttons limit the padding relative to their size (tablets) and update it on size changes
                    circle.ApplyNeoPadding(shape.ShapeInset, AppStyle.CardMinPadding);
                }
                else
                {
                    int padding = tag == TagNoPadding ? shape.ShapeInset : shape.ShapeInset + AppStyle.CardMinPadding;
                    elementToSet.SetPadding(padding, padding, padding, padding);
                }

                // No negative margins: the shape and its shadow stay inside the view,
                // so the tile gap (module ease / card padding) stays visible.
                // Free-standing buttons (not inside a CardView) get the card gap as margin.
                ApplyRectMargins(elementToSet, 0, 0);
                if (elementToSet.Parent is not AndroidX.CardView.Widget.CardView
                    && elementToSet.LayoutParameters is ViewGroup.MarginLayoutParams buttonParams)
                {
                    // Content tiles in a row/column get the same gap as the RecyclerView tiles
                    // (root padding + shape margin); buttons only half of it.
                    bool isTile = elementToSet.GetChildAt(0) is ViewGroup && elementToSet.Parent is LinearLayout;
                    int gap = isTile ? AppStyle.CardMargin : AppStyle.CardMargin / 2;
                    buttonParams.SetMargins(gap, gap, gap, gap);
                    elementToSet.LayoutParameters = buttonParams;
                }

                bool useElevation = AppStyle.CardElevation;
                elementToSet.OutlineProvider = useElevation ? Android.Views.ViewOutlineProvider.Background : null;
                elementToSet.Elevation = useElevation ? DpToPixel(4) * AppStyle.CardOpacity : 0;
                if (useElevation)
                {
                    var shadowColor = Android.Graphics.Color.Argb(ShadowAlpha(AppStyle.CardOpacity), 0, 0, 0);
                    elementToSet.SetOutlineAmbientShadowColor(shadowColor);
                    elementToSet.SetOutlineSpotShadowColor(shadowColor);
                }
                // Content drawn on top of the shape (e.g. clock face) is a sibling; raise it to the same Z,
                // otherwise the elevated shape covers it
                if (elementToSet.Elevation > 0 && elementToSet.Parent is ViewGroup siblings)
                {
                    for (int i = siblings.IndexOfChild(elementToSet) + 1; i < siblings.ChildCount; i++)
                    {
                        var sibling = siblings.GetChildAt(i);
                        if (sibling is not null && sibling.Elevation < elementToSet.Elevation)
                            sibling.Elevation = elementToSet.Elevation;
                    }
                }
                shape.InvalidateSelf();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }


        private static float GetNeoShadowScale(View element, int elementSize)
        {
            int size = Math.Min(element.MeasuredWidth, element.MeasuredHeight);
            if (size <= 0) size = elementSize;
            if (size <= 0) return 1f;
            float scale = size / (float)DpToPixel(ShadowReferenceSizeDp);
            return Math.Clamp(scale, ShadowMinScale, 1f);
        }

        /// <summary>
        /// Opaque color behind the content of a tile. Background photos are represented by the background color.
        /// </summary>
        public static int GetTileBackgroundColor()
        {
            if (AppStyle is null) return AG.Color.Black.ToArgb();
            AG.Color page = AppStyle.ColorBackground;
            return AndroidX.Core.Graphics.ColorUtils.CompositeColors(
                AppStyle.CardColorBackground.ToArgb(), AG.Color.Argb(255, page.R, page.G, page.B).ToArgb());
        }

        // The neo shadows are drawn underneath the (possibly translucent) background,
        // so they must fade with the card opacity, otherwise the card looks opaque.
        private static AG.Color WithAlpha(AG.Color color, byte alpha) =>
            AG.Color.Argb(color.A * alpha / 255, color.R, color.G, color.B);

        /// <summary>
        /// Returns the 3D (neumorphic) tile colors (background, dark and light shadow) for a preview using the given (not yet active) style.
        /// </summary>
        public static (AG.Color Background, AG.Color Dark, AG.Color Light) GetPreviewNeoColors(AppStyle style)
        {
            ArgumentNullException.ThrowIfNull(style);
            AG.Color backColor = style.CardColorBackground;
            return (backColor,
                WithAlpha(GetNeoShadeColor(backColor, darkShadow: true, style), backColor.A),
                WithAlpha(GetNeoShadeColor(backColor, darkShadow: false, style), backColor.A));
        }


        private static void ApplyPressedStyleToChild(View parent)
        {
            try
            {
                if (parent is ViewGroup viewGroup)
                {
                    View? firstChild = viewGroup.GetChildAt(0);
                    if (firstChild is not null && AppStyle is not null)
                        ApplyScaleAndTint(firstChild, PressedScaleFactor, AppStyle.ColorAccent);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ApplyNormalStyleToChild(View parent)
        {
            try
            {
                if (parent is ViewGroup viewGroup)
                {
                    View? firstChild = viewGroup.GetChildAt(0);
                    if (firstChild is not null && AppStyle is not null)
                        ApplyScaleAndTint(firstChild, NormalScaleFactor, AppStyle.ColorText);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ApplyScaleAndTint(View view, float scale, AG.Color tintColor)
        {
            if (view is null) return;

            try
            {
                view.ScaleX = scale;
                view.ScaleY = scale;
                
                if (view is ImageView imageView)
                {
                    imageView.ImageTintList = ColorStateList.ValueOf(tintColor);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ApplyRectMargins(View element, int marginBase, double multiplier)
        {
            int margin = (int)(DpToPixel(marginBase) * multiplier);

            switch (element.LayoutParameters)
            {
                case FrameLayout.LayoutParams frameParams:
                    ApplyMarginsToLayoutParams(element, new FrameLayout.LayoutParams(frameParams), margin);
                    break;

                case LinearLayout.LayoutParams linearParams:
                    var newLinearParams = new LinearLayout.LayoutParams(linearParams)
                    {
                        Weight = linearParams.Weight
                    };
                    ApplyMarginsToLayoutParams(element, newLinearParams, margin);
                    break;
            }
        }

        private static void ApplyMarginsToLayoutParams(View element, ViewGroup.MarginLayoutParams layoutParams, int margin)
        {
            layoutParams.SetMargins(margin, margin, margin, margin);
            element.LayoutParameters = layoutParams;
        }


        /// <summary>
        /// Calculates the neo-style inner padding using the same formula as ApplyNeoPadding,
        /// but takes an explicit <paramref name="referenceSize"/> instead of the element's
        /// MeasuredHeight — safe to call before layout and without causing a wrap_content
        /// feedback loop.
        /// </summary>
        public static int CalculateNeoPadding(int referenceSize = 0)
        {
            if (AppStyle is null) return 0;

            int padding = AppStyle.CardMinPadding;
            double multiplier = AppSize is not null && AppSize.IsTablet ? 0.1 : 0.125;

            if (referenceSize > 0)
            {
                int maxPadding = (int)(referenceSize * multiplier);
                padding = Math.Max(padding, maxPadding);
            }

            if (AppStyle.CardShadow || AppStyle.CardShadow3D)
            {
                padding = (int)(padding * PaddingAdjustmentFactor);
                int shadow3DMin = AppStyle.CardShadow3DSize * 2;
                if (padding < shadow3DMin) padding = shadow3DMin;
            }

            return padding;
        }

        private static AG.Color GetNeoShadeColor(AG.Color backColor, bool darkShadow, AppStyle? style = null)
        {
            style ??= AppStyle;
            try
            {
                var (limitLight, limitDark) = CheckColorLimits(backColor);

                if (style is null)
                    return backColor;

                return (style.StyleMode, darkShadow) switch
                {
                    (AppModeValue.light, true) => 
                        GraphicFunctions.ChangeColorBrightness(backColor, -0.75f),
                    
                    (AppModeValue.light, false) when limitLight => 
                        GraphicFunctions.ChangeColorBrightness(backColor, -0.1f),
                    
                    (AppModeValue.light, false) => 
                        GraphicFunctions.ChangeColorBrightness(backColor, 0.75f),
                    
                    (AppModeValue.dark, true) when limitDark => 
                        GraphicFunctions.ChangeColorBrightness(backColor, 0.1f),
                    
                    (AppModeValue.dark, true) => 
                        GraphicFunctions.ChangeColorBrightness(backColor, -0.75f),
                    
                    (AppModeValue.dark, false) => 
                        GraphicFunctions.ChangeColorBrightness(backColor, 0.75f),
                    
                    _ => GraphicFunctions.ChangeColorBrightness(backColor, 0.75f)
                };
            }
            catch (Exception)
            {
                return AG.Color.White;
            }
        }

        private static (bool limitLight, bool limitDark) CheckColorLimits(AG.Color color)
        {
            float red = color.R;
            float green = color.G;
            float blue = color.B;

            bool limitLight = red > MaxColorValue - ColorLimitThreshold && 
                            green > MaxColorValue - ColorLimitThreshold && 
                            blue > MaxColorValue - ColorLimitThreshold;

            bool limitDark = red < ColorLimitThreshold && 
                           green < ColorLimitThreshold && 
                           blue < ColorLimitThreshold;

            return (limitLight, limitDark);
        }
    }
}
