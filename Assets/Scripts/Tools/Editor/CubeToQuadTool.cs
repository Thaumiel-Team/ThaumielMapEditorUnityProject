using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Components.Objects;
using Assets.Scripts.Enums;
using Assets.Scripts.Tools.CubeToQuad;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Assets.Scripts.Tools.Editor
{
    public class CubeToQuadToolWindow : EditorWindow
    {
        private const string PrefSceneHighlight = "CQT_SceneHighlight";
        private const string PrefIncludeChildren = "CQT_IncludeChildren";
        private const string PrefFaces = "CQT_Faces";

        private static readonly Color ColCubeWire = new(0.20f, 1.00f, 0.40f, 0.80f);
        private static readonly Color ColCubeWireHover = new(1.00f, 0.85f, 0.20f, 1.00f);
        private static readonly Color ColFaceFill = new(0.20f, 1.00f, 0.40f, 0.22f);
        private static readonly Color ColFaceOutline = new(0.20f, 1.00f, 0.40f, 1.00f);
        private static readonly Color ColFaceHoverFill = new(1.00f, 0.85f, 0.20f, 0.45f);
        private static readonly Color ColFaceHoverOutline = new(1.00f, 0.90f, 0.30f, 1.00f);
        private static readonly Color ColFaceUnselectedFill = new(1.00f, 1.00f, 1.00f, 0.20f);
        private static readonly Color ColFaceUnselectedOutline = new(1.00f, 1.00f, 1.00f, 0.90f);

        private static readonly List<PrimitiveObject> HighlightedCubes = new();
        private static readonly Vector3[] CornerBuffer = new Vector3[4];
        private static bool _cacheDirty = true;
        private static double _lastCacheRefresh;
        private static PrimitiveObject _hoverCube;
        private static CubeFaceInfo _hoverFace;
        private static bool _hasHoverFace;
        private static GUIStyle _sceneTooltipStyle;

        private PreviewRenderUtility _preview;
        private Mesh _previewMesh;
        private Material _materialFace;
        private Material _materialSelected;
        private Material _materialHover;
        private Rect _previewRect;
        private float _previewYaw = 35f;
        private float _previewPitch = 22f;
        private float _previewDistance = 2.8f;
        private bool _draggingPreview;
        private bool _draggedPreview;
        private bool _previewRenderErrorLogged;
        private Vector2 _dragStart;
        private CubeFaces _hoverPreviewFace = CubeFaces.None;
        private CubeFaces _faces = CubeFaces.All;
        private List<PrimitiveObject> _selectedCubes = new();
        private bool _selectionMixed;
        private bool _includeChildren;
        private bool _sceneHighlight;
        private Vector2 _scroll;
        private GUIStyle _previewHintStyle;
        private GUIStyle _previewTooltipStyle;

        [NonSerialized]
        private bool _previewReady;

        [InitializeOnLoadMethod]
        private static void InitializeSceneHighlight()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            SceneView.duringSceneGui += OnSceneGUI;
            EditorApplication.hierarchyChanged -= InvalidateHighlightCache;
            EditorApplication.hierarchyChanged += InvalidateHighlightCache;
            Undo.undoRedoPerformed -= InvalidateHighlightCache;
            Undo.undoRedoPerformed += InvalidateHighlightCache;
            Selection.selectionChanged -= InvalidateHighlightCache;
            Selection.selectionChanged += InvalidateHighlightCache;
        }

        [MenuItem("Thaumiel/Tools/Cube to Quad Tool")]
        public static void Open()
        {
            CubeToQuadToolWindow window = GetWindow<CubeToQuadToolWindow>(false, "Cube to Quad");
            window.minSize = new Vector2(400f, 640f);
            window.Show();
        }

        private void OnEnable()
        {
            wantsMouseMove = true;
            wantsMouseEnterLeaveWindow = true;
            CleanupPreviewResources();
            _includeChildren = EditorPrefs.GetBool(PrefIncludeChildren, false);
            _sceneHighlight = EditorPrefs.GetBool(PrefSceneHighlight, true);
            _faces = (CubeFaces)EditorPrefs.GetInt(PrefFaces, (int)CubeFaces.All);
            if ((_faces & ~CubeFaces.All) != 0)
                _faces = CubeFaces.All;

            Selection.selectionChanged += OnSelectionChanged;
            Undo.undoRedoPerformed += OnUndoRedo;
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            RefreshSelection(loadFaces: true);
            _previewReady = false;
            EditorApplication.delayCall += EnablePreviewWhenReady;
        }

        private void OnDisable()
        {
            Selection.selectionChanged -= OnSelectionChanged;
            Undo.undoRedoPerformed -= OnUndoRedo;
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            CleanupPreviewResources();
            EditorPrefs.SetBool(PrefIncludeChildren, _includeChildren);
            EditorPrefs.SetBool(PrefSceneHighlight, _sceneHighlight);
            SaveFacesPref();
            EditorApplication.delayCall -= EnablePreviewWhenReady;
        }

        private void OnSelectionChanged()
        {
            RefreshSelection(loadFaces: true);
            Repaint();
        }

        private void OnUndoRedo()
        {
            RefreshSelection(loadFaces: true);
            InvalidateHighlightCache();
            Repaint();
            SceneView.RepaintAll();
        }

        private void OnHierarchyChanged()
        {
            RefreshSelection(loadFaces: false);
            InvalidateHighlightCache();
            Repaint();
        }

        private void OnGUI()
        {
            GUILayout.Label("Cube to Quad Tool", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Select Cube primitives, choose which faces should survive, then Apply. The scene object stays a Cube; during SchematicManager > Compile each selected face is exported as a separate Quad primitive.", MessageType.Info);

            DrawPreview();

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            DrawFaceControls();
            DrawApplyControls();
            DrawSelectionInfo();
            DrawOptions();
            EditorGUILayout.EndScrollView();
        }

        private void DrawPreview()
        {
            Rect rect = GUILayoutUtility.GetRect(0f, 260f, GUILayout.ExpandWidth(true));
            if (!_previewReady)
            {
                GUI.Label(rect, "Loading preview...", EditorStyles.centeredGreyMiniLabel);
                return;
            }

            EnsurePreviewResources();
            if (Event.current.type != EventType.Layout)
            {
                _previewRect = rect;
                HandlePreviewInput(_previewRect);
            }

            Rect hitRect = _previewRect;
            HandlePreviewInput(hitRect);

            if (_preview == null || _previewMesh == null || _materialFace == null)
            {
                EditorGUILayout.HelpBox("Preview renderer is unavailable.", MessageType.Warning);
                return;
            }

            if (Event.current.type == EventType.Repaint)
            {
                UpdatePreviewCamera();

                Texture texture = null;

                try
                {
                    _preview.BeginPreview(rect, GUIStyle.none);

                    try
                    {
                        DrawPreviewCube();
                        _preview.Render(false, false);
                    }
                    finally
                    {
                        texture = _preview.EndPreview();
                    }
                }
                catch (Exception exception)
                {
                    if (!_previewRenderErrorLogged)
                    {
                        _previewRenderErrorLogged = true;
                        Debug.LogException(exception);
                    }
                }

                if (texture != null)
                {
                    GUI.DrawTexture(rect, texture, ScaleMode.StretchToFill, false);
                }
                else
                    GUI.Label(rect, "Preview unavailable. Use the face buttons below.", EditorStyles.centeredGreyMiniLabel);
            }

            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1f), new Color(0f, 0f, 0f, 0.35f));
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), new Color(0f, 0f, 0f, 0.35f));
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 1f, rect.height), new Color(0f, 0f, 0f, 0.35f));
            EditorGUI.DrawRect(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), new Color(0f, 0f, 0f, 0.35f));

            DrawPreviewHint(rect);
            DrawPreviewTooltip(rect);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.RotateArrow);
        }

        private void HandlePreviewInput(Rect rect)
        {
            Event e = Event.current;
            if (e == null)
                return;

            bool inside = rect.Contains(e.mousePosition);

            if (e.type == EventType.MouseLeaveWindow)
            {
                _draggingPreview = false;
                _draggedPreview = false;
                _hoverPreviewFace = CubeFaces.None;
                Repaint();
                return;
            }

            if (_draggingPreview)
            {
                if (e.type == EventType.MouseDrag)
                {
                    if ((e.mousePosition - _dragStart).sqrMagnitude > 9f)
                        _draggedPreview = true;

                    if (_draggedPreview)
                    {
                        _previewYaw += e.delta.x * 0.6f;
                        _previewPitch = Mathf.Clamp(_previewPitch - e.delta.y * 0.6f, -85f, 85f);
                        Repaint();
                    }

                    e.Use();
                    return;
                }

                if (e.type == EventType.MouseUp && e.button == 0)
                {
                    _draggingPreview = false;
                    if (!_draggedPreview && rect.Contains(e.mousePosition))
                        TogglePreviewFaceAt(e.mousePosition, rect);

                    e.Use();
                    return;
                }
            }

            if (e.type == EventType.MouseDown && e.button == 0 && inside)
            {
                _draggingPreview = true;
                _draggedPreview = false;
                _dragStart = e.mousePosition;
                e.Use();
                return;
            }

            if (e.type == EventType.ScrollWheel && inside)
            {
                _previewDistance = Mathf.Clamp(_previewDistance + e.delta.y * 0.08f, 1.6f, 6f);
                Repaint();
                e.Use();
                return;
            }

            if (e.type == EventType.MouseMove)
            {
                CubeFaces hover = CubeFaces.None;
                if (inside && TryPickPreviewFace(e.mousePosition, rect, out CubeFaceInfo info))
                    hover = info.Face;

                if (hover != _hoverPreviewFace)
                {
                    _hoverPreviewFace = hover;
                    Repaint();
                }
            }
        }

        private void TogglePreviewFaceAt(Vector2 mousePosition, Rect rect)
        {
            if (!TryPickPreviewFace(mousePosition, rect, out CubeFaceInfo info))
                return;

            SetFaces(_faces ^ info.Face);
        }

        private bool TryPickPreviewFace(Vector2 mousePosition, Rect rect, out CubeFaceInfo info)
        {
            info = default;
            if (_preview == null)
                return false;

            Ray ray = GetPreviewRay(mousePosition, rect);
            return CubeFaceUtility.TryPickUnitCubeFace(ray, out info);
        }

        private Ray GetPreviewRay(Vector2 mousePosition, Rect rect)
        {
            Camera camera = _preview.camera;
            float width = Mathf.Max(1f, rect.width);
            float height = Mathf.Max(1f, rect.height);
            float aspect = width / height;
            float halfFov = camera.fieldOfView * 0.5f * Mathf.Deg2Rad;
            float ndcX = (mousePosition.x - rect.x) / width * 2f - 1f;
            float ndcY = 1f - (mousePosition.y - rect.y) / height * 2f;
            Vector3 direction = camera.transform.forward + aspect * Mathf.Tan(halfFov) * ndcX * camera.transform.right + Mathf.Tan(halfFov) * ndcY * camera.transform.up;
            return new Ray(camera.transform.position, direction.normalized);
        }

        private void UpdatePreviewCamera()
        {
            Quaternion rotation = Quaternion.Euler(_previewPitch, _previewYaw, 0f);
            Vector3 position = rotation * (Vector3.back * _previewDistance);
            Transform cameraTransform = _preview.camera.transform;
            cameraTransform.SetPositionAndRotation(position, Quaternion.LookRotation(-position.normalized, Vector3.up));
        }

        private void DrawPreviewCube()
        {
            foreach (CubeFaceInfo info in CubeFaceUtility.All)
            {
                bool selected = (_faces & info.Face) != 0;
                bool hovered = _hoverPreviewFace == info.Face;
                Material material = hovered ? _materialHover : selected ? _materialSelected : _materialFace;
                if (material == null)
                    continue;

                Vector3 center = info.Normal * 0.5f;
                Quaternion rotation = Quaternion.LookRotation(-info.Normal, info.Up);
                Matrix4x4 matrix = Matrix4x4.TRS(center, rotation, Vector3.one);
                _preview.DrawMesh(_previewMesh, matrix, material, 0);
            }
        }

        private void DrawPreviewHint(Rect rect)
        {
            _previewHintStyle ??= new GUIStyle(EditorStyles.miniLabel)
            {
                normal =
                {
                    textColor = new Color(1f, 1f, 1f, 0.65f)
                },
                alignment = TextAnchor.MiddleCenter
            };

            Rect hintRect = new(rect.x, rect.yMax - 22f, rect.width, 20f);
            EditorGUI.DrawRect(hintRect, new Color(0f, 0f, 0f, 0.35f));
            GUI.Label(hintRect, "Drag to rotate  •  Scroll to zoom  •  Click a face to toggle", _previewHintStyle);
        }

        private void DrawPreviewTooltip(Rect rect)
        {
            if (_hoverPreviewFace == CubeFaces.None || !rect.Contains(Event.current.mousePosition))
                return;

            if (!CubeFaceUtility.TryGet(_hoverPreviewFace, out CubeFaceInfo info))
                return;

            _previewTooltipStyle ??= new GUIStyle(EditorStyles.helpBox)
            {
                richText = true,
                wordWrap = true,
                fontSize = 11,
                padding = new RectOffset(6, 6, 4, 4)
            };

            bool selected = (_faces & info.Face) != 0;
            string text = $"<b>{info.DisplayName}</b>\n{(selected ? "Exports as a Quad." : "Omitted from the export.")}\n<i>Click to toggle.</i>";
            const float width = 220f;
            float height = _previewTooltipStyle.CalcHeight(new GUIContent(text), width);
            Vector2 mouse = Event.current.mousePosition;
            Rect tooltipRect = new(mouse.x + 14f, mouse.y + 14f, width, height);

            if (tooltipRect.xMax > rect.xMax - 4f)
                tooltipRect.x = rect.xMax - tooltipRect.width - 4f;

            if (tooltipRect.yMax > rect.yMax - 4f)
                tooltipRect.y = mouse.y - tooltipRect.height - 8f;

            GUI.Label(tooltipRect, text, _previewTooltipStyle);
        }

        private void DrawFaceControls()
        {
            EditorGUILayout.Space(6);
            GUILayout.Label("Faces to Export as Quads", EditorStyles.boldLabel);

            EditorGUILayout.BeginHorizontal();
            DrawFaceButton(CubeFaces.Right);
            DrawFaceButton(CubeFaces.Left);
            DrawFaceButton(CubeFaces.Top);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            DrawFaceButton(CubeFaces.Bottom);
            DrawFaceButton(CubeFaces.Forward);
            DrawFaceButton(CubeFaces.Back);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("All", "Select every face."), GUILayout.Height(22)))
                SetFaces(CubeFaces.All);

            if (GUILayout.Button(new GUIContent("None", "Clear the face selection."), GUILayout.Height(22)))
                SetFaces(CubeFaces.None);

            if (GUILayout.Button(new GUIContent("Invert", "Invert the current face selection."), GUILayout.Height(22)))
                SetFaces(_faces ^ CubeFaces.All);

            EditorGUILayout.EndHorizontal();
        }

        private void DrawFaceButton(CubeFaces face)
        {
            if (!CubeFaceUtility.TryGet(face, out CubeFaceInfo info))
                return;

            bool selected = (_faces & face) != 0;
            GUIContent content = new(info.DisplayName, selected
                ? $"{info.DisplayName} is selected. This face will be exported as a Quad."
                : $"{info.DisplayName} is not selected. This face will be omitted from the export.");

            Color previous = GUI.backgroundColor;
            GUI.backgroundColor = selected ? new Color(0.35f, 0.90f, 0.45f) : new Color(0.62f, 0.62f, 0.62f);
            if (GUILayout.Button(content, GUILayout.Height(26)))
                SetFaces(_faces ^ face);

            GUI.backgroundColor = previous;
        }

        private void SetFaces(CubeFaces faces)
        {
            _faces = faces & CubeFaces.All;
            SaveFacesPref();
            Repaint();
        }

        private void SaveFacesPref() => EditorPrefs.SetInt(PrefFaces, (int)_faces);

        private void DrawSelectionInfo()
        {
            EditorGUILayout.Space(8);
            GUILayout.Label("Selection", EditorStyles.boldLabel);

            if (_selectedCubes.Count == 0)
            {
                EditorGUILayout.HelpBox("Select one or more Cube primitives in the scene or hierarchy.", MessageType.Info);
                return;
            }

            int converted = 0;
            int outsideBuilder = 0;
            foreach (PrimitiveObject cube in _selectedCubes)
            {
                if (cube.ConvertCubeToQuads && (cube.CubeQuadFaces & CubeFaces.All) != CubeFaces.None)
                    converted++;

                if (cube.GetComponentInParent<Builder>() == null)
                    outsideBuilder++;
            }

            EditorGUILayout.LabelField($"{_selectedCubes.Count} cube(s) selected - {converted} already converted to quads.");

            if (_selectionMixed)
            {
                EditorGUILayout.HelpBox("The selected cubes have different face settings. Applying will overwrite all of them with the faces shown above.", MessageType.Warning);
            }
            else if (HasUnappliedChanges())
            {
                EditorGUILayout.HelpBox("Face changes are not applied to the selected cubes yet.", MessageType.Info);
            }

            if (outsideBuilder > 0)
                EditorGUILayout.HelpBox($"{outsideBuilder} selected cube(s) are not under a Builder and will not be compiled.", MessageType.Warning);

            int shown = 0;
            foreach (PrimitiveObject cube in _selectedCubes)
            {
                if (shown >= 10)
                {
                    EditorGUILayout.LabelField($"... and {_selectedCubes.Count - shown} more", EditorStyles.miniLabel);
                    break;
                }

                string state = cube.ConvertCubeToQuads ? $"Quad export: {CubeFaceUtility.Describe(cube.CubeQuadFaces)}" : "Cube (not converted)";
                EditorGUILayout.LabelField($"{cube.name} - {state}", EditorStyles.miniLabel);
                shown++;
            }
        }

        private bool HasUnappliedChanges()
        {
            if (_selectedCubes.Count == 0 || _faces == CubeFaces.None)
                return false;

            foreach (PrimitiveObject cube in _selectedCubes)
            {
                if (!cube.ConvertCubeToQuads || (cube.CubeQuadFaces & CubeFaces.All) != _faces)
                    return true;
            }

            return false;
        }

        private void DrawApplyControls()
        {
            EditorGUILayout.Space(8);

            bool hasCubes = _selectedCubes.Count > 0;
            bool hasFaces = _faces != CubeFaces.None;
            bool canApply = hasCubes && hasFaces;

            GUI.enabled = canApply;
            GUI.backgroundColor = canApply ? new Color(0.30f, 0.90f, 0.35f) : Color.gray;
            string label = hasCubes ? $"Apply to {_selectedCubes.Count} Cube{(_selectedCubes.Count == 1 ? string.Empty : "s")}" : "Apply to Selected Cubes";
            if (GUILayout.Button(label, GUILayout.Height(38)))
                ApplyFacesToSelected();

            GUI.backgroundColor = Color.white;
            GUI.enabled = true;

            if (!hasCubes)
            {
                EditorGUILayout.HelpBox("Select cubes to enable applying.", MessageType.None);
            }
            else if (!hasFaces)
            {
                EditorGUILayout.HelpBox("Select at least one face to enable applying.", MessageType.None);
            }

            RefreshHighlightCache();
            EditorGUILayout.LabelField($"Scene view highlights: {HighlightedCubes.Count} cube(s)", EditorStyles.miniLabel);

            EditorGUILayout.BeginHorizontal();
            GUI.enabled = hasCubes;
            if (GUILayout.Button(new GUIContent("Reload From Selection", "Load the face settings from the currently selected cubes."), GUILayout.Height(24)))
                RefreshSelection(loadFaces: true);

            if (GUILayout.Button(new GUIContent("Clear Conversion", "Keep these cubes as normal Cubes in the export."), GUILayout.Height(24)))
                ClearConversion();

            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();
        }

        private void DrawOptions()
        {
            EditorGUILayout.Space(8);
            GUILayout.Label("Options", EditorStyles.boldLabel);

            bool includeChildren = EditorGUILayout.Toggle(new GUIContent("Include Child Cubes", "Apply to Cube primitives nested under the selected objects."), _includeChildren);
            if (includeChildren != _includeChildren)
            {
                _includeChildren = includeChildren;
                EditorPrefs.SetBool(PrefIncludeChildren, _includeChildren);
                RefreshSelection(loadFaces: true);
            }

            bool highlight = EditorGUILayout.Toggle(new GUIContent("Scene Highlight", "Highlight cubes and faces that will be exported as Quads in the Scene view."), _sceneHighlight);
            if (highlight != _sceneHighlight)
            {
                _sceneHighlight = highlight;
                EditorPrefs.SetBool(PrefSceneHighlight, _sceneHighlight);
                InvalidateHighlightCache();
                SceneView.RepaintAll();
            }

            EditorGUILayout.HelpBox("Conversion is compile only. The scene object keeps its Cube mesh, but the exported schematic contains Quad primitives for the selected faces.", MessageType.None);
        }

        private void RefreshSelection(bool loadFaces)
        {
            _selectedCubes = GetSelectedCubes(_includeChildren);
            _selectionMixed = false;

            if (_selectedCubes.Count == 0)
                return;

            PrimitiveObject first = _selectedCubes[0];
            foreach (PrimitiveObject cube in _selectedCubes)
            {
                if (cube.ConvertCubeToQuads != first.ConvertCubeToQuads || (cube.CubeQuadFaces & CubeFaces.All) != (first.CubeQuadFaces & CubeFaces.All))
                {
                    _selectionMixed = true;
                    break;
                }
            }

            if (loadFaces && !_selectionMixed)
                _faces = first.CubeQuadFaces & CubeFaces.All;
        }

        private static List<PrimitiveObject> GetSelectedCubes(bool includeChildren)
        {
            List<PrimitiveObject> result = new();
            HashSet<PrimitiveObject> seen = new();

            foreach (GameObject selected in Selection.gameObjects)
            {
                if (selected == null || !selected.scene.IsValid())
                    continue;

                if (includeChildren)
                {
                    foreach (PrimitiveObject cube in selected.GetComponentsInChildren<PrimitiveObject>(true))
                        AddCube(cube, seen, result);
                }
                else if (selected.TryGetComponent(out PrimitiveObject cube))
                {
                    AddCube(cube, seen, result);
                }
            }

            return result;
        }

        private static void AddCube(PrimitiveObject cube, HashSet<PrimitiveObject> seen, List<PrimitiveObject> result)
        {
            if (cube == null || cube.PrimitiveType != PrimitiveType.Cube)
                return;

            if (!cube.gameObject.scene.IsValid())
                return;

            if (seen.Add(cube))
                result.Add(cube);
        }

        private void ApplyFacesToSelected()
        {
            if (_selectedCubes.Count == 0 || _faces == CubeFaces.None)
                return;

            Object[] undoObjects = new Object[_selectedCubes.Count];
            for (int i = 0; i < _selectedCubes.Count; i++)
                undoObjects[i] = _selectedCubes[i];

            Undo.RecordObjects(undoObjects, "Cube to Quad Faces");
            HashSet<Scene> scenes = new();

            foreach (PrimitiveObject cube in _selectedCubes)
            {
                cube.ConvertCubeToQuads = true;
                cube.CubeQuadFaces = _faces;
                EditorUtility.SetDirty(cube);

                if (PrefabUtility.IsPartOfPrefabInstance(cube))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(cube);

                scenes.Add(cube.gameObject.scene);
            }

            MarkScenesDirty(scenes);
            _selectionMixed = false;
            InvalidateHighlightCache();
            SceneView.RepaintAll();
            Repaint();
        }

        private void ClearConversion()
        {
            if (_selectedCubes.Count == 0)
                return;

            Object[] undoObjects = new Object[_selectedCubes.Count];
            for (int i = 0; i < _selectedCubes.Count; i++)
                undoObjects[i] = _selectedCubes[i];

            Undo.RecordObjects(undoObjects, "Clear Cube to Quad Conversion");
            HashSet<Scene> scenes = new();

            foreach (PrimitiveObject cube in _selectedCubes)
            {
                cube.ConvertCubeToQuads = false;
                EditorUtility.SetDirty(cube);

                if (PrefabUtility.IsPartOfPrefabInstance(cube))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(cube);

                scenes.Add(cube.gameObject.scene);
            }

            MarkScenesDirty(scenes);
            _selectionMixed = false;
            InvalidateHighlightCache();
            SceneView.RepaintAll();
            Repaint();
        }

        private static void MarkScenesDirty(HashSet<Scene> scenes)
        {
            foreach (Scene scene in scenes)
            {
                if (scene.IsValid())
                    EditorSceneManager.MarkSceneDirty(scene);
            }
        }

        private void EnsurePreviewResources()
        {
            if (_preview != null)
                return;

            _preview = new PreviewRenderUtility();
            _preview.camera.clearFlags = CameraClearFlags.SolidColor;
            _preview.camera.backgroundColor = new Color(0.11f, 0.12f, 0.14f, 1f);
            _preview.camera.fieldOfView = 30f;
            _preview.camera.nearClipPlane = 0.1f;
            _preview.camera.farClipPlane = 100f;
            _preview.ambientColor = new Color(0.35f, 0.35f, 0.35f, 1f);
            _preview.lights[0].intensity = 1.1f;
            _preview.lights[1].intensity = 0.6f;

            _previewMesh = CreateQuadMesh();
            _materialFace = CreatePreviewMaterial(new Color(0.28f, 0.33f, 0.40f));
            _materialSelected = CreatePreviewMaterial(new Color(0.20f, 0.85f, 0.40f));
            _materialHover = CreatePreviewMaterial(new Color(1.00f, 0.82f, 0.20f));
            UpdatePreviewCamera();
        }

        private static Mesh CreateQuadMesh()
        {
            Mesh mesh = new()
            {
                hideFlags = HideFlags.HideAndDontSave,
                vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f, 0f),
                    new Vector3(0.5f, -0.5f, 0f),
                    new Vector3(-0.5f, 0.5f, 0f),
                    new Vector3(0.5f, 0.5f, 0f)
                },
                normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back },
                uv = new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(1f, 0f),
                    new Vector2(0f, 1f),
                    new Vector2(1f, 1f)
                },
                triangles = new[] { 0, 2, 1, 2, 3, 1 }
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Material CreatePreviewMaterial(Color color)
        {
            Shader shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");

            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Unlit");

            if (shader == null)
                shader = Shader.Find("Standard");

            if (shader == null)
            {
                Debug.LogWarning("[Cube to Quad] Could not find a shader for the preview cube.");
                return null;
            }

            Material material = new(shader) { hideFlags = HideFlags.HideAndDontSave };
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);

            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);

            if (material.HasProperty("_Cull"))
                material.SetFloat("_Cull", 0f);

            if (material.HasProperty("_ZWrite"))
                material.SetFloat("_ZWrite", 1f);

            if (material.HasProperty("_ZTest"))
                material.SetFloat("_ZTest", 4f);

            if (material.HasProperty("_SrcBlend"))
                material.SetFloat("_SrcBlend", 1f);

            if (material.HasProperty("_DstBlend"))
                material.SetFloat("_DstBlend", 0f);

            if (material.HasProperty("_Smoothness"))
                material.SetFloat("_Smoothness", 0.15f);

            if (material.HasProperty("_Glossiness"))
                material.SetFloat("_Glossiness", 0.15f);

            return material;
        }

        private void CleanupPreviewResources()
        {
            _preview?.Cleanup();
            _preview = null;

            DestroyImmediateSafe(_previewMesh);
            DestroyImmediateSafe(_materialFace);
            DestroyImmediateSafe(_materialSelected);
            DestroyImmediateSafe(_materialHover);
            _previewMesh = null;
            _materialFace = null;
            _materialSelected = null;
            _materialHover = null;
        }

        private static void DestroyImmediateSafe(Object obj)
        {
            if (obj != null)
                DestroyImmediate(obj);
        }

        private static void InvalidateHighlightCache() => _cacheDirty = true;

        private void EnablePreviewWhenReady()
        {
            if (this == null) 
                return;

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += EnablePreviewWhenReady;
                return;
            }

            _previewReady = true;
            Repaint();
        }

        private static void OnSceneGUI(SceneView sceneView)
        {
            if (!EditorPrefs.GetBool(PrefSceneHighlight, true))
                return;

            Event e = Event.current;
            if (e == null || EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;

            if (e.type == EventType.MouseMove)
            {
                RefreshHighlightCache();
                if (HighlightedCubes.Count > 0)
                {
                    UpdateSceneHover(sceneView, e);
                }
                else
                    ClearSceneHover(sceneView);
            }
            else if (e.type == EventType.Repaint)
            {
                RefreshHighlightCache();
                DrawSceneHighlights();
                DrawSceneTooltip(sceneView, e);
            }
        }

        private static void RefreshHighlightCache()
        {
            double now = EditorApplication.timeSinceStartup;
            if (!_cacheDirty && now - _lastCacheRefresh < 1.0)
                return;

            _cacheDirty = false;
            _lastCacheRefresh = now;
            HighlightedCubes.Clear();

            foreach (PrimitiveObject cube in FindObjectsByType<PrimitiveObject>(FindObjectsSortMode.None))
            {
                if (!IsConvertedCube(cube))
                    continue;

                if (cube.GetComponentInParent<Builder>() == null)
                    continue;

                HighlightedCubes.Add(cube);
            }
        }

        private static bool IsConvertedCube(PrimitiveObject cube) =>
            cube != null && cube.PrimitiveType == PrimitiveType.Cube && cube.ConvertCubeToQuads && (cube.CubeQuadFaces & CubeFaces.All) != CubeFaces.None;

        private static void UpdateSceneHover(SceneView sceneView, Event e)
        {
            GameObject picked = HandleUtility.PickGameObject(e.mousePosition, false);
            PrimitiveObject cube = picked != null ? picked.GetComponentInParent<PrimitiveObject>() : null;

            if (cube == null || !IsConvertedCube(cube) || cube.GetComponentInParent<Builder>() == null)
            {
                ClearSceneHover(sceneView);
                return;
            }

            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (!CubeFaceUtility.TryPickFace(cube.transform, ray, out CubeFaceInfo info))
            {
                ClearSceneHover(sceneView);
                return;
            }

            if (_hoverCube == cube && _hasHoverFace && _hoverFace.Face == info.Face)
                return;

            _hoverCube = cube;
            _hoverFace = info;
            _hasHoverFace = true;
            sceneView.Repaint();
        }

        private static void ClearSceneHover(SceneView sceneView)
        {
            if (_hoverCube == null && !_hasHoverFace)
                return;

            _hoverCube = null;
            _hasHoverFace = false;
            _hoverFace = default;
            sceneView.Repaint();
        }

        private static void DrawSceneHighlights()
        {
            if (HighlightedCubes.Count == 0)
                return;

            CompareFunction previousZTest = Handles.zTest;
            Matrix4x4 previousMatrix = Handles.matrix;
            Color previousColor = Handles.color;

            try
            {
                Handles.zTest = CompareFunction.LessEqual;

                foreach (PrimitiveObject cube in HighlightedCubes)
                {
                    if (cube == null)
                        continue;

                    Transform cubeTransform = cube.transform;
                    bool hoveredCube = cube == _hoverCube;
                    Color wireColor = hoveredCube ? ColCubeWireHover : ColCubeWire;

                    Handles.matrix = cubeTransform.localToWorldMatrix;
                    Handles.color = wireColor;
                    Handles.zTest = CompareFunction.Always;
                    Handles.DrawWireCube(Vector3.zero, Vector3.one);
                    Handles.matrix = Matrix4x4.identity;
                    Handles.zTest = CompareFunction.LessEqual;

                    foreach (CubeFaceInfo info in CubeFaceUtility.Enumerate(cube.CubeQuadFaces))
                    {
                        bool hoveredFace = hoveredCube && _hasHoverFace && _hoverFace.Face == info.Face;
                        DrawSceneFace(cubeTransform, info, hoveredFace);
                    }

                    if (hoveredCube && _hasHoverFace && (cube.CubeQuadFaces & _hoverFace.Face) == 0)
                        DrawSceneFace(cubeTransform, _hoverFace, true, unselected: true);
                }
            }
            finally
            {
                Handles.zTest = previousZTest;
                Handles.matrix = previousMatrix;
                Handles.color = previousColor;
            }
        }

        private static void DrawSceneFace(Transform cubeTransform, CubeFaceInfo info, bool hovered, bool unselected = false)
        {
            CubeFaceUtility.GetWorldCorners(cubeTransform, info, CornerBuffer);
            Vector3 normal = CubeFaceUtility.GetWorldNormal(cubeTransform, info);
            float offset = HandleUtility.GetHandleSize(CornerBuffer[0]) * 0.01f;
            for (int i = 0; i < CornerBuffer.Length; i++)
                CornerBuffer[i] += normal * offset;

            Color fill;
            Color outline;
            if (unselected)
            {
                fill = ColFaceUnselectedFill;
                outline = ColFaceUnselectedOutline;
            }
            else if (hovered)
            {
                fill = ColFaceHoverFill;
                outline = ColFaceHoverOutline;
            }
            else
            {
                fill = ColFaceFill;
                outline = ColFaceOutline;
            }

            Handles.DrawSolidRectangleWithOutline(CornerBuffer, fill, outline);
        }

        private static void DrawSceneTooltip(SceneView sceneView, Event e)
        {
            if (!_hasHoverFace || _hoverCube == null)
                return;

            _sceneTooltipStyle ??= new GUIStyle(EditorStyles.helpBox)
            {
                richText = true,
                wordWrap = true,
                fontSize = 11,
                padding = new RectOffset(6, 6, 4, 4)
            };

            bool selected = (_hoverCube.CubeQuadFaces & _hoverFace.Face) != 0;
            string state = selected ? "Exports as a Quad" : "Not exported (face omitted)";
            string text = $"<b>{_hoverCube.name}</b>\n{_hoverFace.DisplayName}: {state}\nExported faces: {CubeFaceUtility.Describe(_hoverCube.CubeQuadFaces)}\n<i>Conversion is applied only in the exported schematic.</i>";

            const float width = 280f;
            float height = _sceneTooltipStyle.CalcHeight(new GUIContent(text), width);
            Rect tooltipRect = new(e.mousePosition.x + 16f, e.mousePosition.y + 16f, width, height);

            if (tooltipRect.xMax > sceneView.position.width - 4f)
                tooltipRect.x = e.mousePosition.x - width - 16f;

            if (tooltipRect.yMax > sceneView.position.height - 4f)
                tooltipRect.y = e.mousePosition.y - height - 16f;

            Handles.BeginGUI();
            GUI.Label(tooltipRect, text, _sceneTooltipStyle);
            Handles.EndGUI();
        }
    }
}