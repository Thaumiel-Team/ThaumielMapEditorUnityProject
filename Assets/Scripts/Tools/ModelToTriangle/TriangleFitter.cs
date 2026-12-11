#if UNITY_EDITOR
using System.Collections.Generic;
using Assets.Scripts.Enums;
using UnityEngine;

namespace Assets.Scripts.Tools.ModelToTriangle
{
    public readonly struct TrianglePlacement
    {
        public PrimitiveToyType Type { get; }
        public Vector3 Position { get; }
        public Quaternion Rotation { get; }
        public Vector3 Scale { get; }

        public TrianglePlacement(PrimitiveToyType type, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            Type = type;
            Position = position;
            Rotation = rotation;
            Scale = scale;
        }
    }

    public static class TriangleFitter
    {
        private const float IsoscelesMeshThickness = 0.025f;
        private const float RightMeshThickness = 0.05f;

        public static int Fit(Vector3 a, Vector3 b, Vector3 c, bool solid, float thickness, float tolerance, float minSize, List<TrianglePlacement> results)
        {
            Vector3 p = a, q = b, r = c;
            float ab = (b - a).sqrMagnitude, bc = (c - b).sqrMagnitude, ca = (a - c).sqrMagnitude;
            if (bc >= ab && bc >= ca)
            {
                p = b;
                q = c;
                r = a;
            }
            else if (ca >= ab && ca >= bc)
            {
                p = c;
                q = a;
                r = b;
            }

            float length = (q - p).magnitude;
            if (length < minSize || length <= 0f)
                return 0;

            Vector3 edge = (q - p) / length;
            float along = Vector3.Dot(r - p, edge);
            Vector3 foot = p + edge * along;
            float height = (r - foot).magnitude;
            if (height < minSize || height <= length * 0.0001f)
                return 0;

            Vector3 cross = Vector3.Cross((b - a) / length, (c - a) / length);
            Vector3 normal = cross / cross.magnitude;
            float allowed = tolerance * length;

            if (TryIsosceles(a, b, c, normal, allowed, solid, thickness, results) || TryIsosceles(b, c, a, normal, allowed, solid, thickness, results) || TryIsosceles(c, a, b, normal, allowed, solid, thickness, results))
                return 1;

            Vector3 toP = p - r;
            Vector3 toQ = q - r;
            if (Mathf.Abs(Vector3.Dot(toP, toQ)) / Mathf.Min(toP.magnitude, toQ.magnitude) <= allowed)
            {
                results.Add(Right(r, p, q, normal, solid, thickness));
                return 1;
            }

            int added = 0;
            if (along > allowed)
            {
                results.Add(Right(foot, r, p, normal, solid, thickness));
                added++;
            }

            if (length - along > allowed)
            {
                results.Add(Right(foot, r, q, normal, solid, thickness));
                added++;
            }

            return added;
        }

        private static bool TryIsosceles(Vector3 apex, Vector3 left, Vector3 right, Vector3 normal, float allowed, bool solid, float thickness, List<TrianglePlacement> results)
        {
            Vector3 baseEdge = right - left;
            float width = baseEdge.magnitude;
            if (width <= 0f)
                return false;

            Vector3 middle = (left + right) * 0.5f;
            Vector3 up = apex - middle;
            if (Mathf.Abs(Vector3.Dot(up, baseEdge / width)) > allowed)
                return false;

            up -= baseEdge / width * Vector3.Dot(up, baseEdge / width);
            float height = up.magnitude;
            if (height <= 0f)
                return false;

            results.Add(new TrianglePlacement(
                solid ? PrimitiveToyType.TriangleSolid : PrimitiveToyType.Triangle,
                middle + up * 0.5f,
                Quaternion.LookRotation(normal, up / height),
                new Vector3(width, height, solid ? thickness / IsoscelesMeshThickness : 1f))
            );

            return true;
        }

        private static TrianglePlacement Right(Vector3 corner, Vector3 first, Vector3 second, Vector3 normal, bool solid, float thickness)
        {
            Vector3 upLeg = first - corner;
            Vector3 sideLeg = second - corner;
            if (Vector3.Dot(sideLeg, Vector3.Cross(upLeg, normal)) > 0f)
                (upLeg, sideLeg) = (sideLeg, upLeg);

            float height = upLeg.magnitude;
            Vector3 up = upLeg / height;
            Vector3 right = Vector3.Cross(up, normal);
            float width = Mathf.Abs(Vector3.Dot(sideLeg, right));

            return new TrianglePlacement(
                solid ? PrimitiveToyType.Triangle90Solid : PrimitiveToyType.Triangle90,
                corner + upLeg,
                Quaternion.LookRotation(normal, up),
                new Vector3(width, height, solid ? thickness / RightMeshThickness : 1f)
            );
        }
    }
}
#endif