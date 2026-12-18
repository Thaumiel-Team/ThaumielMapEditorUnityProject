#if UNITY_EDITOR
using Assets.Scripts.Components.Objects;
using Assets.Scripts.Enums;
using Assets.Scripts.Tools.ModelToTriangle;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Assets.Scripts.Tools.Editor
{
    public class ModelToTriangles : EditorWindow
    {
        private enum TriangleStyle
        {
            Solid,
            Flat
        }

        private enum ColorSource
        {
            MaterialAndTexture,
            MaterialOnly,
            SingleColor
        }

        private readonly struct SourceTriangle
        {
            public readonly ModelNode Node;

            public readonly Vector3 A, B, C, D;
            public readonly Color Color;
            public readonly bool IsQuad;

            public SourceTriangle(ModelNode node, Vector3 a, Vector3 b, Vector3 c, Color color) : this(node, a, b, c, Vector3.zero, color, false)
            {
            }

            public SourceTriangle(ModelNode node, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, bool isQuad)
            {
                Node = node;

                A = a;
                B = b;
                C = c;
                D = d;

                Color = color;
                IsQuad = isQuad;
            }
        }

        private enum UpAxis
        {
            Auto,
            Y,
            Z
        }

        private const string PrefLastFolder = "M2T_LastFolder";
        private const int WarnAt = 2000;

        [SerializeField]
        private string _path;

        private ModelData _model;
        private string _error;
        private UpAxis _upAxis = UpAxis.Auto;
        private Vector3 _size;
        private TriangleStyle _style = TriangleStyle.Flat;
        private float _thickness = 0.01f;
        private bool _doubleSided;
        private bool _flipFacing;
        private PrimitiveFlags _flags = PrimitiveFlags.Visible | PrimitiveFlags.Collidable;
        private ColorSource _colorSource = ColorSource.MaterialAndTexture;
        private Color _color = Color.white;
        private float _scale = 1f;
        private float _tolerance = 0.002f;
        private bool _static = true;
        private bool _mergeRegions = true;
        private bool _useQuads = true;
        private int _quadCount;
        private bool _removeInternalFaces;

        private float _minSize = 0.0001f;
        private bool _merge = true;
        private float _flatness = 0.002f;
        private float _colorTolerance = 0.03f;

        [SerializeField]
        private List<TriangleLodLevel> _lods = new();

        [SerializeField]
        private float _lodBoundsGrowth = 1.5f;

        private readonly Dictionary<ModelMaterial, Texture2D> _textures = new();
        private List<SourceTriangle> _prepared = new();

        private int _sourceCount;
        private int _mergedCount;
        private int _primitiveCount;
        private int _skippedCount;
        private bool _dirty = true;
        private bool _analyzeQueued;
        private Vector2 _scroll;

        [MenuItem("Thaumiel/Tools/Model to Triangles")]
        public static void Open()
        {
            ModelToTriangles window = GetWindow<ModelToTriangles>(false, "Model to Triangles");
            window.minSize = new Vector2(360f, 460f);
            window._dirty = true;
            window.Show();
        }

        private void OnDisable() => ClearTextures();

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.HelpBox("Choose an OBJ, STL, GLB or glTF file from your computer. A new schematic will be created from triangle primitives.", MessageType.Info);

            if (GUILayout.Button("Open Model File...", GUILayout.Height(28)))
                EditorApplication.delayCall += Browse;

            if (!string.IsNullOrEmpty(_path))
                EditorGUILayout.LabelField(new GUIContent(Path.GetFileName(_path), _path));

            if (_error != null)
                EditorGUILayout.HelpBox(_error, MessageType.Error);

            EditorGUI.BeginChangeCheck();
            EditorGUILayout.Space(6);
            GUILayout.Label("Shape", EditorStyles.boldLabel);
            _style = (TriangleStyle)EditorGUILayout.EnumPopup(new GUIContent("Triangle Style", "Solid has thickness, like a normal primitive. Flat is one sided, like a Quad."), _style);
            if (_style == TriangleStyle.Solid)
            {
                _thickness = Mathf.Max(0.0001f, EditorGUILayout.FloatField(new GUIContent("Thickness", "Extruded inwards from the model's surface."), _thickness));
            }
            else
            {
                _doubleSided = EditorGUILayout.Toggle(new GUIContent("Double Sided", "Adds a second, reversed triangle. Doubles the primitive count."), _doubleSided);
                _flipFacing = EditorGUILayout.Toggle(new GUIContent("Flip Facing", "Use if the triangles are only visible from inside the model."), _flipFacing);
                _useQuads = EditorGUILayout.Toggle(new GUIContent("Use Quads", "Merges pairs of triangles that form a flat rectangle into one Quad primitive."), _useQuads);
            }

            _scale = Mathf.Max(0.0001f, EditorGUILayout.FloatField("Scale Multiplier", _scale));
            _upAxis = (UpAxis)EditorGUILayout.EnumPopup(new GUIContent("Up Axis", "Auto uses Z for STL and Y for everything else. Change it if the model is lying down."), _upAxis);
            _tolerance = EditorGUILayout.Slider(new GUIContent("Fit Tolerance", "How far from right or isosceles a triangle may be and still use one primitive. Higher means fewer primitives and small gaps."), _tolerance, 0f, 0.05f);

            EditorGUILayout.Space(6);
            GUILayout.Label("Optimization", EditorStyles.boldLabel);
            _minSize = Mathf.Max(0f, EditorGUILayout.DelayedFloatField(new GUIContent("Min Triangle Size (m)", "Triangles with an edge or a height shorter than this are dropped. Raise it to cull tiny details."), _minSize));
            _merge = EditorGUILayout.Toggle(new GUIContent("Merge Flat Areas", "Welds vertices, removes duplicate triangles, removes vertices inside flat areas and picks the triangle layout that needs the fewest primitives. The outline of each flat area is kept."), _merge);
            if (_merge)
            {
                _flatness = Mathf.Max(0f, EditorGUILayout.DelayedFloatField(new GUIContent("Flatness Tolerance (m)", "How far a surface may bend away from flat and still be merged. Higher merges more, and slightly changes the shape."), _flatness));
                _colorTolerance = EditorGUILayout.Slider(new GUIContent("Color Tolerance", "How different two neighbouring colors may be and still be merged into one primitive."), _colorTolerance, 0f, 0.3f);
                _mergeRegions = EditorGUILayout.Toggle(new GUIContent("Merge Regions", "Merges whole coplanar, same colored areas into one outline and retriangulates it. Regions with holes are skipped."), _mergeRegions);
                _removeInternalFaces = EditorGUILayout.Toggle(new GUIContent("Remove Internal Faces", "Deletes pairs of triangles that sit on top of each other facing opposite ways, like the touching sides of two boxes. Do not use this if the model has thin sheets modeled as two opposite faces, because they would be deleted."), _removeInternalFaces);
            }

            EditorGUILayout.Space(6);
            GUILayout.Label("Primitive Settings", EditorStyles.boldLabel);
            _colorSource = (ColorSource)EditorGUILayout.EnumPopup("Color From", _colorSource);
            if (_colorSource == ColorSource.SingleColor)
                _color = EditorGUILayout.ColorField("Color", _color);

            _flags = (PrimitiveFlags)EditorGUILayout.EnumFlagsField("Primitive Flags", _flags);
            _static = EditorGUILayout.Toggle("Static", _static);

            if (EditorGUI.EndChangeCheck())
                _dirty = true;

            EditorGUILayout.Space(6);
            GUILayout.Label("LOD Groups", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Each LOD level becomes its own schematic object with its own Builder. Auto bounds grow with each successive level so the LOD zones nest. The main schematic stores the level list in trilodschm so the plugin hides every level until a player enters the bounds. Generated levels start hidden in the scene.", MessageType.None);

            _lodBoundsGrowth = Mathf.Max(1f, EditorGUILayout.DelayedFloatField(new GUIContent("Auto Bounds Growth", "Multiplier applied for each successive LOD level. LOD 0 is multiplied once, LOD 1 twice, LOD 2 three times, and so on."), _lodBoundsGrowth));

            int removeIndex = -1;

            for (int i = 0; i < _lods.Count; i++)
            {
                TriangleLodLevel level = _lods[i];
                if (level == null)
                {
                    _lods[i] = level = new TriangleLodLevel { Suffix = $"_LOD{i}" };
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        level.Enabled = EditorGUILayout.ToggleLeft($"LOD {i}", level.Enabled);

                        if (GUILayout.Button("Remove", GUILayout.Width(70f)))
                            removeIndex = i;
                    }

                    using (new EditorGUI.DisabledScope(!level.Enabled))
                    {
                        level.Suffix = EditorGUILayout.DelayedTextField(new GUIContent("Name Suffix", "Appended to the schematic name."), level.Suffix);
                        level.AutoBounds = EditorGUILayout.Toggle(new GUIContent("Auto Bounds", "Uses the LOD mesh size as the trigger box, scaled by the Auto Bounds Growth for each level. The box is centered on the schematic root and covers the whole mesh."), level.AutoBounds);
                        if (!level.AutoBounds)
                            level.Bounds = EditorGUILayout.Vector3Field("Bounds (m)", level.Bounds);

                        level.Flatness = Mathf.Max(0f, EditorGUILayout.DelayedFloatField(new GUIContent("Flatness (m)", "How far a surface may bend and still be merged. Higher merges more and produces fewer primitives."), level.Flatness));
                        level.MinSize = Mathf.Max(0f, EditorGUILayout.DelayedFloatField(new GUIContent("Min Triangle Size (m)", "Triangles smaller than this are dropped."), level.MinSize));
                        level.MergeRegions = EditorGUILayout.Toggle("Merge Regions", level.MergeRegions);

                        if (_style == TriangleStyle.Flat)
                        {
                            level.DoubleSided = EditorGUILayout.Toggle("Double Sided", level.DoubleSided);
                            level.UseQuads = EditorGUILayout.Toggle("Use Quads", level.UseQuads);
                        }
                    }
                }
            }

            if (removeIndex >= 0)
                _lods.RemoveAt(removeIndex);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Add LOD Level"))
                    _lods.Add(new TriangleLodLevel { Suffix = $"_LOD{_lods.Count}" });

                using (new EditorGUI.DisabledScope(_lods.Count == 0))
                {
                    if (GUILayout.Button("Clear LOD Levels"))
                        _lods.Clear();
                }
            }

            if (_dirty && !_analyzeQueued && GUIUtility.hotControl == 0)
            {
                _analyzeQueued = true;
                EditorApplication.delayCall += () =>
                {
                    _analyzeQueued = false;
                    if (this == null || !_dirty)
                        return;

                    Analyze();
                    Repaint();
                };
            }

            EditorGUILayout.Space(8);
            if (_model != null && _sourceCount == 0)
            {
                EditorGUILayout.HelpBox("No triangles found in this file.", MessageType.Warning);
            }
            else if (_model != null)
            {
                EditorGUILayout.LabelField("Model Size (m)", $"{_size.x:0.###} x {_size.y:0.###} x {_size.z:0.###}");
                if (_model.Warnings.Count > 0)
                    EditorGUILayout.HelpBox(string.Join("\n", _model.Warnings), MessageType.Warning);

                string skipped = _skippedCount > 0 ? $"\n{_skippedCount:N0} degenerate triangle(s) will be skipped." : string.Empty;
                string merged = _merge ? $" -> {_mergedCount:N0} after merging" : string.Empty;
                string quads = string.Empty;
                if (_quadCount > 0)
                    quads = $" ({_quadCount:N0} quads)";

                EditorGUILayout.HelpBox($"{_sourceCount:N0} model triangles{merged} -> {_primitiveCount:N0} primitives{quads}{skipped}", _primitiveCount > WarnAt ? MessageType.Warning : MessageType.None);
                if (_primitiveCount > WarnAt)
                    EditorGUILayout.HelpBox("This many primitives can cause lag in game. Consider decimating the model (e.g. Blender's Decimate modifier) first.", MessageType.Warning);
            }

            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(_path)))
            {
                if (GUILayout.Button("Reload File"))
                    EditorApplication.delayCall += LoadModel;
            }

            using (new EditorGUI.DisabledScope(_model == null || _primitiveCount == 0))
            {
                if (GUILayout.Button("Convert", GUILayout.Height(36)))
                    EditorApplication.delayCall += Convert;
            }

            EditorGUILayout.EndScrollView();
        }

        private void Browse()
        {
            string path = EditorUtility.OpenFilePanel("Open Model", EditorPrefs.GetString(PrefLastFolder, string.Empty), ModelFileLoader.Extensions);
            if (string.IsNullOrEmpty(path))
                return;

            EditorPrefs.SetString(PrefLastFolder, Path.GetDirectoryName(path));
            _path = path;
            LoadModel();
        }

        private void LoadModel()
        {
            _model = null;
            _error = null;
            _sourceCount = _mergedCount = _primitiveCount = _skippedCount = 0;
            _prepared = new List<SourceTriangle>();
            _quadCount = 0;
            ClearTextures();

            try
            {
                EditorUtility.DisplayProgressBar("Model to Triangles", "Reading file...", 0.5f);
                _model = ModelFileLoader.Load(_path);
            }
            catch (Exception exception)
            {
                _error = $"Could not load the file: {exception.Message}";
                Debug.LogException(exception);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            _dirty = true;
            Repaint();
        }

        private void ClearTextures()
        {
            foreach (Texture2D texture in _textures.Values)
            {
                if (texture != null)
                    DestroyImmediate(texture);
            }

            _textures.Clear();
        }

        private bool IsZUp => _upAxis == UpAxis.Z || (_upAxis == UpAxis.Auto && Path.GetExtension(_path).ToLowerInvariant() == ".stl");

        private Vector3 ToUnityBasis(Vector3 v)
        {
            if (IsZUp)
                v = new Vector3(v.x, v.z, -v.y);

            return new Vector3(-v.x, v.y, v.z);
        }

        private void ApplyNodeTransform(ModelNode source, Transform target)
        {
            target.localPosition = ToUnityBasis(source.Position);

            Vector3 forward = ToUnityBasis(
                source.Rotation * Vector3.forward
            );

            Vector3 up = ToUnityBasis(
                source.Rotation * Vector3.up
            );

            target.localRotation = Quaternion.LookRotation(forward, up);

            target.localScale = IsZUp
                ? new Vector3(source.Scale.x, source.Scale.z, source.Scale.y)
                : source.Scale;
        }

        private void Analyze()
        {
            if (_model == null && _error == null && !string.IsNullOrEmpty(_path))
                LoadModel();

            _dirty = false;
            _prepared = new List<SourceTriangle>();
            _sourceCount = _mergedCount = _primitiveCount = _skippedCount = 0;
            _size = Vector3.zero;
            _quadCount = 0;

            if (_model == null)
                return;

            try
            {
                _prepared = Gather(out _sourceCount);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            _mergedCount = _prepared.Count;
            if (_prepared.Count == 0)
                return;

            foreach (SourceTriangle prepared in _prepared)
            {
                if (prepared.IsQuad)
                    _quadCount++;
            }

            bool hasBounds = false;
            Vector3 min = Vector3.zero;
            Vector3 max = Vector3.zero;

            void MeasurePoint(Vector3 point)
            {
                if (!hasBounds)
                {
                    min = max = point;
                    hasBounds = true;
                    return;
                }

                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }

            void MeasureNode(ModelNode node, Matrix4x4 parent)
            {
                Matrix4x4 world = parent * node.LocalMatrix;

                foreach (ModelTriangle triangle in node.Triangles)
                {
                    MeasurePoint(ToUnityBasis(world.MultiplyPoint3x4(triangle.A)) * _scale);
                    MeasurePoint(ToUnityBasis(world.MultiplyPoint3x4(triangle.B)) * _scale);
                    MeasurePoint(ToUnityBasis(world.MultiplyPoint3x4(triangle.C)) * _scale);
                }

                foreach (ModelNode child in node.Children)
                    MeasureNode(child, world);
            }

            MeasureNode(_model.Root, Matrix4x4.identity);

            if (hasBounds)
                _size = max - min;

            List<TrianglePlacement> placements = new();
            foreach (SourceTriangle triangle in _prepared)
            {
                placements.Clear();

                if (Fit(triangle, placements) == 0)
                    _skippedCount++;

                _primitiveCount += placements.Count;
            }
        }

        private Transform CreateNode(ModelNode source, Transform parent, GameObject prefab, Dictionary<ModelNode, Transform> nodeTransforms)
        {
            GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;

            if (instance == null)
                throw new InvalidOperationException($"Could not instantiate EmptyGameObject prefab for '{source.Name}'.");

            instance.name = source.Name;
            instance.transform.SetParent(parent, false);
            ApplyNodeTransform(source, instance.transform);
            instance.isStatic = _static;
            nodeTransforms.Add(source, instance.transform);
            foreach (ModelNode child in source.Children)
            {
                CreateNode(
                    child,
                    instance.transform,
                    prefab,
                    nodeTransforms
                );
            }

            return instance.transform;
        }

        private int Fit(in SourceTriangle triangle, List<TrianglePlacement> placements) =>
            Fit(triangle, placements, _minSize, _doubleSided);

        private int Fit(in SourceTriangle triangle, List<TrianglePlacement> placements, float minSize, bool doubleSided)
        {
            if (triangle.IsQuad)
                return FitQuad(triangle, placements, minSize, doubleSided);

            bool solid = _style == TriangleStyle.Solid;
            float thickness = _thickness / _scale;
            float minimum = minSize / _scale;
            Vector3 b = triangle.B;
            Vector3 c = triangle.C;
            if (!solid && _flipFacing)
                (b, c) = (c, b);

            int added = TriangleFitter.Fit(triangle.A, b, c, solid, thickness, _tolerance, minimum, placements);
            if (!solid && doubleSided)
                TriangleFitter.Fit(triangle.A, c, b, false, thickness, _tolerance, minimum, placements);

            return added;
        }

        private int FitQuad(in SourceTriangle quad, List<TrianglePlacement> placements, float minSize, bool doubleSided)
        {
            float minimum = minSize / _scale;
            Vector3 b = quad.B;
            Vector3 d = quad.D;

            if (_flipFacing)
                (b, d) = (d, b);

            int added = 0;

            if (QuadFitter.TryPlace(quad.A, b, quad.C, d, minimum, out TrianglePlacement placement))
            {
                placements.Add(placement);
                added++;
            }

            if (doubleSided && QuadFitter.TryPlace(quad.A, d, quad.C, b, minimum, out placement))
            {
                placements.Add(placement);
                added++;
            }

            return added;
        }

        private List<SourceTriangle> Gather(out int inputCount)
        {
            OptimizerSettings settings = new()
            {
                PlanarTolerance = _flatness / _scale,
                ColorTolerance = _colorTolerance,
                FitTolerance = _tolerance,
                MinSize = _minSize / _scale,
                MergeRegions = _mergeRegions,
                RemoveInternalFaces = _removeInternalFaces
            };

            return Gather(_merge, settings, "Merging flat areas...", _useQuads, out inputCount);
        }

        private List<SourceTriangle> Gather(bool merge, OptimizerSettings settings, string title, bool useQuads, out int inputCount)
        {
            List<SourceTriangle> result = new();
            List<MeshTriangle> leftovers = new();
            List<MeshQuad> quads = new();
            int total = 0;

            if (_model != null)
            {
                List<MeshTriangle> buffer = new();
                bool stopped = false;

                bool Report(float progress) => stopped = EditorUtility.DisplayCancelableProgressBar("Model to Triangles", title, progress);

                void GatherNode(ModelNode node)
                {
                    buffer.Clear();

                    foreach (ModelTriangle triangle in node.Triangles)
                    {
                        buffer.Add(new MeshTriangle(
                            ToUnityBasis(triangle.A),
                            ToUnityBasis(triangle.C),
                            ToUnityBasis(triangle.B),
                            GetColor(triangle.Material, triangle.UvA, triangle.UvB, triangle.UvC)
                        ));
                    }

                    total += buffer.Count;

                    List<MeshTriangle> final = merge && !stopped && buffer.Count > 0
                        ? TriangleOptimizer.Optimize(buffer, settings, Report)
                        : buffer;

                    if (useQuads && _style == TriangleStyle.Flat && final.Count > 1)
                    {
                        QuadMerger.Merge(final, settings.FitTolerance, settings.PlanarTolerance, settings.ColorTolerance, settings.MinSize, leftovers, quads);

                        foreach (MeshQuad quad in quads)
                            result.Add(new SourceTriangle(node, quad.A, quad.B, quad.C, quad.D, quad.Color, true));

                        foreach (MeshTriangle triangle in leftovers)
                            result.Add(new SourceTriangle(node, triangle.A, triangle.B, triangle.C, triangle.Color));
                    }
                    else
                    {
                        foreach (MeshTriangle triangle in final)
                            result.Add(new SourceTriangle(node, triangle.A, triangle.B, triangle.C, triangle.Color));
                    }

                    foreach (ModelNode child in node.Children)
                        GatherNode(child);
                }

                GatherNode(_model.Root);
            }

            inputCount = total;
            return result;
        }

        private bool UsesQuads()
        {
            if (_style != TriangleStyle.Flat)
                return false;

            if (_useQuads)
                return true;

            foreach (TriangleLodLevel level in _lods)
            {
                if (level != null && level.Enabled && level.UseQuads)
                    return true;
            }

            return false;
        }

        private void Convert()
        {
            if (_dirty || _prepared.Count == 0)
                Analyze();

            List<SourceTriangle> triangles = _prepared;
            if (_primitiveCount == 0)
                return;

            if (_primitiveCount > WarnAt && !EditorUtility.DisplayDialog("Model to Triangles", $"This will create {_primitiveCount:N0} primitives. Continue?", "Convert", "Cancel"))
                return;

            Dictionary<PrimitiveToyType, GameObject> prefabs = new();
            List<PrimitiveToyType> types = new();
            if (_style == TriangleStyle.Solid)
            {
                types.Add(PrimitiveToyType.TriangleSolid);
                types.Add(PrimitiveToyType.Triangle90Solid);
            }
            else
            {
                types.Add(PrimitiveToyType.Triangle);
                types.Add(PrimitiveToyType.Triangle90);

                if (UsesQuads())
                    types.Add(PrimitiveToyType.Quad);
            }

            foreach (PrimitiveToyType type in types)
            {
                string path = $"Assets/Parts/Primitives/{type}.prefab";
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null || !prefab.TryGetComponent(out PrimitiveObject _))
                {
                    EditorUtility.DisplayDialog("Model to Triangles", $"Missing primitive prefab at '{path}'.", "OK");
                    return;
                }

                prefabs[type] = prefab;
            }

            string name = SanitizeName($"{Path.GetFileNameWithoutExtension(_path)}_Triangles");

            GameObject emptyGameObjectPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Parts/Empty GameObject.prefab");
            if (emptyGameObjectPrefab == null || !emptyGameObjectPrefab.TryGetComponent<EmptyGameObject>(out _))
            {
                EditorUtility.DisplayDialog("Model to Triangles", "Missing EmptyGameObject prefab or component at 'Assets/Parts/Empty GameObject.prefab'.", "OK");
                return;
            }

            GameObject root = new(name);
            Builder builder = root.AddComponent<Builder>();

            Dictionary<ModelNode, Transform> nodeTransforms = new();
            Transform modelRoot = CreateNode(_model.Root, root.transform, emptyGameObjectPrefab, nodeTransforms);
            modelRoot.localScale = Vector3.one * _scale;

            List<GameObject> lodRoots = new();
            int created = 0;
            bool cancelled = false;

            try
            {
                created = CreatePrimitives(nodeTransforms, triangles, prefabs, _minSize, _doubleSided, "Triangle", ref cancelled);

                List<string> lodEntries = new();
                HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase) { name };
                Vector3 previousBounds = Vector3.zero;

                if (!cancelled)
                {
                    for (int i = 0; i < _lods.Count; i++)
                    {
                        TriangleLodLevel level = _lods[i];
                        if (level == null || !level.Enabled)
                            continue;

                        if (BuildLod(root.transform, name, i, level, usedNames, ref previousBounds, prefabs, emptyGameObjectPrefab, lodRoots, out string lodEntry, ref cancelled))
                            lodEntries.Add(lodEntry);

                        if (cancelled)
                            break;
                    }
                }

                if (cancelled)
                {
                    foreach (GameObject lodRoot in lodRoots)
                    {
                        DestroyImmediate(lodRoot);
                    }

                    DestroyImmediate(root);
                    return;
                }

                builder.SetInfo("trilodenabled", lodEntries.Count > 0 ? "true" : "false");
                builder.SetInfo("trilodschm", string.Join(",", lodEntries));
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            Undo.RegisterCreatedObjectUndo(root, "Model to Triangles");

            foreach (GameObject lodRoot in lodRoots)
            {
                Undo.RegisterCreatedObjectUndo(lodRoot, "Model to Triangles LOD");
                SceneVisibilityManager.instance.Hide(lodRoot, true);
            }

            EditorSceneManager.MarkSceneDirty(root.scene);
            Selection.activeGameObject = root;

            Debug.Log($"[Model to Triangles] Created '{name}' with {created:N0} primitives and {lodRoots.Count} LOD schematic(s).");

            if (!string.IsNullOrWhiteSpace(builder.GetInfo("trilodschm")))
                Debug.Log($"[Model to Triangles] LOD groups: {builder.GetInfo("trilodschm")}");
        }

        private bool BuildLod(Transform mainRoot, string baseName, int index, TriangleLodLevel level, HashSet<string> usedNames, ref Vector3 previousBounds, Dictionary<PrimitiveToyType, GameObject> prefabs, GameObject emptyGameObjectPrefab, List<GameObject> lodRoots, out string entry, ref bool cancelled)
        {
            entry = null;

            OptimizerSettings settings = new()
            {
                PlanarTolerance = Mathf.Max(0f, level.Flatness) / _scale,
                ColorTolerance = _colorTolerance,
                FitTolerance = _tolerance,
                MinSize = Mathf.Max(0f, level.MinSize) / _scale,
                MergeRegions = level.MergeRegions,
                RemoveInternalFaces = _removeInternalFaces
            };

            List<SourceTriangle> triangles = Gather(true, settings, $"Merging LOD {index}...", level.UseQuads, out _);
            if (triangles.Count == 0)
            {
                Debug.LogWarning($"[Model to Triangles] LOD {index} has no triangles and was skipped.");
                return false;
            }

            string lodName = ResolveLodName(baseName, level, index);
            if (!usedNames.Add(lodName))
            {
                Debug.LogWarning($"[Model to Triangles] LOD {index} uses the name '{lodName}' more than once and was skipped.");
                return false;
            }

            GameObject lodRoot = new(lodName);
            lodRoot.transform.SetPositionAndRotation(mainRoot.position, mainRoot.rotation);
            lodRoot.AddComponent<Builder>();

            Dictionary<ModelNode, Transform> nodeTransforms = new();
            Transform modelRoot = CreateNode(_model.Root, lodRoot.transform, emptyGameObjectPrefab, nodeTransforms);
            modelRoot.localScale = Vector3.one * _scale;

            int created = CreatePrimitives(nodeTransforms, triangles, prefabs, level.MinSize, level.DoubleSided, $"LOD {index}", ref cancelled);
            if (cancelled || created == 0)
            {
                if (!cancelled)
                    Debug.LogWarning($"[Model to Triangles] LOD {index} produced no primitives and was skipped.");

                DestroyImmediate(lodRoot);
                return false;
            }

            bool useAuto = level.AutoBounds || level.Bounds.x <= 0f || level.Bounds.y <= 0f || level.Bounds.z <= 0f;
            Vector3 bounds = useAuto
                ? CalculateAutoBounds(lodRoot.transform, nodeTransforms, triangles, index, previousBounds)
                : level.Bounds;

            previousBounds = bounds;
            lodRoots.Add(lodRoot);
            entry = FormatLodEntry(lodName, bounds);
            Debug.Log($"[Model to Triangles] Created LOD '{lodName}' with {created:N0} primitives and bounds {bounds}.");
            return true;
        }

        private Vector3 CalculateAutoBounds(Transform root, Dictionary<ModelNode, Transform> nodeTransforms, List<SourceTriangle> triangles, int index, Vector3 previousBounds)
        {
            Vector3 measured = MeasureBounds(root, nodeTransforms, triangles);
            float multiplier = Mathf.Pow(Mathf.Max(1f, _lodBoundsGrowth), index + 1);
            Vector3 bounds = measured * multiplier;

            if (previousBounds != Vector3.zero)
                bounds = Vector3.Max(bounds, previousBounds * 1.001f);

            return bounds;
        }

        private static Vector3 MeasureBounds(Transform root, Dictionary<ModelNode, Transform> nodeTransforms, List<SourceTriangle> triangles)
        {
            bool hasBounds = false;
            Vector3 min = Vector3.zero;
            Vector3 max = Vector3.zero;

            void Measure(ModelNode node, Vector3 point)
            {
                if (!nodeTransforms.TryGetValue(node, out Transform nodeTransform))
                    return;

                Vector3 local = root.InverseTransformPoint(nodeTransform.TransformPoint(point));

                if (!hasBounds)
                {
                    min = max = local;
                    hasBounds = true;
                    return;
                }

                min = Vector3.Min(min, local);
                max = Vector3.Max(max, local);
            }

            foreach (SourceTriangle triangle in triangles)
            {
                Measure(triangle.Node, triangle.A);
                Measure(triangle.Node, triangle.B);
                Measure(triangle.Node, triangle.C);

                if (triangle.IsQuad)
                    Measure(triangle.Node, triangle.D);
            }

            if (!hasBounds)
                return Vector3.one;

            Vector3 extent = Vector3.Max(Vector3.Max(-min, max), Vector3.zero) * 2f;

            return new Vector3(
                Mathf.Max(extent.x, 0.001f),
                Mathf.Max(extent.y, 0.001f),
                Mathf.Max(extent.z, 0.001f)
            );
        }

        private int CreatePrimitives(Dictionary<ModelNode, Transform> nodeTransforms, List<SourceTriangle> triangles, Dictionary<PrimitiveToyType, GameObject> prefabs, float minSize, bool doubleSided, string label, ref bool cancelled)
        {
            List<TrianglePlacement> placements = new();
            int created = 0;

            for (int i = 0; i < triangles.Count; i++)
            {
                if (i % 50 == 0 && EditorUtility.DisplayCancelableProgressBar("Model to Triangles", $"{label} {i:N0} / {triangles.Count:N0}", (float)i / triangles.Count))
                {
                    cancelled = true;
                    break;
                }

                SourceTriangle triangle = triangles[i];
                placements.Clear();
                Fit(triangle, placements, minSize, doubleSided);
                if (placements.Count == 0)
                    continue;

                Color color = triangle.Color;
                foreach (TrianglePlacement placement in placements)
                {
                    GameObject instance = Instantiate(
                        prefabs[placement.Type],
                        nodeTransforms[triangle.Node],
                        false
                    );

                    instance.name = $"{placement.Type} {created++}";
                    instance.transform.SetLocalPositionAndRotation(placement.Position, placement.Rotation);
                    instance.transform.localScale = placement.Scale;
                    instance.isStatic = _static;

                    PrimitiveObject primitive = instance.GetComponent<PrimitiveObject>();
                    primitive.PrimitiveType = placement.Type;
                    primitive.PrimitiveFlags = _flags;
                    primitive.Color = color;
                    primitive.Static = _static;
                }
            }

            return created;
        }

        private static string ResolveLodName(string baseName, TriangleLodLevel level, int index)
        {
            string suffix = level != null && !string.IsNullOrWhiteSpace(level.Suffix) ? level.Suffix.Trim() : $"_LOD{index}";
            return SanitizeName(baseName + suffix);
        }

        private static string SanitizeName(string value)
        {
            foreach (char invalid in Path.GetInvalidFileNameChars())
                value = value.Replace(invalid, '_');

            return value.Replace(',', '_').Replace('[', '_').Replace(']', '_');
        }

        private static string FormatLodEntry(string name, Vector3 bounds) =>
            $"[{name}, {FormatFloat(bounds.x)}, {FormatFloat(bounds.y)}, {FormatFloat(bounds.z)}]";

        private static string FormatFloat(float value) =>
            value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

        private Color GetColor(ModelMaterial material, Vector2 uvA, Vector2 uvB, Vector2 uvC)
        {
            if (_colorSource == ColorSource.SingleColor || material == null)
                return _color;

            Color color = material.Color;
            if (_colorSource == ColorSource.MaterialAndTexture && material.TextureBytes != null)
            {
                if (!_textures.TryGetValue(material, out Texture2D texture))
                {
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!texture.LoadImage(material.TextureBytes))
                    {
                        Debug.LogWarning("[Model to Triangles] A texture is not a PNG or JPG; using its material color.");
                        DestroyImmediate(texture);
                        texture = null;
                    }

                    _textures[material] = texture;
                }

                if (texture != null)
                {
                    Vector2 centre = (uvA + uvB + uvC) / 3f;

                    Color sum = Sample(texture, centre) + Sample(texture, (centre + uvA) * 0.5f) + Sample(texture, (centre + uvB) * 0.5f) + Sample(texture, (centre + uvC) * 0.5f);
                    color *= sum / 4f;
                }
            }

            if (!material.Transparent)
                color.a = 1f;

            return color;
        }

        private static Color Sample(Texture2D texture, Vector2 uv) =>
            texture.GetPixelBilinear(Mathf.Repeat(uv.x, 1f), Mathf.Repeat(uv.y, 1f));
    }
}
#endif