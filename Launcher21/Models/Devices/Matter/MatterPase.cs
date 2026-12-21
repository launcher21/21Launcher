using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Minimale affine P-256-Punktarithmetik (nur für SPAKE2+; nicht für Signaturen gedacht).</summary>
    public sealed class P256Point
    {
        public static readonly BigInteger P = BigInteger.Parse("0FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF", System.Globalization.NumberStyles.HexNumber);
        public static readonly BigInteger Order = BigInteger.Parse("0FFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551", System.Globalization.NumberStyles.HexNumber);
        public static readonly BigInteger B = BigInteger.Parse("05AC635D8AA3A93E7B3EBBD55769886BC651D06B0CC53B0F63BCE3C3E27D2604B", System.Globalization.NumberStyles.HexNumber);
        public static readonly P256Point G = new(
            BigInteger.Parse("06B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296", System.Globalization.NumberStyles.HexNumber),
            BigInteger.Parse("04FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5", System.Globalization.NumberStyles.HexNumber));
        public static readonly P256Point Infinity = new(BigInteger.Zero, BigInteger.Zero, true);

        public BigInteger X { get; }
        public BigInteger Y { get; }
        public bool IsInfinity { get; }

        private P256Point(BigInteger x, BigInteger y, bool infinity = false)
        {
            X = x;
            Y = y;
            IsInfinity = infinity;
        }

        public static P256Point Create(BigInteger x, BigInteger y)
        {
            var p = new P256Point(x, y);
            if (!p.IsOnCurve())
                throw new CryptographicException("Punkt liegt nicht auf P-256.");
            return p;
        }

        public bool IsOnCurve()
        {
            if (IsInfinity) return true;
            var lhs = Mod(Y * Y);
            var rhs = Mod(X * X * X - 3 * X + B);
            return lhs == rhs;
        }

        public P256Point Negate() => IsInfinity ? this : new P256Point(X, Mod(-Y));

        public P256Point Add(P256Point other)
        {
            if (IsInfinity) return other;
            if (other.IsInfinity) return this;

            BigInteger lambda;
            if (X == other.X)
            {
                if (Mod(Y + other.Y).IsZero)
                    return Infinity;
                lambda = Mod((3 * X * X - 3) * Inverse(2 * Y));
            }
            else
            {
                lambda = Mod((other.Y - Y) * Inverse(other.X - X));
            }

            var x3 = Mod(lambda * lambda - X - other.X);
            var y3 = Mod(lambda * (X - x3) - Y);
            return new P256Point(x3, y3);
        }

        public P256Point Multiply(BigInteger scalar)
        {
            scalar = ((scalar % Order) + Order) % Order;
            var result = Infinity;
            var addend = this;
            while (!scalar.IsZero)
            {
                if (!scalar.IsEven)
                    result = result.Add(addend);
                addend = addend.Add(addend);
                scalar >>= 1;
            }
            return result;
        }

        /// <summary>Unkomprimiert: 0x04 || X(32) || Y(32).</summary>
        public byte[] Encode()
        {
            var result = new byte[65];
            result[0] = 0x04;
            ToFixed(X).CopyTo(result, 1);
            ToFixed(Y).CopyTo(result, 33);
            return result;
        }

        public static P256Point Decode(ReadOnlySpan<byte> data)
        {
            if (data.Length == 65 && data[0] == 0x04)
            {
                var x = new BigInteger(data.Slice(1, 32), isUnsigned: true, isBigEndian: true);
                var y = new BigInteger(data.Slice(33, 32), isUnsigned: true, isBigEndian: true);
                return Create(x, y);
            }
            if (data.Length == 33 && (data[0] == 0x02 || data[0] == 0x03))
            {
                var x = new BigInteger(data.Slice(1, 32), isUnsigned: true, isBigEndian: true);
                var rhs = Mod(x * x * x - 3 * x + B);
                var y = BigInteger.ModPow(rhs, (P + 1) / 4, P);
                if ((y.IsEven ? 0x02 : 0x03) != data[0])
                    y = P - y;
                return Create(x, y);
            }
            throw new CryptographicException("Ungültige Punktkodierung.");
        }

        private static byte[] ToFixed(BigInteger value)
        {
            var bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);
            var result = new byte[32];
            bytes.CopyTo(result, 32 - bytes.Length);
            return result;
        }

        private static BigInteger Mod(BigInteger v) => ((v % P) + P) % P;

        private static BigInteger Inverse(BigInteger v) => BigInteger.ModPow(Mod(v), P - 2, P);

        public override bool Equals(object? obj) =>
            obj is P256Point o && o.IsInfinity == IsInfinity && o.X == X && o.Y == Y;

        public override int GetHashCode() => HashCode.Combine(X, Y, IsInfinity);
    }

    /// <summary>Ergebnis eines abgeschlossenen PASE-Handshakes.</summary>
    public sealed class PaseResult
    {
        public required byte[] ConfirmationFromProver { get; init; }
        public required byte[] ConfirmationFromVerifier { get; init; }
        public required MatterSessionKeys Keys { get; init; }
    }

    /// <summary>SPAKE2+ (P-256, SHA-256) nach Matter-Spezifikation, Abschnitt PASE.</summary>
    public static class MatterPase
    {
        public static readonly P256Point M = P256Point.Decode(Convert.FromHexString("02886e2f97ace46e55ba9dd7242579f2993b64e16ef3dcab95afd497333d8fa12f"));
        public static readonly P256Point N = P256Point.Decode(Convert.FromHexString("03d8bbd6c639c62937b04d997f38c3770719c629d7014d49a24b4f98baa1292b49"));

        private static readonly byte[] ContextPrefix = Encoding.ASCII.GetBytes("CHIP PAKE V1 Commissioning");

        public static (BigInteger W0, BigInteger W1) DeriveW(uint passcode, byte[] salt, int iterations)
        {
            var pin = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(pin, passcode);
            var w = Rfc2898DeriveBytes.Pbkdf2(pin, salt, iterations, HashAlgorithmName.SHA256, 80);
            var w0 = new BigInteger(w.AsSpan(0, 40), isUnsigned: true, isBigEndian: true) % P256Point.Order;
            var w1 = new BigInteger(w.AsSpan(40, 40), isUnsigned: true, isBigEndian: true) % P256Point.Order;
            return (w0, w1);
        }

        public static P256Point ComputeL(BigInteger w1) => P256Point.G.Multiply(w1);

        public static BigInteger RandomScalar()
        {
            var value = new BigInteger(RandomNumberGenerator.GetBytes(40), isUnsigned: true, isBigEndian: true);
            return value % (P256Point.Order - 1) + 1;
        }

        public static byte[] ComputeContext(byte[] pbkdfParamRequest, byte[] pbkdfParamResponse)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(ContextPrefix);
            sha.AppendData(pbkdfParamRequest);
            sha.AppendData(pbkdfParamResponse);
            return sha.GetHashAndReset();
        }

        /// <summary>Prover (Controller): X = x*G + w0*M.</summary>
        public static P256Point ProverShare(BigInteger x, BigInteger w0) =>
            P256Point.G.Multiply(x).Add(M.Multiply(w0));

        /// <summary>Verifier (Gerät): Y = y*G + w0*N.</summary>
        public static P256Point VerifierShare(BigInteger y, BigInteger w0) =>
            P256Point.G.Multiply(y).Add(N.Multiply(w0));

        public static PaseResult FinishProver(BigInteger x, BigInteger w0, BigInteger w1, P256Point shareX, P256Point shareY, byte[] context)
        {
            var yMinus = shareY.Add(N.Multiply(w0).Negate());
            var z = yMinus.Multiply(x);
            var v = yMinus.Multiply(w1);
            return Derive(context, shareX, shareY, z, v, w0);
        }

        public static PaseResult FinishVerifier(BigInteger y, BigInteger w0, P256Point l, P256Point shareX, P256Point shareY, byte[] context)
        {
            var xMinus = shareX.Add(M.Multiply(w0).Negate());
            var z = xMinus.Multiply(y);
            var v = l.Multiply(y);
            return Derive(context, shareX, shareY, z, v, w0);
        }

        private static PaseResult Derive(byte[] context, P256Point x, P256Point y, P256Point z, P256Point v, BigInteger w0)
        {
            if (z.IsInfinity || v.IsInfinity)
                throw new CryptographicException("Ungültiger SPAKE2+-Austausch.");

            using var tt = new MemoryStream();
            Append(tt, context);
            Append(tt, Array.Empty<byte>());
            Append(tt, Array.Empty<byte>());
            Append(tt, M.Encode());
            Append(tt, N.Encode());
            Append(tt, x.Encode());
            Append(tt, y.Encode());
            Append(tt, z.Encode());
            Append(tt, v.Encode());
            var w0Bytes = new byte[32];
            var raw = w0.ToByteArray(isUnsigned: true, isBigEndian: true);
            raw.CopyTo(w0Bytes, 32 - raw.Length);
            Append(tt, w0Bytes);

            var hash = SHA256.HashData(tt.ToArray());
            var ka = hash.AsSpan(0, 16).ToArray();
            var ke = hash.AsSpan(16, 16).ToArray();

            var kc = HKDF.DeriveKey(HashAlgorithmName.SHA256, ka, 32, null, Encoding.ASCII.GetBytes("ConfirmationKeys"));
            var kcA = kc.AsSpan(0, 16).ToArray();
            var kcB = kc.AsSpan(16, 16).ToArray();

            var session = HKDF.DeriveKey(HashAlgorithmName.SHA256, ke, 48, null, Encoding.ASCII.GetBytes("SessionKeys"));

            return new PaseResult
            {
                ConfirmationFromProver = HMACSHA256.HashData(kcA, y.Encode()),
                ConfirmationFromVerifier = HMACSHA256.HashData(kcB, x.Encode()),
                Keys = new MatterSessionKeys
                {
                    I2RKey = session.AsSpan(0, 16).ToArray(),
                    R2IKey = session.AsSpan(16, 16).ToArray(),
                    AttestationChallenge = session.AsSpan(32, 16).ToArray()
                }
            };
        }

        private static void Append(Stream stream, byte[] data)
        {
            Span<byte> length = stackalloc byte[8];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(length, (ulong)data.Length);
            stream.Write(length);
            stream.Write(data);
        }
    }
}
