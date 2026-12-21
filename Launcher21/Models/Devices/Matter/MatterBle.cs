#pragma warning disable CA1422, CS0618
using System.Net;
using Android.Bluetooth;
using Android.Bluetooth.LE;
using Android.Content;
using Microsoft.Maui.ApplicationModel;

namespace Launcher21.Models.Devices.Matter
{
    public sealed record MatterBleDevice(string Address, string Name, ushort Discriminator, ushort VendorId, ushort ProductId);

    /// <summary>Hilfsfunktionen und Scan nach commissionierbaren Matter-Geräten per BLE (Service 0xFFF6).</summary>
    public static class MatterBle
    {
        public const string ServiceUuid = "0000FFF6-0000-1000-8000-00805F9B34FB";
        public const string WriteCharacteristicUuid = "18EE2EF5-263D-4559-959F-4F9C429F9D11";
        public const string IndicateCharacteristicUuid = "18EE2EF5-263D-4559-959F-4F9C429F9D12";
        public const string ClientConfigUuid = "00002902-0000-1000-8000-00805F9B34FB";

        internal static string Text(int resId, params object[] args)
                {
                    string text = Android.App.Application.Context.GetString(resId) ?? string.Empty;
                    if (args.Length == 0)
                        return text;
                    var javaArgs = args.Select(a => (Java.Lang.Object)new Java.Lang.String(Convert.ToString(a, System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty)).ToArray();
                    return Java.Lang.String.Format(text, javaArgs) ?? text;
                }

                internal static BluetoothAdapter? GetAdapter()
        {
            var manager = Android.App.Application.Context.GetSystemService(Context.BluetoothService) as BluetoothManager;
            var adapter = manager?.Adapter;
            return adapter is { IsEnabled: true } ? adapter : null;
        }

        internal static async Task<bool> EnsurePermissionAsync()
        {
            try
            {
                return await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    var status = await Permissions.CheckStatusAsync<Permissions.Bluetooth>();
                    if (status != PermissionStatus.Granted)
                        status = await Permissions.RequestAsync<Permissions.Bluetooth>();
                    return status == PermissionStatus.Granted;
                }).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private sealed class ScanCb : ScanCallback
        {
            public readonly Dictionary<string, MatterBleDevice> Results = new();
            public Action<MatterBleDevice>? OnFound;
            private readonly Android.OS.ParcelUuid _service = Android.OS.ParcelUuid.FromString(ServiceUuid)!;

            public override void OnScanResult(ScanCallbackType callbackType, ScanResult? result)
            {
                var device = result?.Device;
                var data = result?.ScanRecord?.GetServiceData(_service);
                if (device?.Address is null || data is null || data.Length < 7 || data[0] != 0)
                    return;

                ushort discriminator = (ushort)((data[1] | (data[2] << 8)) & 0x0FFF);
                ushort vendor = (ushort)(data[3] | (data[4] << 8));
                ushort product = (ushort)(data[5] | (data[6] << 8));
                string name = result?.ScanRecord?.DeviceName ?? device.Name ?? string.Empty;
                var found = new MatterBleDevice(device.Address, name, discriminator, vendor, product);
                bool isNew;
                lock (Results)
                {
                    isNew = !Results.ContainsKey(device.Address);
                    Results[device.Address] = found;
                }
                if (isNew)
                {
                    Android.Util.Log.Warn("MatterBle", $"Scan-Treffer {found.Address} name='{name}' disc={discriminator} vendor=0x{vendor:X4} product=0x{product:X4} rssi={result?.Rssi}");
                    OnFound?.Invoke(found);
                }
            }
        }

        public static readonly TimeSpan BleGracePeriod = TimeSpan.FromSeconds(3);

        public static async Task<List<MatterBleDevice>> ScanAsync(TimeSpan duration, CancellationToken ct, Action<MatterBleDevice>? onFound = null)
        {
            if (!await EnsurePermissionAsync().ConfigureAwait(false))
                return [];

            var scanner = GetAdapter()?.BluetoothLeScanner;
            if (scanner is null)
                return [];

            var scanCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var cb = new ScanCb();
            int fired = 0;
            cb.OnFound = d =>
            {
                try
                {
                    // Nach dem ersten Treffer kurz weitersuchen, damit gleichzeitig im Pairing befindliche Geräte ebenfalls erscheinen
                    if (Interlocked.Exchange(ref fired, 1) == 0)
                        scanCts.CancelAfter(BleGracePeriod);
                    onFound?.Invoke(d);
                }
                catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            };
            try
            {
                scanner.StartScan(cb);
                await Task.Delay(duration, scanCts.Token).ConfigureAwait(false);
            }
            catch (System.OperationCanceledException) { }
            finally
            {
                try { scanner.StopScan(cb); } catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
                Interlocked.Exchange(ref fired, 1);
                scanCts.Dispose();
            }

            lock (cb.Results)
                return cb.Results.Values.ToList();
        }
    }

    /// <summary>Matter-Transport über BLE (Bluetooth Transport Protocol, BTP): GATT-Verbindung, Handshake, Fragmentierung, ACKs.</summary>
    public sealed class MatterBleTransport : IMatterTransport, IDisposable
    {
        private const byte FlagStart = 0x01, FlagContinue = 0x02, FlagEnd = 0x04, FlagAck = 0x08, FlagManagement = 0x20, FlagHandshake = 0x40;
        private const int DefaultAttMtu = 23;
        private const int RequestedAttMtu = 247;
        private const byte ClientWindow = 5;
        private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(10);
        public static readonly IPEndPoint VirtualEndpoint = new(IPAddress.Loopback, 5540);

        private readonly Callback _callback;
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private readonly object _rxLock = new();
        private BluetoothGatt? _gatt;
        private BluetoothGattCharacteristic? _write;
        private BluetoothGattCharacteristic? _indicate;
        private TaskCompletionSource<bool>? _writeDone;
        private TaskCompletionSource<byte[]> _handshake = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _attMtu = DefaultAttMtu;
        private int _fragmentPayload = DefaultAttMtu - 3;
        private int _window = 1;
        private byte _txSeq;
        private int _outstanding;
        private int _pendingAck = -1;
        private MemoryStream? _rxBuffer;
        private int _rxExpected;
        private volatile bool _disposed;

        public event Action<IPEndPoint, byte[]>? DatagramReceived;
        public bool IsReliable => true;

        private MatterBleTransport() => _callback = new Callback(this);

		private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task<MatterBleTransport>> Prepared = new();

		/// <summary>Baut die GATT-Verbindung (ohne Handshake) schon beim Scan-Treffer auf, solange das Gerät noch advertist.</summary>
		public static void PreConnect(string address)
		{
			Prepared.GetOrAdd(address, a => PrepareNewAsync(a, false, CancellationToken.None));
		}

		public static void ReleasePrepared()
		{
			foreach (var key in Prepared.Keys.ToList())
			{
				if (!Prepared.TryRemove(key, out var task)) continue;
				_ = task.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); }, TaskScheduler.Default);
			}
		}

		private static async Task<MatterBleTransport> PrepareNewAsync(string address, bool finish, CancellationToken ct)
		{
			if (!await MatterBle.EnsurePermissionAsync().ConfigureAwait(false))
				throw new MatterCommissioningException(MatterBle.Text(Launcher21.Resource.String.MatterBleNoPermission));
			var adapter = MatterBle.GetAdapter() ?? throw new MatterCommissioningException(MatterBle.Text(Launcher21.Resource.String.MatterBleNotEnabled));

			// Android liefert bei GATT-Verbindungen häufig sporadisch Status 133 – dann mit frischem GATT erneut versuchen.
			for (int attempt = 0; ; attempt++)
			{
				var transport = new MatterBleTransport();
				try
				{
					await transport.PrepareAsync(adapter, address, ct).ConfigureAwait(false);
					if (finish)
						await transport.FinishAsync(ct).ConfigureAwait(false);
					return transport;
				}
				catch (IOException) when (attempt < 2 && !ct.IsCancellationRequested)
				{
					transport.Dispose();
					Android.Util.Log.Warn("MatterBle", $"Verbindung fehlgeschlagen, neuer Versuch {attempt + 2}");
					await Task.Delay(1000, ct).ConfigureAwait(false);
				}
				catch
				{
					transport.Dispose();
					throw;
				}
			}
		}

		/// <summary>BTP-Handshake erst unmittelbar vor dem ersten Datenpaket: manche Geräte (z. B. Govee) verwerfen Daten,
		/// wenn zwischen Handshake und erster Nachricht zu viel Zeit vergeht.</summary>
		public static async Task<MatterBleTransport> ConnectAsync(string address, CancellationToken ct)
		{
			if (Prepared.TryRemove(address, out var preparedTask))
			{
				MatterBleTransport? prepared = null;
				try
				{
					prepared = await preparedTask.ConfigureAwait(false);
					await prepared.FinishAsync(ct).ConfigureAwait(false);
					return prepared;
				}
				catch (Exception ex) when (ex is not OperationCanceledException)
				{
					prepared?.Dispose();
					global::Launcher21.AppLog.Swallowed(ex);
				}
			}

			return await PrepareNewAsync(address, true, ct).ConfigureAwait(false);
		}

        private static async Task<T> WaitAsync<T>(TaskCompletionSource<T> tcs, TimeSpan timeout, CancellationToken ct, string what)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            using var reg = cts.Token.Register(() => tcs.TrySetCanceled());
            try
            {
                return await tcs.Task.ConfigureAwait(false);
            }
            catch (System.OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException(MatterBle.Text(Launcher21.Resource.String.MatterBleTimeout, what));
            }
        }

        private async Task PrepareAsync(BluetoothAdapter adapter, string address, CancellationToken ct)
        {
            var device = adapter.GetRemoteDevice(address) ?? throw new MatterCommissioningException(MatterBle.Text(Launcher21.Resource.String.MatterBleDeviceNotFound));
            _gatt = device.ConnectGatt(Android.App.Application.Context, false, _callback, BluetoothTransports.Le)
                ?? throw new MatterCommissioningException(MatterBle.Text(Launcher21.Resource.String.MatterBleConnectFailed));

            await WaitAsync(_callback.Connected, TimeSpan.FromSeconds(15), ct, MatterBle.Text(Launcher21.Resource.String.MatterBleStepConnect)).ConfigureAwait(false);

            if (_gatt.RequestMtu(RequestedAttMtu))
            {
                try { _attMtu = await WaitAsync(_callback.MtuChanged, TimeSpan.FromSeconds(3), ct, "MTU").ConfigureAwait(false); }
                catch (TimeoutException) { _attMtu = DefaultAttMtu; }
            }

            if (!_gatt.DiscoverServices())
                throw new MatterCommissioningException(MatterBle.Text(Launcher21.Resource.String.MatterBleServicesFailed));
            await WaitAsync(_callback.ServicesDiscovered, StepTimeout, ct, MatterBle.Text(Launcher21.Resource.String.MatterBleStepServices)).ConfigureAwait(false);

            var service = _gatt.GetService(Java.Util.UUID.FromString(MatterBle.ServiceUuid)!)
                ?? throw new MatterCommissioningException(MatterBle.Text(Launcher21.Resource.String.MatterBleNoService));
            _write = service.GetCharacteristic(Java.Util.UUID.FromString(MatterBle.WriteCharacteristicUuid)!);
            var indicate = service.GetCharacteristic(Java.Util.UUID.FromString(MatterBle.IndicateCharacteristicUuid)!);
            if (_write is null || indicate is null)
                throw new MatterCommissioningException(MatterBle.Text(Launcher21.Resource.String.MatterBleNoCharacteristics));
            _indicate = indicate;
        }

        private async Task FinishAsync(CancellationToken ct)
        {
            if (_gatt is null || _indicate is null)
                throw new MatterCommissioningException(MatterBle.Text(Launcher21.Resource.String.MatterBleNotPrepared));
            var indicate = _indicate;

            var cccd = indicate.GetDescriptor(Java.Util.UUID.FromString(MatterBle.ClientConfigUuid)!)
                ?? throw new MatterCommissioningException(MatterBle.Text(Launcher21.Resource.String.MatterBleNoIndication));
            _gatt.SetCharacteristicNotification(indicate, true);

            int mtu = await SendHandshakeRequestAsync(ct).ConfigureAwait(false);

            cccd.SetValue(new byte[] { 0x02, 0x00 });
            if (!_gatt.WriteDescriptor(cccd))
                throw new MatterCommissioningException(MatterBle.Text(Launcher21.Resource.String.MatterBleIndicationFailed));
            await WaitAsync(_callback.DescriptorWritten, StepTimeout, ct, "Indication").ConfigureAwait(false);

            await ReceiveHandshakeResponseAsync(mtu, ct).ConfigureAwait(false);
        }

        private async Task<int> SendHandshakeRequestAsync(CancellationToken ct)
        {
            int mtu = Math.Min(_attMtu, RequestedAttMtu);
            var request = new byte[]
            {
                FlagHandshake | FlagManagement | FlagEnd | FlagStart, 0x6C,
                0x04, 0x00, 0x00, 0x00,
                (byte)(mtu & 0xFF), (byte)(mtu >> 8),
                ClientWindow
            };
            Android.Util.Log.Warn("MatterBle", "Handshake TX: " + Convert.ToHexString(request) + " attMtu=" + _attMtu);
            await WriteRawAsync(request, ct).ConfigureAwait(false);
            return mtu;
        }

        private async Task ReceiveHandshakeResponseAsync(int mtu, CancellationToken ct)
        {
            var response = await WaitAsync(_handshake, StepTimeout, ct, "BTP-Handshake").ConfigureAwait(false);
            Android.Util.Log.Warn("MatterBle", "Handshake RX: " + Convert.ToHexString(response));
            if (response.Length < 6 || response[1] != 0x6C || (response[2] & 0x0F) != 4)
                throw new MatterCommissioningException(MatterBle.Text(Launcher21.Resource.String.MatterBleHandshakeRejected));

            // Die Handshake-Antwort trägt implizit Sequenz 0 des Geräts und muss bestätigt werden.
            Volatile.Write(ref _pendingAck, 0);

            int selectedMtu = response[3] | (response[4] << 8);
            if (selectedMtu < DefaultAttMtu) selectedMtu = DefaultAttMtu;
            _fragmentPayload = Math.Min(selectedMtu, mtu) - 3;
            int window = response[5];
            _window = window < 1 ? 1 : window;
        }

        private async Task WriteRawAsync(byte[] packet, CancellationToken ct)
        {
            await _writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await WriteLockedAsync(packet, ct).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        private async Task WriteLockedAsync(byte[] packet, CancellationToken ct)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _writeDone = done;
            _write!.WriteType = GattWriteType.Default;
            _write.SetValue(packet);
            // Android lehnt Schreibvorgänge ab, solange noch eine andere GATT-Operation läuft (z. B. CCCD-Write) – kurz erneut versuchen
            int attempt = 0;
            while (!_gatt!.WriteCharacteristic(_write))
            {
                if (++attempt >= 20)
                    throw new IOException(MatterBle.Text(Launcher21.Resource.String.MatterBleWriteFailed));
                await Task.Delay(50, ct).ConfigureAwait(false);
                ObjectDisposedException.ThrowIf(_disposed, this);
                _write.SetValue(packet);
            }
            if (!await WaitAsync(done, StepTimeout, ct, MatterBle.Text(Launcher21.Resource.String.MatterBleStepWrite)).ConfigureAwait(false))
            {
                Android.Util.Log.Warn("MatterBle", "TX abgelehnt: " + Convert.ToHexString(packet));
                throw new IOException(MatterBle.Text(Launcher21.Resource.String.MatterBleWriteRejected));
            }
            Android.Util.Log.Warn("MatterBle", $"TX ok ({packet.Length} B, Versuche {attempt + 1}): " + Convert.ToHexString(packet));
        }

        private async Task SendDataPacketAsync(Func<byte, byte[]> build, CancellationToken ct)
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (Volatile.Read(ref _outstanding) >= Math.Max(1, _window - 1))
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException(MatterBle.Text(Launcher21.Resource.String.MatterBleNoAck));
                await Task.Delay(10, ct).ConfigureAwait(false);
            }

            await _writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                byte seq = _txSeq++;
                Interlocked.Increment(ref _outstanding);
                var packet = build(seq);
                int ack = Interlocked.Exchange(ref _pendingAck, -1);
                if (ack >= 0)
                {
                    var withAck = new byte[packet.Length + 1];
                    withAck[0] = (byte)(packet[0] | FlagAck);
                    withAck[1] = (byte)ack;
                    Buffer.BlockCopy(packet, 1, withAck, 2, packet.Length - 1);
                    packet = withAck;
                }
                await WriteLockedAsync(packet, ct).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public async ValueTask SendAsync(IPEndPoint remote, ReadOnlyMemory<byte> data, CancellationToken ct = default)
        {
            var message = data.ToArray();
            int offset = 0;
            bool first = true;
            while (first || offset < message.Length)
            {
                int header = (first ? 4 : 2) + 1;
                int count = Math.Min(message.Length - offset, _fragmentPayload - header);
                bool last = offset + count >= message.Length;
                byte flags = (byte)((first ? FlagStart : FlagContinue) & 0xFF);
                if (last) flags = (byte)((flags & ~FlagContinue) | FlagEnd);
                if (first && last) flags = FlagStart | FlagEnd;
                int from = offset;
                bool isFirst = first;

                await SendDataPacketAsync(seq =>
                {
                    var packet = new byte[header - 1 + count];
                    packet[0] = flags;
                    packet[1] = seq;
                    if (isFirst)
                    {
                        packet[2] = (byte)(message.Length & 0xFF);
                        packet[3] = (byte)(message.Length >> 8);
                    }
                    Buffer.BlockCopy(message, from, packet, header - 1, count);
                    return packet;
                }, ct).ConfigureAwait(false);

                offset += count;
                first = false;
            }
        }

        private void OnIndication(byte[] p)
        {
            if (_disposed || p.Length < 2)
                return;

            byte flags = p[0];
            if ((flags & FlagHandshake) != 0)
            {
                _handshake.TrySetResult(p);
                return;
            }

            int idx = 1;
            if ((flags & FlagAck) != 0)
            {
                byte ack = p[idx++];
                int outstanding = (byte)(_txSeq - 1 - ack);
                Volatile.Write(ref _outstanding, Math.Clamp(outstanding, 0, 255));
            }
            if (idx >= p.Length)
                return;

            byte seq = p[idx++];
            byte[]? complete = null;
            bool hasPayload = (flags & (FlagStart | FlagContinue | FlagEnd)) != 0;

            lock (_rxLock)
            {
                if (hasPayload)
                {
                    if ((flags & FlagStart) != 0)
                    {
                        if (idx + 2 > p.Length) return;
                        _rxExpected = p[idx] | (p[idx + 1] << 8);
                        idx += 2;
                        _rxBuffer = new MemoryStream();
                    }
                    if (_rxBuffer is not null)
                    {
                        _rxBuffer.Write(p, idx, p.Length - idx);
                        if ((flags & FlagEnd) != 0 || _rxBuffer.Length >= _rxExpected)
                        {
                            complete = _rxBuffer.ToArray();
                            _rxBuffer = null;
                        }
                    }
                }
            }

            Volatile.Write(ref _pendingAck, seq);
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(hasPayload ? 50 : 500).ConfigureAwait(false);
                    if (Volatile.Read(ref _pendingAck) == seq)
                        await SendAckAsync(seq).ConfigureAwait(false);
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            });

            if (complete is not null)
            {
                try { DatagramReceived?.Invoke(VirtualEndpoint, complete); }
                catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            }
        }

        private async Task SendAckAsync(byte ackSeq)
        {
            try
            {
                await _writeLock.WaitAsync().ConfigureAwait(false);
                try
                {
                    if (Interlocked.CompareExchange(ref _pendingAck, -1, ackSeq) != ackSeq)
                        return;
                    await WriteLockedAsync(new[] { FlagAck, ackSeq, _txSeq++ }, CancellationToken.None).ConfigureAwait(false);
                }
                finally
                {
                    _writeLock.Release();
                }
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException)
            {
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            try { _gatt?.Disconnect(); } catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            try { _gatt?.Close(); } catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            _callback.Connected.TrySetCanceled();
            _handshake.TrySetCanceled();
        }

        private sealed class Callback : BluetoothGattCallback
        {
            private readonly MatterBleTransport _owner;

            public readonly TaskCompletionSource<bool> Connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public readonly TaskCompletionSource<int> MtuChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public readonly TaskCompletionSource<bool> ServicesDiscovered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public readonly TaskCompletionSource<bool> DescriptorWritten = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public Callback(MatterBleTransport owner) => _owner = owner;

            public override void OnConnectionStateChange(BluetoothGatt? gatt, GattStatus status, ProfileState newState)
            {
                Android.Util.Log.Warn("MatterBle", $"ConnectionState status={(int)status} state={newState}");
                if (newState == ProfileState.Connected)
                {
                    Connected.TrySetResult(true);
                }
                else if (newState == ProfileState.Disconnected)
                {
                    Connected.TrySetException(new IOException("Bluetooth-Verbindung getrennt."));
                    ServicesDiscovered.TrySetException(new IOException("Bluetooth-Verbindung getrennt."));
                    DescriptorWritten.TrySetException(new IOException("Bluetooth-Verbindung getrennt."));
                    _owner._handshake.TrySetException(new IOException("Bluetooth-Verbindung getrennt."));
                    _owner._writeDone?.TrySetResult(false);
                }
            }

            public override void OnMtuChanged(BluetoothGatt? gatt, int mtu, GattStatus status) =>
                MtuChanged.TrySetResult(status == GattStatus.Success ? mtu : DefaultAttMtu);

            public override void OnServicesDiscovered(BluetoothGatt? gatt, GattStatus status) =>
                ServicesDiscovered.TrySetResult(status == GattStatus.Success);

            public override void OnDescriptorWrite(BluetoothGatt? gatt, BluetoothGattDescriptor? descriptor, GattStatus status)
            {
                Android.Util.Log.Warn("MatterBle", "CCCD write status=" + status);
                DescriptorWritten.TrySetResult(status == GattStatus.Success);
            }

            public override void OnCharacteristicWrite(BluetoothGatt? gatt, BluetoothGattCharacteristic? characteristic, GattStatus status) =>
                _owner._writeDone?.TrySetResult(status == GattStatus.Success);

            public override void OnCharacteristicChanged(BluetoothGatt? gatt, BluetoothGattCharacteristic? characteristic, byte[] value)
            {
                Android.Util.Log.Warn("MatterBle", "RX(new): " + Convert.ToHexString(value));
                _owner.OnIndication(value);
            }

            public override void OnCharacteristicChanged(BluetoothGatt? gatt, BluetoothGattCharacteristic? characteristic)
            {
                var value = characteristic?.GetValue();
                Android.Util.Log.Warn("MatterBle", "RX(old): " + (value is null ? "null" : Convert.ToHexString(value)));
                if (value is not null)
                    _owner.OnIndication(value);
            }
        }
    }
}
