#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Assets.Scripts.Tools.ModelToTriangle
{
    public readonly struct MeshTriangle
    {
        public readonly Vector3 A, B, C;
        public readonly Color Color;

        public MeshTriangle(Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            A = a;
            B = b;
            C = c;
            Color = color;
        }
    }

    public sealed class OptimizerSettings
    {
        public float WeldDistance = 0.00001f;

        public float PlanarTolerance = 0.002f;

        public float ColorTolerance = 0.03f;

        public float FitTolerance = 0.002f;
        public float MinSize = 0.00001f;

        public int MaxRing = 12;
        public int MaxPasses = 8;

        public bool MergeRegions = true;
        public int MaxRegionRing = 48;

        public bool RemoveInternalFaces;
    }

    public sealed class TriangleOptimizer
    {
        private sealed class Tri
        {
            public int A, B, C;
            public Color Color;
            public bool Alive = true;
        }

        private const float AreaEpsilon = 1e-12f;

        private readonly OptimizerSettings _settings;
        private readonly List<Vector3> _positions = new();
        private readonly List<List<int>> _around = new();
        private readonly List<Tri> _tris = new();
        private readonly List<TrianglePlacement> _scratch = new();

        private readonly List<int> _from = new();
        private readonly List<int> _to = new();
        private readonly List<int> _ring = new();
        private readonly List<int> _ids = new();
        private readonly List<Vector2> _flat = new();
        private readonly List<(int, int, int)> _plan = new();
        private readonly Stack<(int, int)> _stack = new();
        private readonly double[,] _dp;
        private readonly int[,] _pick;

        private readonly Dictionary<(int, int), int> _edgeOwner = new();
        private readonly Dictionary<int, int> _next = new();
        private readonly HashSet<(int, int)> _regionEdges = new();
        private readonly List<int> _regionIds = new();
        private readonly Queue<int> _queue = new();
        private Vector3 _regionOrigin;
        private Vector3 _regionNormal;
        private Color _regionColor;

        private TriangleOptimizer(OptimizerSettings settings)
        {
            _settings = settings;

            int size = Mathf.Max(3, Mathf.Max(settings.MaxRing, settings.MaxRegionRing));
            _dp = new double[size, size];
            _pick = new int[size, size];
        }

        public static List<MeshTriangle> Optimize(List<MeshTriangle> input, OptimizerSettings settings, Func<float, bool> progress = null)
        {
            TriangleOptimizer optimizer = new(settings);
            optimizer.Load(input);
            optimizer.Run(progress);

            List<MeshTriangle> result = optimizer.Export();
            Debug.Log($"[Model to Triangles] Optimized {input.Count:N0} -> {result.Count:N0} triangles.");

            return result;
        }

        private void Run(Func<float, bool> progress)
        {
            for (int pass = 0; pass < _settings.MaxPasses; pass++)
            {
                if (progress != null && progress((float)pass / _settings.MaxPasses))
                    return;

                bool changed = false;

                if (_settings.MergeRegions)
                    changed = MergeRegions();

                changed |= RemoveVertices();
                changed |= FlipEdges();

                if (!changed)
                    break;
            }
        }

        private bool MergeRegions()
        {
            _edgeOwner.Clear();
            for (int id = 0; id < _tris.Count; id++)
            {
                Tri t = _tris[id];
                if (!t.Alive)
                    continue;

                AddEdgeOwner(t.A, t.B, id);
                AddEdgeOwner(t.B, t.C, id);
                AddEdgeOwner(t.C, t.A, id);
            }

            bool[] visited = new bool[_tris.Count];
            bool changed = false;

            for (int seed = 0; seed < visited.Length; seed++)
            {
                if (visited[seed] || !_tris[seed].Alive)
                    continue;

                CollectRegion(seed, visited);

                if (_regionIds.Count >= 2 && TryMergeRegion())
                    changed = true;
            }

            return changed;
        }

        private void AddEdgeOwner(int from, int to, int id)
        {
            if (_edgeOwner.ContainsKey((from, to)))
            {
                _edgeOwner[(from, to)] = -1;
                return;
            }

            _edgeOwner[(from, to)] = id;
        }

        private void CollectRegion(int seed, bool[] visited)
        {
            _regionIds.Clear();
            _queue.Clear();

            Tri first = _tris[seed];
            _regionOrigin = _positions[first.A];
            _regionNormal = AreaVector(first).normalized;
            _regionColor = first.Color;

            visited[seed] = true;
            _queue.Enqueue(seed);

            while (_queue.Count > 0)
            {
                int id = _queue.Dequeue();
                _regionIds.Add(id);

                Tri t = _tris[id];
                Expand(t.A, t.B, visited);
                Expand(t.B, t.C, visited);
                Expand(t.C, t.A, visited);
            }
        }

        private void Expand(int from, int to, bool[] visited)
        {
            if (!_edgeOwner.TryGetValue((to, from), out int other) || !CanJoin(other, visited))
                return;

            visited[other] = true;
            _queue.Enqueue(other);
        }

        private bool CanJoin(int other, bool[] visited)
        {
            if (other < 0 || visited[other])
                return false;

            Tri o = _tris[other];
            if (!o.Alive || !ColorsClose(o.Color, _regionColor))
                return false;

            if (Vector3.Dot(AreaVector(o), _regionNormal) <= 0f)
                return false;

            float tolerance = _settings.PlanarTolerance;
            return Mathf.Abs(Vector3.Dot(_regionNormal, P(o.A) - _regionOrigin)) <= tolerance && Mathf.Abs(Vector3.Dot(_regionNormal, P(o.B) - _regionOrigin)) <= tolerance && Mathf.Abs(Vector3.Dot(_regionNormal, P(o.C) - _regionOrigin)) <= tolerance;
        }

        private bool BuildRegionLoop()
        {
            _regionEdges.Clear();
            foreach (int id in _regionIds)
            {
                Tri t = _tris[id];
                if (!_regionEdges.Add((t.A, t.B)) || !_regionEdges.Add((t.B, t.C)) || !_regionEdges.Add((t.C, t.A)))
                    return false;
            }

            _next.Clear();
            foreach ((int a, int b) in _regionEdges)
            {
                if (_regionEdges.Contains((b, a)))
                    continue;

                if (!_next.TryAdd(a, b))
                    return false;
            }

            if (_next.Count < 3)
                return false;

            int start = int.MaxValue;
            foreach (int key in _next.Keys)
            {
                start = Mathf.Min(start, key);
            }

            _ring.Clear();
            int current = start;
            do
            {
                _ring.Add(current);

                if (_ring.Count > _next.Count || !_next.TryGetValue(current, out current))
                    return false;
            }
            while (current != start);

            return _ring.Count == _next.Count;
        }

        private void SimplifyRing()
        {
            float tolerance = Mathf.Max(_settings.PlanarTolerance, 1e-7f);
            bool removed = true;

            while (removed && _ring.Count > 3)
            {
                removed = false;

                for (int i = 0; i < _ring.Count && _ring.Count > 3; i++)
                {
                    Vector3 previous = P(_ring[(i + _ring.Count - 1) % _ring.Count]);
                    Vector3 current = P(_ring[i]);
                    Vector3 following = P(_ring[(i + 1) % _ring.Count]);

                    if (!IsOnSegment(previous, current, following, tolerance))
                        continue;

                    _ring.RemoveAt(i);
                    i--;
                    removed = true;
                }
            }
        }

        private static bool IsOnSegment(Vector3 a, Vector3 b, Vector3 c, float tolerance)
        {
            Vector3 ac = c - a;
            float lengthSquared = ac.sqrMagnitude;
            if (lengthSquared <= 0f)
                return false;

            float t = Vector3.Dot(b - a, ac) / lengthSquared;
            if (t < 0f || t > 1f)
                return false;

            return (b - (a + ac * t)).magnitude <= tolerance;
        }

        private void Flatten(Vector3 normal, Vector3 centre)
        {
            Vector3 axis = Vector3.up;
            if (Mathf.Abs(normal.x) < 0.9f)
                axis = Vector3.right;

            Vector3 u = Vector3.Cross(normal, axis).normalized;
            Vector3 w = Vector3.Cross(normal, u);

            _flat.Clear();
            foreach (int r in _ring)
            {
                Vector3 offset = P(r) - centre;
                _flat.Add(new Vector2(Vector3.Dot(offset, u), Vector3.Dot(offset, w)));
            }
        }

        private bool TryMergeRegion()
        {
            if (!BuildRegionLoop())
                return false;

            SimplifyRing();

            int count = _ring.Count;
            if (count < 3 || count > _settings.MaxRegionRing)
                return false;

            Vector3 normal = Vector3.zero;
            foreach (int id in _regionIds)
            {
                normal += AreaVector(_tris[id]);
            }

            float length = normal.magnitude;
            if (length <= 1e-12f)
                return false;

            normal /= length;

            Vector3 centre = Vector3.zero;
            foreach (int r in _ring)
            {
                centre += P(r);
            }

            centre /= count;

            int oldCost = 0;
            float weight = 0f;
            Color sum = new(0f, 0f, 0f, 0f);
            foreach (int id in _regionIds)
            {
                Tri t = _tris[id];
                float area = Vector3.Dot(AreaVector(t), normal);
                if (area <= 0f)
                    return false;

                sum += t.Color * area;
                weight += area;
                oldCost += Cost(t.A, t.B, t.C);
            }

            Color color = sum / weight;

            Flatten(normal, centre);

            float signedArea = 0f;
            for (int i = 0; i < count; i++)
            {
                Vector2 a = _flat[i];
                Vector2 b = _flat[(i + 1) % count];
                signedArea += a.x * b.y - b.x * a.y;
            }

            if (signedArea <= 0f || !Triangulate(count))
                return false;

            int newCost = 0;
            foreach ((int a, int b, int c) in _plan)
            {
                newCost += Cost(_ring[a], _ring[b], _ring[c]);
            }

            if (newCost > oldCost)
                return false;

            if (newCost == oldCost && _plan.Count >= _regionIds.Count)
                return false;

            ApplyPlan(color);
            return true;
        }

        private void ApplyPlan(Color color)
        {
            _ids.Clear();
            _ids.AddRange(_regionIds);

            foreach (int id in _ids)
            {
                Tri t = _tris[id];
                _around[t.A].Remove(id);
                _around[t.B].Remove(id);
                _around[t.C].Remove(id);
            }

            for (int i = 0; i < _plan.Count; i++)
            {
                (int a, int b, int c) = _plan[i];
                Tri t = _tris[_ids[i]];

                t.A = _ring[a];
                t.B = _ring[b];
                t.C = _ring[c];
                t.Color = color;

                _around[t.A].Add(_ids[i]);
                _around[t.B].Add(_ids[i]);
                _around[t.C].Add(_ids[i]);
            }

            for (int i = _plan.Count; i < _ids.Count; i++)
            {
                _tris[_ids[i]].Alive = false;
            }
        }

        private void Load(List<MeshTriangle> input)
        {
            float cell = Mathf.Max(_settings.WeldDistance, 1e-9f);
            Dictionary<(long, long, long), int> lookup = new();
            Dictionary<(int, int, int), int> seen = new();

            int Weld(Vector3 p)
            {
                (long, long, long) key = ((long)Math.Round(p.x / cell), (long)Math.Round(p.y / cell), (long)Math.Round(p.z / cell));
                if (!lookup.TryGetValue(key, out int index))
                {
                    index = _positions.Count;
                    lookup[key] = index;
                    _positions.Add(p);
                    _around.Add(new List<int>(6));
                }

                return index;
            }

            foreach (MeshTriangle triangle in input)
            {
                int a = Weld(triangle.A);
                int b = Weld(triangle.B);
                int c = Weld(triangle.C);

                if (a == b || b == c || c == a)
                    continue;

                if (Vector3.Cross(_positions[b] - _positions[a], _positions[c] - _positions[a]).sqrMagnitude < 1e-14f)
                    continue;

                (int, int, int) key = Canonical(a, b, c);
                if (seen.ContainsKey(key))
                    continue;

                if (_settings.RemoveInternalFaces)
                {
                    (int, int, int) reversed = Canonical(a, c, b);

                    if (seen.TryGetValue(reversed, out int opposite) && _tris[opposite].Alive)
                    {
                        KillTriangle(opposite);
                        seen.Remove(reversed);
                        continue;
                    }
                }

                int id = _tris.Count;
                seen[key] = id;
                _tris.Add(new Tri { A = a, B = b, C = c, Color = triangle.Color });
                _around[a].Add(id);
                _around[b].Add(id);
                _around[c].Add(id);
            }
        }

        private void KillTriangle(int id)
        {
            Tri t = _tris[id];
            t.Alive = false;

            _around[t.A].Remove(id);
            _around[t.B].Remove(id);
            _around[t.C].Remove(id);
        }

        private static (int, int, int) Canonical(int a, int b, int c)
        {
            if (a < b && a < c)
                return (a, b, c);

            return b < c ? (b, c, a) : (c, a, b);
        }

        private List<MeshTriangle> Export()
        {
            List<MeshTriangle> result = new(_tris.Count);
            foreach (Tri t in _tris)
            {
                if (t.Alive)
                    result.Add(new MeshTriangle(_positions[t.A], _positions[t.B], _positions[t.C], t.Color));
            }

            return result;
        }

        private Vector3 P(int index) => _positions[index];

        private int Cost(int a, int b, int c) => Cost(_positions[a], _positions[b], _positions[c]);

        private int Cost(Vector3 a, Vector3 b, Vector3 c)
        {
            _scratch.Clear();
            return TriangleFitter.Fit(a, b, c, false, 0f, _settings.FitTolerance, _settings.MinSize, _scratch);
        }

        private Vector3 AreaVector(Tri t) => Vector3.Cross(_positions[t.B] - _positions[t.A], _positions[t.C] - _positions[t.A]);

        private bool ColorsClose(Color x, Color y)
        {
            float t = _settings.ColorTolerance;
            return Mathf.Abs(x.r - y.r) <= t && Mathf.Abs(x.g - y.g) <= t && Mathf.Abs(x.b - y.b) <= t && Mathf.Abs(x.a - y.a) <= t;
        }

        private bool RemoveVertices()
        {
            bool changed = false;

            for (int v = 0; v < _positions.Count; v++)
            {
                int count = _around[v].Count;
                if (count >= 3 && count <= _settings.MaxRing && TryRemoveVertex(v))
                    changed = true;
            }

            return changed;
        }

        private bool TryRemoveVertex(int v)
        {
            List<int> around = _around[v];
            int count = around.Count;

            _from.Clear();
            _to.Clear();
            foreach (int id in around)
            {
                Tri t = _tris[id];
                if (t.A == v)
                {
                    _from.Add(t.B);
                    _to.Add(t.C);
                }
                else if (t.B == v)
                {
                    _from.Add(t.C);
                    _to.Add(t.A);
                }
                else
                {
                    _from.Add(t.A);
                    _to.Add(t.B);
                }
            }

            if (!BuildRing(count))
                return false;

            Vector3 vertex = _positions[v];
            Vector3 centre = vertex;
            foreach (int r in _ring)
                centre += _positions[r];

            centre /= count + 1;

            Color first = _tris[around[0]].Color;
            Vector3 normal = Vector3.zero;
            foreach (int id in around)
            {
                Tri t = _tris[id];
                if (!ColorsClose(t.Color, first))
                    return false;

                normal += AreaVector(t);
            }

            float length = normal.magnitude;
            if (length <= 1e-12f)
                return false;

            normal /= length;

            float tolerance = _settings.PlanarTolerance;
            if (Mathf.Abs(Vector3.Dot(normal, vertex - centre)) > tolerance)
                return false;

            foreach (int r in _ring)
            {
                if (Mathf.Abs(Vector3.Dot(normal, _positions[r] - centre)) > tolerance)
                    return false;
            }

            int oldCost = 0;
            float weight = 0f;
            Color sum = new(0f, 0f, 0f, 0f);
            foreach (int id in around)
            {
                Tri t = _tris[id];
                float area = Vector3.Dot(AreaVector(t), normal);
                if (area <= 0f)
                    return false;

                sum += t.Color * area;
                weight += area;
                oldCost += Cost(t.A, t.B, t.C);
            }

            Color color = sum / weight;

            Vector3 u = Vector3.Cross(normal, Mathf.Abs(normal.x) < 0.9f ? Vector3.right : Vector3.up).normalized;
            Vector3 w = Vector3.Cross(normal, u);

            _flat.Clear();
            foreach (int r in _ring)
            {
                Vector3 offset = _positions[r] - centre;
                _flat.Add(new Vector2(Vector3.Dot(offset, u), Vector3.Dot(offset, w)));
            }

            float signedArea = 0f;
            for (int i = 0; i < count; i++)
            {
                Vector2 a = _flat[i];
                Vector2 b = _flat[(i + 1) % count];
                signedArea += a.x * b.y - b.x * a.y;
            }

            if (signedArea <= 0f)
                return false;

            if (!Triangulate(count))
                return false;

            int newCost = 0;
            foreach ((int a, int b, int c) in _plan)
                newCost += Cost(_ring[a], _ring[b], _ring[c]);

            if (newCost > oldCost)
                return false;

            _ids.Clear();
            _ids.AddRange(around);

            foreach (int id in _ids)
            {
                Tri t = _tris[id];
                _around[t.A].Remove(id);
                _around[t.B].Remove(id);
                _around[t.C].Remove(id);
            }

            for (int i = 0; i < _plan.Count; i++)
            {
                (int a, int b, int c) = _plan[i];
                int id = _ids[i];
                Tri t = _tris[id];

                t.A = _ring[a];
                t.B = _ring[b];
                t.C = _ring[c];
                t.Color = color;

                _around[t.A].Add(id);
                _around[t.B].Add(id);
                _around[t.C].Add(id);
            }

            for (int i = _plan.Count; i < _ids.Count; i++)
                _tris[_ids[i]].Alive = false;

            return true;
        }

        private bool BuildRing(int count)
        {
            _ring.Clear();

            int start = _from[0];
            int current = start;
            for (int step = 0; step < count; step++)
            {
                _ring.Add(current);

                int next = -1;
                for (int i = 0; i < count; i++)
                {
                    if (_from[i] != current)
                        continue;

                    if (next >= 0)
                        return false;

                    next = _to[i];
                }

                if (next < 0)
                    return false;

                current = next;
            }

            if (current != start)
                return false;

            for (int i = 0; i < count; i++)
            {
                for (int j = i + 1; j < count; j++)
                {
                    if (_ring[i] == _ring[j])
                        return false;
                }
            }

            return true;
        }

        private bool Triangulate(int n)
        {
            float perimeter = 0f;
            for (int i = 0; i < n; i++)
                perimeter += Vector3.Distance(P(_ring[i]), P(_ring[(i + 1) % n]));

            if (perimeter <= 0f)
                return false;

            for (int i = 0; i + 1 < n; i++)
                _dp[i, i + 1] = 0.0;

            for (int span = 2; span < n; span++)
            {
                for (int i = 0; i + span < n; i++)
                {
                    int j = i + span;
                    _dp[i, j] = double.PositiveInfinity;
                    _pick[i, j] = -1;

                    bool closing = i == 0 && j == n - 1;
                    if (!closing && !ChordInside(i, j, n))
                        continue;

                    for (int k = i + 1; k < j; k++)
                    {
                        double sides = _dp[i, k] + _dp[k, j];
                        if (double.IsPositiveInfinity(sides))
                            continue;

                        double cost = sides + TriangleCost(i, k, j, perimeter);
                        if (cost < _dp[i, j])
                        {
                            _dp[i, j] = cost;
                            _pick[i, j] = k;
                        }
                    }
                }
            }

            if (double.IsPositiveInfinity(_dp[0, n - 1]))
                return false;

            _plan.Clear();
            _stack.Clear();
            _stack.Push((0, n - 1));
            while (_stack.Count > 0)
            {
                (int i, int j) = _stack.Pop();
                if (j - i < 2)
                    continue;

                int k = _pick[i, j];
                _plan.Add((i, k, j));
                _stack.Push((i, k));
                _stack.Push((k, j));
            }

            return true;
        }

        private double TriangleCost(int i, int k, int j, float perimeter)
        {
            if (Orient(_flat[i], _flat[k], _flat[j]) <= AreaEpsilon)
                return double.PositiveInfinity;

            Vector3 a = P(_ring[i]);
            Vector3 b = P(_ring[k]);
            Vector3 c = P(_ring[j]);
            float edges = (a - b).magnitude + (b - c).magnitude + (c - a).magnitude;

            return Cost(a, b, c) + 0.01 * edges / perimeter;
        }

        private bool ChordInside(int i, int j, int n)
        {
            Vector2 a = _flat[i];
            Vector2 b = _flat[j];

            for (int e = 0; e < n; e++)
            {
                int f = (e + 1) % n;
                if (e == i || e == j || f == i || f == j)
                    continue;

                if (Crosses(a, b, _flat[e], _flat[f]))
                    return false;
            }

            float epsilon = 1e-5f * Vector2.Distance(a, b);
            for (int m = 0; m < n; m++)
            {
                if (m != i && m != j && DistanceToSegment(_flat[m], a, b) <= epsilon)
                    return false;
            }

            return Inside((a + b) * 0.5f, n);
        }

        private bool Inside(Vector2 p, int n)
        {
            bool inside = false;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Vector2 a = _flat[i];
                Vector2 b = _flat[j];
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }

            return inside;
        }

        private static float Orient(Vector2 a, Vector2 b, Vector2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

        private static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float d1 = Orient(c, d, a);
            float d2 = Orient(c, d, b);
            float d3 = Orient(a, b, c);
            float d4 = Orient(a, b, d);

            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lengthSquared = ab.sqrMagnitude;
            float t = lengthSquared > 0f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lengthSquared) : 0f;

            return (p - (a + ab * t)).magnitude;
        }

        private bool FlipEdges()
        {
            bool changed = false;

            for (int id = 0; id < _tris.Count; id++)
            {
                if (!_tris[id].Alive)
                    continue;

                for (int edge = 0; edge < 3; edge++)
                {
                    if (TryFlip(id, edge))
                    {
                        changed = true;
                        break;
                    }
                }
            }

            return changed;
        }

        private bool TryFlip(int id, int edge)
        {
            Tri t = _tris[id];
            int a, b, c;
            (a, b, c) = edge switch
            {
                0 => (t.A, t.B, t.C),
                1 => (t.B, t.C, t.A),
                _ => (t.C, t.A, t.B),
            };
            
            int other = -1;
            int d = -1;
            foreach (int candidate in _around[a])
            {
                if (candidate == id)
                    continue;

                Tri o = _tris[candidate];

                if ((o.A == a && o.B == b) || (o.B == a && o.C == b) || (o.C == a && o.A == b))
                    return false;

                int third;
                if (o.A == b && o.B == a)
                {
                    third = o.C;
                }
                else if (o.B == b && o.C == a)
                {
                    third = o.A;
                }
                else if (o.C == b && o.A == a)
                {
                    third = o.B;
                }
                else
                    continue;

                if (other >= 0)
                    return false;

                other = candidate;
                d = third;
            }

            if (other < 0 || d == c)
                return false;

            Tri u = _tris[other];
            if (!ColorsClose(t.Color, u.Color))
                return false;

            Vector3 pa = _positions[a];
            Vector3 pb = _positions[b];
            Vector3 pc = _positions[c];
            Vector3 pd = _positions[d];

            Vector3 n1 = Vector3.Cross(pb - pa, pc - pa);
            Vector3 n2 = Vector3.Cross(pa - pb, pd - pb);
            Vector3 normal = n1 + n2;
            if (normal.sqrMagnitude < 1e-20f)
                return false;

            normal.Normalize();
            if (Vector3.Dot(n1, normal) <= 0f || Vector3.Dot(n2, normal) <= 0f)
                return false;

            float tolerance = _settings.PlanarTolerance;
            if (Mathf.Abs(Vector3.Dot(normal, pc - pa)) > tolerance || Mathf.Abs(Vector3.Dot(normal, pd - pa)) > tolerance)
                return false;

            if (Vector3.Dot(Vector3.Cross(pa - pc, pd - pc), normal) <= AreaEpsilon || Vector3.Dot(Vector3.Cross(pd - pc, pb - pc), normal) <= AreaEpsilon)
                return false;

            int oldCost = Cost(pa, pb, pc) + Cost(pb, pa, pd);
            int newCost = Cost(pc, pa, pd) + Cost(pc, pd, pb);
            if (newCost >= oldCost)
                return false;

            Color color = (t.Color + u.Color) * 0.5f;

            _around[a].Remove(other);
            _around[b].Remove(id);
            _around[c].Add(other);
            _around[d].Add(id);

            t.A = c;
            t.B = a;
            t.C = d;
            t.Color = color;

            u.A = c;
            u.B = d;
            u.C = b;
            u.Color = color;

            return true;
        }
    }
}
#endif