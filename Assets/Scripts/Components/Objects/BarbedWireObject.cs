using System;
using System.Collections.Generic;
using Assets.Scripts.Enums;
using Assets.Scripts.Yaml;
using UnityEngine;

namespace Assets.Scripts.Components.Objects
{
    public class BarbedWireObject : ObjectBase
    {
        public override ObjectType ObjectType => ObjectType.BarbedWire;

        public List<RoleTypeId> RoleWhiteList;

        public bool AllowJailbirdPassThrough = true;

        public bool Allow096ChargePassThrough = true;

        public float EffectDuration { get; set; } = 0.05f;

        public byte EffectIntensity { get; set; } = 1;

        public bool AddEffectDuration { get; set; }

        public override void Compile(Transform root)
        {
            base.Compile(root);
            Properties = new()
            {
                ["RoleWhiteList"] = RoleWhiteList,
                ["AllowJailbirdPassThrough"] = AllowJailbirdPassThrough,
                ["Allow096ChargePassThrough"] = Allow096ChargePassThrough,
                ["EffectDuration"] = EffectDuration,
                ["EffectIntensity"] = EffectIntensity,
                ["AddEffectDuration"] = AddEffectDuration
            };
        }

        public override void Decompile(Transform root)
        {
            base.Decompile(root);

            RoleWhiteList = Properties.TryGetValue("RoleWhiteList", out object list) ? YamlHelpers.ParseObject<List<RoleTypeId>>(list) : new();
            AllowJailbirdPassThrough = Properties.TryGetValue("AllowJailbirdPassThrough", out object jail) && Convert.ToBoolean(jail);
            Allow096ChargePassThrough = Properties.TryGetValue("Allow096ChargePassThrough", out object scp) && Convert.ToBoolean(scp);
            EffectDuration = Properties.TryGetValue("EffectDuration", out object duration) ? Convert.ToSingle(duration) : default;
            EffectIntensity = Properties.TryGetValue("EffectIntensity", out object intensity) ? Convert.ToByte(intensity) : default;
            AddEffectDuration = Properties.TryGetValue("AddEffectDuration", out object add) && Convert.ToBoolean(add);
        }
    }
}