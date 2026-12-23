namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Prozessweiter Zugang zum Matter-Controller. Die Fabric wird beim ersten Zugriff angelegt und per Android Keystore geschützt gespeichert.</summary>
    public static class MatterService
    {
        private const string FabricFileName = "matter_fabric.bin";
        private const ulong DefaultFabricId = 1;

        private static readonly Lock Sync = new();
        private static MatterController? _controller;

        public static MatterController Controller
        {
            get
            {
                lock (Sync)
                {
                    return _controller ??= CreateController();
                }
            }
        }

        public static bool IsInitialized
        {
            get
            {
                lock (Sync)
                {
                    return _controller != null;
                }
            }
        }

        /// <summary>Für Tests oder Zurücksetzen: Controller schließen, die Fabric-Datei bleibt erhalten.</summary>
        public static void Shutdown()
        {
            lock (Sync)
            {
                _controller?.Dispose();
                _controller = null;
            }
        }

        public static string FabricFile => FabricFileName;

        /// <summary>Liefert die Fabric unverschlüsselt (für die Übertragung auf ein anderes Gerät), null wenn keine existiert.</summary>
        public static byte[]? ExportFabric()
        {
            lock (Sync)
            {
                var store = CreateStore();
                return store.Exists ? store.Load()?.Export() : null;
            }
        }

        /// <summary>
        /// Ersetzt die Fabric durch eine übertragene und verschlüsselt sie mit dem Keystore dieses Geräts.
        /// Diese Installation erhält dabei eine eigene Controller-Identität, damit Quell- und Zielgerät parallel steuern können.
        /// </summary>
        public static void ImportFabric(byte[] data)
        {
            lock (Sync)
            {
                _controller?.Dispose();
                _controller = null;
                using var fabric = MatterFabric.Import(data);
                fabric.CreateNewControllerIdentity();
                CreateStore().Save(fabric);
            }
        }

        private static MatterFabricStore CreateStore()
        {
            var directory = Android.App.Application.Context.FilesDir?.AbsolutePath
                ?? throw new InvalidOperationException(Android.App.Application.Context.GetString(Resource.String.MatterFileDirectoryUnavailable));
            return new MatterFabricStore(Path.Combine(directory, FabricFileName), new MatterAndroidKeystoreProtector());
        }

        private static MatterController CreateController() =>
            new(CreateStore().LoadOrCreate(DefaultFabricId));
    }
}
