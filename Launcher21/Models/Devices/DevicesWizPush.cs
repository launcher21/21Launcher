using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// WiZ push: bulbs registered via "registration" send syncPilot messages to UDP port 38900.
    /// Registration expires after a short time and is therefore renewed periodically.
    /// </summary>
    public static partial class DataPoolDevices
    {
        private const int WizPushPort = 38900;
        private static readonly TimeSpan WizRegistrationInterval = TimeSpan.FromSeconds(20);
        // Registered bulbs send syncPilot regularly; silence longer than this means push is not working
        private static readonly TimeSpan WizPushFreshness = TimeSpan.FromSeconds(60);

        private static readonly object _wizPushLock = new();
        private static CancellationTokenSource? _wizPushCts;
        private static Task? _wizPushTask;
        private static readonly ConcurrentDictionary<string, DateTime> _wizLastPush = new();

        private static void EnsureWizPushListener()
        {
            lock (_wizPushLock)
            {
                if (_wizPushTask is { IsCompleted: false }) return;
                _wizPushCts?.Dispose();
                _wizPushCts = new CancellationTokenSource();
                var token = _wizPushCts.Token;
                _wizPushTask = Task.Run(() => RunWizPushAsync(token));
            }
        }

        private static void StopWizPushListener()
        {
            lock (_wizPushLock)
            {
                try { _wizPushCts?.Cancel(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                _wizPushTask = null;
            }
            _wizLastPush.Clear();
        }

        private static bool CanSkipWizPoll(DeviceItem device)
        {
            if (!device.IsOnline || _wizPushTask is not { IsCompleted: false }) return false;
            if (!_wizLastPush.TryGetValue(device.NetworkAddress, out var last) || DateTime.UtcNow - last > WizPushFreshness)
                return false;

            var now = DateTime.UtcNow;
            if (_lastPushSafetyPoll.TryGetValue(device.ID, out var safety) && now - safety < PushSafetyPollInterval) return true;
            _lastPushSafetyPoll[device.ID] = now;
            return false;
        }

        private static async Task RunWizPushAsync(CancellationToken token)
        {
            UdpClient udp;
            try
            {
                udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, WizPushPort));
            }
            catch (Exception exSwallowed)
            {
                // Port in use or not permitted: keep normal polling
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return;
            }

            using (udp)
            {
                var registerTask = RunWizRegistrationLoopAsync(token);
                try
                {
                    while (!token.IsCancellationRequested)
                    {
                        var received = await udp.ReceiveAsync(token).ConfigureAwait(false);
                        var status = WizLan.ParseSyncPilot(received.Buffer);
                        if (status is null) continue;

                        string ip = received.RemoteEndPoint.Address.ToString();
                        _wizLastPush[ip] = DateTime.UtcNow;

                        List<DeviceItem> targets;
                        lock (_lockObject)
                        {
                            targets = _devices.Where(d => d.SourceType == DeviceSourceType.Wiz && d.NetworkAddress == ip).ToList();
                        }
                        foreach (var device in targets)
                        {
                            ApplyWizStatus(device, status);
                            ResetPollBackoff(device.ID);
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try { await registerTask.ConfigureAwait(false); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        private static async Task RunWizRegistrationLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                List<string> addresses;
                lock (_lockObject)
                {
                    addresses = _devices
                        .Where(d => d.SourceType == DeviceSourceType.Wiz && !string.IsNullOrWhiteSpace(d.NetworkAddress))
                        .Select(d => d.NetworkAddress)
                        .Distinct()
                        .ToList();
                }

                foreach (var ip in addresses)
                {
                    try { await WizLan.RegisterPushAsync(ip).ConfigureAwait(false); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                try { await Task.Delay(WizRegistrationInterval, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }
}
