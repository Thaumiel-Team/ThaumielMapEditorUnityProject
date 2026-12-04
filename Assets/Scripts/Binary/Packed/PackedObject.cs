#if UNITY_EDITOR
#nullable enable

using System.Collections.Generic;
using MessagePack;
using UnityEngine;

namespace Assets.Scripts.Binary
{
    [MessagePackObject]
    public sealed class PackedObject
    {
        [Key(0)]
        public int ObjectId { get; set; }

        [Key(1)]
        public int ParentId { get; set; }

        [Key(2)]
        public string Name { get; set; } = string.Empty;

        [Key(3)]
        public Vector3 Position { get; set; }

        [Key(4)]
        public Vector3 Scale { get; set; }

        [Key(5)]
        public Quaternion Rotation { get; set; }

        [Key(6)]
        public bool IsStatic { get; set; }

        [Key(7)]
        public float MovementSmoothing { get; set; }

        [Key(8)]
        public int ObjectType { get; set; }

        [Key(9)]
        public Dictionary<string, object?> Values { get; set; } = new();

        [Key(10)]
        public List<PackedTool> Tools { get; set; } = new();

        [Key(11)]
        public string AnimatorName { get; set; } = string.Empty;
    }
}
#endif