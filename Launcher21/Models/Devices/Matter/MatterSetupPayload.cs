using System.Text;

namespace Launcher21.Models.Devices.Matter
{
    public sealed class MatterSetupPayload
    {
        private const string Base38Chars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-.";
        private const string QrPrefix = "MT:";

        private static readonly int[] InvalidPasscodes =
        {
            0, 11111111, 22222222, 33333333, 44444444, 55555555, 66666666, 77777777, 88888888, 99999999, 12345678, 87654321
        };

        public uint Passcode { get; set; }

        /// <summary>Volle 12 Bit bei QR-Code, bei Manual Code nur die oberen 4 Bit (ShortDiscriminator) gesetzt.</summary>
        public ushort Discriminator { get; set; }
        public bool HasFullDiscriminator { get; set; }
        public ushort VendorId { get; set; }
        public ushort ProductId { get; set; }
        public byte CommissioningFlow { get; set; }
        public byte RendezvousFlags { get; set; }

        public byte ShortDiscriminator => HasFullDiscriminator ? (byte)(Discriminator >> 8) : (byte)Discriminator;

        public bool MatchesDiscriminator(ushort advertisedFull) =>
            HasFullDiscriminator ? Discriminator == advertisedFull : ShortDiscriminator == (advertisedFull >> 8);

        public static bool TryParse(string input, out MatterSetupPayload? payload)
        {
            payload = null;
            if (string.IsNullOrWhiteSpace(input))
                return false;

            string text = input.Trim();
            try
            {
                payload = text.StartsWith(QrPrefix, StringComparison.OrdinalIgnoreCase)
                    ? ParseQr(text)
                    : ParseManualCode(text);
                return payload != null;
            }
            catch (Exception ex) when (ex is FormatException or InvalidDataException or OverflowException)
            {
                return false;
            }
        }

        public static MatterSetupPayload ParseManualCode(string code)
        {
            var digits = new StringBuilder();
            foreach (char c in code)
            {
                if (char.IsDigit(c)) digits.Append(c);
                else if (c != '-' && c != ' ') throw new FormatException("Ungültiges Zeichen im Setup-Code.");
            }

            string d = digits.ToString();
            if (d.Length != 11 && d.Length != 21)
                throw new FormatException("Setup-Code muss 11 oder 21 Stellen haben.");
            if (!VerhoeffValidate(d))
                throw new FormatException("Prüfziffer des Setup-Codes ist falsch.");

            int chunk1 = d[0] - '0';
            int chunk2 = int.Parse(d.AsSpan(1, 5));
            int chunk3 = int.Parse(d.AsSpan(6, 4));

            bool hasVidPid = (chunk1 & 0x04) != 0;
            if (hasVidPid != (d.Length == 21))
                throw new FormatException("Länge des Setup-Codes passt nicht zum VID/PID-Flag.");

            var result = new MatterSetupPayload
            {
                Passcode = (uint)((chunk2 & 0x3FFF) | (chunk3 << 14)),
                Discriminator = (ushort)(((chunk1 & 0x03) << 2) | (chunk2 >> 14)),
                HasFullDiscriminator = false
            };

            if (hasVidPid)
            {
                result.VendorId = ushort.Parse(d.AsSpan(10, 5));
                result.ProductId = ushort.Parse(d.AsSpan(15, 5));
            }

            result.ValidatePasscode();
            return result;
        }

        public static MatterSetupPayload ParseQr(string qr)
        {
            if (!qr.StartsWith(QrPrefix, StringComparison.OrdinalIgnoreCase))
                throw new FormatException("QR-Payload muss mit 'MT:' beginnen.");

            string body = qr[QrPrefix.Length..];
            int dataEnd = body.IndexOf('*');
            if (dataEnd >= 0) body = body[..dataEnd];

            byte[] bytes = Base38Decode(body.ToUpperInvariant());
            if (bytes.Length < 11)
                throw new InvalidDataException("QR-Payload zu kurz.");

            ulong bits = 0;
            ulong high = 0;
            for (int i = 0; i < 8; i++) bits |= (ulong)bytes[i] << (8 * i);
            for (int i = 8; i < 11; i++) high |= (ulong)bytes[i] << (8 * (i - 8));

            int version = (int)(bits & 0x7);
            if (version != 0)
                throw new InvalidDataException("Nicht unterstützte QR-Version.");

            var result = new MatterSetupPayload
            {
                VendorId = (ushort)((bits >> 3) & 0xFFFF),
                ProductId = (ushort)((bits >> 19) & 0xFFFF),
                CommissioningFlow = (byte)((bits >> 35) & 0x3),
                RendezvousFlags = (byte)((bits >> 37) & 0xFF),
                Discriminator = (ushort)((bits >> 45) & 0xFFF),
                HasFullDiscriminator = true
            };

            // Passcode: 27 Bit ab Bit 57 (7 Bit im unteren, 20 Bit im oberen Teil)
            ulong passLow = (bits >> 57) & 0x7F;
            ulong passHigh = high & 0xFFFFF;
            result.Passcode = (uint)(passLow | (passHigh << 7));

            result.ValidatePasscode();
            return result;
        }

        public string ToQrString()
        {
            ulong low = 0;
            low |= (ulong)VendorId << 3;
            low |= (ulong)ProductId << 19;
            low |= (ulong)(CommissioningFlow & 0x3) << 35;
            low |= (ulong)RendezvousFlags << 37;
            low |= (ulong)(Discriminator & 0xFFF) << 45;
            low |= (ulong)(Passcode & 0x7F) << 57;
            ulong high = Passcode >> 7;

            var bytes = new byte[11];
            for (int i = 0; i < 8; i++) bytes[i] = (byte)(low >> (8 * i));
            for (int i = 0; i < 3; i++) bytes[8 + i] = (byte)(high >> (8 * i));
            return QrPrefix + Base38Encode(bytes);
        }

        private void ValidatePasscode()
        {
            if (Passcode > 99999998 || Array.IndexOf(InvalidPasscodes, (int)Passcode) >= 0)
                throw new InvalidDataException("Ungültiger Passcode.");
        }

        public static string Base38Encode(ReadOnlySpan<byte> data)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < data.Length; i += 3)
            {
                int count = Math.Min(3, data.Length - i);
                uint value = 0;
                for (int j = 0; j < count; j++) value |= (uint)data[i + j] << (8 * j);
                int chars = count == 3 ? 5 : count == 2 ? 4 : 2;
                for (int k = 0; k < chars; k++)
                {
                    sb.Append(Base38Chars[(int)(value % 38)]);
                    value /= 38;
                }
            }
            return sb.ToString();
        }

        public static byte[] Base38Decode(string text)
        {
            var result = new List<byte>();
            int pos = 0;
            while (pos < text.Length)
            {
                int remaining = text.Length - pos;
                int chars = remaining >= 5 ? 5 : remaining == 4 ? 4 : remaining == 2 ? 2 : throw new FormatException("Ungültige Base38-Länge.");
                int bytesOut = chars == 5 ? 3 : chars == 4 ? 2 : 1;

                ulong value = 0;
                for (int k = chars - 1; k >= 0; k--)
                {
                    int idx = Base38Chars.IndexOf(text[pos + k]);
                    if (idx < 0) throw new FormatException("Ungültiges Base38-Zeichen.");
                    value = value * 38 + (ulong)idx;
                }
                if (value >> (8 * bytesOut) != 0)
                    throw new FormatException("Base38-Wert zu groß.");

                for (int j = 0; j < bytesOut; j++) result.Add((byte)(value >> (8 * j)));
                pos += chars;
            }
            return result.ToArray();
        }

        private static readonly byte[,] VerhoeffD =
        {
            { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, { 1, 2, 3, 4, 0, 6, 7, 8, 9, 5 }, { 2, 3, 4, 0, 1, 7, 8, 9, 5, 6 },
            { 3, 4, 0, 1, 2, 8, 9, 5, 6, 7 }, { 4, 0, 1, 2, 3, 9, 5, 6, 7, 8 }, { 5, 9, 8, 7, 6, 0, 4, 3, 2, 1 },
            { 6, 5, 9, 8, 7, 1, 0, 4, 3, 2 }, { 7, 6, 5, 9, 8, 2, 1, 0, 4, 3 }, { 8, 7, 6, 5, 9, 3, 2, 1, 0, 4 },
            { 9, 8, 7, 6, 5, 4, 3, 2, 1, 0 }
        };

        private static readonly byte[,] VerhoeffP =
        {
            { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, { 1, 5, 7, 6, 2, 8, 3, 0, 9, 4 }, { 5, 8, 0, 3, 7, 9, 6, 1, 4, 2 },
            { 8, 9, 1, 6, 0, 4, 3, 5, 2, 7 }, { 9, 4, 5, 3, 1, 2, 6, 8, 7, 0 }, { 4, 2, 8, 6, 5, 7, 3, 9, 0, 1 },
            { 2, 7, 9, 3, 8, 0, 6, 4, 1, 5 }, { 7, 0, 4, 6, 9, 1, 3, 2, 5, 8 }
        };

        private static readonly byte[] VerhoeffInv = { 0, 4, 3, 2, 1, 5, 6, 7, 8, 9 };

        public static bool VerhoeffValidate(string digits)
        {
            int c = 0;
            for (int i = 0; i < digits.Length; i++)
            {
                int digit = digits[digits.Length - 1 - i] - '0';
                c = VerhoeffD[c, VerhoeffP[i % 8, digit]];
            }
            return c == 0;
        }

        public static char VerhoeffCheckDigit(string digits)
        {
            int c = 0;
            for (int i = 0; i < digits.Length; i++)
            {
                int digit = digits[digits.Length - 1 - i] - '0';
                c = VerhoeffD[c, VerhoeffP[(i + 1) % 8, digit]];
            }
            return (char)('0' + VerhoeffInv[c]);
        }

        public string ToManualCode()
        {
            bool vidPid = VendorId != 0 || ProductId != 0;
            int shortDisc = ShortDiscriminator;
            int chunk1 = (vidPid ? 4 : 0) | (shortDisc >> 2);
            int chunk2 = ((shortDisc & 0x3) << 14) | (int)(Passcode & 0x3FFF);
            int chunk3 = (int)(Passcode >> 14);

            string body = $"{chunk1}{chunk2:D5}{chunk3:D4}";
            if (vidPid)
                body += $"{VendorId:D5}{ProductId:D5}";
            return body + VerhoeffCheckDigit(body);
        }
    }
}
