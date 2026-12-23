using System.Globalization;

namespace Launcher21.Models.Devices.Matter;

internal enum MatterCommissioningMessage
{
    DeviceNotFound,
    AddNocEmpty,
    AddNocRejected,
    CsrEmpty,
    CsrNonceMismatch,
    CsrInvalidKey,
    CsrInvalid,
    WifiRejected,
    StepFailed
}

internal static class MatterCommissioningMessages
{
    internal static string Format(MatterCommissioningMessage message, params object[] args)
    {
#if ANDROID
        int resource = message switch
        {
            MatterCommissioningMessage.DeviceNotFound => Resource.String.MatterErrorDeviceNotFoundOperational,
            MatterCommissioningMessage.AddNocEmpty => Resource.String.MatterCommissionAddNocEmpty,
            MatterCommissioningMessage.AddNocRejected => Resource.String.MatterCommissionAddNocRejected,
            MatterCommissioningMessage.CsrEmpty => Resource.String.MatterCommissionCsrEmpty,
            MatterCommissioningMessage.CsrNonceMismatch => Resource.String.MatterCommissionCsrNonceMismatch,
            MatterCommissioningMessage.CsrInvalidKey => Resource.String.MatterCommissionCsrInvalidKey,
            MatterCommissioningMessage.CsrInvalid => Resource.String.MatterCommissionCsrInvalid,
            MatterCommissioningMessage.WifiRejected => Resource.String.MatterCommissionWifiRejected,
            MatterCommissioningMessage.StepFailed => Resource.String.MatterCommissionStepFailed,
            _ => throw new ArgumentOutOfRangeException(nameof(message))
        };
        string template = Android.App.Application.Context.GetString(resource);
#else
        string template = message switch
        {
            MatterCommissioningMessage.DeviceNotFound => "Device not found in operational network (mDNS _matter._tcp).",
            MatterCommissioningMessage.AddNocEmpty => "AddNOC returned no response data.",
            MatterCommissioningMessage.AddNocRejected => "AddNOC rejected (status code {0}).",
            MatterCommissioningMessage.CsrEmpty => "CSRResponse returned no data.",
            MatterCommissioningMessage.CsrNonceMismatch => "CSR nonce does not match.",
            MatterCommissioningMessage.CsrInvalidKey => "CSR does not contain a P-256 key.",
            MatterCommissioningMessage.CsrInvalid => "Invalid CSR.",
            MatterCommissioningMessage.WifiRejected => "Wi-Fi password rejected by the device (AuthFailure).",
            MatterCommissioningMessage.StepFailed => "{0} failed (error code {1}).",
            _ => throw new ArgumentOutOfRangeException(nameof(message))
        };
#endif
        return string.Format(CultureInfo.CurrentCulture, template, args);
    }
}
