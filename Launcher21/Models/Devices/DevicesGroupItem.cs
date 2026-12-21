using Android.Runtime;

namespace Launcher21.Models.Devices
{
    public class GroupItem : Java.Lang.Object
    {
        protected GroupItem(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer) { }
        public DeviceGroup Group { get; }
        public string? CustomGroupName { get; }
        public string? Category { get; private set; }
        public string Title { get; private set; } = string.Empty;
        public bool Expanded { get; set; }
        public bool IsSelected { get; set; }
        public bool IsPowerOn { get; set; }
        public bool AnyOnline { get; set; }
        public bool HasPowerDevices { get; set; }
        public bool HasSelectableDevices { get; set; }
        public bool HasWarning { get; set; }
        public bool HasToCheck { get; set; }
        public int ControlsKey { get; set; }

        /// <summary>
        /// Unique ID for the group. Uses CustomGroupName if set, otherwise the Group enum.
        /// </summary>
        public string ID => !string.IsNullOrEmpty(Category)
            ? $"CategoryGroup_{Category}"
            : !string.IsNullOrEmpty(CustomGroupName) 
            ? $"CustomGroup_{CustomGroupName}" 
            : $"Group_{Group}";

        /// <summary>
        /// Creates a GroupItem that groups devices by category (used in room lists).
        /// </summary>
        public static GroupItem ForCategory(string category, string title, bool expanded, bool isSelected, bool isPowerOn, bool anyOnline, bool hasPowerDevices, bool hasSelectableDevices, bool hasWarning, bool hasToCheck)
            => new(DeviceGroup.None, null, expanded, isSelected, isPowerOn, anyOnline, hasPowerDevices, hasSelectableDevices, hasWarning, hasToCheck)
            {
                Category = category,
                Title = title
            };

        /// <summary>
        /// Creates a GroupItem for a built-in DeviceGroup enum value.
        /// </summary>
        public GroupItem(DeviceGroup group, bool expanded, bool isSelected, bool isPowerOn, bool anyOnline, bool hasPowerDevices = true, bool hasSelectableDevices = true, bool hasWarning = false, bool hasToCheck = false)
            : this(group, null, expanded, isSelected, isPowerOn, anyOnline, hasPowerDevices, hasSelectableDevices, hasWarning, hasToCheck)
        {
        }


        /// <summary>
        /// Creates a GroupItem with optional custom group name.
        /// </summary>
        public GroupItem(DeviceGroup group, string? customGroupName, bool expanded, bool isSelected, bool isPowerOn, bool anyOnline, bool hasPowerDevices = true, bool hasSelectableDevices = true, bool hasWarning = false, bool hasToCheck = false)
            : base()
        {
            Group = group;
            CustomGroupName = customGroupName;
            
            // Use custom group name if provided, otherwise localize the enum value
            if (!string.IsNullOrEmpty(customGroupName))
            {
                Title = customGroupName;
            }
            else
            {
                string resourceName = $"DeviceGroup{group}";
                var context = Android.App.Application.Context;
                int resourceId = context.Resources?.GetIdentifier(resourceName, "string", context.PackageName) ?? 0;
                Title = resourceId != 0 ? context.GetString(resourceId) : group.ToString();
            }

            Expanded = expanded;
            IsSelected = isSelected;
            IsPowerOn = isPowerOn;
            AnyOnline = anyOnline;
            HasPowerDevices = hasPowerDevices;
            HasSelectableDevices = hasSelectableDevices;
            HasWarning = hasWarning;
            HasToCheck = hasToCheck;
        }
    }

    /// <summary>
    /// Invisible placeholder item inserted in multi-column grid layouts
    /// to ensure GroupItem headers always start on the left column.
    /// </summary>
    public sealed class SpacerItem
    {
        public static readonly SpacerItem Instance = new();
    }
}
