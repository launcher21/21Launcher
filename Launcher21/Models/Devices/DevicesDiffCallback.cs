using AndroidX.RecyclerView.Widget;
using Launcher21.Models;
using Launcher21.Models.Devices;
using System;
using System.Collections.Generic;

namespace Launcher21.Models.Devices
{
    public sealed class DeviceDiffCallback : DiffUtil.Callback
    {
        private readonly List<object> _oldList;
        private readonly List<object> _newList;

        public DeviceDiffCallback(List<object> oldList, List<object> newList)
        {
            _oldList = oldList ?? [];
            _newList = newList ?? [];
        }

        public override int OldListSize => _oldList.Count;
        public override int NewListSize => _newList.Count;

        public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
        {
            if ((uint)oldItemPosition >= (uint)_oldList.Count || (uint)newItemPosition >= (uint)_newList.Count)
                return false;

            try
            {
                var oldItem = _oldList[oldItemPosition];
                var newItem = _newList[newItemPosition];

                if (oldItem is DeviceItem d1 && newItem is DeviceItem d2)
                    return d1.ID == d2.ID;
                if (oldItem is GroupItem g1 && newItem is GroupItem g2)
                    return g1.ID == g2.ID;
                if (oldItem is SpacerItem && newItem is SpacerItem)
                    return true;

                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        public override bool AreContentsTheSame(int oldItemPosition, int newItemPosition)
        {
            if ((uint)oldItemPosition >= (uint)_oldList.Count || (uint)newItemPosition >= (uint)_newList.Count)
                return false;

            try
            {
                var oldItemObj = _oldList[oldItemPosition];
                var newItemObj = _newList[newItemPosition];

                // If both lists reference the exact same mutable object, we cannot detect
                // in-place property mutations. Assume contents changed to force rebind.
                if (ReferenceEquals(oldItemObj, newItemObj))
                    return false;

                if (oldItemObj is DeviceItem oldItem && newItemObj is DeviceItem newItem)
                {
                    return oldItem.ID == newItem.ID
                        && oldItem.Label == newItem.Label
                        && oldItem.Favorite == newItem.Favorite
                        && oldItem.FavoriteButtonShow == newItem.FavoriteButtonShow
                        && oldItem.IsSelected == newItem.IsSelected
                        && oldItem.On == newItem.On
                        && oldItem.IsOnline == newItem.IsOnline
                        && oldItem.LightBrightness == newItem.LightBrightness
                        && oldItem.LightColor.ToArgb() == newItem.LightColor.ToArgb()
                        && oldItem.LightWhiteIntensity == newItem.LightWhiteIntensity
                        && oldItem.SensorValue == newItem.SensorValue
                        && oldItem.TargetTemperature == newItem.TargetTemperature;
                }
                
                if (oldItemObj is GroupItem g1 && newItemObj is GroupItem g2)
                {
                     return g1.Expanded == g2.Expanded 
                         && g1.IsSelected == g2.IsSelected 
                         && g1.IsPowerOn == g2.IsPowerOn
                         && g1.AnyOnline == g2.AnyOnline
                         && g1.ControlsKey == g2.ControlsKey;
                }
                
                if (oldItemObj is SpacerItem && newItemObj is SpacerItem)
                    return true;

                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }
    }
}
