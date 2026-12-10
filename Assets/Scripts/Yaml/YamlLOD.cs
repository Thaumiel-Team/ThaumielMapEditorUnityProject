#if UNITY_EDITOR
using Assets.Scripts.Enums;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Assets.Scripts.Yaml
{
    [Serializable]
    public class YamlLOD
    {
        [field: SerializeField]
        public Vector3 Bounds { get; set; }
        
        [field: SerializeField]
        public List<PrimitiveToyType> Primitives { get; set; }
    }
}
#endif