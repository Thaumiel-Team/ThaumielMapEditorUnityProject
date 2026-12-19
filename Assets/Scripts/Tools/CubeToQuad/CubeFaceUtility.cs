#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using Assets.Scripts.Enums;
using UnityEngine;

namespace Assets.Scripts.Tools.CubeToQuad
{
    public static class CubeFaceUtility
    {
        public static readonly CubeFaceInfo[] All =
        {
            new(CubeFaces.Right, "Right (+X)", "+X", Vector3.right, Vector3.up, Vector3.forward, Vector3.up),
            new(CubeFaces.Left, "Left (-X)", "-X", Vector3.left, Vector3.up, Vector3.forward, Vector3.up),
            new(CubeFaces.Top, "Top (+Y)", "+Y", Vector3.up, Vector3.forward, Vector3.right, Vector3.forward),
            new(CubeFaces.Bottom, "Bottom (-Y)", "-Y", Vector3.down, Vector3.forward, Vector3.right, Vector3.forward),
            new(CubeFaces.Forward, "Forward (+Z)", "+Z", Vector3.forward, Vector3.up, Vector3.right, Vector3.up),
            new(CubeFaces.Back, "Back (-Z)", "-Z", Vector3.back, Vector3.up, Vector3.right, Vector3.up)
        };

        public static IEnumerable<CubeFaceInfo> Enumerate(CubeFaces faces)
        {
            foreach (CubeFaceInfo info in All)
            {
                if ((faces & info.Face) != 0)
                    yield return info;
            }
        }

        public static bool TryGet(CubeFaces face, out CubeFaceInfo info)
        {
            foreach (CubeFaceInfo candidate in All)
            {
                if (candidate.Face != face)
                    continue;

                info = candidate;
                return true;
            }

            info = default;
            return false;
        }

        public static string Describe(CubeFaces faces)
        {
            if (faces == CubeFaces.None)
                return "None";

            StringBuilder builder = new();
            foreach (CubeFaceInfo info in All)
            {
                if ((faces & info.Face) == 0)
                    continue;

                if (builder.Length > 0)
                    builder.Append(", ");

                builder.Append(info.ShortName);
            }

            return builder.ToString();
        }

        public static int Count(CubeFaces faces)
        {
            int count = 0;
            foreach (CubeFaceInfo info in All)
            {
                if ((faces & info.Face) != 0)
                    count++;
            }

            return count;
        }

        public static (Vector3 Position, Vector3 Rotation, Vector3 Scale) GetQuadTransform(Transform cube, CubeFaceInfo info)
        {
            Vector3 localScale = cube.localScale;
            Vector3 localCenter = Vector3.Scale(info.Normal * 0.5f, localScale);
            Vector3 position = cube.localPosition + cube.localRotation * localCenter;
            Quaternion rotation = cube.localRotation * Quaternion.LookRotation(-info.Normal, info.Up);
            float width = Mathf.Abs(Vector3.Dot(localScale, info.WidthAxis));
            float height = Mathf.Abs(Vector3.Dot(localScale, info.HeightAxis));
            return (position, rotation.eulerAngles, new Vector3(width, height, 1f));
        }

        public static (Vector3 Position, Vector3 Rotation, Vector3 Scale) GetQuadTransformUnderCubeAnchor(CubeFaceInfo info)
        {
            Quaternion rotation = Quaternion.LookRotation(-info.Normal, info.Up);
            return (info.Normal * 0.5f, rotation.eulerAngles, Vector3.one);
        }

        public static Vector3 GetWorldCenter(Transform cube, CubeFaceInfo info) =>
            cube.TransformPoint(info.Normal * 0.5f);

        public static void GetWorldCorners(Transform cube, CubeFaceInfo info, Vector3[] corners)
        {
            Vector3 center = info.Normal * 0.5f;
            Vector3 width = info.WidthAxis * 0.5f;
            Vector3 height = info.HeightAxis * 0.5f;
            corners[0] = cube.TransformPoint(center - width - height);
            corners[1] = cube.TransformPoint(center - width + height);
            corners[2] = cube.TransformPoint(center + width + height);
            corners[3] = cube.TransformPoint(center + width - height);

            Vector3 quadNormal = Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0]);
            if (Vector3.Dot(quadNormal, GetWorldNormal(cube, info)) < 0f)
                (corners[1], corners[3]) = (corners[3], corners[1]);
        }

        public static Vector3 GetWorldNormal(Transform cube, CubeFaceInfo info)
        {
            Vector3 outward = cube.TransformPoint(info.Normal * 0.5f) - cube.position;
            if (outward.sqrMagnitude > 0.000001f)
                return outward.normalized;

            return cube.TransformDirection(info.Normal).normalized;
        }

        public static bool TryPickFace(Transform cube, Ray worldRay, out CubeFaceInfo info)
        {
            info = default;
            if (cube == null)
                return false;

            Ray localRay = new(cube.InverseTransformPoint(worldRay.origin), cube.InverseTransformDirection(worldRay.direction));
            return TryPickUnitCubeFace(localRay, out info);
        }

        public static bool TryPickUnitCubeFace(Ray localRay, out CubeFaceInfo info)
        {
            info = default;
            float best = float.MaxValue;

            foreach (CubeFaceInfo candidate in All)
            {
                float denominator = Vector3.Dot(localRay.direction, candidate.Normal);
                if (Mathf.Abs(denominator) < 0.000001f)
                    continue;

                float distance = (0.5f - Vector3.Dot(localRay.origin, candidate.Normal)) / denominator;
                if (distance <= 0f || distance >= best)
                    continue;

                Vector3 hit = localRay.origin + localRay.direction * distance;
                if (Mathf.Abs(Vector3.Dot(hit, candidate.WidthAxis)) > 0.5f + 0.0001f)
                    continue;

                if (Mathf.Abs(Vector3.Dot(hit, candidate.HeightAxis)) > 0.5f + 0.0001f)
                    continue;

                best = distance;
                info = candidate;
            }

            return info.Face != CubeFaces.None;
        }
    }
}
#endif