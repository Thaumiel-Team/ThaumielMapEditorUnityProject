using Assets.Scripts.Enums;
using Assets.Scripts.Lockers;
using System;

namespace Assets.Scripts.Components.Objects.Lockers
{
    public class PersonnelLocker : LockerObject
    {
        public override LockerType LockerType { get; set; } = LockerType.PersonnelLocker;

        protected override LockerChamber[] CreateDefaultChambers()
        {
            static LockerChamber Chamber(uint index, ItemType item, string name) => new()
            {
                Name = name,
                Index = index,
                Permissions = DoorPermissionFlags.ArmoryLevelTwo,
                Data = new()
                {
                    new ChamberData
                    {
                        ItemType = item,
                        SpawnPercent = 100f,
                        AmountToSpawn = 1
                    }
                }
            };

            return new[]
            {
                Chamber(0, ItemType.GunE11SR, "Main Chamber"),
                Chamber(1, ItemType.Ammo556x45, "Drawer"),
            };
        }
    }
}