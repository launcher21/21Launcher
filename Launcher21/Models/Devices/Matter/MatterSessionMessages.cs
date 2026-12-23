using System.Globalization;

namespace Launcher21.Models.Devices.Matter;

internal enum MatterSessionMessage
{
    InvalidParameters,
    InvalidPakePoint,
    InvalidConfirmation,
    PaseRejected,
    Timeout,
    HandshakeAborted,
    UnexpectedMessage,
    InvalidSigmaKey,
    SigmaDecryptFailed,
    CertificateMismatch,
    InvalidSignature,
    CaseRejected
}

internal static class MatterSessionMessages
{
    internal static string Format(MatterSessionMessage message, params object[] args)
    {
#if ANDROID
        int resource = message switch
        {
            MatterSessionMessage.InvalidParameters => Resource.String.MatterSessionInvalidParameters,
            MatterSessionMessage.InvalidPakePoint => Resource.String.MatterSessionInvalidPakePoint,
            MatterSessionMessage.InvalidConfirmation => Resource.String.MatterSessionInvalidConfirmation,
            MatterSessionMessage.PaseRejected => Resource.String.MatterSessionPaseRejected,
            MatterSessionMessage.Timeout => Resource.String.MatterSessionTimeout,
            MatterSessionMessage.HandshakeAborted => Resource.String.MatterSessionHandshakeAborted,
            MatterSessionMessage.UnexpectedMessage => Resource.String.MatterSessionUnexpectedMessage,
            MatterSessionMessage.InvalidSigmaKey => Resource.String.MatterSessionInvalidSigmaKey,
            MatterSessionMessage.SigmaDecryptFailed => Resource.String.MatterSessionSigmaDecryptFailed,
            MatterSessionMessage.CertificateMismatch => Resource.String.MatterSessionCertificateMismatch,
            MatterSessionMessage.InvalidSignature => Resource.String.MatterSessionInvalidSignature,
            MatterSessionMessage.CaseRejected => Resource.String.MatterSessionCaseRejected,
            _ => throw new ArgumentOutOfRangeException(nameof(message))
        };
        string template = Android.App.Application.Context.GetString(resource);
#else
        string template = message switch
        {
            MatterSessionMessage.InvalidParameters => "Invalid PBKDF parameters from the device.",
            MatterSessionMessage.InvalidPakePoint => "Invalid point in the Pake2 message from the device.",
            MatterSessionMessage.InvalidConfirmation => "Invalid device confirmation (incorrect setup code?).",
            MatterSessionMessage.PaseRejected => "PASE rejected by the device.",
            MatterSessionMessage.Timeout => "Secure session (waiting for opcode 0x{0:X2}): {1}",
            MatterSessionMessage.HandshakeAborted => "Device aborted the secure handshake with a StatusReport.",
            MatterSessionMessage.UnexpectedMessage => "Unexpected message (opcode 0x{0:X2}).",
            MatterSessionMessage.InvalidSigmaKey => "Invalid ephemeral key in Sigma2.",
            MatterSessionMessage.SigmaDecryptFailed => "Could not decrypt Sigma2.",
            MatterSessionMessage.CertificateMismatch => "Device certificate does not match the fabric.",
            MatterSessionMessage.InvalidSignature => "Invalid device signature.",
            MatterSessionMessage.CaseRejected => "CASE rejected by the device.",
            _ => throw new ArgumentOutOfRangeException(nameof(message))
        };
#endif
        return string.Format(CultureInfo.CurrentCulture, template, args);
    }
}
