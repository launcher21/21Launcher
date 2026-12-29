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
using Android.Widget;

namespace L21.Picker;

public sealed class ColorPickerDialog : Android.App.AlertDialog
{
    private readonly ColorPicker _colorPickerView;
    private readonly IOnColorSelectedListener _onColorSelectedListener;

    public ColorPickerDialog(Context context, int initialColor, IOnColorSelectedListener onColorSelectedListener)
        : base(context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(onColorSelectedListener);

        _onColorSelectedListener = onColorSelectedListener;

        var relativeLayout = new RelativeLayout(context);
        var layoutParams = new RelativeLayout.LayoutParams(
            RelativeLayout.LayoutParams.MatchParent,
            RelativeLayout.LayoutParams.MatchParent);
        layoutParams.AddRule(LayoutRules.CenterInParent);

        _colorPickerView = new ColorPicker(context);
        _colorPickerView.SetColor(initialColor);

        relativeLayout.AddView(_colorPickerView, layoutParams);

        SetButton((int)DialogButtonType.Positive, context.GetString(Android.Resource.String.Ok), OnButtonClick);
        SetButton((int)DialogButtonType.Negative, context.GetString(Android.Resource.String.Cancel), OnButtonClick);

        SetView(relativeLayout);
    }

    private void OnButtonClick(object? sender, DialogClickEventArgs e)
    {
        switch (e.Which)
        {
            case (int)DialogButtonType.Positive:
                _onColorSelectedListener.OnColorSelected(_colorPickerView.GetColor());
                break;
        }
    }

    public interface IOnColorSelectedListener
    {
        void OnColorSelected(int color);
    }
}
