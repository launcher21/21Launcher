namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Translates common function names delivered by the sources (mostly English, e.g. HA entity names) for display.
    /// Only exact names (optionally followed by a number, e.g. "Siren 2") are translated; unknown names stay as they are.
    /// The stored source name is never changed (keyword detection like restart/maintenance relies on it).
    /// </summary>
    internal static class DeviceFunctionNames
    {
        private static readonly Dictionary<string, int> Known = new(StringComparer.OrdinalIgnoreCase)
        {
            ["spotlight"] = Resource.String.FunctionNameSpotlight,
            ["floodlight"] = Resource.String.FunctionNameFloodlight,
            ["flood light"] = Resource.String.FunctionNameFloodlight,
            ["light"] = Resource.String.FunctionNameLight,
            ["camera"] = Resource.String.DeviceTypeCamera,
            ["siren"] = Resource.String.FunctionNameSiren,
            ["motion detection"] = Resource.String.FunctionNameMotionDetection,
            ["motion detection enabled"] = Resource.String.FunctionNameMotionDetection,
            ["motion"] = Resource.String.FunctionNameMotionDetection,
            ["person detection"] = Resource.String.FunctionNamePersonDetection,
            ["vehicle detection"] = Resource.String.FunctionNameVehicleDetection,
            ["pet detection"] = Resource.String.FunctionNamePetDetection,
            ["sound detection"] = Resource.String.FunctionNameSoundDetection,
            ["privacy mode"] = Resource.String.FunctionNamePrivacyMode,
            ["privacy"] = Resource.String.FunctionNamePrivacyMode,
            ["night vision"] = Resource.String.FunctionNameNightVision,
            ["infrared"] = Resource.String.FunctionNameInfrared,
            ["infrared lights"] = Resource.String.FunctionNameInfrared,
            ["ir lights"] = Resource.String.FunctionNameInfrared,
            ["ir light"] = Resource.String.FunctionNameInfrared,
            ["status led"] = Resource.String.FunctionNameStatusLed,
            ["status light"] = Resource.String.FunctionNameStatusLed,
            ["record"] = Resource.String.CameraRecording,
            ["recording"] = Resource.String.CameraRecording,
            ["record audio"] = Resource.String.FunctionNameRecordAudio,
            ["audio recording"] = Resource.String.FunctionNameRecordAudio,
            ["microphone"] = Resource.String.FunctionNameMicrophone,
            ["auto tracking"] = Resource.String.FunctionNameAutoTracking,
            ["email on event"] = Resource.String.FunctionNameEmail,
            ["push notifications"] = Resource.String.Notifications,
            ["notifications"] = Resource.String.Notifications,
            ["doorbell"] = Resource.String.FunctionNameDoorbell,
            ["chime"] = Resource.String.FunctionNameChime,
            ["restart"] = Resource.String.FunctionNameRestart,
            ["reboot"] = Resource.String.FunctionNameRestart,
            ["reconnect"] = Resource.String.FunctionNameReconnect,
            ["identify"] = Resource.String.FunctionNameIdentify,
            ["child lock"] = Resource.String.FunctionNameChildLock,
            ["do not disturb"] = Resource.String.FunctionNameDoNotDisturb,
            ["volume"] = Resource.String.MediaVolume,
            ["mute"] = Resource.String.MediaMute,
            ["brightness"] = Resource.String.Brightness,
            ["snapshot"] = Resource.String.FunctionNameSnapshot,
            ["take snapshot"] = Resource.String.FunctionNameSnapshot,
        };

        public static string Localize(string name) =>
            DeviceFunctionNameFormatter.Localize(name, Known,
                static resource => Android.App.Application.Context.GetString(resource));
    }
}
