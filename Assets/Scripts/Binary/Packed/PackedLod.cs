#if UNITY_EDITOR
#nullable enable

using System.Collections.Generic;
using MessagePack;
using UnityEngine;

namespace Assets.Scripts.Binary
{
    [MessagePackObject]
    public sealed class PackedLod
    {
        [Key(0)]
        public Vector3 Bounds { get; set; }

        [Key(1)]
        public List<int> Primitives { get; set; } = new();
    }
}
#endif