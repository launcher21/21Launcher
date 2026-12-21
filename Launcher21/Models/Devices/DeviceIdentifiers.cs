namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Builds stable, source-independent device identifiers (used by Hue, Matter and future integrations).
    /// Format: "{source}:{connectionId}:{sourceId}" (connectionId optional).
    /// </summary>
    public static class DeviceIdentifiers
    {
        private const char Separator = ':';

        public static string Build(DeviceSourceType sourceType, string sourceId, string? connectionId = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
            string source = sourceType.ToString().ToLowerInvariant();
            return string.IsNullOrEmpty(connectionId)
                ? $"{source}{Separator}{sourceId}"
                : $"{source}{Separator}{connectionId}{Separator}{sourceId}";
        }
    }
}
