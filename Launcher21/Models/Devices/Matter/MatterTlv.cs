using System.Buffers.Binary;
using System.Text;

namespace Launcher21.Models.Devices.Matter
{
    public enum TlvTagKind { Anonymous, Context, Common, Implicit, FullyQualified }

    public readonly struct TlvTag : IEquatable<TlvTag>
    {
        public TlvTag(TlvTagKind kind, ulong value)
        {
            Kind = kind;
            Value = value;
        }

        public TlvTagKind Kind { get; }
        public ulong Value { get; }

        public static TlvTag Anonymous => new(TlvTagKind.Anonymous, 0);
        public static TlvTag Context(byte number) => new(TlvTagKind.Context, number);
        public static TlvTag CommonProfile(uint number) => new(TlvTagKind.Common, number);

        public static implicit operator TlvTag(int contextNumber) => Context((byte)contextNumber);

        public bool Equals(TlvTag other) => Kind == other.Kind && Value == other.Value;
        public override bool Equals(object? obj) => obj is TlvTag t && Equals(t);
        public override int GetHashCode() => HashCode.Combine(Kind, Value);
        public static bool operator ==(TlvTag a, TlvTag b) => a.Equals(b);
        public static bool operator !=(TlvTag a, TlvTag b) => !a.Equals(b);
    }

    public enum TlvType
    {
        SignedInt,
        UnsignedInt,
        Bool,
        Float,
        Utf8String,
        ByteString,
        Null,
        Structure,
        Array,
        List,
        EndOfContainer
    }

    internal static class TlvConst
    {
        public const byte SInt1 = 0x00, SInt2 = 0x01, SInt4 = 0x02, SInt8 = 0x03;
        public const byte UInt1 = 0x04, UInt2 = 0x05, UInt4 = 0x06, UInt8 = 0x07;
        public const byte False = 0x08, True = 0x09;
        public const byte Float4 = 0x0A, Float8 = 0x0B;
        public const byte Utf8Len1 = 0x0C;
        public const byte Bytes1 = 0x10;
        public const byte Null = 0x14, Struct = 0x15, Array = 0x16, List = 0x17, End = 0x18;

        public const byte TagAnonymous = 0 << 5;
        public const byte TagContext = 1 << 5;
        public const byte TagCommon2 = 2 << 5;
        public const byte TagCommon4 = 3 << 5;
        public const byte TagImplicit2 = 4 << 5;
        public const byte TagImplicit4 = 5 << 5;
        public const byte TagFq6 = 6 << 5;
        public const byte TagFq8 = 7 << 5;
    }

    public sealed class TlvWriter
    {
        private readonly MemoryStream _stream = new();
        private int _depth;

        public byte[] ToArray() => _stream.ToArray();

        public bool IsBalanced => _depth == 0;

        public TlvWriter PutUnsigned(TlvTag tag, ulong value)
        {
            if (value <= byte.MaxValue) { Header(tag, TlvConst.UInt1); _stream.WriteByte((byte)value); }
            else if (value <= ushort.MaxValue) { Header(tag, TlvConst.UInt2); WriteLe((ushort)value); }
            else if (value <= uint.MaxValue) { Header(tag, TlvConst.UInt4); WriteLe((uint)value); }
            else { Header(tag, TlvConst.UInt8); WriteLe(value); }
            return this;
        }

        public TlvWriter PutSigned(TlvTag tag, long value)
        {
            if (value >= sbyte.MinValue && value <= sbyte.MaxValue) { Header(tag, TlvConst.SInt1); _stream.WriteByte((byte)(sbyte)value); }
            else if (value >= short.MinValue && value <= short.MaxValue) { Header(tag, TlvConst.SInt2); WriteLe((ushort)(short)value); }
            else if (value >= int.MinValue && value <= int.MaxValue) { Header(tag, TlvConst.SInt4); WriteLe((uint)(int)value); }
            else { Header(tag, TlvConst.SInt8); WriteLe((ulong)value); }
            return this;
        }

        public TlvWriter PutBool(TlvTag tag, bool value)
        {
            Header(tag, value ? TlvConst.True : TlvConst.False);
            return this;
        }

        public TlvWriter PutNull(TlvTag tag)
        {
            Header(tag, TlvConst.Null);
            return this;
        }

        public TlvWriter PutFloat(TlvTag tag, float value)
        {
            Header(tag, TlvConst.Float4);
            WriteLe(BitConverter.SingleToUInt32Bits(value));
            return this;
        }

        public TlvWriter PutDouble(TlvTag tag, double value)
        {
            Header(tag, TlvConst.Float8);
            WriteLe(BitConverter.DoubleToUInt64Bits(value));
            return this;
        }

        public TlvWriter PutString(TlvTag tag, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            WriteLengthPrefixed(tag, TlvConst.Utf8Len1, bytes);
            return this;
        }

        public TlvWriter PutBytes(TlvTag tag, ReadOnlySpan<byte> value)
        {
            WriteLengthPrefixed(tag, TlvConst.Bytes1, value);
            return this;
        }

        public TlvWriter StartStructure(TlvTag tag) => Start(tag, TlvConst.Struct);
        public TlvWriter StartArray(TlvTag tag) => Start(tag, TlvConst.Array);
        public TlvWriter StartList(TlvTag tag) => Start(tag, TlvConst.List);

        public TlvWriter EndContainer()
        {
            if (_depth == 0)
                throw new InvalidOperationException(MatterTlvMessages.Format(MatterTlvMessage.NoOpenContainer));
            _depth--;
            _stream.WriteByte(TlvConst.End);
            return this;
        }

        public TlvWriter PutRaw(ReadOnlySpan<byte> encodedElement)
        {
            _stream.Write(encodedElement);
            return this;
        }

        private TlvWriter Start(TlvTag tag, byte type)
        {
            Header(tag, type);
            _depth++;
            return this;
        }

        private void WriteLengthPrefixed(TlvTag tag, byte baseType, ReadOnlySpan<byte> data)
        {
            int length = data.Length;
            if (length <= byte.MaxValue) { Header(tag, baseType); _stream.WriteByte((byte)length); }
            else if (length <= ushort.MaxValue) { Header(tag, (byte)(baseType + 1)); WriteLe((ushort)length); }
            else { Header(tag, (byte)(baseType + 2)); WriteLe((uint)length); }
            _stream.Write(data);
        }

        private void Header(TlvTag tag, byte type)
        {
            switch (tag.Kind)
            {
                case TlvTagKind.Anonymous:
                    _stream.WriteByte((byte)(TlvConst.TagAnonymous | type));
                    break;
                case TlvTagKind.Context:
                    _stream.WriteByte((byte)(TlvConst.TagContext | type));
                    _stream.WriteByte((byte)tag.Value);
                    break;
                case TlvTagKind.Common:
                    if (tag.Value <= ushort.MaxValue)
                    {
                        _stream.WriteByte((byte)(TlvConst.TagCommon2 | type));
                        WriteLe((ushort)tag.Value);
                    }
                    else
                    {
                        _stream.WriteByte((byte)(TlvConst.TagCommon4 | type));
                        WriteLe((uint)tag.Value);
                    }
                    break;
                default:
                    throw new NotSupportedException(MatterTlvMessages.Format(MatterTlvMessage.UnsupportedTag));
            }
        }

        private void WriteLe(ushort v)
        {
            Span<byte> b = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(b, v);
            _stream.Write(b);
        }

        private void WriteLe(uint v)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(b, v);
            _stream.Write(b);
        }

        private void WriteLe(ulong v)
        {
            Span<byte> b = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(b, v);
            _stream.Write(b);
        }
    }

    public sealed class TlvReader
    {
        private readonly byte[] _data;
        private int _position;
        private ulong _unsigned;
        private long _signed;
        private double _double;
        private byte[] _bytes = Array.Empty<byte>();

        public TlvReader(byte[] data)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
        }

        public TlvType Type { get; private set; }
        public TlvTag Tag { get; private set; }
        public bool AtEnd => _position >= _data.Length;

        public ulong UnsignedValue => Type == TlvType.UnsignedInt ? _unsigned : throw Wrong(TlvType.UnsignedInt);
        public long SignedValue => Type == TlvType.SignedInt ? _signed : throw Wrong(TlvType.SignedInt);
        public bool BoolValue => Type == TlvType.Bool ? _unsigned != 0 : throw Wrong(TlvType.Bool);
        public double FloatValue => Type == TlvType.Float ? _double : throw Wrong(TlvType.Float);
        public byte[] BytesValue => Type == TlvType.ByteString ? _bytes : throw Wrong(TlvType.ByteString);
        public string StringValue => Type == TlvType.Utf8String ? Encoding.UTF8.GetString(_bytes) : throw Wrong(TlvType.Utf8String);

        public bool IsContainerStart => Type is TlvType.Structure or TlvType.Array or TlvType.List;

        private InvalidDataException Wrong(TlvType expected) =>
            new(MatterTlvMessages.Format(MatterTlvMessage.WrongType, Type, expected));

        public bool Read()
        {
            if (AtEnd)
                return false;

            byte control = _data[_position++];
            byte elementType = (byte)(control & 0x1F);
            byte tagControl = (byte)(control & 0xE0);

            Tag = ReadTag(tagControl);
            _bytes = Array.Empty<byte>();

            switch (elementType)
            {
                case TlvConst.SInt1: Type = TlvType.SignedInt; _signed = (sbyte)Take(1)[0]; break;
                case TlvConst.SInt2: Type = TlvType.SignedInt; _signed = BinaryPrimitives.ReadInt16LittleEndian(Take(2)); break;
                case TlvConst.SInt4: Type = TlvType.SignedInt; _signed = BinaryPrimitives.ReadInt32LittleEndian(Take(4)); break;
                case TlvConst.SInt8: Type = TlvType.SignedInt; _signed = BinaryPrimitives.ReadInt64LittleEndian(Take(8)); break;
                case TlvConst.UInt1: Type = TlvType.UnsignedInt; _unsigned = Take(1)[0]; break;
                case TlvConst.UInt2: Type = TlvType.UnsignedInt; _unsigned = BinaryPrimitives.ReadUInt16LittleEndian(Take(2)); break;
                case TlvConst.UInt4: Type = TlvType.UnsignedInt; _unsigned = BinaryPrimitives.ReadUInt32LittleEndian(Take(4)); break;
                case TlvConst.UInt8: Type = TlvType.UnsignedInt; _unsigned = BinaryPrimitives.ReadUInt64LittleEndian(Take(8)); break;
                case TlvConst.False: Type = TlvType.Bool; _unsigned = 0; break;
                case TlvConst.True: Type = TlvType.Bool; _unsigned = 1; break;
                case TlvConst.Float4: Type = TlvType.Float; _double = BinaryPrimitives.ReadSingleLittleEndian(Take(4)); break;
                case TlvConst.Float8: Type = TlvType.Float; _double = BinaryPrimitives.ReadDoubleLittleEndian(Take(8)); break;
                case >= 0x0C and <= 0x0F:
                    Type = TlvType.Utf8String;
                    _bytes = Take(checked((int)ReadLength(elementType - TlvConst.Utf8Len1))).ToArray();
                    break;
                case >= 0x10 and <= 0x13:
                    Type = TlvType.ByteString;
                    _bytes = Take(checked((int)ReadLength(elementType - TlvConst.Bytes1))).ToArray();
                    break;
                case TlvConst.Null: Type = TlvType.Null; break;
                case TlvConst.Struct: Type = TlvType.Structure; break;
                case TlvConst.Array: Type = TlvType.Array; break;
                case TlvConst.List: Type = TlvType.List; break;
                case TlvConst.End: Type = TlvType.EndOfContainer; break;
                default:
                    throw new InvalidDataException(MatterTlvMessages.Format(MatterTlvMessage.UnknownElement, elementType));
            }
            return true;
        }

        public void SkipContainer()
        {
            if (!IsContainerStart)
                return;
            int depth = 1;
            while (depth > 0 && Read())
            {
                if (IsContainerStart) depth++;
                else if (Type == TlvType.EndOfContainer) depth--;
            }
            if (depth != 0)
                throw new InvalidDataException(MatterTlvMessages.Format(MatterTlvMessage.UnclosedContainer));
        }

        private ulong ReadLength(int sizeIndex) => sizeIndex switch
        {
            0 => Take(1)[0],
            1 => BinaryPrimitives.ReadUInt16LittleEndian(Take(2)),
            2 => BinaryPrimitives.ReadUInt32LittleEndian(Take(4)),
            _ => BinaryPrimitives.ReadUInt64LittleEndian(Take(8))
        };

        private TlvTag ReadTag(byte tagControl)
        {
            switch (tagControl)
            {
                case TlvConst.TagAnonymous: return TlvTag.Anonymous;
                case TlvConst.TagContext: return TlvTag.Context(Take(1)[0]);
                case TlvConst.TagCommon2: return new TlvTag(TlvTagKind.Common, BinaryPrimitives.ReadUInt16LittleEndian(Take(2)));
                case TlvConst.TagCommon4: return new TlvTag(TlvTagKind.Common, BinaryPrimitives.ReadUInt32LittleEndian(Take(4)));
                case TlvConst.TagImplicit2: return new TlvTag(TlvTagKind.Implicit, BinaryPrimitives.ReadUInt16LittleEndian(Take(2)));
                case TlvConst.TagImplicit4: return new TlvTag(TlvTagKind.Implicit, BinaryPrimitives.ReadUInt32LittleEndian(Take(4)));
                case TlvConst.TagFq6:
                {
                    var s = Take(6);
                    return new TlvTag(TlvTagKind.FullyQualified, BinaryPrimitives.ReadUInt16LittleEndian(s[4..]));
                }
                default:
                {
                    var s = Take(8);
                    return new TlvTag(TlvTagKind.FullyQualified, BinaryPrimitives.ReadUInt32LittleEndian(s[4..]));
                }
            }
        }

        private ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || _position + count > _data.Length)
                throw new InvalidDataException(MatterTlvMessages.Format(MatterTlvMessage.TruncatedData));
            var span = new ReadOnlySpan<byte>(_data, _position, count);
            _position += count;
            return span;
        }
    }

    /// <summary>Gelesener TLV-Baum, für den bequemen Zugriff auf Strukturen über Context-Tags.</summary>
    public sealed class TlvNode
    {
        public TlvTag Tag { get; init; }
        public TlvType Type { get; init; }
        public ulong UnsignedValue { get; init; }
        public long SignedValue { get; init; }
        public double FloatValue { get; init; }
        public byte[] BytesValue { get; init; } = Array.Empty<byte>();
        public string StringValue { get; init; } = string.Empty;
        public List<TlvNode> Children { get; } = new();

        public bool IsContainer => Type is TlvType.Structure or TlvType.Array or TlvType.List;

        public bool BoolValue => UnsignedValue != 0;

        public static TlvNode Parse(byte[] data)
        {
            var reader = new TlvReader(data);
            if (!reader.Read())
                throw new InvalidDataException(MatterTlvMessages.Format(MatterTlvMessage.EmptyData));
            return ReadNode(reader);
        }

        private static TlvNode ReadNode(TlvReader r)
        {
            var node = new TlvNode
            {
                Tag = r.Tag,
                Type = r.Type,
                UnsignedValue = r.Type is TlvType.UnsignedInt or TlvType.Bool ? r.Type == TlvType.Bool ? (r.BoolValue ? 1UL : 0UL) : r.UnsignedValue : 0,
                SignedValue = r.Type == TlvType.SignedInt ? r.SignedValue : 0,
                FloatValue = r.Type == TlvType.Float ? r.FloatValue : 0,
                BytesValue = r.Type == TlvType.ByteString ? r.BytesValue : Array.Empty<byte>(),
                StringValue = r.Type == TlvType.Utf8String ? r.StringValue : string.Empty
            };

            if (r.IsContainerStart)
            {
                while (r.Read())
                {
                    if (r.Type == TlvType.EndOfContainer)
                        return node;
                    node.Children.Add(ReadNode(r));
                }
                throw new InvalidDataException(MatterTlvMessages.Format(MatterTlvMessage.UnclosedContainer));
            }
            return node;
        }

        public TlvNode? Find(byte contextTag) =>
            Children.FirstOrDefault(c => c.Tag.Kind == TlvTagKind.Context && c.Tag.Value == contextTag);

        public TlvNode Get(byte contextTag) =>
            Find(contextTag) ?? throw new InvalidDataException(MatterTlvMessages.Format(MatterTlvMessage.MissingField, contextTag));

        public ulong GetUInt(byte contextTag, ulong defaultValue = 0) =>
            Find(contextTag)?.UnsignedValue ?? defaultValue;

        public bool GetBool(byte contextTag, bool defaultValue = false) =>
            Find(contextTag)?.BoolValue ?? defaultValue;
    }
}
