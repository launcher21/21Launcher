/*
 * Copyright 2013 Piotr Adamus
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
 * Modified: ported from Java to C# for .NET for Android and adapted for 21Launcher.
 * Original: https://github.com/chiralcode/Android-Color-Picker
 */

using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Util;
using Android.Views;

namespace L21.Picker;

[Register("l21.picker.ColorPicker")]
public class ColorPicker : View
{
    // Customizable display parameters (in percents)
    private const int ParamOuterPadding = 2;
    private const int ParamInnerPadding = 5;
    private const int ParamValueSliderWidth = 10;
    private const int ParamArrowPointerSize = 4;

    private Paint _colorWheelPaint = null!;
    private Paint _valueSliderPaint = null!;
    private Paint _colorViewPaint = null!;
    private Paint _colorPointerPaint = null!;
    private RectF _colorPointerCoords = null!;
    private Paint _valuePointerPaint = null!;
    private Paint _valuePointerArrowPaint = null!;

    private RectF _outerWheelRect = null!;
    private RectF _innerWheelRect = null!;

    private Android.Graphics.Path _colorViewPath = null!;
    private Android.Graphics.Path _valueSliderPath = null!;
    private Android.Graphics.Path _arrowPointerPath = null!;

    private Bitmap? _colorWheelBitmap;

    private int _valueSliderWidth;
    private int _innerPadding;
    private int _outerPadding;
    private int _arrowPointerSize;
    private int _outerWheelRadius;
    private int _innerWheelRadius;
    private int _colorWheelRadius;
    private float _valueMin = 0f;
    private float _valueMax = 1f;

    private Matrix? _gradientRotationMatrix;

    private readonly float[] _colorHSV = [0f, 0f, 1f];
    private readonly float[] _tempHsv = new float[3];
    private readonly float[] _valuePointerHsv = new float[3];
    private readonly int[] _valueGradientColors = new int[3];

    protected ColorPicker(IntPtr javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    public ColorPicker(Context context) : base(context)
    {
        Init();
    }

    public ColorPicker(Context context, IAttributeSet? attrs) : base(context, attrs)
    {
        Init();
    }

    public ColorPicker(Context context, IAttributeSet? attrs, int defStyle) : base(context, attrs, defStyle)
    {
        Init();
    }

    private void Init()
    {
        _colorPointerPaint = new Paint();
        _colorPointerPaint.SetStyle(Paint.Style.Stroke);
        _colorPointerPaint.StrokeWidth = 2f;
        _colorPointerPaint.SetARGB(128, 0, 0, 0);

        _valuePointerPaint = new Paint();
        _valuePointerPaint.SetStyle(Paint.Style.Stroke);
        _valuePointerPaint.StrokeWidth = 2f;

        _valuePointerArrowPaint = new Paint();

        _colorWheelPaint = new Paint();
        _colorWheelPaint.AntiAlias = true;
        _colorWheelPaint.Dither = true;

        _valueSliderPaint = new Paint();
        _valueSliderPaint.AntiAlias = true;
        _valueSliderPaint.Dither = true;

        _colorViewPaint = new Paint();
        _colorViewPaint.AntiAlias = true;

        _colorViewPath = new Android.Graphics.Path();
        _valueSliderPath = new Android.Graphics.Path();
        _arrowPointerPath = new Android.Graphics.Path();

        _outerWheelRect = new RectF();
        _innerWheelRect = new RectF();

        _colorPointerCoords = new RectF();

        SaveEnabled = false;
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int widthSize = MeasureSpec.GetSize(widthMeasureSpec);
        int heightSize = MeasureSpec.GetSize(heightMeasureSpec);
        int size = Math.Min(widthSize, heightSize);
        SetMeasuredDimension(size, size);
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (_colorWheelBitmap is null || _gradientRotationMatrix is null)
            return;

        int centerX = Width / 2;
        int centerY = Height / 2;

        // drawing color wheel
        canvas.DrawBitmap(_colorWheelBitmap, centerX - _colorWheelRadius, centerY - _colorWheelRadius, null);

        // drawing color view
        _colorViewPaint.Color = new Color(GetMixedColor());
        canvas.DrawPath(_colorViewPath, _colorViewPaint);

        // drawing value slider
        _tempHsv[0] = _colorHSV[0];
        _tempHsv[1] = _colorHSV[1];

        _tempHsv[2] = _valueMax;
        _valueGradientColors[0] = Color.White;
        _valueGradientColors[1] = Color.HSVToColor(_tempHsv);
        _valueGradientColors[2] = Color.White;

        var sweepGradient = new SweepGradient(centerX, centerY,
            _valueGradientColors, null);
        sweepGradient.SetLocalMatrix(_gradientRotationMatrix);
        _valueSliderPaint.SetShader(sweepGradient);

        canvas.DrawPath(_valueSliderPath, _valueSliderPaint);

        // drawing color wheel pointer
        float hueAngle = (float)Java.Lang.Math.ToRadians(_colorHSV[0]);
        int colorPointX = (int)(-Math.Cos(hueAngle) * _colorHSV[1] * _colorWheelRadius) + centerX;
        int colorPointY = (int)(-Math.Sin(hueAngle) * _colorHSV[1] * _colorWheelRadius) + centerY;

        float pointerRadius = 0.075f * _colorWheelRadius;
        int pointerX = (int)(colorPointX - pointerRadius / 2);
        int pointerY = (int)(colorPointY - pointerRadius / 2);

        _colorPointerCoords.Set(pointerX, pointerY, pointerX + pointerRadius, pointerY + pointerRadius);
        canvas.DrawOval(_colorPointerCoords, _colorPointerPaint);

        // drawing value pointer
        var normalizedValue = NormalizeValue(_colorHSV[2]);

        _valuePointerHsv[0] = 0f;
        _valuePointerHsv[1] = 0f;
        _valuePointerHsv[2] = 1f - normalizedValue;
        _valuePointerPaint.Color = new Color(Color.HSVToColor(_valuePointerHsv));

        double valueAngle = (normalizedValue - 0.5f) * Math.PI;
        float valueAngleX = (float)Math.Cos(valueAngle);
        float valueAngleY = (float)Math.Sin(valueAngle);

        canvas.DrawLine(
            valueAngleX * _innerWheelRadius + centerX,
            valueAngleY * _innerWheelRadius + centerY,
            valueAngleX * _outerWheelRadius + centerX,
            valueAngleY * _outerWheelRadius + centerY,
            _valuePointerPaint);

        // drawing pointer arrow
        if (_arrowPointerSize > 0)
        {
            DrawPointerArrow(canvas);
        }
    }

    private void DrawPointerArrow(Canvas canvas)
    {
        int centerX = Width / 2;
        int centerY = Height / 2;

        double tipAngle = (NormalizeValue(_colorHSV[2]) - 0.5f) * Math.PI;
        double leftAngle = tipAngle + Math.PI / 96;
        double rightAngle = tipAngle - Math.PI / 96;

        double tipAngleX = Math.Cos(tipAngle) * _outerWheelRadius;
        double tipAngleY = Math.Sin(tipAngle) * _outerWheelRadius;
        double leftAngleX = Math.Cos(leftAngle) * (_outerWheelRadius + _arrowPointerSize);
        double leftAngleY = Math.Sin(leftAngle) * (_outerWheelRadius + _arrowPointerSize);
        double rightAngleX = Math.Cos(rightAngle) * (_outerWheelRadius + _arrowPointerSize);
        double rightAngleY = Math.Sin(rightAngle) * (_outerWheelRadius + _arrowPointerSize);

        _arrowPointerPath.Reset();
        _arrowPointerPath.MoveTo((float)tipAngleX + centerX, (float)tipAngleY + centerY);
        _arrowPointerPath.LineTo((float)leftAngleX + centerX, (float)leftAngleY + centerY);
        _arrowPointerPath.LineTo((float)rightAngleX + centerX, (float)rightAngleY + centerY);
        _arrowPointerPath.LineTo((float)tipAngleX + centerX, (float)tipAngleY + centerY);

        _valuePointerArrowPaint.Color = new Color(GetMixedColor());
        _valuePointerArrowPaint.SetStyle(Paint.Style.Fill);
        canvas.DrawPath(_arrowPointerPath, _valuePointerArrowPaint);

        _valuePointerArrowPaint.SetStyle(Paint.Style.Stroke);
        _valuePointerArrowPaint.StrokeJoin = Paint.Join.Round;
        _valuePointerArrowPaint.Color = Color.Black;
        canvas.DrawPath(_arrowPointerPath, _valuePointerArrowPaint);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        int centerX = w / 2;
        int centerY = h / 2;

        _innerPadding = ParamInnerPadding * w / 100;
        _outerPadding = ParamOuterPadding * w / 100;
        _arrowPointerSize = ParamArrowPointerSize * w / 100;
        _valueSliderWidth = ParamValueSliderWidth * w / 100;

        _outerWheelRadius = w / 2 - _outerPadding - _arrowPointerSize;
        _innerWheelRadius = _outerWheelRadius - _valueSliderWidth;
        _colorWheelRadius = _innerWheelRadius - _innerPadding;

        _outerWheelRect.Set(
            centerX - _outerWheelRadius, centerY - _outerWheelRadius,
            centerX + _outerWheelRadius, centerY + _outerWheelRadius);
        _innerWheelRect.Set(
            centerX - _innerWheelRadius, centerY - _innerWheelRadius,
            centerX + _innerWheelRadius, centerY + _innerWheelRadius);

        if (_colorWheelRadius <= 0)
            return;

        _colorWheelBitmap?.Recycle();
        _colorWheelBitmap?.Dispose();
        _colorWheelBitmap = CreateColorWheelBitmap(_colorWheelRadius * 2, _colorWheelRadius * 2);

        _gradientRotationMatrix = new Matrix();
        _gradientRotationMatrix.PreRotate(270, w / 2f, h / 2f);

        _colorViewPath.Reset();
        _valueSliderPath.Reset();
        _colorViewPath.ArcTo(_outerWheelRect, 270, -180);
        _colorViewPath.ArcTo(_innerWheelRect, 90, 180);

        _valueSliderPath.ArcTo(_outerWheelRect, 270, 180);
        _valueSliderPath.ArcTo(_innerWheelRect, 90, -180);
    }

    private Bitmap CreateColorWheelBitmap(int width, int height)
    {
        var bitmap = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!)!;

        int colorCount = 12;
        int colorAngleStep = 360 / 12;
        int[] colors = new int[colorCount + 1];
        float[] hsv = [0f, 1f, 1f];
        for (int i = 0; i < colors.Length; i++)
        {
            hsv[0] = (i * colorAngleStep + 180) % 360;
            colors[i] = Color.HSVToColor(hsv);
        }
        colors[colorCount] = colors[0];

        var sweepGradient = new SweepGradient(width / 2f, height / 2f, colors, null);

        // Force the int[] overload to avoid invalid ColorSpace IDs from long colors
        var radialColors = new[]
        {
            0xFFFFFFFFu.AsInt(),
            0x00FFFFFFu.AsInt()
        };
        var radialPositions = new[] { 0f, 1f };
        var radialGradient = new RadialGradient(
            width / 2f, height / 2f, _colorWheelRadius,
            radialColors, radialPositions, Shader.TileMode.Clamp!);
        var composeShader = new ComposeShader(sweepGradient, radialGradient, PorterDuff.Mode.SrcOver!);

        _colorWheelPaint.SetShader(composeShader);

        var canvas = new Canvas(bitmap);
        canvas.DrawCircle(width / 2f, height / 2f, _colorWheelRadius, _colorWheelPaint);

        return bitmap;
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null) return false;

        int action = (int)e.Action;
        switch (action)
        {
            case (int)MotionEventActions.Down:
            case (int)MotionEventActions.Move:
                int x = (int)e.GetX();
                int y = (int)e.GetY();
                int cx = x - Width / 2;
                int cy = y - Height / 2;
                double d = Math.Sqrt(cx * cx + cy * cy);

                if (d <= _colorWheelRadius)
                {
                    _colorHSV[0] = (float)(Java.Lang.Math.ToDegrees(Math.Atan2(cy, cx)) + 180f);
                    _colorHSV[1] = Math.Max(0f, Math.Min(1f, (float)(d / _colorWheelRadius)));
                    Invalidate();
                }
                else if (x >= Width / 2 && d >= _innerWheelRadius)
                {
                    var normalized = (float)Math.Max(0, Math.Min(1, Math.Atan2(cy, cx) / Math.PI + 0.5f));
                    _colorHSV[2] = DenormalizeValue(normalized);
                    Invalidate();
                }

                return true;
        }

        return base.OnTouchEvent(e);
    }

    public void SetColor(int color)
    {
        Color.ColorToHSV(new Color(color), _tempHsv);

        _colorHSV[0] = _tempHsv[0];
        _colorHSV[1] = _tempHsv[1];
        _colorHSV[2] = _valueMax;
        Invalidate();
    }

    public int GetColor()
    {
        return GetMixedColor();
    }

    private int GetMixedColor()
    {
        var normalizedValue = NormalizeValue(_colorHSV[2]);

        _tempHsv[0] = _colorHSV[0];
        _tempHsv[1] = _colorHSV[1] * normalizedValue;
        _tempHsv[2] = 1f;

        return Color.HSVToColor(_tempHsv);
    }

    public void SetValueRange(float minValue, float maxValue)
    {
        minValue = Math.Clamp(minValue, 0f, 1f);
        maxValue = Math.Clamp(maxValue, 0f, 1f);

        if (minValue > maxValue)
        {
            (minValue, maxValue) = (maxValue, minValue);
        }

        _valueMin = minValue;
        _valueMax = maxValue;
        _colorHSV[2] = Math.Clamp(_colorHSV[2], _valueMin, _valueMax);
        Invalidate();
    }

    private float NormalizeValue(float value)
    {
        var range = _valueMax - _valueMin;
        if (range <= 0f)
            return 0f;

        return Math.Clamp((value - _valueMin) / range, 0f, 1f);
    }

    private float DenormalizeValue(float normalizedValue)
    {
        var clamped = Math.Clamp(normalizedValue, 0f, 1f);
        return _valueMin + ((_valueMax - _valueMin) * clamped);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _colorWheelBitmap?.Recycle();
            _colorWheelBitmap?.Dispose();
            _colorWheelBitmap = null;

            _colorWheelPaint?.Dispose();
            _valueSliderPaint?.Dispose();
            _colorViewPaint?.Dispose();
            _colorPointerPaint?.Dispose();
            _valuePointerPaint?.Dispose();
            _valuePointerArrowPaint?.Dispose();

            _outerWheelRect?.Dispose();
            _innerWheelRect?.Dispose();
            _colorPointerCoords?.Dispose();

            _colorViewPath?.Dispose();
            _valueSliderPath?.Dispose();
            _arrowPointerPath?.Dispose();

            _gradientRotationMatrix?.Dispose();
            _gradientRotationMatrix = null;
        }

        base.Dispose(disposing);
    }
}

internal static class ColorPickerExtensions
{
    /// <summary>Reinterprets an unsigned int literal as a signed int for Android color APIs.</summary>
    internal static int AsInt(this uint value) => unchecked((int)value);
}
