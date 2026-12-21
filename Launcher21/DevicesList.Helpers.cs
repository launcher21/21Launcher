using Launcher21.Models.Devices;

namespace Launcher21
{
    public partial class DevicesList
    {
        /// <summary>
        /// Get localized group name for display
        /// </summary>
        private string GetLocalizedGroupName(DeviceGroup group)
        {
            return group switch
            {
                DeviceGroup.None => Resources?.GetString(Resource.String.DeviceGroupNone) ?? "-",
                DeviceGroup.LivingRoom => Resources?.GetString(Resource.String.DeviceGroupLivingRoom) ?? "Living Room",
                DeviceGroup.Kitchen => Resources?.GetString(Resource.String.DeviceGroupKitchen) ?? "Kitchen",
                DeviceGroup.DiningRoom => Resources?.GetString(Resource.String.DeviceGroupDiningRoom) ?? "Dining Room",
                DeviceGroup.Bedroom => Resources?.GetString(Resource.String.DeviceGroupBedroom) ?? "Bedroom",
                DeviceGroup.Bathroom => Resources?.GetString(Resource.String.DeviceGroupBathroom) ?? "Bathroom",
                DeviceGroup.Bath => Resources?.GetString(Resource.String.DeviceGroupBath) ?? "Bath",
                DeviceGroup.Toilet => Resources?.GetString(Resource.String.DeviceGroupToilet) ?? "Toilet",
                DeviceGroup.Hallway => Resources?.GetString(Resource.String.DeviceGroupHallway) ?? "Hallway",
                DeviceGroup.Stairway => Resources?.GetString(Resource.String.DeviceGroupStairway) ?? "Stairway",
                DeviceGroup.Office => Resources?.GetString(Resource.String.DeviceGroupOffice) ?? "Office",
                DeviceGroup.Workroom => Resources?.GetString(Resource.String.DeviceGroupWorkroom) ?? "Workroom",
                DeviceGroup.Childroom => Resources?.GetString(Resource.String.DeviceGroupChildroom) ?? "Children's Room",
                DeviceGroup.Guestroom => Resources?.GetString(Resource.String.DeviceGroupGuestroom) ?? "Guest Room",
                DeviceGroup.Basement => Resources?.GetString(Resource.String.DeviceGroupBasement) ?? "Basement",
                DeviceGroup.Laundry => Resources?.GetString(Resource.String.DeviceGroupLaundry) ?? "Laundry Room",
                DeviceGroup.Heating => Resources?.GetString(Resource.String.DeviceGroupHeating) ?? "Heating",
                DeviceGroup.Storage => Resources?.GetString(Resource.String.DeviceGroupStorage) ?? "Storage",
                DeviceGroup.Workshop => Resources?.GetString(Resource.String.DeviceGroupWorkshop) ?? "Workshop",
                DeviceGroup.Outdoor => Resources?.GetString(Resource.String.DeviceGroupOutdoor) ?? "Outdoor Area",
                DeviceGroup.Terrace => Resources?.GetString(Resource.String.DeviceGroupTerrace) ?? "Terrace",
                DeviceGroup.Garden => Resources?.GetString(Resource.String.DeviceGroupGarden) ?? "Garden",
                DeviceGroup.Conservatory => Resources?.GetString(Resource.String.DeviceGroupConservatory) ?? "Conservatory",
                DeviceGroup.Garage => Resources?.GetString(Resource.String.DeviceGroupGarage) ?? "Garage",
                DeviceGroup.Carport => Resources?.GetString(Resource.String.DeviceGroupCarport) ?? "Carport",
                DeviceGroup.GardenHouse => Resources?.GetString(Resource.String.DeviceGroupGardenHouse) ?? "Garden House",
                DeviceGroup.Car => Resources?.GetString(Resource.String.DeviceGroupCar) ?? "Car",
                DeviceGroup.Van => Resources?.GetString(Resource.String.DeviceGroupVan) ?? "Van",
                DeviceGroup.Camper => Resources?.GetString(Resource.String.DeviceGroupCamper) ?? "Camper",
                DeviceGroup.RV => Resources?.GetString(Resource.String.DeviceGroupRV) ?? "RV",
                DeviceGroup.Caravan => Resources?.GetString(Resource.String.DeviceGroupCaravan) ?? "Caravan",
                DeviceGroup.Vehicle => Resources?.GetString(Resource.String.DeviceGroupVehicle) ?? "Vehicle",
                DeviceGroup.System => Resources?.GetString(Resource.String.DeviceGroupSystem) ?? "System",
                DeviceGroup.Technology => Resources?.GetString(Resource.String.DeviceGroupTechnology) ?? "Technology",
                DeviceGroup.Security => Resources?.GetString(Resource.String.DeviceGroupSecurity) ?? "Security",
                DeviceGroup.Climate => Resources?.GetString(Resource.String.DeviceGroupClimate) ?? "Climate",
                DeviceGroup.Water => Resources?.GetString(Resource.String.DeviceGroupWater) ?? "Water",
                DeviceGroup.Gas => Resources?.GetString(Resource.String.DeviceGroupGas) ?? "Gas",
                DeviceGroup.Electricity => Resources?.GetString(Resource.String.DeviceGroupElectricity) ?? "Electricity",
                DeviceGroup.Battery => Resources?.GetString(Resource.String.DeviceGroupBattery) ?? "Battery",
                DeviceGroup.Solar => Resources?.GetString(Resource.String.DeviceGroupSolar) ?? "Solar",
                DeviceGroup.Light => Resources?.GetString(Resource.String.DeviceGroupLight) ?? "Light",
                DeviceGroup.Indoor => Resources?.GetString(Resource.String.DeviceGroupIndoor) ?? "Indoor",
                DeviceGroup.Outside => Resources?.GetString(Resource.String.DeviceGroupOutside) ?? "Outside",
                DeviceGroup.Other => Resources?.GetString(Resource.String.DeviceGroupOther) ?? "Other",
                _ => group.ToString()
            };
        }
    }
}
