#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Assets.Scripts.Components.Objects;
using Assets.Scripts.Enums;
using UnityEngine;

namespace Assets.Scripts.Tools.CubeToQuad
{
    public readonly struct PrimitiveQuad
    {
        public Vector3 Center { get; }
        public Vector3 Normal { get; }
        public Vector3 WidthAxis { get; }
        public Vector3 HeightAxis { get; }
        public float Width { get; }
        public float Height { get; }

        public PrimitiveQuad(Vector3 center, Vector3 normal, Vector3 widthAxis, Vector3 heightAxis, float width, float height)
        {
            Center = center;
            Normal = normal;
            WidthAxis = widthAxis;
            HeightAxis = heightAxis;
            Width = width;
            Height = height;
        }
    }

    public readonly struct PrimitiveMeshFace
    {
        public int Index { get; }
        public Vector3[] Vertices { get; }
        public int[] Triangles { get; }
        public PrimitiveQuad Quad { get; }

        public Vector3 Normal => Quad.Normal;
        public Vector3 Center => Quad.Center;
        public float Width => Quad.Width;
        public float Height => Quad.Height;

        public PrimitiveMeshFace(int index, Vector3[] vertices, int[] triangles, PrimitiveQuad quad)
        {
            Index = index;
            Vertices = vertices;
            Triangles = triangles;
            Quad = quad;
        }
    }

    public static class PrimitiveMeshUtility
    {
        private const float CoplanarThreshold = 0.9999f;
        private const float PairNormalThreshold = 0.5f;

        private sealed class MeshFaceCache
        {
            public int VertexCount;
            public int TriangleCount;
            public Vector3[] Vertices;
            public int[] Triangles;
            public PrimitiveMeshFace[] Faces;
            public int[] TriangleToFace;
        }

        private static readonly Dictionary<int, MeshFaceCache> Cache = new();
        private static readonly Dictionary<PrimitiveToyType, Mesh> BuiltinMeshes = new();

        public static bool SupportsQuadConversion(PrimitiveToyType primitiveType) =>
            primitiveType is PrimitiveToyType.Cube or PrimitiveToyType.Sphere or PrimitiveToyType.Capsule or PrimitiveToyType.Cylinder;

        public static Mesh GetBuiltinMesh(PrimitiveToyType primitiveType)
        {
            if (BuiltinMeshes.TryGetValue(primitiveType, out Mesh cached) && cached != null)
                return cached;

            string resource = primitiveType switch
            {
                PrimitiveToyType.Sphere => "Sphere.fbx",
                PrimitiveToyType.Capsule => "Capsule.fbx",
                PrimitiveToyType.Cylinder => "Cylinder.fbx",
                _ => "Cube.fbx"
            };

            Mesh mesh = Resources.GetBuiltinResource<Mesh>(resource);
            BuiltinMeshes[primitiveType] = mesh;
            return mesh;
        }

        public static Mesh GetMesh(PrimitiveObject primitive)
        {
            if (primitive != null && primitive.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null)
                return filter.sharedMesh;

            return GetBuiltinMesh(primitive != null ? primitive.PrimitiveType : PrimitiveToyType.Cube);
        }

        public static PrimitiveMeshFace[] GetFaces(Mesh mesh)
        {
            if (mesh == null)
                return Array.Empty<PrimitiveMeshFace>();

            int instanceId = mesh.GetInstanceID();
            int vertexCount = mesh.vertexCount;
            int triangleCount = (int)mesh.GetIndexCount(0) / 3;

            if (Cache.TryGetValue(instanceId, out MeshFaceCache data) && data.VertexCount == vertexCount && data.TriangleCount == triangleCount)
                return data.Faces;

            PrimitiveMeshFace[] faces = BuildFaces(mesh, out int[] triangleToFace, out Vector3[] vertices, out int[] triangles);
            Cache[instanceId] = new MeshFaceCache
            {
                VertexCount = vertexCount,
                TriangleCount = triangleCount,
                Vertices = vertices,
                Triangles = triangles,
                Faces = faces,
                TriangleToFace = triangleToFace
            };
            return faces;
        }

        public static bool TryPickFace(Mesh mesh, Ray localRay, out int faceIndex)
        {
            faceIndex = -1;
            if (mesh == null)
                return false;

            GetFaces(mesh);
            if (!Cache.TryGetValue(mesh.GetInstanceID(), out MeshFaceCache data) || data.TriangleToFace.Length == 0)
                return false;

            float best = float.MaxValue;
            int bestTriangle = -1;
            for (int t = 0; t < data.TriangleToFace.Length; t++)
            {
                Vector3 a = data.Vertices[data.Triangles[t * 3]];
                Vector3 b = data.Vertices[data.Triangles[t * 3 + 1]];
                Vector3 c = data.Vertices[data.Triangles[t * 3 + 2]];
                if (!RayTriangle(localRay, a, b, c, out float distance) || distance >= best)
                    continue;

                best = distance;
                bestTriangle = t;
            }

            if (bestTriangle < 0)
                return false;

            faceIndex = data.TriangleToFace[bestTriangle];
            return faceIndex >= 0;
        }

        public static IEnumerable<PrimitiveQuad> BuildQuads(Mesh mesh, PrimitiveMeshFace face)
        {
            if (face.Vertices.Length <= 4)
            {
                yield return face.Quad;
                yield break;
            }

            Vector3[] vertices = mesh.vertices;
            int[] triangles = mesh.triangles;
            foreach (int triangle in face.Triangles)
            {
                Vector3 a = vertices[triangles[triangle * 3]];
                Vector3 b = vertices[triangles[triangle * 3 + 1]];
                Vector3 c = vertices[triangles[triangle * 3 + 2]];
                Vector3 normal = Vector3.Cross(b - a, c - a);
                if (normal.sqrMagnitude < 1e-12f)
                    continue;

                yield return FitPoints(new[] { a, b, c }, normal.normalized);
            }
        }

        public static CubeFaces GetDirectionsForFaces(IReadOnlyList<PrimitiveMeshFace> faces, IEnumerable<int> faceIndices)
        {
            CubeFaces mask = CubeFaces.None;
            if (faces == null || faceIndices == null)
                return mask;

            foreach (int index in faceIndices)
            {
                if (index < 0 || index >= faces.Count)
                    continue;

                Vector3 normal = faces[index].Normal;
                float x = Mathf.Abs(normal.x);
                float y = Mathf.Abs(normal.y);
                float z = Mathf.Abs(normal.z);
                if (x >= y && x >= z)
                {
                    mask |= normal.x >= 0f ? CubeFaces.Right : CubeFaces.Left;
                }
                else if (y >= z)
                {
                    mask |= normal.y >= 0f ? CubeFaces.Top : CubeFaces.Bottom;
                }
                else
                    mask |= normal.z >= 0f ? CubeFaces.Forward : CubeFaces.Back;
            }

            return mask;
        }

        public static List<int> GetEffectiveFaceIndices(PrimitiveObject primitive, IReadOnlyList<PrimitiveMeshFace> faces)
        {
            List<int> result = new();
            if (primitive == null || faces == null || faces.Count == 0)
                return result;

            if (primitive.QuadMeshFaces != null && primitive.QuadMeshFaces.Count > 0)
            {
                HashSet<int> seen = new();
                foreach (int index in primitive.QuadMeshFaces)
                {
                    if (index >= 0 && index < faces.Count && seen.Add(index))
                        result.Add(index);
                }

                result.Sort();
                if (result.Count > 0)
                    return result;
            }

            return result;
        }

        public static bool TryGetDirectionFaceIndex(IReadOnlyList<PrimitiveMeshFace> faces, CubeFaces direction, out int faceIndex)
        {
            faceIndex = -1;
            if (faces == null || !CubeFaceUtility.TryGet(direction, out CubeFaceInfo info))
                return false;

            float best = 0.5f;
            for (int i = 0; i < faces.Count; i++)
            {
                float dot = Vector3.Dot(faces[i].Normal, info.Normal);
                if (dot <= best)
                    continue;

                best = dot;
                faceIndex = i;
            }

            return faceIndex >= 0;
        }

        public static (Vector3 Position, Vector3 Rotation, Vector3 Scale) GetQuadTransform(Transform primitive, in PrimitiveQuad quad, bool underAnchor)
        {
            Quaternion rotation = Quaternion.LookRotation(-quad.Normal, quad.HeightAxis);

            if (underAnchor)
                return (quad.Center, rotation.eulerAngles, new Vector3(quad.Width, quad.Height, 1f));

            Vector3 localScale = primitive.localScale;
            Vector3 position = primitive.localPosition + primitive.localRotation * Vector3.Scale(quad.Center, localScale);
            Quaternion worldRotation = primitive.localRotation * rotation;
            float width = quad.Width * Vector3.Scale(quad.WidthAxis, localScale).magnitude;
            float height = quad.Height * Vector3.Scale(quad.HeightAxis, localScale).magnitude;
            return (position, worldRotation.eulerAngles, new Vector3(width, height, 1f));
        }

        public static string DescribeFace(PrimitiveMeshFace face)
        {
            Vector3 normal = face.Normal;
            Vector3 abs = new(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z));
            if (abs.x >= abs.y && abs.x >= abs.z)
                return normal.x >= 0f ? "+X" : "-X";

            if (abs.y >= abs.x && abs.y >= abs.z)
                return normal.y >= 0f ? "+Y" : "-Y";

            return normal.z >= 0f ? "+Z" : "-Z";
        }

        private static PrimitiveMeshFace[] BuildFaces(Mesh mesh, out int[] triangleToFace, out Vector3[] vertices, out int[] triangles)
        {
            vertices = mesh.vertices;
            triangles = mesh.triangles;
            int triangleCount = triangles.Length / 3;
            triangleToFace = new int[triangleCount];
            for (int i = 0; i < triangleToFace.Length; i++)
                triangleToFace[i] = -1;

            if (triangleCount == 0)
                return Array.Empty<PrimitiveMeshFace>();

            int[] weld = Weld(vertices, out List<Vector3> weldedPositions);
            int[] triangleWeld = new int[triangleCount * 3];
            Vector3[] triangleNormals = new Vector3[triangleCount];
            Dictionary<long, List<int>> edgeMap = new();

            for (int t = 0; t < triangleCount; t++)
            {
                int i0 = triangles[t * 3];
                int i1 = triangles[t * 3 + 1];
                int i2 = triangles[t * 3 + 2];
                triangleWeld[t * 3] = weld[i0];
                triangleWeld[t * 3 + 1] = weld[i1];
                triangleWeld[t * 3 + 2] = weld[i2];

                Vector3 normal = Vector3.Cross(vertices[i1] - vertices[i0], vertices[i2] - vertices[i0]);
                triangleNormals[t] = normal.sqrMagnitude > 1e-12f ? normal.normalized : Vector3.up;

                AddEdge(edgeMap, triangleWeld[t * 3], triangleWeld[t * 3 + 1], t);
                AddEdge(edgeMap, triangleWeld[t * 3 + 1], triangleWeld[t * 3 + 2], t);
                AddEdge(edgeMap, triangleWeld[t * 3 + 2], triangleWeld[t * 3], t);
            }

            int[] parent = new int[triangleCount];
            for (int i = 0; i < triangleCount; i++)
                parent[i] = i;

            foreach (List<int> edgeTriangles in edgeMap.Values)
            {
                if (edgeTriangles.Count != 2)
                    continue;

                int a = edgeTriangles[0];
                int b = edgeTriangles[1];
                if (Vector3.Dot(triangleNormals[a], triangleNormals[b]) >= CoplanarThreshold)
                    Union(parent, a, b);
            }

            Dictionary<int, List<int>> components = new();
            for (int t = 0; t < triangleCount; t++)
            {
                int root = Find(parent, t);
                if (!components.TryGetValue(root, out List<int> list))
                {
                    list = new List<int>();
                    components[root] = list;
                }

                list.Add(t);
            }

            List<List<int>> groups = new(components.Values);
            foreach (List<int> group in groups)
                group.Sort();

            groups.Sort((a, b) => a[0].CompareTo(b[0]));
            MergeDiagonalPairs(groups, edgeMap, triangleWeld, weldedPositions, triangleNormals);

            foreach (List<int> group in groups)
                group.Sort();

            groups.Sort((a, b) => a[0].CompareTo(b[0]));

            List<PrimitiveMeshFace> faces = new();
            foreach (List<int> group in groups)
            {
                Vector3[] polygon = BuildPolygon(group, triangleWeld, weldedPositions, out Vector3 normal);
                if (polygon == null || polygon.Length < 3)
                    continue;

                PrimitiveQuad quad = FitPoints(polygon, normal);
                int faceIndex = faces.Count;
                faces.Add(new PrimitiveMeshFace(faceIndex, polygon, group.ToArray(), quad));

                foreach (int triangle in group)
                    triangleToFace[triangle] = faceIndex;
            }

            return faces.ToArray();
        }

        private static void MergeDiagonalPairs(List<List<int>> groups, Dictionary<long, List<int>> edgeMap, int[] triangleWeld, List<Vector3> weldedPositions, Vector3[] triangleNormals)
        {
            int[] groupOfTriangle = new int[triangleNormals.Length];
            for (int g = 0; g < groups.Count; g++)
            {
                foreach (int triangle in groups[g])
                    groupOfTriangle[triangle] = g;
            }

            List<(float Length, int A, int B)> candidates = new();
            foreach (KeyValuePair<long, List<int>> pair in edgeMap)
            {
                if (pair.Value.Count != 2)
                    continue;

                int t1 = pair.Value[0];
                int t2 = pair.Value[1];
                int g1 = groupOfTriangle[t1];
                int g2 = groupOfTriangle[t2];
                if (g1 == g2 || groups[g1].Count != 1 || groups[g2].Count != 1)
                    continue;

                if (Vector3.Dot(triangleNormals[t1], triangleNormals[t2]) < PairNormalThreshold)
                    continue;

                int a = (int)(pair.Key >> 32);
                int b = (int)(pair.Key & 0xFFFFFFFF);
                if (!IsLongestEdge(t1, a, b, triangleWeld, weldedPositions) || !IsLongestEdge(t2, a, b, triangleWeld, weldedPositions))
                    continue;

                float length = (weldedPositions[a] - weldedPositions[b]).sqrMagnitude;
                candidates.Add((length, g1, g2));
            }

            candidates.Sort((x, y) =>
            {
                int comparison = y.Length.CompareTo(x.Length);
                if (comparison != 0)
                    return comparison;

                comparison = x.A.CompareTo(y.A);
                return comparison != 0 ? comparison : x.B.CompareTo(y.B);
            });
            bool[] paired = new bool[groups.Count];
            foreach ((float _, int a, int b) in candidates)
            {
                if (paired[a] || paired[b])
                    continue;

                paired[a] = true;
                paired[b] = true;
                groups[a].AddRange(groups[b]);
                groups[b].Clear();
            }

            groups.RemoveAll(group => group.Count == 0);
        }

        private static bool IsLongestEdge(int triangle, int a, int b, int[] triangleWeld, List<Vector3> positions)
        {
            float shared = (positions[a] - positions[b]).sqrMagnitude;
            float best = 0f;
            for (int i = 0; i < 3; i++)
            {
                int v0 = triangleWeld[triangle * 3 + i];
                int v1 = triangleWeld[triangle * 3 + (i + 1) % 3];
                best = Mathf.Max(best, (positions[v0] - positions[v1]).sqrMagnitude);
            }

            return shared >= best - 1e-5f;
        }

        private static Vector3[] BuildPolygon(List<int> triangles, int[] triangleWeld, List<Vector3> positions, out Vector3 normal)
        {
            Vector3 summed = Vector3.zero;
            Dictionary<long, int> edgeCounts = new();
            foreach (int triangle in triangles)
            {
                for (int i = 0; i < 3; i++)
                {
                    int v0 = triangleWeld[triangle * 3 + i];
                    int v1 = triangleWeld[triangle * 3 + (i + 1) % 3];
                    long key = EdgeKey(v0, v1);
                    edgeCounts.TryGetValue(key, out int count);
                    edgeCounts[key] = count + 1;

                    Vector3 p0 = positions[v0];
                    Vector3 p1 = positions[v1];
                    Vector3 p2 = positions[triangleWeld[triangle * 3 + (i + 2) % 3]];
                    summed += Vector3.Cross(p1 - p0, p2 - p0);
                }
            }

            normal = summed.sqrMagnitude > 1e-12f ? summed.normalized : Vector3.up;

            List<long> boundary = new();
            foreach (KeyValuePair<long, int> edge in edgeCounts)
            {
                if (edge.Value == 1)
                    boundary.Add(edge.Key);
            }

            if (boundary.Count < 3)
                return null;

            Dictionary<int, List<int>> adjacency = new();
            foreach (long edge in boundary)
            {
                int a = (int)(edge >> 32);
                int b = (int)(edge & 0xFFFFFFFF);
                AddNeighbour(adjacency, a, b);
                AddNeighbour(adjacency, b, a);
            }

            List<int> loop = TraceLoop(adjacency);
            if (loop == null)
                return null;

            List<Vector3> polygon = new(loop.Count);
            foreach (int index in loop)
                polygon.Add(positions[index]);

            Simplify(polygon);
            if (polygon.Count < 3)
                return null;

            Vector3 polygonNormal = Vector3.Cross(polygon[1] - polygon[0], polygon[2] - polygon[0]);
            if (Vector3.Dot(polygonNormal, normal) < 0f)
                polygon.Reverse();

            return polygon.ToArray();
        }

        private static List<int> TraceLoop(Dictionary<int, List<int>> adjacency)
        {
            if (adjacency.Count < 3)
                return null;

            int start = int.MaxValue;
            foreach (KeyValuePair<int, List<int>> vertex in adjacency)
            {
                if (vertex.Value.Count != 2)
                    return null;

                start = Mathf.Min(start, vertex.Key);
            }

            List<int> loop = new(adjacency.Count);
            int previous = -1;
            int current = start;
            while (loop.Count <= adjacency.Count)
            {
                loop.Add(current);
                List<int> neighbours = adjacency[current];
                int next = neighbours[0] == previous ? neighbours[1] : neighbours[0];
                if (next == start)
                    return loop;

                previous = current;
                current = next;
            }

            return null;
        }

        private static void Simplify(List<Vector3> polygon)
        {
            for (int i = polygon.Count - 1; i >= 0 && polygon.Count > 3; i--)
            {
                if ((polygon[i] - polygon[(i + 1) % polygon.Count]).sqrMagnitude < 1e-10f)
                    polygon.RemoveAt(i);
            }

            for (int i = polygon.Count - 1; i >= 0 && polygon.Count > 3; i--)
            {
                Vector3 previous = polygon[(i - 1 + polygon.Count) % polygon.Count];
                Vector3 current = polygon[i];
                Vector3 next = polygon[(i + 1) % polygon.Count];
                Vector3 a = (current - previous).normalized;
                Vector3 b = (next - current).normalized;
                if (Vector3.Dot(a, b) > 0.9999f)
                    polygon.RemoveAt(i);
            }
        }

        private static PrimitiveQuad FitPoints(IReadOnlyList<Vector3> points, Vector3 normal)
        {
            if (normal.sqrMagnitude < 1e-12f)
            {
                normal = Vector3.up;
            }
            else
                normal = normal.normalized;

            Vector3 widthAxis = Vector3.zero;
            float bestLength = -1f;
            for (int i = 0; i < points.Count; i++)
            {
                Vector3 edge = Vector3.ProjectOnPlane(points[(i + 1) % points.Count] - points[i], normal);
                float length = edge.sqrMagnitude;
                if (length <= bestLength)
                    continue;

                bestLength = length;
                widthAxis = edge;
            }

            if (widthAxis.sqrMagnitude < 1e-12f)
                widthAxis = Vector3.ProjectOnPlane(Vector3.right, normal);

            if (widthAxis.sqrMagnitude < 1e-12f)
                widthAxis = Vector3.ProjectOnPlane(Vector3.forward, normal);

            widthAxis.Normalize();

            Vector3 heightAxis = Vector3.Cross(normal, widthAxis);
            if (heightAxis.sqrMagnitude < 1e-12f)
                heightAxis = Vector3.ProjectOnPlane(Vector3.up, normal);

            heightAxis.Normalize();

            Vector3 origin = points[0];
            float minWidth = float.MaxValue, maxWidth = float.MinValue;
            float minHeight = float.MaxValue, maxHeight = float.MinValue;
            for (int i = 0; i < points.Count; i++)
            {
                Vector3 offset = points[i] - origin;
                float width = Vector3.Dot(offset, widthAxis);
                float height = Vector3.Dot(offset, heightAxis);
                minWidth = Mathf.Min(minWidth, width);
                maxWidth = Mathf.Max(maxWidth, width);
                minHeight = Mathf.Min(minHeight, height);
                maxHeight = Mathf.Max(maxHeight, height);
            }

            Vector3 center = origin + widthAxis * ((minWidth + maxWidth) * 0.5f) + heightAxis * ((minHeight + maxHeight) * 0.5f);
            return new PrimitiveQuad(center, normal, widthAxis, heightAxis, maxWidth - minWidth, maxHeight - minHeight);
        }

        private static void AddEdge(Dictionary<long, List<int>> map, int a, int b, int triangle)
        {
            long key = EdgeKey(a, b);
            if (!map.TryGetValue(key, out List<int> list))
            {
                list = new List<int>(2);
                map[key] = list;
            }

            list.Add(triangle);
        }

        private static void AddNeighbour(Dictionary<int, List<int>> map, int vertex, int neighbour)
        {
            if (!map.TryGetValue(vertex, out List<int> list))
            {
                list = new List<int>(2);
                map[vertex] = list;
            }

            list.Add(neighbour);
        }

        private static long EdgeKey(int a, int b) =>
            a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

        private static int[] Weld(Vector3[] vertices, out List<Vector3> welded)
        {
            Dictionary<Vector3Int, int> map = new();
            int[] weld = new int[vertices.Length];
            welded = new List<Vector3>(vertices.Length);
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 position = vertices[i];
                Vector3Int key = new(
                    Mathf.RoundToInt(position.x * 10000f),
                    Mathf.RoundToInt(position.y * 10000f),
                    Mathf.RoundToInt(position.z * 10000f)
                );

                if (!map.TryGetValue(key, out int index))
                {
                    index = welded.Count;
                    map[key] = index;
                    welded.Add(position);
                }

                weld[i] = index;
            }

            return weld;
        }

        private static int Find(int[] parent, int index)
        {
            while (parent[index] != index)
            {
                parent[index] = parent[parent[index]];
                index = parent[index];
            }

            return index;
        }

        private static void Union(int[] parent, int a, int b)
        {
            int rootA = Find(parent, a);
            int rootB = Find(parent, b);
            if (rootA != rootB)
                parent[rootB] = rootA;
        }

        private static bool RayTriangle(Ray ray, Vector3 a, Vector3 b, Vector3 c, out float distance)
        {
            const float epsilon = 1e-7f;
            Vector3 edge1 = b - a;
            Vector3 edge2 = c - a;
            Vector3 p = Vector3.Cross(ray.direction, edge2);
            float determinant = Vector3.Dot(edge1, p);
            if (Mathf.Abs(determinant) < epsilon)
            {
                distance = 0f;
                return false;
            }

            float inverse = 1f / determinant;
            Vector3 t = ray.origin - a;
            float u = Vector3.Dot(t, p) * inverse;
            if (u < 0f || u > 1f)
            {
                distance = 0f;
                return false;
            }

            Vector3 q = Vector3.Cross(t, edge1);
            float v = Vector3.Dot(ray.direction, q) * inverse;
            if (v < 0f || u + v > 1f)
            {
                distance = 0f;
                return false;
            }

            distance = Vector3.Dot(edge2, q) * inverse;
            return distance > 0f;
        }
    }
}
#endif