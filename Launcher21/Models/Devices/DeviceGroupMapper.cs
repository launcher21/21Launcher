namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Maps free-form room/area names of external sources (Hue rooms, Home Assistant areas, ...)
    /// to the built-in <see cref="DeviceGroup"/> values. Unknown names become custom groups.
    /// </summary>
    public static class DeviceGroupMapper
    {
        private static readonly Dictionary<string, DeviceGroup> NameToGroup = new(StringComparer.OrdinalIgnoreCase)
        {
            // English (Hue archetypes, HA defaults)
            { "living room", DeviceGroup.LivingRoom }, { "living_room", DeviceGroup.LivingRoom }, { "lounge", DeviceGroup.LivingRoom }, { "tv", DeviceGroup.LivingRoom },
            { "kitchen", DeviceGroup.Kitchen },
            { "dining", DeviceGroup.DiningRoom }, { "dining room", DeviceGroup.DiningRoom },
            { "bedroom", DeviceGroup.Bedroom }, { "nursery", DeviceGroup.Bedroom },
            { "kids bedroom", DeviceGroup.Childroom }, { "kids room", DeviceGroup.Childroom }, { "children's room", DeviceGroup.Childroom },
            { "bathroom", DeviceGroup.Bathroom }, { "bath", DeviceGroup.Bath },
            { "toilet", DeviceGroup.Toilet }, { "wc", DeviceGroup.Toilet },
            { "hallway", DeviceGroup.Hallway }, { "hall", DeviceGroup.Hallway },
            { "staircase", DeviceGroup.Stairway }, { "stairway", DeviceGroup.Stairway },
            { "office", DeviceGroup.Office }, { "computer", DeviceGroup.Office }, { "studio", DeviceGroup.Office },
            { "gym", DeviceGroup.Workroom }, { "workroom", DeviceGroup.Workroom },
            { "guest room", DeviceGroup.Guestroom },
            { "garage", DeviceGroup.Garage },
            { "terrace", DeviceGroup.Terrace }, { "balcony", DeviceGroup.Terrace },
            { "garden", DeviceGroup.Garden }, { "barbecue", DeviceGroup.Garden },
            { "carport", DeviceGroup.Carport },
            { "front door", DeviceGroup.Outdoor }, { "driveway", DeviceGroup.Outdoor }, { "porch", DeviceGroup.Outdoor }, { "pool", DeviceGroup.Outdoor }, { "outdoor", DeviceGroup.Outdoor },
            { "attic", DeviceGroup.Basement }, { "basement", DeviceGroup.Basement },
            { "closet", DeviceGroup.Storage }, { "storage", DeviceGroup.Storage },
            { "laundry room", DeviceGroup.Laundry }, { "laundry", DeviceGroup.Laundry },
            { "workshop", DeviceGroup.Workshop },
            { "conservatory", DeviceGroup.Conservatory },
            { "other", DeviceGroup.Other },
            // German (typical HA area names)
            { "wohnzimmer", DeviceGroup.LivingRoom }, { "küche", DeviceGroup.Kitchen }, { "esszimmer", DeviceGroup.DiningRoom },
            { "schlafzimmer", DeviceGroup.Bedroom }, { "badezimmer", DeviceGroup.Bathroom }, { "bad", DeviceGroup.Bath },
            { "toilette", DeviceGroup.Toilet }, { "gäste-wc", DeviceGroup.Toilet }, { "flur", DeviceGroup.Hallway }, { "diele", DeviceGroup.Hallway },
            { "treppenhaus", DeviceGroup.Stairway }, { "büro", DeviceGroup.Office }, { "arbeitszimmer", DeviceGroup.Workroom },
            { "kinderzimmer", DeviceGroup.Childroom }, { "gästezimmer", DeviceGroup.Guestroom }, { "keller", DeviceGroup.Basement },
            { "waschküche", DeviceGroup.Laundry }, { "hauswirtschaftsraum", DeviceGroup.Laundry }, { "heizungsraum", DeviceGroup.Heating },
            { "abstellraum", DeviceGroup.Storage }, { "werkstatt", DeviceGroup.Workshop }, { "terrasse", DeviceGroup.Terrace },
            { "balkon", DeviceGroup.Terrace }, { "garten", DeviceGroup.Garden }, { "wintergarten", DeviceGroup.Conservatory },
            { "gartenhaus", DeviceGroup.GardenHouse }, { "dachboden", DeviceGroup.Basement }, { "außen", DeviceGroup.Outside },
        };

        /// <summary>
        /// Resolves a room/area. Tries the standardized type (e.g. Hue archetype) first, then the free name.
        /// Returns a built-in group, or <see cref="DeviceGroup.None"/> plus the name as custom group.
        /// </summary>
        public static (DeviceGroup Group, string? CustomGroupName) Resolve(string? areaName, string? areaType = null)
        {
            if (TryMap(areaType, out var byType)) return (byType, null);
            if (TryMap(areaName, out var byName)) return (byName, null);
            return string.IsNullOrWhiteSpace(areaName) ? (DeviceGroup.None, null) : (DeviceGroup.None, areaName.Trim());
        }

        /// <summary>
        /// Applies a source room/area to a device. Unknown names are registered as custom groups.
        /// The original area name is kept in SourceMetadata.
        /// </summary>
        public static void Apply(DeviceItem device, string? areaName, string? areaType = null, IDeviceRegistry? registry = null)
        {
            var (group, custom) = Resolve(areaName, areaType);
            if (group != DeviceGroup.None)
                custom = GetLocalizedName(group);
            if (!string.IsNullOrEmpty(custom))
            {
                (registry ?? DataPoolDeviceRegistry.Default).AddCustomGroup(custom);
                device.CustomGroupName = custom;
                device.Group = DeviceGroup.Other;
            }
            device.SourceMetadata.SetValue(SourceMetadataKeys.SourceArea, areaName);
        }

        /// <summary>
        /// Localized room name of a built-in group (used to convert it into a named room).
        /// </summary>
        public static string GetLocalizedName(DeviceGroup group)
        {
            var context = Android.App.Application.Context;
            int id = context.Resources?.GetIdentifier($"DeviceGroup{group}", "string", context.PackageName) ?? 0;
            string? s = id != 0 ? context.Resources?.GetString(id) : null;
            return string.IsNullOrEmpty(s) ? group.ToString() : s;
        }

        private static bool TryMap(string? value, out DeviceGroup group)
        {
            group = DeviceGroup.None;
            if (string.IsNullOrWhiteSpace(value)) return false;
            var key = value.Trim();
            return NameToGroup.TryGetValue(key, out group) || NameToGroup.TryGetValue(key.Replace('_', ' '), out group);
        }
    }
}
