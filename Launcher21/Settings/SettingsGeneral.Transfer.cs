using System.Net;
using System.Security.Cryptography;
using Android.Views;
using Launcher21.Helpers;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Storage;

namespace Launcher21
{
    public partial class SettingsGeneral
    {
        private void TransferButtonsInit()
        {
            try
            {
                myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralTransferSend)!.Click += TransferSendClicked;
                myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralTransferReceive)!.Click += TransferReceiveClicked;
                myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralTransferExport)!.Click += TransferExportClicked;
                myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralTransferImport)!.Click += TransferImportClicked;
                myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralBackupCode)!.Click += BackupCodeClicked;
                myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralBackupNow)!.Click += BackupNowClicked;
                myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralBackupRestore)!.Click += BackupRestoreClicked;
                if (myView.FindViewById<CheckBox>(Resource.Id.checkBoxSettingsGeneralBackupEnabled) is { } backupEnabled)
                {
                    backupEnabled.Checked = DataBackup.Enabled;
                    backupEnabled.CheckedChange += BackupEnabledChanged;
                }
                UpdateBackupInfo();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private string TransferText(int resId) => myContext.Resources?.GetString(resId) ?? string.Empty;

        private async void TransferSendClicked(object? sender, EventArgs args)
        {
            try
            {
                if (sender is View view) AppLayout.AnimateClickedView(view);
                var dialogs = new Dialogs(myContext);
                string title = TransferText(Resource.String.Transfer);

                List<DataTransfer.Receiver> receivers;
                using (dialogs.BusyBox(title, TransferText(Resource.String.TransferSearching)))
                    receivers = await DataTransfer.DiscoverReceiversAsync(TimeSpan.FromSeconds(3));

                IPAddress? address = null;
                if (receivers.Count == 0)
                {
                    string? ip = await dialogs.InputBox(title, TransferText(Resource.String.TransferNoReceiver), DataTransfer.GetLocalIpAddress() is { } own ? own[..(own.LastIndexOf('.') + 1)] : null,
                        TransferText(Resource.String.OK), TransferText(Resource.String.Cancel), TransferText(Resource.String.TransferIpAddress),
                        Android.Text.InputTypes.ClassText);
                    if (string.IsNullOrWhiteSpace(ip) || !IPAddress.TryParse(ip.Trim(), out address))
                        return;
                }
                else
                {
                    var names = receivers.Select(r => $"{r.Name} ({r.Address})").ToArray();
                    string? selected = await dialogs.SelectionBox(title, TransferText(Resource.String.Cancel), names);
                    int index = Array.IndexOf(names, selected);
                    if (index < 0) return;
                    address = receivers[index].Address;
                }

                string? code = await dialogs.InputBox(title, TransferText(Resource.String.TransferEnterCode), null,
                    TransferText(Resource.String.OK), TransferText(Resource.String.Cancel), TransferText(Resource.String.TransferCode),
                    Android.Text.InputTypes.ClassNumber);
                if (string.IsNullOrWhiteSpace(code)) return;

                var scope = await AskTransferScope();
                if (scope == DataTransfer.TransferScope.None) return;

                bool accepted;
                using (dialogs.BusyBox(title, TransferText(Resource.String.TransferSending)))
                {
                    byte[] package = await Task.Run(() => DataTransfer.CreatePackage(code, scope));
                    using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                    accepted = await DataTransfer.SendAsync(address, package, cts.Token);
                }

                await dialogs.MessageBox(title, TransferText(accepted ? Resource.String.TransferSent : Resource.String.TransferWrongCode), TransferText(Resource.String.OK));
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                await ShowTransferFailed();
            }
        }

        private async void TransferReceiveClicked(object? sender, EventArgs args)
        {
            try
            {
                if (sender is View view) AppLayout.AnimateClickedView(view);
                var dialogs = new Dialogs(myContext);
                string title = TransferText(Resource.String.Transfer);
                string code = DataTransfer.CreateCode();

                string message = TransferText(Resource.String.TransferWaiting)
                    .Replace("#1", DataTransfer.GetDeviceName())
                    .Replace("#2", DataTransfer.GetLocalIpAddress() ?? "-")
                    .Replace("#3", code);

                using var cts = new CancellationTokenSource();
                var builder = dialogs.CreateStyledDialog(title, out var closeButton);
                builder.SetMessage(message);
                builder.SetNegativeButton(TransferText(Resource.String.Cancel), (_, _) => cts.Cancel());
                var waitDialog = builder.Create();
                waitDialog.SetCanceledOnTouchOutside(false);
                waitDialog.CancelEvent += (_, _) => cts.Cancel();
                closeButton.Click += (_, _) => waitDialog.Cancel();
                waitDialog.Show();
                AppLayout.SetPopUpLayout(waitDialog, AppDimension.PopUpDialogSize.NoSize);

                byte[] package;
                try
                {
                    package = await Task.Run(() => DataTransfer.ReceiveAsync(code, cts.Token));
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                finally
                {
                    await MainThread.InvokeOnMainThreadAsync(() => { if (waitDialog.IsShowing) waitDialog.Dismiss(); });
                }

                await MainThread.InvokeOnMainThreadAsync(() => ApplyTransferPackage(package, code));
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                await ShowTransferFailed();
            }
        }

        private async void TransferExportClicked(object? sender, EventArgs args)
        {
            try
            {
                if (sender is View view) AppLayout.AnimateClickedView(view);
                var dialogs = new Dialogs(myContext);
                string title = TransferText(Resource.String.Transfer);
                string code = DataTransfer.CreateCode();

                var scope = await AskTransferScope();
                if (scope == DataTransfer.TransferScope.None) return;

                string path;
                using (dialogs.BusyBox(title, TransferText(Resource.String.TransferPreparing)))
                {
                    byte[] package = await Task.Run(() => DataTransfer.CreatePackage(code, scope));
                    path = Path.Combine(FileSystem.CacheDirectory, $"Launcher21_{DateTime.Now:yyyyMMdd_HHmm}{DataTransfer.FileExtension}");
                    await File.WriteAllBytesAsync(path, package);
                }

                await dialogs.MessageBox(title, TransferText(Resource.String.TransferExportCode).Replace("#1", code), TransferText(Resource.String.OK));
                await Share.Default.RequestAsync(new ShareFileRequest(title, new ShareFile(path, "application/octet-stream")));
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                await ShowTransferFailed();
            }
        }

        private async void TransferImportClicked(object? sender, EventArgs args)
        {
            try
            {
                if (sender is View view) AppLayout.AnimateClickedView(view);
                var dialogs = new Dialogs(myContext);
                string title = TransferText(Resource.String.Transfer);

                var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = title });
                if (file is null) return;

                byte[] package;
                using (var stream = await file.OpenReadAsync())
                using (var ms = new MemoryStream())
                {
                    await stream.CopyToAsync(ms);
                    package = ms.ToArray();
                }

                string? code = await dialogs.InputBox(title, TransferText(Resource.String.TransferEnterFileCode), null,
                    TransferText(Resource.String.OK), TransferText(Resource.String.Cancel), TransferText(Resource.String.TransferCode),
                    Android.Text.InputTypes.ClassNumber);
                if (string.IsNullOrWhiteSpace(code)) return;

                await ApplyTransferPackage(package, code);
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                await ShowTransferFailed();
            }
        }

        private async Task ApplyTransferPackage(byte[] package, string code)
        {
            var dialogs = new Dialogs(myContext);
            string title = TransferText(Resource.String.Transfer);
            string yes = TransferText(Resource.String.Yes);

            DataTransfer.TransferScope scope;
            try
            {
                scope = await Task.Run(() => DataTransfer.GetPackageScope(package, code));
            }
            catch (CryptographicException)
            {
                await dialogs.MessageBox(title, TransferText(Resource.String.TransferWrongCode), TransferText(Resource.String.OK));
                return;
            }

            var areas = new List<string>();
            if (scope.HasFlag(DataTransfer.TransferScope.Devices)) areas.Add("• " + TransferText(Resource.String.TransferScopeDevices));
            if (scope.HasFlag(DataTransfer.TransferScope.Settings)) areas.Add("• " + TransferText(Resource.String.TransferScopeSettings));
            string question = TransferText(Resource.String.TransferAskReplace).Replace("#1", string.Join("\n", areas));

            string? answer = await dialogs.QuestionBox(title, question, yes, TransferText(Resource.String.Cancel));
            if (answer != yes) return;

            bool secrets;
            try
            {
                using (dialogs.BusyBox(title, TransferText(Resource.String.TransferImporting)))
                    secrets = await Task.Run(() => DataTransfer.ApplyPackage(package, code, DataBackup.GetSecretsKey(false)));
            }
            catch (CryptographicException)
            {
                await dialogs.MessageBox(title, TransferText(Resource.String.TransferWrongCode), TransferText(Resource.String.OK));
                return;
            }

            using (dialogs.BusyBox(title, TransferText(Resource.String.TransferImporting)))
                await DataTransfer.ReloadDataPools();

            if (!secrets)
                await dialogs.MessageBox(title, TransferText(Resource.String.BackupRestoredWithoutSecrets), TransferText(Resource.String.OK));

            await OfferRevokeAllFilesAccess(dialogs, title);

            isRestartRequired = true;
            isDirty = true;
            RestartRequest?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Apps cannot revoke special permissions themselves, so after a restore the user is
        /// offered to remove the no longer needed all-files access in the system settings.
        /// </summary>
        private async Task OfferRevokeAllFilesAccess(Dialogs dialogs, string title)
        {
            try
            {
                if (Android.OS.Build.VERSION.SdkInt < Android.OS.BuildVersionCodes.R
                    || !Android.OS.Environment.IsExternalStorageManager)
                    return;

                string revoke = TransferText(Resource.String.BackupAllFilesRevoke);
                string? answer = await dialogs.QuestionBox(title, TransferText(Resource.String.BackupAllFilesRevokeQuestion),
                    revoke, TransferText(Resource.String.BackupAllFilesKeep));
                if (answer != revoke) return;

                var intent = new Android.Content.Intent(Android.Provider.Settings.ActionManageAppAllFilesAccessPermission,
                    Android.Net.Uri.Parse("package:" + myContext.PackageName));
                intent.AddFlags(Android.Content.ActivityFlags.NewTask);
                myContext.StartActivity(intent);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        private async Task<DataTransfer.TransferScope> AskTransferScope()
        {
            var selected = await new Dialogs(myContext).MultiSelectBox(TransferText(Resource.String.TransferScope), TransferText(Resource.String.OK),
                [TransferText(Resource.String.TransferScopeDevices), TransferText(Resource.String.TransferScopeSettings)],
                [true, true],
                [TransferText(Resource.String.TransferScopeDevicesInfo), TransferText(Resource.String.TransferScopeSettingsInfo)]);
            if (selected is null) return DataTransfer.TransferScope.None;
            return (selected[0] ? DataTransfer.TransferScope.Devices : DataTransfer.TransferScope.None)
                | (selected[1] ? DataTransfer.TransferScope.Settings : DataTransfer.TransferScope.None);
        }

        private Task ShowTransferFailed() =>
            new Dialogs(myContext).MessageBox(TransferText(Resource.String.Transfer), TransferText(Resource.String.TransferFailed), TransferText(Resource.String.OK));

        private void UpdateBackupInfo()
        {
            if (myView.FindViewById<TextView>(Resource.Id.textViewSettingsGeneralBackupInfo) is not { } info) return;
            var last = DataBackup.LastBackup;
            info.Text = TransferText(Resource.String.BackupInfo)
                .Replace("#1", last == DateTime.MinValue ? TransferText(Resource.String.BackupNever) : last.ToString("g"));
            if (!DataBackup.CodeAcknowledged)
                info.Text += "\n\n" + TransferText(Resource.String.BackupNoCodeHint);
        }

        private async void BackupEnabledChanged(object? sender, CompoundButton.CheckedChangeEventArgs e)
        {
            try
            {
                DataBackup.Enabled = e.IsChecked;
                if (e.IsChecked) await DataBackup.RunIfDueAsync();
                UpdateBackupInfo();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void BackupCodeClicked(object? sender, EventArgs args)
        {
            try
            {
                if (sender is View view) AppLayout.AnimateClickedView(view);
                string change = TransferText(Resource.String.BackupChangeCode);
                string? answer = await DataBackup.ShowCodeDialogAsync(myContext, await DataBackup.GetCodeAsync(), change);
                if (answer is not null) DataBackup.CodeAcknowledged = true;
                UpdateBackupInfo();
                if (answer == change && !await AskBackupCode())
                    return;
                // Code is known now: create a complete backup including credentials right away
                if (DataBackup.Enabled && DataBackup.CodeAcknowledged)
                {
                    await DataBackup.CreateBackupAsync();
                    UpdateBackupInfo();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async Task<bool> AskBackupCode()
        {
            var dialogs = new Dialogs(myContext);
            string title = TransferText(Resource.String.Backup);
            string? code = await dialogs.InputBox(title, TransferText(Resource.String.BackupEnterCode), null,
                TransferText(Resource.String.OK), TransferText(Resource.String.Cancel), TransferText(Resource.String.TransferCode),
                Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationVisiblePassword);
            if (string.IsNullOrWhiteSpace(code)) return false;
            if (code.Trim().Length < 6)
            {
                await dialogs.MessageBox(title, TransferText(Resource.String.BackupCodeTooShort), TransferText(Resource.String.OK));
                return false;
            }
            await DataBackup.SetCodeAsync(code.Trim());
            return true;
        }

        private async void BackupNowClicked(object? sender, EventArgs args)
        {
            try
            {
                if (sender is View view) AppLayout.AnimateClickedView(view);
                var dialogs = new Dialogs(myContext);
                string title = TransferText(Resource.String.Backup);

                bool created;
                using (dialogs.BusyBox(title, TransferText(Resource.String.TransferPreparing)))
                    created = await DataBackup.CreateBackupAsync();
                UpdateBackupInfo();
                await dialogs.MessageBox(title, TransferText(created ? Resource.String.BackupCreated : Resource.String.TransferFailed), TransferText(Resource.String.OK));
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                await ShowTransferFailed();
            }
        }

        private async void BackupRestoreClicked(object? sender, EventArgs args)
        {
            try
            {
                if (sender is View view) AppLayout.AnimateClickedView(view);
                var dialogs = new Dialogs(myContext);
                string title = TransferText(Resource.String.BackupRestore);

                // Backups of earlier installations are only visible with all-files access
                if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.R
                    && !Android.OS.Environment.IsExternalStorageManager)
                {
                    string allow = TransferText(Resource.String.BackupAllFilesAllow);
                    string? permAnswer = await dialogs.QuestionBox(title, TransferText(Resource.String.BackupAllFilesQuestion),
                        allow, TransferText(Resource.String.BackupAllFilesSkip));
                    if (permAnswer == allow)
                    {
                        var intent = new Android.Content.Intent(Android.Provider.Settings.ActionManageAppAllFilesAccessPermission,
                            Android.Net.Uri.Parse("package:" + myContext.PackageName));
                        intent.AddFlags(Android.Content.ActivityFlags.NewTask);
                        myContext.StartActivity(intent);
                        return;
                    }
                }

                var backups = await Task.Run(DataBackup.GetBackups);
                string otherFile = TransferText(Resource.String.BackupOtherFile);
                var names = new List<string>();
                foreach (var b in backups)
                    names.Add(b.Created.ToString("dddd") + ", " + b.Created.ToString("g"));
                names.Add(otherFile);
                string? selected = await dialogs.SelectionBox(title, TransferText(Resource.String.Cancel), names.ToArray());
                int index = names.IndexOf(selected ?? string.Empty);
                if (index < 0) return;

                byte[] package;
                if (index < backups.Count)
                {
                    package = await Task.Run(() => DataBackup.ReadBackup(backups[index]));
                }
                else
                {
                    var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = title });
                    if (file is null) return;
                    using var stream = await file.OpenReadAsync();
                    using var ms = new MemoryStream();
                    await stream.CopyToAsync(ms);
                    package = ms.ToArray();
                }

                if (!DataTransfer.IsPackage(package))
                {
                    await dialogs.MessageBox(title, TransferText(Resource.String.BackupInvalidFile), TransferText(Resource.String.OK));
                    return;
                }

                // Backup without credentials (fixed key), same device: stored code; otherwise (or if it does not fit) ask for it
                string? code = DataTransfer.NoSecretsCode;
                bool fits;
                using (dialogs.BusyBox(title, TransferText(Resource.String.TransferPreparing)))
                {
                    fits = await Task.Run(() => DataTransfer.CanDecrypt(package, code));
                    if (!fits)
                    {
                        code = await DataBackup.GetStoredCodeAsync();
                        fits = !string.IsNullOrEmpty(code) && await Task.Run(() => DataTransfer.CanDecrypt(package, code));
                    }
                }
                if (!fits)
                {
                    code = await dialogs.InputBox(title, TransferText(Resource.String.BackupEnterRestoreCode), null,
                        TransferText(Resource.String.OK), TransferText(Resource.String.Cancel), TransferText(Resource.String.TransferCode),
                        Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationVisiblePassword);
                    if (string.IsNullOrWhiteSpace(code)) return;
                    code = code.Trim();
                }

                await ApplyTransferPackage(package, code!);
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                await new Dialogs(myContext).MessageBox(TransferText(Resource.String.BackupRestore),
                    TransferText(Resource.String.TransferFailed) + "\n\n" + ex.GetType().Name + ": " + ex.Message, TransferText(Resource.String.OK));
            }
        }
    }
}
