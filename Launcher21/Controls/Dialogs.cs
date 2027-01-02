using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Runtime;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using static L21.Picker.ColorPickerDialog;
using static Launcher21.AppDimension;

namespace Launcher21
{
    public sealed class Dialogs
    {
        private readonly Context _context;
        
        public Dialogs(Context context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        /// <summary>
        /// Shows a styled dialog with a loading spinner and message. Dispose the result to close it.
        /// The dialog can only be cancelled by the user if <paramref name="onCancel"/> is given.
        /// </summary>
        public IDisposable BusyBox(string dialogTitle, string dialogMessage, Action? onCancel = null)
        {
            var dialog = CreateDialog(dialogTitle, out var closeButton);
            if (onCancel is null) closeButton.Visibility = ViewStates.Gone;

            int pad = (int)(16 * (_context.Resources?.DisplayMetrics?.Density ?? 1f));
            var layout = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal };
            layout.SetGravity(GravityFlags.CenterVertical);
            layout.SetPadding(pad * 3 / 2, pad, pad * 3 / 2, pad);
            var spinner = new ProgressBar(_context) { Indeterminate = true };
            AppLayout.SetProgressBarStyle(spinner);
            var text = new TextView(_context) { Text = dialogMessage };
            text.SetPadding(pad, 0, 0, 0);
            layout.AddView(spinner);
            layout.AddView(text);
            dialog.SetView(layout);
            dialog.SetCancelable(onCancel is not null);

            var alertDialog = dialog.Create();
            if (onCancel is not null)
            {
                alertDialog.SetCanceledOnTouchOutside(false);
                alertDialog.CancelEvent += (_, _) => onCancel();
                closeButton.Click += (_, _) => alertDialog.Cancel();
            }
            alertDialog.Show();
            AppLayout.SetPopUpLayout(alertDialog, PopUpDialogSize.NoSize);
            return new BusyHandle(alertDialog);
        }

        private sealed class BusyHandle(AndroidX.AppCompat.App.AlertDialog dialog) : IDisposable
        {
            public void Dispose()
            {
                try { if (dialog.IsShowing) dialog.Dismiss(); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        /// <summary>Styled dialog that shows a custom (scrollable) content view and one close button.</summary>
        public Task<string?> ViewBox(string dialogTitle, View content, string dialogBtnLabel)
        {
            if (string.IsNullOrWhiteSpace(dialogTitle))
                return Task.FromResult<string?>(null);

            try
            {
                var tcs = new TaskCompletionSource<string?>();
                var dialog = CreateDialog(dialogTitle, out var closeButton);

                var scroll = new ScrollView(_context);
                scroll.AddView(content);
                dialog.SetView(scroll);

                if (!string.IsNullOrWhiteSpace(dialogBtnLabel))
                    dialog.SetPositiveButton(dialogBtnLabel, (_, _) => tcs.TrySetResult(dialogBtnLabel));

                var alertDialog = dialog.Create();
                closeButton.Click += (_, _) =>
                {
                    alertDialog.Cancel();
                    tcs.TrySetResult(null);
                };
                alertDialog.CancelEvent += (_, _) => tcs.TrySetResult(null);
                alertDialog.Show();
                AppLayout.SetPopUpLayout(alertDialog, PopUpDialogSize.NoSize);

                return tcs.Task;
            }
            catch (Exception)
            {
                return Task.FromResult<string?>(null);
            }
        }

        public Task<string?> MessageBox(string dialogTitle, string dialogMessage, string dialogBtnLabel)
        {
            if (string.IsNullOrWhiteSpace(dialogTitle) || string.IsNullOrWhiteSpace(dialogMessage))
                return Task.FromResult<string?>(null);

            try
            {
                var tcs = new TaskCompletionSource<string?>();
                var dialog = CreateDialog(dialogTitle, out var closeButton);

                dialog.SetMessage(dialogMessage);

                if (!string.IsNullOrWhiteSpace(dialogBtnLabel))
                {
                    dialog.SetPositiveButton(dialogBtnLabel, (_, _) => tcs.TrySetResult(dialogBtnLabel));
                }

                var alertDialog = dialog.Create();
                        closeButton.Click += (_, _) => 
                        {
                            alertDialog.Cancel();
                            tcs.TrySetResult(null);
                        };

                        alertDialog.CancelEvent += (_, _) => tcs.TrySetResult(null);
                        alertDialog.Show();
                        AppLayout.SetPopUpLayout(alertDialog, PopUpDialogSize.NoSize);

                        return tcs.Task;
                    }
                    catch (Exception)
                    {
                        return Task.FromResult<string?>(null);
                    }
                }

                public Task<string?> QuestionBox(string dialogTitle, string dialogMessage,
            string dialogPositiveBtnLabel, string? dialogNegativeBtnLabel = null, string? dialogNeutralBtnLabel = null)
        {
            if (string.IsNullOrWhiteSpace(dialogTitle) || string.IsNullOrWhiteSpace(dialogMessage))
                return Task.FromResult<string?>(null);

            try
            {
                var tcs = new TaskCompletionSource<string?>();
                var dialog = CreateDialog(dialogTitle, out var closeButton);

                dialog.SetMessage(dialogMessage);

                if (!string.IsNullOrWhiteSpace(dialogPositiveBtnLabel))
                {
                    dialog.SetPositiveButton(dialogPositiveBtnLabel, (_, _) => tcs.TrySetResult(dialogPositiveBtnLabel));
                }

                // Cancel always belongs in the neutral slot when three buttons are shown:
                // it is then the last button when stacked and the leftmost one in a single row.
                string? cancelLabel = _context.Resources?.GetString(Resource.String.Cancel);
                if (!string.IsNullOrWhiteSpace(dialogNeutralBtnLabel) && dialogNegativeBtnLabel == cancelLabel)
                    (dialogNegativeBtnLabel, dialogNeutralBtnLabel) = (dialogNeutralBtnLabel, dialogNegativeBtnLabel);

                if (!string.IsNullOrWhiteSpace(dialogNegativeBtnLabel))
                {
                    dialog.SetNegativeButton(dialogNegativeBtnLabel, (_, _) => tcs.TrySetResult(dialogNegativeBtnLabel));
                }

                if (!string.IsNullOrWhiteSpace(dialogNeutralBtnLabel))
                {
                    dialog.SetNeutralButton(dialogNeutralBtnLabel, (_, _) => tcs.TrySetResult(dialogNeutralBtnLabel));
                }

                var alertDialog = dialog.Create();
                        closeButton.Click += (_, _) =>
                        {
                            alertDialog.Cancel();
                            tcs.TrySetResult(null);
                        };

                        alertDialog.CancelEvent += (_, _) => tcs.TrySetResult(null);
                        alertDialog.Show();
                        AppLayout.SetPopUpLayout(alertDialog, PopUpDialogSize.NoSize);

                        return tcs.Task;
                    }
                    catch (Exception)
                    {
                        return Task.FromResult<string?>(null);
                    }
                }

                public Task<string?> InputBox(string dialogTitle, string dialogMessage, string? defaultValue,
            string dialogPositiveBtnLabel, string? dialogNeutralBtnLabel = null, string? hint = null,
            Android.Text.InputTypes? inputType = null, bool modal = false)
        {
            if (string.IsNullOrWhiteSpace(dialogTitle) || string.IsNullOrWhiteSpace(dialogMessage))
                return Task.FromResult<string?>(null);

            try
            {
                var tcs = new TaskCompletionSource<string?>();
                var dialog = CreateDialog(dialogTitle, out var closeButton);

                dialog.SetMessage(dialogMessage);

                var inflater = (LayoutInflater)_context.GetSystemService(Context.LayoutInflaterService)!;
                var inputView = inflater.Inflate(Resource.Layout.InputBox, null)!;
                var inputEditText = inputView.FindViewById<EditText>(Resource.Id.editTextInput)!;
                inputEditText.Text = defaultValue ?? string.Empty;
                if (inputType is { } it)
                    inputEditText.InputType = it;
                
                // ? NEW: Set hint if provided
                if (!string.IsNullOrEmpty(hint))
                {
                    inputEditText.Hint = hint;
                }

                if (inputView is LinearLayout inputRow)
                {
                    inputRow.SetGravity(GravityFlags.CenterVertical);
                    // Before the trailing spacer so the button keeps the right margin
                    inputRow.AddView(CreatePasteButton(inputEditText), inputRow.IndexOfChild(inputEditText) + 1,
                        new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                }

                dialog.SetView(inputView);

                if (!string.IsNullOrWhiteSpace(dialogPositiveBtnLabel))
                {
                    dialog.SetPositiveButton(dialogPositiveBtnLabel, (_, _) =>
                    {
                        tcs.TrySetResult(inputEditText.Text);
                    });
                }
                
                if (!string.IsNullOrWhiteSpace(dialogNeutralBtnLabel))
                {
                    dialog.SetNegativeButton(dialogNeutralBtnLabel, (_, _) =>
                    {
                        tcs.TrySetResult(string.Empty);
                    });
                }

                var alertDialog = dialog.Create();
                if (modal)
                {
                    alertDialog.SetCancelable(false);
                    DialogMinimizer.Attach(alertDialog, closeButton.Parent as View);
                }
                closeButton.Click += (_, _) =>
                {
                    alertDialog.Cancel();
                    tcs.TrySetResult(null);
                };

                alertDialog.CancelEvent += (_, _) => tcs.TrySetResult(null);
                        alertDialog.Show();
                        AppLayout.SetPopUpLayout(alertDialog, PopUpDialogSize.NoSize);
                        inputEditText.RequestFocus();
                        inputEditText.SelectAll();

                        return tcs.Task;
                    }
                    catch (Exception)
                    {
                        return Task.FromResult<string?>(null);
                    }
                }

        /// <summary>
        /// Shows several labeled input fields in one dialog. Returns the values in field order or null on cancel.
        /// </summary>
        public sealed record InputField(string Label, Android.Text.InputTypes InputType, string? Value = null, string? Hint = null);

        /// <summary>
        /// Companion app (e.g. the vendor app holding the API key) that can be opened from the dialog
        /// without closing it. The first installed package is launched, otherwise the store page of the first one.
        /// </summary>
        public sealed record CompanionApp(string Label, params string[] Packages);

        public Task<string[]?> MultiInputBox(string dialogTitle, InputField[] fields,
            string dialogPositiveBtnLabel, string? dialogNegativeBtnLabel = null, bool modal = false,
            CompanionApp? companionApp = null)
        {
            if (string.IsNullOrWhiteSpace(dialogTitle) || fields is not { Length: > 0 })
                return Task.FromResult<string[]?>(null);

            try
            {
                var tcs = new TaskCompletionSource<string[]?>();
                var dialog = CreateDialog(dialogTitle, out var closeButton);

                int pad = (int)(16 * (_context.Resources?.DisplayMetrics?.Density ?? 1f));
                var layout = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
                layout.SetPadding(pad * 3 / 2, pad / 2, pad * 3 / 2, 0);
                var inputs = new EditText[fields.Length];
                for (int i = 0; i < fields.Length; i++)
                {
                    var label = new TextView(_context) { Text = fields[i].Label };
                    label.SetPadding(0, i == 0 ? 0 : pad / 2, 0, 0);
                    layout.AddView(label);
                    var row = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal };
                    row.SetGravity(GravityFlags.CenterVertical);
                    inputs[i] = new EditText(_context) { InputType = fields[i].InputType, Text = fields[i].Value ?? string.Empty, Hint = fields[i].Hint };
                    row.AddView(inputs[i], new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                    row.AddView(CreatePasteButton(inputs[i]), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                    layout.AddView(row);
                }
                dialog.SetView(layout);

                dialog.SetPositiveButton(dialogPositiveBtnLabel, (_, _) =>
                    tcs.TrySetResult(inputs.Select(e => e.Text ?? string.Empty).ToArray()));
                // Cancel last: with a companion app it moves to the neutral slot (last when stacked)
                string? cancelSlot = companionApp is null ? null : dialogNegativeBtnLabel;
                if (companionApp is not null)
                    dialog.SetNegativeButton(companionApp.Label, (_, _) => { });
                else if (!string.IsNullOrWhiteSpace(dialogNegativeBtnLabel))
                    dialog.SetNegativeButton(dialogNegativeBtnLabel, (_, _) => tcs.TrySetResult(null));
                if (!string.IsNullOrWhiteSpace(cancelSlot))
                    dialog.SetNeutralButton(cancelSlot, (_, _) => tcs.TrySetResult(null));

                var alertDialog = dialog.Create();
                if (modal)
                {
                    alertDialog.SetCancelable(false);
                    DialogMinimizer.Attach(alertDialog, closeButton.Parent as View);
                }
                closeButton.Click += (_, _) =>
                {
                    alertDialog.Cancel();
                    tcs.TrySetResult(null);
                };
                alertDialog.CancelEvent += (_, _) => tcs.TrySetResult(null);
                alertDialog.Show();
                AppLayout.SetPopUpLayout(alertDialog, PopUpDialogSize.NoSize);
                inputs[0].RequestFocus();

                // Open the companion app without closing the dialog (default neutral handling would dismiss it)
                if (companionApp is not null && alertDialog.GetButton((int)DialogButtonType.Negative) is { } companionButton)
                    companionButton.Click += (_, _) => OpenCompanionApp(companionApp);

                return tcs.Task;
            }
            catch (Exception)
            {
                return Task.FromResult<string[]?>(null);
            }
        }

        private ImageButton CreatePasteButton(EditText target)
        {
            int pad = (int)(16 * (_context.Resources?.DisplayMetrics?.Density ?? 1f));
            var pasteButton = new ImageButton(_context) { ContentDescription = _context.Resources?.GetString(Resource.String.Paste) ?? "Paste" };
            pasteButton.SetImageResource(Resource.Drawable.ContentPaste);
            pasteButton.SetBackgroundColor(Color.Transparent);
            pasteButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
            pasteButton.SetPadding(pad / 2, pad / 4, 0, pad / 4);
            pasteButton.Click += (_, _) =>
            {
                if (ReadClipboardText() is { Length: > 0 } clip)
                {
                    target.Text = clip;
                    target.SetSelection(target.Text?.Length ?? 0);
                }
            };
            return pasteButton;
        }

        private string? ReadClipboardText()
        {
            try
            {
                var clipboard = (Android.Content.ClipboardManager?)_context.GetSystemService(Context.ClipboardService);
                var clip = clipboard?.PrimaryClip;
                if (clip is null || clip.ItemCount == 0) return null;
                return clip.GetItemAt(0)?.CoerceToText(_context)?.Trim();
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return null;
            }
        }

        private void OpenCompanionApp(CompanionApp app)
        {
            try
            {
                var pm = _context.PackageManager;
                foreach (var package in app.Packages)
                {
                    if (pm?.GetLaunchIntentForPackage(package) is { } launch)
                    {
                        _context.StartActivity(launch);
                        return;
                    }
                }
                if (app.Packages.FirstOrDefault() is { } first)
                {
                    var store = new Intent(Intent.ActionView, Android.Net.Uri.Parse($"market://details?id={first}"));
                    try { _context.StartActivity(store); }
                    catch (ActivityNotFoundException)
                    {
                        _context.StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse($"https://play.google.com/store/apps/details?id={first}")));
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public Task<string?> SelectionBox(string dialogTitle, string dialogCancelBtnLabel, string[] options)
        {
            if (string.IsNullOrWhiteSpace(dialogTitle) || options is not { Length: > 0 })
                return Task.FromResult<string?>(null);

            try
            {
                var tcs = new TaskCompletionSource<string?>();
                var dialog = CreateDialog(dialogTitle, out var closeButton);

                var inflater = (LayoutInflater)_context.GetSystemService(Context.LayoutInflaterService)!;
                var viewListView = inflater.Inflate(Resource.Layout.SimpleSelectionBoxList, null)!;
                var listView = viewListView.FindViewById<ListView>(Resource.Id.listViewSimpleSelectionBoxList)!;
                
                ConfigureListView(listView);
                listView.ChildViewAdded += SelectionBoxListItemAdded;

                // Set Scrollbar color
                if (AppLayout.AppStyle is not null && Build.VERSION.SdkInt >= BuildVersionCodes.Q)
                    listView.VerticalScrollbarThumbDrawable = new ColorDrawable(AppLayout.AppStyle.ColorAccent);

                var listData = options.Select(option =>
                {
                    var listItem = new JavaDictionary<string, object> { ["value"] = option };
                    return (IDictionary<string, object>)listItem;
                }).ToList();

                var adapter = new SimpleAdapter(
                    _context, 
                    listData, 
                    Resource.Layout.SimpleSelectionBoxListItem, 
                    new[] { "value" },
                    new[] { Resource.Id.textViewSimpleSelectionBoxListItem });

                listView.Adapter = adapter;
                dialog.SetView(viewListView);

                var alertDialog = dialog.Create();
                
                listView.ItemClick += (_, args) =>
                {
                    alertDialog.Cancel();
                    tcs.TrySetResult(options[args.Position]);
                };

                closeButton.Click += (_, _) =>
                {
                    alertDialog.Cancel();
                    tcs.TrySetResult(null);
                };
                
                        alertDialog.CancelEvent += (_, _) => tcs.TrySetResult(null);
                        alertDialog.Show();
                        AppLayout.SetPopUpLayout(alertDialog, PopUpDialogSize.Small);

                        return tcs.Task;
                    }
                    catch (Exception)
                    {
                        return Task.FromResult<string?>(null);
                    }
                }

                public Task<bool[]?> MultiSelectBox(string dialogTitle, string okBtnLabel, string[] options, bool[]? initialChecked = null, string[]? subLabels = null, string? toggleAllBtnLabel = null)
                {
                    if (string.IsNullOrWhiteSpace(dialogTitle) || options is not { Length: > 0 })
                        return Task.FromResult<bool[]?>(null);

                    try
                    {
                        var tcs = new TaskCompletionSource<bool[]?>();
                        var dialog = CreateDialog(dialogTitle, out var closeButton);

                        var inflater = (LayoutInflater)_context.GetSystemService(Context.LayoutInflaterService)!;
                        var viewListView = inflater.Inflate(Resource.Layout.SimpleSelectionBoxList, null)!;
                        var listView = viewListView.FindViewById<ListView>(Resource.Id.listViewSimpleSelectionBoxList)!;

                        ConfigureListView(listView);
                        listView.ChoiceMode = ChoiceMode.None; // state managed by adapter

                        if (AppLayout.AppStyle is not null && Build.VERSION.SdkInt >= BuildVersionCodes.Q)
                            listView.VerticalScrollbarThumbDrawable = new ColorDrawable(AppLayout.AppStyle.ColorAccent);

                        var checkedStates = initialChecked is not null
                            ? (bool[])initialChecked.Clone()
                            : new bool[options.Length];

                        var adapter = new MultiSelectAdapter(_context, options, checkedStates, subLabels);
                        listView.Adapter = adapter;
                        dialog.SetView(viewListView);

                        dialog.SetPositiveButton(okBtnLabel, (_, _) => tcs.TrySetResult(checkedStates));
                        if (!string.IsNullOrWhiteSpace(toggleAllBtnLabel))
                            dialog.SetNeutralButton(toggleAllBtnLabel, (_, _) => { });

                        var alertDialog = dialog.Create();

                        listView.ItemClick += (_, args) =>
                        {
                            adapter.Toggle(args.Position);
                            int visibleIndex = args.Position - listView.FirstVisiblePosition;
                            var row = listView.GetChildAt(visibleIndex);
                            if (row?.FindViewById<CheckBox>(Resource.Id.checkBoxSimpleSelectionBoxListMultiItem) is { } cb)
                                cb.Checked = checkedStates[args.Position];
                        };

                        closeButton.Click += (_, _) => { alertDialog.Cancel(); tcs.TrySetResult(null); };
                        alertDialog.CancelEvent += (_, _) => tcs.TrySetResult(null);
                        alertDialog.Show();
                        AppLayout.SetPopUpLayout(alertDialog, PopUpDialogSize.Small);
                        MoveButtonsAboveContent(alertDialog, viewListView);

                        if (!string.IsNullOrWhiteSpace(toggleAllBtnLabel)
                            && alertDialog.GetButton((int)DialogButtonType.Neutral) is { } toggleButton)
                        {
                            toggleButton.Click += (_, _) =>
                            {
                                bool select = checkedStates.Any(c => !c);
                                Array.Fill(checkedStates, select);
                                adapter.NotifyDataSetChanged();
                            };
                        }

                        return tcs.Task;
                    }
                    catch (Exception)
                    {
                        return Task.FromResult<bool[]?>(null);
                    }
                }

                public Task<int> SelectionBoxExtended(string dialogTitle, string dialogCancelBtnLabel, SimpleAdapter adapter)
        {
            if (string.IsNullOrWhiteSpace(dialogTitle) || adapter is null)
                return Task.FromResult(-1);

            try
            {
                var tcs = new TaskCompletionSource<int>();
                var dialog = CreateDialog(dialogTitle, out var closeButton);
                
                var inflater = (LayoutInflater)_context.GetSystemService(Context.LayoutInflaterService)!;
                var viewListView = inflater.Inflate(Resource.Layout.SimpleSelectionBoxList, null)!;
                var listView = viewListView.FindViewById<ListView>(Resource.Id.listViewSimpleSelectionBoxList)!;
                
                        ConfigureListView(listView);
                        listView.ChildViewAdded += SelectionBoxExtendedListItemAdded;
                        listView.Adapter = adapter;
                        dialog.SetView(viewListView);

                        // Set Scrollbar color
                        if (AppLayout.AppStyle is not null && Build.VERSION.SdkInt >= BuildVersionCodes.Q)
                            listView.VerticalScrollbarThumbDrawable = new ColorDrawable(AppLayout.AppStyle.ColorAccent);

                        var alertDialog = dialog.Create();

                        listView.ItemClick += (_, args) =>
                        {
                            alertDialog.Cancel();
                            tcs.TrySetResult(args.Position);
                        };

                        closeButton.Click += (_, _) =>
                        {
                            alertDialog.Cancel();
                            tcs.TrySetResult(-1);
                        };

                        alertDialog.CancelEvent += (_, _) => tcs.TrySetResult(-1);
                        alertDialog.Show();
                        AppLayout.SetPopUpLayout(alertDialog, PopUpDialogSize.Small);

                        return tcs.Task;
                    }
                    catch (Exception)
                    {
                        return Task.FromResult(-1);
                    }
                }

        // Moves the dialog's button bar above the (scrollable) content, with spacing to the content
        private void MoveButtonsAboveContent(AndroidX.AppCompat.App.AlertDialog alertDialog, View content)
        {
            try
            {
                if (alertDialog.GetButton((int)DialogButtonType.Positive) is not View button)
                    return;

                var contentAncestors = new List<View>();
                for (View? v = content; v is not null; v = v.Parent as View)
                    contentAncestors.Add(v);

                View buttonPanel = button;
                while (buttonPanel.Parent is View parent && !contentAncestors.Contains(parent))
                    buttonPanel = parent;
                if (buttonPanel.Parent is not ViewGroup common)
                    return;

                View? contentPanel = contentAncestors.FirstOrDefault(v => v.Parent == common);
                if (contentPanel is null || contentPanel == buttonPanel)
                    return;

                common.RemoveView(buttonPanel);
                common.AddView(buttonPanel, common.IndexOfChild(contentPanel));

                // Padding instead of margins: AlertDialogLayout ignores margins when sizing the content, which cut off the list
                int spacing = (int)(8 * _context.Resources!.DisplayMetrics!.Density);
                buttonPanel.SetPadding(buttonPanel.PaddingLeft, buttonPanel.PaddingTop + spacing, buttonPanel.PaddingRight, buttonPanel.PaddingBottom + spacing);

                // AlertDialogLayout first sizes the button panel at its minimum height and gives the rest to the content:
                // pin the minimum to the natural height so the buttons are not cut off
                int widthSpec = View.MeasureSpec.MakeMeasureSpec(Math.Max(common.Width, _context.Resources.DisplayMetrics.WidthPixels), MeasureSpecMode.AtMost);
                buttonPanel.Measure(widthSpec, View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
                buttonPanel.SetMinimumHeight(buttonPanel.MeasuredHeight);

                // Content takes only the remaining height (otherwise a long list is laid out at full height and cut off at the bottom)
                switch (contentPanel.LayoutParameters)
                {
                    case AndroidX.AppCompat.Widget.LinearLayoutCompat.LayoutParams compatLp:
                        compatLp.Height = 0;
                        compatLp.Weight = 1;
                        contentPanel.LayoutParameters = compatLp;
                        break;
                    case LinearLayout.LayoutParams linearLp:
                        linearLp.Height = 0;
                        linearLp.Weight = 1;
                        contentPanel.LayoutParameters = linearLp;
                        break;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Styled builder (app header
        public AndroidX.AppCompat.App.AlertDialog.Builder CreateStyledDialog(string title, out ImageButton closeButton) =>
            CreateDialog(title, out closeButton);

        // Helper method to reduce code duplication
        /// <summary>
        /// Group edit dialog: name input plus option rows (label, current value, "..." button).
        /// Each row's edit action is awaited, then all row values are refreshed.
        /// Returns null on cancel, otherwise the entered name.
        /// </summary>
        public Task<string?> GroupEditBox(string dialogTitle, string nameHint, string name,
            IReadOnlyList<(string Label, Func<string> Value, Func<Task> Edit)> rows, string dialogPositiveBtnLabel, (int RowIndex, Func<View> Create)? rowContent = null)
        {
            var tcs = new TaskCompletionSource<string?>();
            try
            {
                var dialog = CreateDialog(dialogTitle, out var closeButton);
                var inflater = (LayoutInflater)_context.GetSystemService(Context.LayoutInflaterService)!;
                var inputView = inflater.Inflate(Resource.Layout.InputBox, null)!;
                var inputEditText = inputView.FindViewById<EditText>(Resource.Id.editTextInput)!;
                inputEditText.Text = name;
                inputEditText.Hint = nameHint;

                int pad = (int)(16 * (_context.Resources?.DisplayMetrics?.Density ?? 1f));
                var layout = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
                AndroidX.AppCompat.App.AlertDialog? alertDialog = null;
                var saveButton = new Button(_context) { Text = dialogPositiveBtnLabel };
                saveButton.SetMinHeight(0);
                saveButton.SetMinimumHeight(0);
                saveButton.SetPadding(0, 0, 0, 0);
                AppLayout.SetButtonStyle(saveButton, false);
                var saveParams = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, (int)(36 * (_context.Resources?.DisplayMetrics?.Density ?? 1f)));
                saveParams.SetMargins(pad * 3 / 2, pad, pad * 3 / 2, 0);
                layout.AddView(saveButton, saveParams);
                saveButton.Click += (_, _) =>
                {
                    tcs.TrySetResult(inputEditText.Text ?? string.Empty);
                    alertDialog?.Dismiss();
                };
                var nameLabel = new TextView(_context) { Text = _context.GetString(Resource.String.GroupName) };
                nameLabel.SetPadding(pad * 3 / 2, pad, pad * 3 / 2, 0);
                layout.AddView(nameLabel);
                layout.AddView(inputView);

                var valueViews = new List<(TextView View, Func<string> Value)>();
                LinearLayout? contentHost = null;
                void RefreshValues()
                {
                    foreach (var (view, value) in valueViews)
                        view.Text = value();
                    if (contentHost is not null && rowContent is { } rc)
                    {
                        contentHost.RemoveAllViews();
                        contentHost.AddView(rc.Create());
                    }
                }

                int size = (int)(40 * (_context.Resources?.DisplayMetrics?.Density ?? 1f));
                int rowIndex = 0;
                foreach (var (rowLabel, rowValue, rowEdit) in rows)
                {
                    var label = new TextView(_context) { Text = rowLabel };
                    label.SetPadding(pad * 3 / 2, pad, pad * 3 / 2, 0);
                    layout.AddView(label);

                    var row = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal };
                    row.SetGravity(GravityFlags.CenterVertical);
                    row.SetPadding(pad * 3 / 2, 0, pad, pad / 2);
                    var value = new TextView(_context) { Text = rowValue() };
                    if (rowContent is { } content && content.RowIndex == rowIndex)
                    {
                        row.SetGravity(GravityFlags.Top);
                        contentHost = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
                        contentHost.AddView(content.Create());
                        row.AddView(contentHost, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                    }
                    else
                    {
                        row.AddView(value, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                        valueViews.Add((value, rowValue));
                    }
                    rowIndex++;
                    var button = new ImageButton(_context) { Tag = "ColorForeground" };
                    button.SetImageResource(Resource.Drawable.FABDots);
                    button.SetScaleType(ImageView.ScaleType.CenterInside);
                    button.SetBackgroundColor(Color.Transparent);
                    row.AddView(button, new LinearLayout.LayoutParams(size, size));
                    layout.AddView(row);

                    async void OnEdit()
                    {
                        try
                        {
                            await rowEdit();
                            RefreshValues();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }
                    button.Click += (_, _) => OnEdit();
                    value.Click += (_, _) => OnEdit();
                }
                var scroll = new ScrollView(_context);
                scroll.AddView(layout);
                dialog.SetView(scroll);

                alertDialog = dialog.Create();
                closeButton.Click += (_, _) =>
                {
                    alertDialog.Cancel();
                    tcs.TrySetResult(null);
                };
                alertDialog.CancelEvent += (_, _) => tcs.TrySetResult(null);
                alertDialog.Show();
                AppLayout.SetPopUpLayout(alertDialog, PopUpDialogSize.NoSize);
                inputEditText.RequestFocus();
                inputEditText.SelectAll();
            }
            catch (Exception)
            {
                tcs.TrySetResult(null);
            }
            return tcs.Task;
        }

        private AndroidX.AppCompat.App.AlertDialog.Builder CreateDialog(string title, out ImageButton closeButton)
        {
            var dialogBuilder = new AndroidX.AppCompat.App.AlertDialog.Builder(_context, Resource.Style.AlertDialogTheme);

            var inflater = (LayoutInflater)_context.GetSystemService(Context.LayoutInflaterService)!;
            var titleView = inflater.Inflate(Resource.Layout.SettingsDialogHeader, null)!;

            var headerLayout = titleView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsDialogHeader);
            if (headerLayout is not null && AppLayout.AppStyle is not null)
            {
                headerLayout.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);
            }

            closeButton = titleView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsDialogClose)!;
            titleView.FindViewById<TextView>(Resource.Id.textViewSettingsDialogHeader)!.Text = title;
            
            dialogBuilder.SetCustomTitle(titleView);
            
            return dialogBuilder;
        }

        // Helper method for ListView configuration
        private static void ConfigureListView(ListView listView)
        {
            if (AppLayout.AppStyle is null)
                return;

            listView.Divider = new ColorDrawable(AppLayout.AppStyle.ColorText);
            listView.DividerHeight = 1;
            listView.Selector = new ColorDrawable(AppLayout.AppStyle.ColorAccentAlternativ);
            listView.ChoiceMode = ChoiceMode.Single;
            listView.SetBackgroundColor(AppLayout.AppStyle.ColorBackground);
        }

        private static void SelectionBoxListItemAdded(object? sender, ListView.ChildViewAddedEventArgs args)
        {
            try
            {
                if (AppLayout.AppStyle is null || args.Child is null)
                    return;

                var textView = args.Child.FindViewById<TextView>(Resource.Id.textViewSimpleSelectionBoxListItem);
                if (textView is not null)
                {
                    textView.SetTextColor(AppLayout.AppStyle.ColorText);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void SelectionBoxExtendedListItemAdded(object? sender, ListView.ChildViewAddedEventArgs args)
        {
            try
            {
                if (AppLayout.AppStyle is null || args.Child is null)
                    return;

                var imageView = args.Child.FindViewById<AndroidX.AppCompat.Widget.AppCompatImageView>(Resource.Id.imageViewSimpleSelectionBoxListExtendedItem);
                if (imageView is not null)
                {
                    imageView.ImageTintList = ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                }

                var textView = args.Child.FindViewById<TextView>(Resource.Id.textViewSimpleSelectionBoxListExtendedItem);
                if (textView is not null)
                {
                    textView.SetTextColor(AppLayout.AppStyle.ColorText);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public List<SimpleSelectionBoxItem> GetNumberSelectionBoxList(bool includeZero = true)
        {
            var items = Enumerable.Range(1, 9)
                .Select(i => new SimpleSelectionBoxItem(i, i.ToString(), i.ToString()))
                .ToList();

            if (includeZero)
            {
                items.Add(new SimpleSelectionBoxItem(0, "0", "0"));
            }

            return items;
        }

        /// <summary>
        /// Selection box where each item (at or after <paramref name="deletableFromIndex"/>) has a delete button.
        /// Returns the selected option text, or null on cancel.
        /// The <paramref name="onDelete"/> callback is invoked with the deleted item's index (in the original array) so the caller can persist the change.
        /// The dialog stays open after a deletion so the user can continue selecting or deleting.
        /// </summary>
        public Task<string?> SelectionBoxWithDelete(string dialogTitle, string dialogCancelBtnLabel, string[] options, int deletableFromIndex, Action<int> onDelete)
        {
            if (string.IsNullOrWhiteSpace(dialogTitle) || options is not { Length: > 0 })
                return Task.FromResult<string?>(null);

            try
            {
                var tcs = new TaskCompletionSource<string?>();
                var dialog = CreateDialog(dialogTitle, out var closeButton);

                var inflater = (LayoutInflater)_context.GetSystemService(Context.LayoutInflaterService)!;
                var viewListView = inflater.Inflate(Resource.Layout.SimpleSelectionBoxList, null)!;
                var listView = viewListView.FindViewById<ListView>(Resource.Id.listViewSimpleSelectionBoxList)!;

                ConfigureListView(listView);

                if (AppLayout.AppStyle is not null && Build.VERSION.SdkInt >= BuildVersionCodes.Q)
                    listView.VerticalScrollbarThumbDrawable = new ColorDrawable(AppLayout.AppStyle.ColorAccent);

                var itemList = new List<string>(options);
                var adapter = new SelectionWithDeleteAdapter(_context, itemList, deletableFromIndex, onDelete);
                listView.Adapter = adapter;
                dialog.SetView(viewListView);

                var alertDialog = dialog.Create();

                adapter.ItemDeletedCallback = () =>
                {
                    listView.Post(() => adapter.NotifyDataSetChanged());
                };

                adapter.ItemSelectedCallback = position =>
                {
                    if (position >= 0 && position < adapter.Count)
                    {
                        alertDialog.Cancel();
                        tcs.TrySetResult(adapter[position]);
                    }
                };

                listView.ItemClick += (_, args) =>
                {
                    if (args.Position >= 0 && args.Position < adapter.Count)
                    {
                        alertDialog.Cancel();
                        tcs.TrySetResult(adapter[args.Position]);
                    }
                };

                closeButton.Click += (_, _) =>
                {
                    alertDialog.Cancel();
                    tcs.TrySetResult(null);
                };

                alertDialog.CancelEvent += (_, _) => tcs.TrySetResult(null);
                alertDialog.Show();
                AppLayout.SetPopUpLayout(alertDialog, PopUpDialogSize.Small);

                return tcs.Task;
            }
            catch (Exception)
            {
                return Task.FromResult<string?>(null);
            }
        }

        private sealed class SelectionWithDeleteAdapter : BaseAdapter<string>
        {
            private readonly Context _context;
            private readonly List<string> _items;
            private readonly int _deletableFromIndex;
            private readonly Action<int> _onDelete;
            // maps current list position → original array index
            private readonly List<int> _originalIndices;

            public Action? ItemDeletedCallback { get; set; }
            public Action<int>? ItemSelectedCallback { get; set; }

            public SelectionWithDeleteAdapter(Context context, List<string> items, int deletableFromIndex, Action<int> onDelete)
            {
                _context = context;
                _items = items;
                _deletableFromIndex = deletableFromIndex;
                _onDelete = onDelete;
                _originalIndices = Enumerable.Range(0, items.Count).ToList();
            }

            public override int Count => _items.Count;
            public override string this[int position] => _items[position];
            public override long GetItemId(int position) => position;

            public override View GetView(int position, View? convertView, ViewGroup? parent)
            {
                bool isDeletable = position >= _deletableFromIndex;
                View view;
                TextView textView;
                ImageButton? deleteButton;

                if (isDeletable)
                {
                    view = convertView as ConstraintLayout ?? null!;
                    // reuse only if it has the delete button
                    if (view?.FindViewById<ImageButton>(Resource.Id.imageButtonSimpleSelectionBoxListItemDelete) is null)
                        view = null!;

                    view ??= LayoutInflater.From(_context)!
                        .Inflate(Resource.Layout.SimpleSelectionBoxListItemWithDelete, parent, false)!;

                    textView = view.FindViewById<TextView>(Resource.Id.textViewSimpleSelectionBoxListItemWithDelete)!;
                    deleteButton = view.FindViewById<ImageButton>(Resource.Id.imageButtonSimpleSelectionBoxListItemDelete)!;
                    deleteButton.Tag = new Java.Lang.Integer(position);
                    deleteButton.Click -= OnDeleteClick;
                    deleteButton.Click += OnDeleteClick;

                    if (AppLayout.AppStyle is not null)
                        deleteButton.ImageTintList = ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                }
                else
                {
                    view = convertView as ConstraintLayout ?? null!;
                    if (view?.FindViewById<ImageButton>(Resource.Id.imageButtonSimpleSelectionBoxListItemDelete) is not null)
                        view = null!;

                    view ??= LayoutInflater.From(_context)!
                        .Inflate(Resource.Layout.SimpleSelectionBoxListItem, parent, false)!;

                    textView = view.FindViewById<TextView>(Resource.Id.textViewSimpleSelectionBoxListItem)!;
                }

                textView.Text = _items[position];
                textView.Clickable = true;
                textView.Click -= OnItemTextClick;
                textView.Tag = new Java.Lang.Integer(position);
                textView.Click += OnItemTextClick;
                if (AppLayout.AppStyle is not null)
                    textView.SetTextColor(AppLayout.AppStyle.ColorText);

                view.SetBackgroundColor(AppLayout.AppStyle?.ColorBackground ?? Android.Graphics.Color.Transparent);
                return view;
            }

            private void OnItemTextClick(object? sender, EventArgs e)
            {
                if (sender is not View view || view.Tag is not Java.Lang.Integer tag)
                    return;
                ItemSelectedCallback?.Invoke(tag.IntValue());
            }

            private void OnDeleteClick(object? sender, EventArgs e)
            {
                if (sender is not ImageButton btn || btn.Tag is not Java.Lang.Integer tag)
                    return;
                int pos = tag.IntValue();
                if (pos < 0 || pos >= _items.Count)
                    return;
                int originalIndex = _originalIndices[pos];
                _items.RemoveAt(pos);
                _originalIndices.RemoveAt(pos);
                _onDelete(originalIndex);
                ItemDeletedCallback?.Invoke();
            }
        }

        private sealed class MultiSelectAdapter : BaseAdapter<string>
        {
            private readonly Context _context;
            private readonly string[] _items;
            private readonly bool[] _checked;
            private readonly string[]? _subLabels;

            public MultiSelectAdapter(Context context, string[] items, bool[] checkedStates, string[]? subLabels = null)
            {
                _context = context;
                _items = items;
                _checked = checkedStates;
                _subLabels = subLabels;
            }

            public override int Count => _items.Length;
            public override string this[int position] => _items[position];
            public override long GetItemId(int position) => position;

            public override View GetView(int position, View? convertView, ViewGroup? parent)
            {
                var inflater = LayoutInflater.From(_context)!;
                var view = convertView ?? inflater.Inflate(Resource.Layout.SimpleSelectionBoxListMultiItem, parent, false)!;

                if (view.FindViewById<CheckBox>(Resource.Id.checkBoxSimpleSelectionBoxListMultiItem) is { } cb)
                {
                    cb.Checked = _checked[position];
                    if (AppLayout.AppStyle is not null)
                        cb.ButtonTintList = ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                }

                if (view.FindViewById<TextView>(Resource.Id.textViewSimpleSelectionBoxListMultiItem) is { } tv)
                {
                    tv.Text = _items[position];
                    if (AppLayout.AppStyle is not null)
                    {
                        tv.SetTextColor(AppLayout.AppStyle.ColorText);
                        if (AppLayout.AppStyle.FontTypeFace is not null)
                            tv.Typeface = AppLayout.AppStyle.FontTypeFace;
                    }
                }

                if (view.FindViewById<TextView>(Resource.Id.textViewSimpleSelectionBoxListMultiItemSub) is { } tvSub)
                {
                    string? sub = _subLabels is not null && position < _subLabels.Length ? _subLabels[position] : null;
                    if (!string.IsNullOrEmpty(sub))
                    {
                        tvSub.Text = sub;
                        tvSub.Visibility = ViewStates.Visible;
                        if (AppLayout.AppStyle is not null)
                        {
                            tvSub.SetTextColor(AppLayout.AppStyle.ColorSubText);
                            if (AppLayout.AppStyle.FontTypeFace is not null)
                                tvSub.Typeface = AppLayout.AppStyle.FontTypeFace;
                        }
                    }
                    else
                    {
                        tvSub.Visibility = ViewStates.Gone;
                    }
                }

                if (AppLayout.AppStyle is not null)
                    view.SetBackgroundColor(AppLayout.AppStyle.ColorBackground);

                return view;
            }

            public void Toggle(int position)
            {
                if (position >= 0 && position < _checked.Length)
                    _checked[position] = !_checked[position];
            }
        }
    } // end Dialogs

    public sealed class ColorPickerListener
    {
        public event EventHandler<Color>? ColorSelected;
        public Color ColorPickerSelectedColor { get; private set; } = Color.Black;
        
        public void OnColorSelected(int color)
        {
            ColorPickerSelectedColor = new Color(color);
            ColorSelected?.Invoke(this, ColorPickerSelectedColor);
        }
    }
}
