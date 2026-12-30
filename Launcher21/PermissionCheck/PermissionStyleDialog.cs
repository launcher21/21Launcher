using Android.App;
using Android.Content.Res;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace Launcher21.PermissionCheck
{
    /// <summary>
    /// Dialog in the look of the Android permission prompts: rounded box, icon on top and stacked buttons.
    /// Follows the system light/dark mode like the system prompts do.
    /// </summary>
    internal static class PermissionStyleDialog
    {
        private const int CornerRadiusDp = 28;
        private const int InnerRadiusDp = 6;
        private const int MaxWidthDp = 400;

        /// <summary>
        /// With <paramref name="details"/> or <paramref name="notice"/> the message is highlighted as the question,
        /// followed by the details and the notice in small print.
        /// The info button opens <paramref name="onInfo"/> without closing the dialog.
        /// </summary>
        public static void Show(Activity activity, int iconRes, string title, string message,
            string primaryText, Action onPrimary, string secondaryText, Action onSecondary,
            string? details = null, string? notice = null, string? infoText = null, Action? onInfo = null)
        {
            var card = new Card(activity, iconRes, title);
            card.Dialog.SetCancelable(false);

            var texts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            void AddText(string text, float size, Color color, int topMargin)
            {
                var view = new TextView(activity) { Text = text, TextSize = size, Gravity = GravityFlags.Center };
                view.SetTextColor(color);
                texts.AddView(view, MatchWidth(topMargin));
            }

            bool highlight = details is not null || notice is not null;
            AddText(message, highlight ? 18f : 14f, highlight ? card.TextColor : card.SecondaryTextColor, 0);
            if (details is not null) AddText(details, 14f, card.SecondaryTextColor, card.Px(12));
            if (notice is not null) AddText(notice, 11f, card.SecondaryTextColor, card.Px(16));
            card.AddScrollable(texts, card.Px(12));

            bool hasInfo = infoText is not null && onInfo is not null;
            card.Root.AddView(card.CreateButton(primaryText, true, false, onPrimary), MatchWidth(card.Px(20)));
            card.Root.AddView(card.CreateButton(secondaryText, false, !hasInfo, onSecondary), MatchWidth(card.Px(3)));
            if (hasInfo)
                card.Root.AddView(card.CreateButton(infoText!, false, true, onInfo!, dismiss: false), MatchWidth(card.Px(3)));

            card.Show();
        }

        /// <summary>
        /// Explanation text in the same look, closed with a single button.
        /// </summary>
        public static void ShowInfo(Activity activity, int iconRes, string title, string message, string closeText)
        {
            var card = new Card(activity, iconRes, title);

            var view = new TextView(activity) { Text = message, TextSize = 14f };
            view.SetTextColor(card.SecondaryTextColor);
            card.AddScrollable(view, card.Px(12));
            card.Root.AddView(card.CreateButton(closeText, true, true, () => { }), MatchWidth(card.Px(20)));

            card.Show();
        }

        /// <summary>
        /// Selection list in the same look. Back button or a tap outside cancels.
        /// </summary>
        public static void ShowList(Activity activity, int iconRes, string title, IReadOnlyList<string> items,
            Action<int> onSelected, Action onCancel)
        {
            var card = new Card(activity, iconRes, title);
            card.Dialog.CancelEvent += (_, _) => onCancel();

            var list = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            for (int i = 0; i < items.Count; i++)
            {
                int index = i;
                var button = card.CreateButton(items[i], i == 0, i == items.Count - 1, () => onSelected(index));
                list.AddView(button, MatchWidth(i == 0 ? 0 : card.Px(3)));
            }
            card.AddScrollable(list, card.Px(20));

            card.Show();
        }

        private sealed class Card
        {
            private readonly Activity _activity;
            private readonly float _density;
            private readonly Color _buttonColor;
            private readonly Color _accent;

            public Dialog Dialog { get; }
            public LinearLayout Root { get; }
            public Color TextColor { get; }
            public Color SecondaryTextColor { get; }

            public Card(Activity activity, int iconRes, string title)
            {
                _activity = activity;
                _density = activity.Resources!.DisplayMetrics!.Density;

                bool dark = (activity.Resources.Configuration!.UiMode & UiMode.NightMask) == UiMode.NightYes;
                var surface = Color.ParseColor(dark ? "#FF2A2A2E" : "#FFF7F7FA");
                _buttonColor = Color.ParseColor(dark ? "#FF3E3F45" : "#FFE2E3E9");
                TextColor = dark ? Color.White : Color.ParseColor("#FF1B1B1F");
                SecondaryTextColor = Color.ParseColor(dark ? "#FFC7C6CA" : "#FF46464A");
                _accent = Color.ParseColor(dark ? "#FFFFC107" : "#FFE08600");

                Dialog = new Dialog(activity);
                Dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);

                Root = new LinearLayout(activity) { Orientation = Orientation.Vertical };
                Root.SetPadding(Px(20), Px(24), Px(20), Px(20));
                Root.Background = Rounded(surface, Px(CornerRadiusDp), Px(CornerRadiusDp));

                var icon = new ImageView(activity);
                icon.SetImageResource(iconRes);
                icon.SetColorFilter(_accent);
                Root.AddView(icon, new LinearLayout.LayoutParams(Px(40), Px(32)) { Gravity = GravityFlags.CenterHorizontal });

                var titleView = new TextView(activity) { Text = title, TextSize = 20f, Gravity = GravityFlags.Center };
                titleView.SetTextColor(TextColor);
                Root.AddView(titleView, MatchWidth(Px(16)));
            }

            public int Px(int dp) => (int)(dp * _density + 0.5f);

            // Weight lets long content scroll while title and buttons stay visible
            public void AddScrollable(View content, int topMargin)
            {
                var scroll = new ScrollView(_activity);
                scroll.AddView(content);
                var scrollParams = MatchWidth(topMargin);
                scrollParams.Weight = 1;
                Root.AddView(scroll, scrollParams);
            }

            public Button CreateButton(string text, bool first, bool last, Action onClick, bool dismiss = true)
            {
                var button = new Button(_activity) { Text = text, TextSize = 14f };
                button.SetAllCaps(false);
                button.SetTextColor(TextColor);
                button.SetMinHeight(Px(52));
                button.StateListAnimator = null;
                button.Background = new RippleDrawable(
                    ColorStateList.ValueOf(Color.Argb(60, _accent.R, _accent.G, _accent.B)),
                    Rounded(_buttonColor,
                        Px(first ? CornerRadiusDp - 8 : InnerRadiusDp),
                        Px(last ? CornerRadiusDp - 8 : InnerRadiusDp)),
                    null);
                button.Click += (_, _) =>
                {
                    if (dismiss) Dialog.Dismiss();
                    onClick();
                };
                return button;
            }

            public void Show()
            {
                Dialog.SetContentView(Root);
                Dialog.Show();

                var window = Dialog.Window;
                window?.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
                int width = Math.Min(_activity.Resources!.DisplayMetrics!.WidthPixels - Px(48), Px(MaxWidthDp));
                window?.SetLayout(width, ViewGroup.LayoutParams.WrapContent);
            }
        }

        private static LinearLayout.LayoutParams MatchWidth(int topMargin) =>
            new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = topMargin };

        private static GradientDrawable Rounded(Color color, int topRadius, int bottomRadius)
        {
            var shape = new GradientDrawable();
            shape.SetColor(color);
            shape.SetCornerRadii([topRadius, topRadius, topRadius, topRadius, bottomRadius, bottomRadius, bottomRadius, bottomRadius]);
            return shape;
        }
    }
}
