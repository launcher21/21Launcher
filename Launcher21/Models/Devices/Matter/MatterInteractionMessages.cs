using System.Globalization;

namespace Launcher21.Models.Devices.Matter;

internal enum MatterInteractionMessage
{
    SubscriptionRejected,
    UnexpectedResponse,
    TimedRequestRejected,
    EmptyInvokeResponse,
    CommandRejected,
    EmptyReadResponse,
    AttributeUnreadable,
    AttributeWriteRejected,
    DeviceStatus
}

internal static class MatterInteractionMessages
{
    internal static string Format(MatterInteractionMessage message, params object[] args)
    {
#if ANDROID
        int resource = message switch
        {
            MatterInteractionMessage.SubscriptionRejected => Resource.String.MatterInteractionSubscriptionRejected,
            MatterInteractionMessage.UnexpectedResponse => Resource.String.MatterInteractionUnexpectedResponse,
            MatterInteractionMessage.TimedRequestRejected => Resource.String.MatterInteractionTimedRequestRejected,
            MatterInteractionMessage.EmptyInvokeResponse => Resource.String.MatterInteractionEmptyInvokeResponse,
            MatterInteractionMessage.CommandRejected => Resource.String.MatterInteractionCommandRejected,
            MatterInteractionMessage.EmptyReadResponse => Resource.String.MatterInteractionEmptyReadResponse,
            MatterInteractionMessage.AttributeUnreadable => Resource.String.MatterInteractionAttributeUnreadable,
            MatterInteractionMessage.AttributeWriteRejected => Resource.String.MatterInteractionAttributeWriteRejected,
            MatterInteractionMessage.DeviceStatus => Resource.String.MatterInteractionDeviceStatus,
            _ => throw new ArgumentOutOfRangeException(nameof(message))
        };
        string template = Android.App.Application.Context.GetString(resource);
#else
        string template = message switch
        {
            MatterInteractionMessage.SubscriptionRejected => "Subscription rejected (status 0x{0:X2}).",
            MatterInteractionMessage.UnexpectedResponse => "Unexpected response (opcode 0x{0:X2}).",
            MatterInteractionMessage.TimedRequestRejected => "Timed request rejected (status 0x{0:X2}).",
            MatterInteractionMessage.EmptyInvokeResponse => "InvokeResponse has no entry.",
            MatterInteractionMessage.CommandRejected => "Command 0x{0:X} rejected (status 0x{1:X2}).",
            MatterInteractionMessage.EmptyReadResponse => "No response to read request.",
            MatterInteractionMessage.AttributeUnreadable => "Attribute 0x{0:X} cannot be read (status 0x{1:X2}).",
            MatterInteractionMessage.AttributeWriteRejected => "Write to attribute 0x{0:X} rejected (status 0x{1:X2}).",
            MatterInteractionMessage.DeviceStatus => "Device responded with status 0x{0:X2}.",
            _ => throw new ArgumentOutOfRangeException(nameof(message))
        };
#endif
        return string.Format(CultureInfo.CurrentCulture, template, args);
    }
}
