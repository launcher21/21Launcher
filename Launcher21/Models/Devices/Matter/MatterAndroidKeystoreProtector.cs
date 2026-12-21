using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Verschlüsselt mit einem nicht exportierbaren AES-256-GCM-Schlüssel im Android Keystore.</summary>
    public sealed class MatterAndroidKeystoreProtector : IMatterSecretProtector
    {
        private const string Provider = "AndroidKeyStore";
        private const string Transformation = "AES/GCM/NoPadding";
        private const int IvLength = 12;
        private readonly string _alias;

        public MatterAndroidKeystoreProtector(string alias = "Launcher21.Matter.FabricKey")
        {
            _alias = alias;
        }

        public byte[] Protect(byte[] plain)
        {
            var cipher = Cipher.GetInstance(Transformation)!;
            cipher.Init(CipherMode.EncryptMode, GetOrCreateKey());
            var iv = cipher.GetIV()!;
            var encrypted = cipher.DoFinal(plain)!;

            var result = new byte[iv.Length + encrypted.Length];
            iv.CopyTo(result, 0);
            encrypted.CopyTo(result, iv.Length);
            return result;
        }

        public byte[] Unprotect(byte[] protectedData)
        {
            if (protectedData.Length <= IvLength)
                throw new System.Security.Cryptography.CryptographicException("Geschützte Daten zu kurz.");

            var cipher = Cipher.GetInstance(Transformation)!;
            cipher.Init(CipherMode.DecryptMode, GetOrCreateKey(), new GCMParameterSpec(128, protectedData, 0, IvLength));
            return cipher.DoFinal(protectedData, IvLength, protectedData.Length - IvLength)!;
        }

        private IKey GetOrCreateKey()
        {
            var keyStore = KeyStore.GetInstance(Provider)!;
            keyStore.Load(null);

            if (!keyStore.ContainsAlias(_alias))
            {
                var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Provider)!;
                var spec = new KeyGenParameterSpec.Builder(_alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
                    .SetBlockModes(KeyProperties.BlockModeGcm)!
                    .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
                    .SetKeySize(256)!
                    .Build()!;
                generator.Init(spec);
                generator.GenerateKey();
            }

            return keyStore.GetKey(_alias, null)!;
        }
    }
}
