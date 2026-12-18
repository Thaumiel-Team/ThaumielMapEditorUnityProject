#if UNITY_EDITOR
using Assets.Scripts.Enums;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Assets.Scripts.Tools.ModelToTriangle
{
    public readonly struct MeshQuad
    {
        public readonly Vector3 A, B, C, D;
        public readonly Color Color;

        public MeshQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            A = a;
            B = b;
            C = c;
            D = d;
            Color = color;
        }
    }

    public static class QuadFitter
    {
        public static bool IsRectangle(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float angleTolerance, float planarTolerance)
        {
            Vector3 ab = b - a;
            Vector3 bc = c - b;

            float abLength = ab.magnitude;
            float bcLength = bc.magnitude;
            float longest = Mathf.Max(
                Mathf.Max(abLength, bcLength),
                Mathf.Max((d - c).magnitude, (a - d).magnitude)
            );

            if (longest <= 0f)
                return false;

            float deviation = ((a + c) - (b + d)).magnitude * 0.5f;
            if (deviation > Mathf.Max(planarTolerance, 0.000001f))
                return false;

            float shortest = Mathf.Min(abLength, bcLength);
            if (shortest <= longest * 0.0001f)
                return false;

            return Mathf.Abs(Vector3.Dot(ab, bc)) / shortest <= angleTolerance * longest;
        }

        public static bool TryPlace(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float minSize, out TrianglePlacement placement)
        {
            placement = default;

            Vector3 cross = Vector3.Cross(b - a, c - b);
            float crossLength = cross.magnitude;
            if (crossLength <= 0f)
                return false;

            Vector3 forward = cross / crossLength;
            forward = -forward;
            Vector3 upEdge = c - b;
            if (upEdge.sqrMagnitude <= 0f)
                return false;

            Quaternion rotation = Quaternion.LookRotation(forward, upEdge);
            Vector3 right = rotation * Vector3.right;
            Vector3 up = rotation * Vector3.up;

            float width = (Mathf.Abs(Vector3.Dot(b - a, right)) + Mathf.Abs(Vector3.Dot(c - d, right))) * 0.5f;
            float height = (Mathf.Abs(Vector3.Dot(c - b, up)) + Mathf.Abs(Vector3.Dot(d - a, up))) * 0.5f;
            if (width <= 0f || height <= 0f || width < minSize || height < minSize)
                return false;

            placement = new TrianglePlacement(
                PrimitiveToyType.Quad,
                (a + b + c + d) * 0.25f,
                rotation,
                new Vector3(width, height, 1f)
            );

            return true;
        }
    }

    public static class QuadMerger
    {
        private const float VertexCell = 0.00001f;
        private const int MaxGrowPasses = 32;

        public static void Merge(List<MeshTriangle> input, float angleTolerance, float planarTolerance, float colorTolerance, float minSize, List<MeshTriangle> triangles, List<MeshQuad> quads)
        {
            triangles.Clear();
            quads.Clear();

            int count = input.Count;
            int[] corners = new int[count * 3];
            Dictionary<(long, long, long), int> lookup = new();
            Dictionary<(int, int), int> owners = new();

            int Weld(Vector3 p)
            {
                (long, long, long) key = (
                    (long)Math.Round(p.x / VertexCell),
                    (long)Math.Round(p.y / VertexCell),
                    (long)Math.Round(p.z / VertexCell)
                );

                if (!lookup.TryGetValue(key, out int index))
                {
                    index = lookup.Count;
                    lookup[key] = index;
                }

                return index;
            }

            for (int i = 0; i < count; i++)
            {
                MeshTriangle t = input[i];
                corners[i * 3] = Weld(t.A);
                corners[i * 3 + 1] = Weld(t.B);
                corners[i * 3 + 2] = Weld(t.C);

                for (int e = 0; e < 3; e++)
                {
                    (int, int) key = (corners[i * 3 + e], corners[i * 3 + (e + 1) % 3]);

                    if (owners.ContainsKey(key))
                    {
                        owners[key] = -1;
                    }
                    else
                        owners[key] = i;
                }
            }

            bool[] used = new bool[count];

            for (int i = 0; i < count; i++)
            {
                if (used[i])
                    continue;

                for (int e = 0; e < 3 && !used[i]; e++)
                {
                    int p = corners[i * 3 + e];
                    int q = corners[i * 3 + (e + 1) % 3];
                    int r = corners[i * 3 + (e + 2) % 3];

                    if (p == q || q == r || r == p)
                        continue;

                    if (!owners.TryGetValue((q, p), out int j) || j <= i || used[j])
                        continue;

                    if (owners[(p, q)] != i)
                        continue;

                    int sIndex = -1;
                    for (int k = 0; k < 3; k++)
                    {
                        int id = corners[j * 3 + k];
                        if (id != p && id != q)
                            sIndex = k;
                    }

                    if (sIndex < 0 || corners[j * 3 + sIndex] == r)
                        continue;

                    if (!ColorsClose(input[i].Color, input[j].Color, colorTolerance))
                        continue;

                    Vector3 vp = Vertex(input[i], e);
                    Vector3 vq = Vertex(input[i], (e + 1) % 3);
                    Vector3 vr = Vertex(input[i], (e + 2) % 3);
                    Vector3 vs = Vertex(input[j], sIndex);

                    if (!QuadFitter.IsRectangle(vq, vr, vp, vs, angleTolerance, planarTolerance))
                        continue;

                    if ((vr - vq).magnitude < minSize || (vp - vr).magnitude < minSize)
                        continue;

                    quads.Add(new MeshQuad(vq, vr, vp, vs, (input[i].Color + input[j].Color) * 0.5f));
                    used[i] = true;
                    used[j] = true;
                }

                if (!used[i])
                    triangles.Add(input[i]);
            }

            Grow(quads, angleTolerance, planarTolerance, colorTolerance);
        }

        private static void Grow(List<MeshQuad> quads, float angleTolerance, float planarTolerance, float colorTolerance)
        {
            for (int pass = 0; pass < MaxGrowPasses; pass++)
            {
                if (!GrowPass(quads, angleTolerance, planarTolerance, colorTolerance))
                    break;
            }
        }

        private static bool GrowPass(List<MeshQuad> quads, float angleTolerance, float planarTolerance, float colorTolerance)
        {
            int count = quads.Count;
            if (count < 2)
                return false;

            Dictionary<(long, long, long), int> lookup = new();
            Dictionary<(int, int), int> owners = new();
            int[] ids = new int[count * 4];

            for (int i = 0; i < count; i++)
            {
                for (int k = 0; k < 4; k++)
                {
                    ids[i * 4 + k] = WeldPoint(lookup, Corner(quads[i], k));
                }

                for (int e = 0; e < 4; e++)
                {
                    (int, int) key = (ids[i * 4 + e], ids[i * 4 + (e + 1) % 4]);

                    if (owners.ContainsKey(key))
                    {
                        owners[key] = -1;
                    }
                    else
                        owners[key] = i * 4 + e;
                }
            }

            float tolerance = Mathf.Max(planarTolerance, 0.000001f);
            bool[] touched = new bool[count];
            List<MeshQuad> merged = new();

            for (int i = 0; i < count; i++)
            {
                if (touched[i])
                    continue;

                for (int e = 0; e < 4 && !touched[i]; e++)
                {
                    int u = ids[i * 4 + e];
                    int v = ids[i * 4 + (e + 1) % 4];
                    if (u == v || owners[(u, v)] != i * 4 + e)
                        continue;

                    if (!owners.TryGetValue((v, u), out int other) || other < 0)
                        continue;

                    int j = other / 4;
                    int f = other % 4;
                    if (j <= i || touched[j])
                        continue;

                    MeshQuad qi = quads[i];
                    MeshQuad qj = quads[j];
                    if (!ColorsClose(qi.Color, qj.Color, colorTolerance))
                        continue;

                    Vector3 pu = Corner(qi, e);
                    Vector3 pv = Corner(qi, (e + 1) % 4);
                    Vector3 i2 = Corner(qi, (e + 2) % 4);
                    Vector3 i3 = Corner(qi, (e + 3) % 4);
                    Vector3 j2 = Corner(qj, (f + 2) % 4);
                    Vector3 j3 = Corner(qj, (f + 3) % 4);

                    if (DistanceToSegment(pu, i3, j2) > tolerance || DistanceToSegment(pv, j3, i2) > tolerance)
                        continue;

                    if (!QuadFitter.IsRectangle(j2, j3, i2, i3, angleTolerance, planarTolerance))
                        continue;

                    float areaI = Vector3.Cross(qi.B - qi.A, qi.D - qi.A).magnitude;
                    float areaJ = Vector3.Cross(qj.B - qj.A, qj.D - qj.A).magnitude;
                    float total = areaI + areaJ;

                    Color color = qi.Color;
                    if (total > 0f)
                        color = (qi.Color * areaI + qj.Color * areaJ) / total;

                    merged.Add(new MeshQuad(j2, j3, i2, i3, color));
                    touched[i] = true;
                    touched[j] = true;
                }
            }

            if (merged.Count == 0)
                return false;

            List<MeshQuad> next = new(count);
            for (int i = 0; i < count; i++)
            {
                if (!touched[i])
                    next.Add(quads[i]);
            }

            next.AddRange(merged);
            quads.Clear();
            quads.AddRange(next);

            return true;
        }

        private static Vector3 Corner(MeshQuad quad, int index)
        {
            return index switch
            {
                0 => quad.A,
                1 => quad.B,
                2 => quad.C,
                _ => quad.D,
            };
        }

        private static int WeldPoint(Dictionary<(long, long, long), int> lookup, Vector3 p)
        {
            (long, long, long) key = (
                (long)Math.Round(p.x / VertexCell),
                (long)Math.Round(p.y / VertexCell),
                (long)Math.Round(p.z / VertexCell)
            );

            if (!lookup.TryGetValue(key, out int index))
            {
                index = lookup.Count;
                lookup[key] = index;
            }

            return index;
        }

        private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float lengthSquared = ab.sqrMagnitude;
            float t = 0f;

            if (lengthSquared > 0f)
                t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / lengthSquared);

            return (p - (a + ab * t)).magnitude;
        }

        private static Vector3 Vertex(MeshTriangle triangle, int index)
        {
            return index switch
            {
                0 => triangle.A,
                1 => triangle.B,
                _ => triangle.C,
            };
        }

        private static bool ColorsClose(Color x, Color y, float t) =>
            Mathf.Abs(x.r - y.r) <= t && Mathf.Abs(x.g - y.g) <= t && Mathf.Abs(x.b - y.b) <= t && Mathf.Abs(x.a - y.a) <= t;
    }
}
#endif