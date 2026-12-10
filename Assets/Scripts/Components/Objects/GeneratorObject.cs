using Assets.Scripts.Enums;
using Assets.Scripts.Yaml;
using System;
using UnityEngine;

namespace Assets.Scripts.Components.Objects
{
    public class GeneratorObject : ObjectBase
    {
        public override ObjectType ObjectType => ObjectType.Generator;

        public bool Locked;

        public override void Compile(Transform root)
        {
            base.Compile(root);
            Properties = new()
            {
                ["Locked"] = Locked
            };
        }

        public override void Decompile(Transform root)
        {
            base.Decompile(root);
            Locked = Properties.TryGetValue("Locked", out object locked) ? Convert.ToBoolean(locked) : default;
        }
    }
}