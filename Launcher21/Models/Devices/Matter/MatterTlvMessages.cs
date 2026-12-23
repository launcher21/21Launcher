using System.Globalization;

namespace Launcher21.Models.Devices.Matter;

internal enum MatterTlvMessage
{
    NoOpenContainer,
    UnsupportedTag,
    WrongType,
    UnknownElement,
    UnclosedContainer,
    TruncatedData,
    EmptyData,
    MissingField
}

internal static class MatterTlvMessages
{
    internal static string Format(MatterTlvMessage message, params object[] args)
    {
#if ANDROID
        int resource = message switch
        {
            MatterTlvMessage.NoOpenContainer => Resource.String.MatterTlvNoOpenContainer,
            MatterTlvMessage.UnsupportedTag => Resource.String.MatterTlvUnsupportedTag,
            MatterTlvMessage.WrongType => Resource.String.MatterTlvWrongType,
            MatterTlvMessage.UnknownElement => Resource.String.MatterTlvUnknownElement,
            MatterTlvMessage.UnclosedContainer => Resource.String.MatterTlvUnclosedContainer,
            MatterTlvMessage.TruncatedData => Resource.String.MatterTlvTruncatedData,
            MatterTlvMessage.EmptyData => Resource.String.MatterTlvEmptyData,
            MatterTlvMessage.MissingField => Resource.String.MatterTlvMissingField,
            _ => throw new ArgumentOutOfRangeException(nameof(message))
        };
        string template = Android.App.Application.Context.GetString(resource);
#else
        string template = message switch
        {
            MatterTlvMessage.NoOpenContainer => "No open TLV container.",
            MatterTlvMessage.UnsupportedTag => "Tag type is not supported by the TLV writer.",
            MatterTlvMessage.WrongType => "TLV element is {0}, expected {1}.",
            MatterTlvMessage.UnknownElement => "Unknown TLV element type 0x{0:X2}.",
            MatterTlvMessage.UnclosedContainer => "TLV container is not closed.",
            MatterTlvMessage.TruncatedData => "TLV data is truncated.",
            MatterTlvMessage.EmptyData => "TLV data is empty.",
            MatterTlvMessage.MissingField => "TLV field {0} is missing.",
            _ => throw new ArgumentOutOfRangeException(nameof(message))
        };
#endif
        return string.Format(CultureInfo.CurrentCulture, template, args);
    }
}
