using System;

namespace Assets.Scripts.Enums
{
    [Flags]
    public enum ItemFlags
    {
        None = 0,
        Lethal = 1 << 0,
        Utility = 1 << 1,
        MilitaryEquipment = 1 << 2,
        Access = 1 << 3,
        SpecialWeapon = 1 << 4,
        Scp = 1 << 5,
        Throwable = 1 << 6,
        Medical = 1 << 7,
        Wearable = 1 << 8,
        Firearm = 1 << 9,
        Melee = 1 << 10,
        Deployable = 1 << 11,
        Ammunition = 1 << 12,
        Seasonal = 1 << 13,
        Consumable = 1 << 14,
        Metal = 1 << 15
    }
}