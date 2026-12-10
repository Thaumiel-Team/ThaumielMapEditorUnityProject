using Assets.Scripts.Enums;
using System;
using UnityEngine;

namespace Assets.Scripts.Components.Objects
{
    public class TeslaObject : ObjectBase
    {
        public override ObjectType ObjectType => ObjectType.Tesla;

        public float TriggerRange;

        public float IdleRange;

        public float WindupTime;

        public float CooldownTime;

        public override void Compile(Transform root)
        {
            base.Compile(root);
            Properties = new()
            {
                ["TriggerRange"] = TriggerRange,
                ["IdleRange"] = IdleRange,
                ["WindupTime"] = WindupTime,
                ["CooldownTime"] = CooldownTime
            };
        }

        public override void Decompile(Transform root)
        {
            base.Decompile(root);
            TriggerRange = Properties.TryGetValue("TriggerRange", out object triggerRange) ? Convert.ToSingle(triggerRange) : default;
            IdleRange = Properties.TryGetValue("IdleRange", out object idleRange) ? Convert.ToSingle(idleRange) : default;
            WindupTime = Properties.TryGetValue("WindupTime", out object windupTime) ? Convert.ToSingle(windupTime) : default;
            CooldownTime = Properties.TryGetValue("CooldownTime", out object cooldownTime) ? Convert.ToSingle(cooldownTime) : default;
        }
    }
}