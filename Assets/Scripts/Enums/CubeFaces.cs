#if UNITY_EDITOR
using System;

namespace Assets.Scripts.Enums
{
    [Flags]
    public enum CubeFaces
    {
        None = 0,
        Right = 1 << 0,
        Left = 1 << 1,
        Top = 1 << 2,
        Bottom = 1 << 3,
        Forward = 1 << 4,
        Back = 1 << 5,
        All = Right | Left | Top | Bottom | Forward | Back
    }
}
#endif