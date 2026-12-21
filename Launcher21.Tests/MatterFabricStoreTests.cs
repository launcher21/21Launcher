using System.Security.Cryptography;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests
{
    public class MatterFabricStoreTests
    {
        private static string TempFile() => Path.Combine(Path.GetTempPath(), "l21-" + Guid.NewGuid().ToString("N") + ".bin");

        [Fact]
        public void SaveLoad_RoundTrips_AndFileIsNotPlaintext()
        {
            var path = TempFile();
            try
            {
                var protector = new MatterAesGcmProtector(RandomNumberGenerator.GetBytes(32));
                var store = new MatterFabricStore(path, protector);
                using var fabric = MatterFabric.Create(42);
                store.Save(fabric);

                var raw = File.ReadAllBytes(path);
                Assert.DoesNotContain(true, Enumerable.Range(0, raw.Length - 8).Select(i => raw.AsSpan(i, 8).SequenceEqual(fabric.RootCertificate.AsSpan(0, 8))));

                using var loaded = store.Load()!;
                Assert.Equal(fabric.RootPublicKey, loaded.RootPublicKey);
                Assert.Equal(fabric.FabricId, loaded.FabricId);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void WrongKey_Fails()
        {
            var path = TempFile();
            try
            {
                new MatterFabricStore(path, new MatterAesGcmProtector(RandomNumberGenerator.GetBytes(32))).Save(MatterFabric.Create(1));
                var other = new MatterFabricStore(path, new MatterAesGcmProtector(RandomNumberGenerator.GetBytes(32)));
                Assert.ThrowsAny<CryptographicException>(() => other.Load());
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void LoadOrCreate_CreatesOnce()
        {
            var path = TempFile();
            try
            {
                var store = new MatterFabricStore(path, new MatterAesGcmProtector(RandomNumberGenerator.GetBytes(32)));
                using var first = store.LoadOrCreate(5);
                using var second = store.LoadOrCreate(999);
                Assert.Equal(first.RootPublicKey, second.RootPublicKey);
                Assert.Equal(5UL, second.FabricId);
            }
            finally { File.Delete(path); }
        }
    }
}
