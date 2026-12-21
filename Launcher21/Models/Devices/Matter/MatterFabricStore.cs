using System.Security.Cryptography;

namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Schützt Geheimnisse (Fabric-Schlüssel) vor dem Ablegen im Dateisystem.</summary>
    public interface IMatterSecretProtector
    {
        byte[] Protect(byte[] plain);
        byte[] Unprotect(byte[] protectedData);
    }

    /// <summary>AES-256-GCM mit extern gehaltenem Schlüssel (für Tests und als Fallback ohne Keystore).</summary>
    public sealed class MatterAesGcmProtector : IMatterSecretProtector
    {
        private readonly byte[] _key;

        public MatterAesGcmProtector(byte[] key)
        {
            if (key.Length != 32)
                throw new ArgumentException("AES-256-Schlüssel erwartet.", nameof(key));
            _key = key;
        }

        public byte[] Protect(byte[] plain)
        {
            var result = new byte[12 + plain.Length + 16];
            RandomNumberGenerator.Fill(result.AsSpan(0, 12));
            using var gcm = new AesGcm(_key, 16);
            gcm.Encrypt(result.AsSpan(0, 12), plain, result.AsSpan(12, plain.Length), result.AsSpan(12 + plain.Length, 16));
            return result;
        }

        public byte[] Unprotect(byte[] protectedData)
        {
            if (protectedData.Length < 28)
                throw new CryptographicException("Geschützte Daten zu kurz.");
            int length = protectedData.Length - 28;
            var plain = new byte[length];
            using var gcm = new AesGcm(_key, 16);
            gcm.Decrypt(protectedData.AsSpan(0, 12), protectedData.AsSpan(12, length), protectedData.AsSpan(12 + length, 16), plain);
            return plain;
        }
    }

    /// <summary>Speichert die Fabric verschlüsselt in einer Datei (atomar über Temp-Datei).</summary>
    public sealed class MatterFabricStore
    {
        private readonly string _path;
        private readonly IMatterSecretProtector _protector;

        public MatterFabricStore(string path, IMatterSecretProtector protector)
        {
            _path = path;
            _protector = protector;
        }

        public bool Exists => File.Exists(_path);

        public void Save(MatterFabric fabric)
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temp = _path + ".tmp";
            File.WriteAllBytes(temp, _protector.Protect(fabric.Export()));
            File.Move(temp, _path, overwrite: true);
        }

        public MatterFabric? Load()
        {
            if (!File.Exists(_path))
                return null;
            return MatterFabric.Import(_protector.Unprotect(File.ReadAllBytes(_path)));
        }

        public MatterFabric LoadOrCreate(ulong fabricId)
        {
            var fabric = Load();
            if (fabric != null)
                return fabric;
            fabric = MatterFabric.Create(fabricId);
            Save(fabric);
            return fabric;
        }
    }
}
