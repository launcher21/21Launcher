using Android.Bluetooth;
using Android.Content;
using Android.Net;
using Android.OS;
using Java.Util;
using Launcher21.Helpers;
using Microsoft.Maui.Networking;
using System.Buffers;
using System.Text;

namespace Launcher21.Models
{
    public sealed class ConnectivityCheck
    {
        public enum CurrentNetworkState
        {
            NoNetwork,
            WiFi,
            Mobile,
            None
        }

        public static CurrentNetworkState GetNetworkStatus()
        {
            try
            {
                if (Connectivity.NetworkAccess != NetworkAccess.Internet)
                    return CurrentNetworkState.None;

                if (Android.App.Application.Context
                    .GetSystemService(Android.Content.Context.ConnectivityService) is not ConnectivityManager connMgr)
                    return CurrentNetworkState.NoNetwork;

                if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
                {
                    // Modern API (Android 29+)
                    var activeNetwork = connMgr.ActiveNetwork;
                    if (activeNetwork is null)
                        return CurrentNetworkState.NoNetwork;

                    var capabilities = connMgr.GetNetworkCapabilities(activeNetwork);
                    if (capabilities is null)
                        return CurrentNetworkState.NoNetwork;

                    if (capabilities.HasTransport(Android.Net.TransportType.Wifi))
                        return CurrentNetworkState.WiFi;
                    if (capabilities.HasTransport(Android.Net.TransportType.Cellular))
                        return CurrentNetworkState.Mobile;

                    return CurrentNetworkState.None;
                }
                else
                {
                    // Legacy API (Android < 29)
#pragma warning disable CA1422
                    var activeNetwork = connMgr.ActiveNetworkInfo;
                    if (activeNetwork?.IsConnectedOrConnecting != true)
                        return CurrentNetworkState.NoNetwork;

                    return activeNetwork.Type switch
                    {
                        ConnectivityType.Wifi => CurrentNetworkState.WiFi,
                        ConnectivityType.Mobile => CurrentNetworkState.Mobile,
                        _ => CurrentNetworkState.None
                    };
#pragma warning restore CA1422
                }
            }
            catch (Exception)
            {
                return CurrentNetworkState.None;
            }
        }

        public static bool GetIsInternetConnected() => 
            Connectivity.NetworkAccess == NetworkAccess.Internet;
    }

    public sealed class ModuleBluetooth : IDisposable
    {
        // From: https://stackoverflow.com/questions/51493042/bluetooth-connection-between-xamarin-android-and-uwp/51589235#51589235
        private const string TargetUuid = "00001105-0000-1000-8000-00805f9b34fb";
        private const string DefaultDeviceName = "OBDII";
        private const int UintSize = sizeof(uint);
        private const int MaxMessageSize = 1024 * 1024; // 1MB max
        private const int DefaultTimeoutMs = 5000;

        private readonly string _deviceName;
        private readonly SemaphoreSlim _connectionLock = new(1, 1);
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        
        private BluetoothSocket? _socket;
        private Stream? _outStream;
        private Stream? _inStream;
        private CancellationTokenSource? _listenCts;
        private bool _disposed;

        public event EventHandler<string>? MessageReceived;
        public event EventHandler<string>? ConnectionError;

        public ModuleBluetooth(string deviceName = DefaultDeviceName)
        {
            _deviceName = deviceName;
        }

        public bool IsConnected => _socket?.IsConnected == true && !_disposed;

        public async Task<bool> Connect(Context context)
        {
            await _connectionLock.WaitAsync();
            try
            {
                if (IsConnected)
                    return true;

                BluetoothAdapter? adapter = null;
                if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
                {
                    // Modern API (Android 31+)
                    var bluetoothManager = (BluetoothManager?)context.GetSystemService(Context.BluetoothService);
                    adapter = bluetoothManager?.Adapter;
                }
                else
                {
                    // Legacy API (Android < 31)
#pragma warning disable CA1422
                    adapter = BluetoothAdapter.DefaultAdapter;
#pragma warning restore CA1422
                }

                if (!ValidateAdapter(context, adapter))
                    return false;

                var device = FindDevice(context, adapter!);
                if (device == null)
                    return false;

                return await ConnectToDevice(context, device);
            }
            catch (Exception ex)
            {
                ConnectionError?.Invoke(this, $"Connection failed: {ex.Message}");
                return false;
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        private static bool ValidateAdapter(Context context, BluetoothAdapter? adapter)
        {
            switch (adapter)
            {
                case null:
                    ShowToast(context, "No Bluetooth adapter found.");
                    return false;
                case { IsEnabled: false }:
                    ShowToast(context, "Bluetooth adapter is not enabled.");
                    return false;
                default:
                    return true;
            }
        }

        private BluetoothDevice? FindDevice(Context context, BluetoothAdapter adapter)
        {
            var bondedDevices = adapter.BondedDevices?.ToList() ?? [];

            if (bondedDevices.Count == 0)
            {
                ShowToast(context, "No bonded devices found.");
                return null;
            }

            var targetDevice = bondedDevices.FirstOrDefault(d => 
                string.Equals(d.Name, _deviceName, StringComparison.OrdinalIgnoreCase));

            if (targetDevice != null)
            {
                ShowToast(context, $"Found: {targetDevice.Name} ({targetDevice.Address})");
            }
            else
            {
                ShowToast(context, $"Device '{_deviceName}' not found.");
            }

            return targetDevice;
        }

        private async Task<bool> ConnectToDevice(Context context, BluetoothDevice device)
        {
            try
            {
                _socket = device.CreateRfcommSocketToServiceRecord(UUID.FromString(TargetUuid));
                await _socket!.ConnectAsync();

                if (!IsConnected)
                {
                    ShowToast(context, "Connection failed!");
                    return false;
                }

                ShowToast(context, "Connected successfully!");
                _inStream = _socket!.InputStream;
                _outStream = _socket.OutputStream;

                // Start listening
                _listenCts = new CancellationTokenSource();
                _ = Task.Run(() => Listen(context, _inStream!, _listenCts.Token), _listenCts.Token);
                
                return true;
            }
            catch (Exception ex)
            {
                ShowToast(context, $"Connection error: {ex.Message}");
                await CleanupConnection();
                return false;
            }
        }

        private async Task Listen(Context context, Stream inStream, CancellationToken cancellationToken)
        {
            ShowToast(context, "Listening started.");

            try
            {
                while (IsConnected && !cancellationToken.IsCancellationRequested)
                {
                    var message = await ReceiveMessage(inStream, cancellationToken);
                    if (message == null)
                        break;

                    ShowToast(context, $"Received: {message}");
                    MessageReceived?.Invoke(this, message);
                }
            }
            catch (System.OperationCanceledException)
            {
                // Expected when disconnecting
            }
            catch (Java.IO.IOException ex)
            {
                var error = $"IO Error: {ex.Message}";
                ShowToast(context, error);
                ConnectionError?.Invoke(this, error);
            }
            catch (Exception ex)
            {
                var error = $"Unexpected error: {ex.Message}";
                ShowToast(context, error);
                ConnectionError?.Invoke(this, error);
            }
            finally
            {
                ShowToast(context, "Listening ended.");
            }
        }

        private static async Task<string?> ReceiveMessage(Stream inStream, CancellationToken cancellationToken = default)
        {
            // Rent buffer from pool for better performance
            byte[] lengthBuffer = ArrayPool<byte>.Shared.Rent(UintSize);
            
            try
            {
                // Read message length (4 bytes)
                int bytesRead = await inStream.ReadAsync(lengthBuffer.AsMemory(0, UintSize), cancellationToken);
                if (bytesRead != UintSize)
                    return null;

                uint messageLength = BitConverter.ToUInt32(lengthBuffer, 0);
                if (messageLength == 0 || messageLength > MaxMessageSize)
                    return null;

                // Rent buffer for message
                byte[] messageBuffer = ArrayPool<byte>.Shared.Rent((int)messageLength);
                try
                {
                    bytesRead = await inStream.ReadAsync(messageBuffer.AsMemory(0, (int)messageLength), cancellationToken);
                    if (bytesRead != messageLength)
                        return null;

                    return Encoding.UTF8.GetString(messageBuffer, 0, (int)messageLength);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(messageBuffer);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(lengthBuffer);
            }
        }

        public async Task Disconnect()
        {
            await _connectionLock.WaitAsync();
            try
            {
                await CleanupConnection();
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        private async Task CleanupConnection()
        {
            try
            {
                // Cancel listening
                _listenCts?.Cancel();
                
                // Wait a bit for graceful shutdown
                if (_listenCts != null)
                {
                    await Task.Delay(100);
                    _listenCts.Dispose();
                    _listenCts = null;
                }

                // Dispose streams and socket
                _inStream?.Dispose();
                _outStream?.Dispose();
                _socket?.Close();
                _socket?.Dispose();
                
                _inStream = null;
                _outStream = null;
                _socket = null;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public async Task<bool> SendMessage(string message, CancellationToken cancellationToken = default)
        {
            if (!IsConnected || _outStream == null)
                return false;

            await _sendLock.WaitAsync(cancellationToken);
            try
            {
                byte[] messageBytes = Encoding.UTF8.GetBytes(message);
                uint messageLength = (uint)messageBytes.Length;
                
                if (messageLength > MaxMessageSize)
                    return false;

                byte[] lengthBytes = BitConverter.GetBytes(messageLength);

                // Send length + message
                await _outStream.WriteAsync(lengthBytes.AsMemory(), cancellationToken);
                await _outStream.WriteAsync(messageBytes.AsMemory(), cancellationToken);
                await _outStream.FlushAsync(cancellationToken);

                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                _sendLock.Release();
            }
        }

        public async Task<string?> SendAndReceive(string message, int timeoutMs = DefaultTimeoutMs)
        {
            if (!IsConnected || _inStream == null)
                return null;

            await _sendLock.WaitAsync();
            try
            {
                if (!await SendMessageInternal(message))
                    return null;

                using var cts = new CancellationTokenSource(timeoutMs);
                return await ReceiveMessage(_inStream, cts.Token);
            }
            catch (System.OperationCanceledException)
            {
                return null; // Timeout
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                _sendLock.Release();
            }
        }

        private async Task<bool> SendMessageInternal(string message)
        {
            if (_outStream == null)
                return false;

            try
            {
                byte[] messageBytes = Encoding.UTF8.GetBytes(message);
                uint messageLength = (uint)messageBytes.Length;
                
                if (messageLength > MaxMessageSize)
                    return false;

                byte[] lengthBytes = BitConverter.GetBytes(messageLength);

                await _outStream.WriteAsync(lengthBytes);
                await _outStream.WriteAsync(messageBytes);
                await _outStream.FlushAsync();

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void ShowToast(Context context, string message)
        {
            try
            {
                var mainLooper = Android.OS.Looper.MainLooper;
                if (mainLooper != null)
                {
                    new Android.OS.Handler(mainLooper).Post(() =>
                    {
                        Toast.MakeText(context, message, ToastLength.Short)?.Show();
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            
            // Use TaskTracker instead of fire-and-forget
            TaskTracker.RunAsync(async () =>
            {
                await CleanupConnection();
                _connectionLock.Dispose();
                _sendLock.Dispose();
            }, "ModuleBluetooth.Dispose");
        }
    }
}