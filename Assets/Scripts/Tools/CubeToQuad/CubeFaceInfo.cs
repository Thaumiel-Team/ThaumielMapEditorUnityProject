#if UNITY_EDITOR
using Assets.Scripts.Enums;
using UnityEngine;

namespace Assets.Scripts.Tools.CubeToQuad
{
    public readonly struct CubeFaceInfo
    {
        public CubeFaces Face { get; }
        public string DisplayName { get; }
        public string ShortName { get; }
        public Vector3 Normal { get; }
        public Vector3 Up { get; }
        public Vector3 WidthAxis { get; }
        public Vector3 HeightAxis { get; }

        public CubeFaceInfo(CubeFaces face, string displayName, string shortName, Vector3 normal, Vector3 up, Vector3 widthAxis, Vector3 heightAxis)
        {
            Face = face;
            DisplayName = displayName;
            ShortName = shortName;
            Normal = normal;
            Up = up;
            WidthAxis = widthAxis;
            HeightAxis = heightAxis;
        }
    }
}
#endif