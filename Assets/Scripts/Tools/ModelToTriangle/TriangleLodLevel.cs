#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Assets.Scripts.Tools.ModelToTriangle
{
    [Serializable]
    public sealed class TriangleLodLevel
    {
        public bool Enabled = true;

        public string Suffix = "_LOD0";

        public bool AutoBounds = true;

        public Vector3 Bounds = new(1f, 1f, 1f);

        public float Flatness = 0.01f;

        public float MinSize = 0.0001f;

        public bool MergeRegions = true;

        public bool DoubleSided;

        public bool UseQuads = true;
    }
}
#endif