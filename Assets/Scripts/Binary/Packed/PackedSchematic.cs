#if UNITY_EDITOR
#nullable enable

using System;
using System.Collections.Generic;
using MessagePack;
using UnityEngine;

namespace Assets.Scripts.Binary
{
    [MessagePackObject]
    public sealed class PackedSchematic
    {
        [Key(0)]
        public int RootObjectId { get; set; }

        [Key(1)]
        public string FileName { get; set; } = string.Empty;

        [Key(2)]
        public Quaternion Rotation { get; set; }

        [Key(3)]
        public Vector3 Scale { get; set; }

        [Key(4)]
        public List<PackedObject> Objects { get; set; } = new();

        [Key(5)]
        public List<PackedObject> ServerSideObjects { get; set; } = new();

        [Key(6)]
        public List<PackedLod> Lod { get; set; } = new();

        [Key(7)]
        public Dictionary<string, string> Info { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
#endif