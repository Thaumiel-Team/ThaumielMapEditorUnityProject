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

        private static readonly Color ColCubeWire = new(0.20f, 1.00f, 0.40f, 0.80f);
        private static readonly Color ColCubeWireHover = new(1.00f, 0.85f, 0.20f, 1.00f);
        private static readonly Color ColFaceFill = new(0.20f, 1.00f, 0.40f, 0.22f);
        private static readonly Color ColFaceOutline = new(0.20f, 1.00f, 0.40f, 1.00f);
        private static readonly Color ColFaceHoverFill = new(1.00f, 0.85f, 0.20f, 0.45f);
        private static readonly Color ColFaceHoverOutline = new(1.00f, 0.90f, 0.30f, 1.00f);
        private static readonly Color ColFaceUnselectedFill = new(1.00f, 1.00f, 1.00f, 0.20f);
        private static readonly Color ColFaceUnselectedOutline = new(1.00f, 1.00f, 1.00f, 0.90f);

        private static readonly List<PrimitiveObject> HighlightedCubes = new();
        private static readonly List<PrimitiveObject> HighlightedSelection = new();
        private static bool _cacheDirty = true;
        private static double _lastCacheRefresh;
        private static PrimitiveObject _hoverCube;
        private static int _hoverSceneFaceIndex = -1;
        private static bool _hasHoverFace;
        private static GUIStyle _sceneTooltipStyle;

        private readonly HashSet<int> _selectedFaces = new();
        private PreviewRenderUtility _preview;
        private Mesh _previewMesh;
        private Mesh _selectionOverlayMesh;
        private Mesh _hoverOverlayMesh;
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
        private int _hoverPreviewFaceIndex = -1;
        private const int NoFace = -1;
        private PrimitiveMeshFace[] _previewFaces = Array.Empty<PrimitiveMeshFace>();
        private bool _selectionOverlayDirty = true;
        private bool _hoverOverlayDirty = true;
        private List<PrimitiveObject> _selectedCubes = new();
        private bool _selectionMixed;
        private bool _selectionTypeFiltered;
        private int _ignoredTypeCount;
        private bool _includeChildren;
        private bool _sceneHighlight;
        private Vector2 _scroll;
        private GUIStyle _previewHintStyle;
        private GUIStyle _previewTooltipStyle;
        private GUIStyle _previewCaptionStyle;
        private Vector3 _previewSize = Vector3.one;
        private PrimitiveToyType _previewType = PrimitiveToyType.Cube;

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
            EditorGUILayout.HelpBox("Select one or more Cube, Sphere, Capsule, or Cylinder primitives of the same type. Click individual faces in the preview to choose which ones are exported as Quads. The scene object keeps its original mesh; SchematicManager > Compile writes one Quad per selected mesh face.", MessageType.Info);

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
                        DrawPreviewShape();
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
            DrawPreviewCaption(rect);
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
                SetHoverFace(NoFace);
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
                int hover = NoFace;
                if (inside && TryPickPreviewFace(e.mousePosition, rect, out int faceIndex))
                    hover = faceIndex;

                if (hover != _hoverPreviewFaceIndex)
                {
                    SetHoverFace(hover);
                    Repaint();
                }
            }
        }

        private void SetHoverFace(int faceIndex)
        {
            if (_hoverPreviewFaceIndex == faceIndex)
                return;

            _hoverPreviewFaceIndex = faceIndex;
            _hoverOverlayDirty = true;
        }

        private void TogglePreviewFaceAt(Vector2 mousePosition, Rect rect)
        {
            if (!TryPickPreviewFace(mousePosition, rect, out int faceIndex))
                return;

            ToggleFace(faceIndex);
        }

        private bool TryPickPreviewFace(Vector2 mousePosition, Rect rect, out int faceIndex)
        {
            faceIndex = NoFace;
            if (_preview == null || _previewMesh == null)
                return false;

            Ray ray = GetPreviewRay(mousePosition, rect);
            return PrimitiveMeshUtility.TryPickFace(_previewMesh, ray, out faceIndex);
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
            float extent = Mathf.Max(1f, Mathf.Max(_previewSize.x, Mathf.Max(_previewSize.y, _previewSize.z)));
            Vector3 position = rotation * (Vector3.back * (_previewDistance * extent));
            Transform cameraTransform = _preview.camera.transform;
            cameraTransform.SetPositionAndRotation(position, Quaternion.LookRotation(-position.normalized, Vector3.up));
        }

        private void DrawPreviewShape()
        {
            if (_previewMesh == null)
                return;

            if (_materialFace != null)
                _preview.DrawMesh(_previewMesh, Matrix4x4.identity, _materialFace, 0);

            RebuildPreviewOverlays();

            if (_selectionOverlayMesh != null && _materialSelected != null)
                _preview.DrawMesh(_selectionOverlayMesh, Matrix4x4.identity, _materialSelected, 0);

            if (_hoverOverlayMesh != null && _materialHover != null)
                _preview.DrawMesh(_hoverOverlayMesh, Matrix4x4.identity, _materialHover, 0);
        }

        private void RebuildPreviewOverlays()
        {
            if (_selectionOverlayDirty)
            {
                _selectionOverlayDirty = false;
                _selectionOverlayMesh = BuildOverlayMesh(_selectionOverlayMesh, _selectedFaces, 0.002f);
            }

            if (_hoverOverlayDirty)
            {
                _hoverOverlayDirty = false;
                _hoverOverlayMesh = _hoverPreviewFaceIndex == NoFace
                    ? BuildOverlayMesh(_hoverOverlayMesh, null, 0.004f)
                    : BuildOverlayMesh(_hoverOverlayMesh, new[] { _hoverPreviewFaceIndex }, 0.004f);
            }
        }

        private Mesh BuildOverlayMesh(Mesh target, IEnumerable<int> faceIndices, float normalOffset)
        {
            List<Vector3> vertices = new();
            List<int> triangles = new();

            if (faceIndices != null && _previewMesh != null)
            {
                Vector3[] meshVertices = _previewMesh.vertices;
                int[] meshTriangles = _previewMesh.triangles;
                foreach (int faceIndex in faceIndices)
                {
                    if (faceIndex < 0 || faceIndex >= _previewFaces.Length)
                        continue;

                    Vector3 offset = _previewFaces[faceIndex].Normal * normalOffset;
                    foreach (int triangle in _previewFaces[faceIndex].Triangles)
                    {
                        int start = vertices.Count;
                        vertices.Add(meshVertices[meshTriangles[triangle * 3]] + offset);
                        vertices.Add(meshVertices[meshTriangles[triangle * 3 + 1]] + offset);
                        vertices.Add(meshVertices[meshTriangles[triangle * 3 + 2]] + offset);
                        triangles.Add(start);
                        triangles.Add(start + 1);
                        triangles.Add(start + 2);
                    }
                }
            }

            target = target != null ? target : new Mesh { hideFlags = HideFlags.HideAndDontSave };
            target.Clear();
            if (vertices.Count == 0)
                return target;

            target.SetVertices(vertices);
            target.SetTriangles(triangles, 0);
            target.RecalculateBounds();
            return target;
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

        private void DrawPreviewCaption(Rect rect)
        {
            _previewCaptionStyle ??= new GUIStyle(EditorStyles.miniLabel)
            {
                normal =
                {
                    textColor = new Color(1f, 1f, 1f, 0.75f)
                },
                alignment = TextAnchor.MiddleLeft
            };

            string text = $"{_previewType}  •  {_selectedFaces.Count}/{_previewFaces.Length} faces selected";
            Rect captionRect = new(rect.x + 6f, rect.y + 3f, rect.width - 12f, 16f);
            GUI.Label(captionRect, text, _previewCaptionStyle);
        }

        private void DrawPreviewTooltip(Rect rect)
        {
            if (_hoverPreviewFaceIndex == NoFace || !rect.Contains(Event.current.mousePosition))
                return;

            if (_hoverPreviewFaceIndex < 0 || _hoverPreviewFaceIndex >= _previewFaces.Length)
                return;

            _previewTooltipStyle ??= new GUIStyle(EditorStyles.helpBox)
            {
                richText = true,
                wordWrap = true,
                fontSize = 11,
                padding = new RectOffset(6, 6, 4, 4)
            };

            PrimitiveMeshFace face = _previewFaces[_hoverPreviewFaceIndex];
            int quadCount = face.Vertices.Length <= 4 ? 1 : face.Triangles.Length;
            bool selected = _selectedFaces.Contains(face.Index);
            string text = $"<b>Face {face.Index}</b> ({PrimitiveMeshUtility.DescribeFace(face)}-facing)\n{face.Width:0.##} × {face.Height:0.##}  •  {quadCount} Quad{(quadCount == 1 ? string.Empty : "s")}\n{(selected ? "Will be exported." : "Omitted from the export.")}\n<i>Click to toggle.</i>";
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
            EditorGUILayout.LabelField($"{_selectedFaces.Count} of {_previewFaces.Length} face(s) selected. Click faces in the preview to toggle them.", EditorStyles.miniLabel);

            if (_previewType == PrimitiveToyType.Cube)
            {
                EditorGUILayout.BeginHorizontal();
                DrawDirectionButton(CubeFaces.Right);
                DrawDirectionButton(CubeFaces.Left);
                DrawDirectionButton(CubeFaces.Top);
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginHorizontal();
                DrawDirectionButton(CubeFaces.Bottom);
                DrawDirectionButton(CubeFaces.Forward);
                DrawDirectionButton(CubeFaces.Back);
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("All", "Select every face of this mesh."), GUILayout.Height(22)))
                SelectAllFaces();

            if (GUILayout.Button(new GUIContent("None", "Clear the face selection."), GUILayout.Height(22)))
                ClearFaces();

            if (GUILayout.Button(new GUIContent("Invert", "Invert the current face selection."), GUILayout.Height(22)))
                InvertFaces();

            EditorGUILayout.EndHorizontal();
        }

        private void DrawDirectionButton(CubeFaces direction)
        {
            if (!CubeFaceUtility.TryGet(direction, out CubeFaceInfo info))
                return;

            if (!PrimitiveMeshUtility.TryGetDirectionFaceIndex(_previewFaces, direction, out int faceIndex))
                return;

            bool selected = _selectedFaces.Contains(faceIndex);
            GUIContent content = new(info.DisplayName, selected
                ? $"{info.DisplayName} is selected. This face will be exported as a Quad."
                : $"{info.DisplayName} is not selected. This face will be omitted from the export.");

            Color previous = GUI.backgroundColor;
            GUI.backgroundColor = selected ? new Color(0.35f, 0.90f, 0.45f) : new Color(0.62f, 0.62f, 0.62f);
            if (GUILayout.Button(content, GUILayout.Height(26)))
                ToggleFace(faceIndex);

            GUI.backgroundColor = previous;
        }

        private void ToggleFace(int faceIndex)
        {
            if (faceIndex < 0 || faceIndex >= _previewFaces.Length)
                return;

            if (!_selectedFaces.Remove(faceIndex))
                _selectedFaces.Add(faceIndex);

            _selectionOverlayDirty = true;
            Repaint();
        }

        private void SelectAllFaces()
        {
            for (int i = 0; i < _previewFaces.Length; i++)
                _selectedFaces.Add(i);

            _selectionOverlayDirty = true;
            Repaint();
        }

        private void ClearFaces()
        {
            _selectedFaces.Clear();
            _selectionOverlayDirty = true;
            Repaint();
        }

        private void InvertFaces()
        {
            for (int i = 0; i < _previewFaces.Length; i++)
            {
                if (!_selectedFaces.Remove(i))
                    _selectedFaces.Add(i);
            }

            _selectionOverlayDirty = true;
            Repaint();
        }

        private void DrawSelectionInfo()
        {
            EditorGUILayout.Space(8);
            GUILayout.Label("Selection", EditorStyles.boldLabel);

            if (_selectedCubes.Count == 0)
            {
                EditorGUILayout.HelpBox("Select one or more Cube, Sphere, Capsule, or Cylinder primitives in the scene or hierarchy.", MessageType.Info);
                return;
            }

            int converted = 0;
            int outsideBuilder = 0;
            foreach (PrimitiveObject cube in _selectedCubes)
            {
                if (IsConverted(cube))
                    converted++;

                if (cube.GetComponentInParent<Builder>() == null)
                    outsideBuilder++;
            }

            EditorGUILayout.LabelField($"{_selectedCubes.Count} {_previewType} primitive(s) selected - {converted} already converted to quads.");

            if (_selectionTypeFiltered)
                EditorGUILayout.HelpBox($"Only primitives of the same type can be edited together. Ignored {_ignoredTypeCount} primitive(s) of a different type.", MessageType.Warning);

            if (_selectionMixed)
            {
                EditorGUILayout.HelpBox("The selected primitives have different face settings. Applying will overwrite all of them with the faces shown above.", MessageType.Warning);
            }
            else if (HasUnappliedChanges())
            {
                EditorGUILayout.HelpBox("Face changes are not applied to the selected primitives yet.", MessageType.Info);
            }

            if (outsideBuilder > 0)
                EditorGUILayout.HelpBox($"{outsideBuilder} selected primitive(s) are not under a Builder and will not be compiled.", MessageType.Warning);

            int shown = 0;
            foreach (PrimitiveObject cube in _selectedCubes)
            {
                if (shown >= 10)
                {
                    EditorGUILayout.LabelField($"... and {_selectedCubes.Count - shown} more", EditorStyles.miniLabel);
                    break;
                }

                int faceCount = PrimitiveMeshUtility.GetEffectiveFaceIndices(cube, GetMeshFaces(cube)).Count;
                string state = cube.ConvertCubeToQuads && faceCount > 0 ? $"Quad export: {faceCount} face(s)" : $"{cube.PrimitiveType} (not converted)";
                EditorGUILayout.LabelField($"{cube.name} - {state}", EditorStyles.miniLabel);
                shown++;
            }
        }

        private static PrimitiveMeshFace[] GetMeshFaces(PrimitiveObject primitive) =>
            PrimitiveMeshUtility.GetFaces(PrimitiveMeshUtility.GetMesh(primitive));

        private static bool IsConverted(PrimitiveObject primitive) =>
            primitive != null && primitive.ConvertCubeToQuads && PrimitiveMeshUtility.GetEffectiveFaceIndices(primitive, GetMeshFaces(primitive)).Count > 0;

        private bool HasUnappliedChanges()
        {
            if (_selectedCubes.Count == 0 || _selectedFaces.Count == 0)
                return false;

            foreach (PrimitiveObject primitive in _selectedCubes)
            {
                if (!primitive.ConvertCubeToQuads)
                    return true;

                List<int> faces = PrimitiveMeshUtility.GetEffectiveFaceIndices(primitive, GetMeshFaces(primitive));
                if (faces.Count != _selectedFaces.Count)
                    return true;

                foreach (int face in faces)
                {
                    if (!_selectedFaces.Contains(face))
                        return true;
                }
            }

            return false;
        }

        private void DrawApplyControls()
        {
            EditorGUILayout.Space(8);

            bool hasCubes = _selectedCubes.Count > 0;
            bool hasFaces = _selectedFaces.Count > 0;
            bool canApply = hasCubes && hasFaces;

            GUI.enabled = canApply;
            GUI.backgroundColor = canApply ? new Color(0.30f, 0.90f, 0.35f) : Color.gray;
            string label = hasCubes ? $"Apply to {_selectedCubes.Count} Primitive{(_selectedCubes.Count == 1 ? string.Empty : "s")}" : "Apply to Selected Primitives";
            if (GUILayout.Button(label, GUILayout.Height(38)))
                ApplyFacesToSelected();

            GUI.backgroundColor = Color.white;
            GUI.enabled = true;

            if (!hasCubes)
            {
                EditorGUILayout.HelpBox("Select primitives to enable applying.", MessageType.None);
            }
            else if (!hasFaces)
            {
                EditorGUILayout.HelpBox("Select at least one face to enable applying.", MessageType.None);
            }

            RefreshHighlightCache();
            EditorGUILayout.LabelField($"Scene view highlights: {HighlightedCubes.Count} primitive(s)", EditorStyles.miniLabel);

            EditorGUILayout.BeginHorizontal();
            GUI.enabled = hasCubes;
            if (GUILayout.Button(new GUIContent("Reload From Selection", "Load the face settings from the currently selected primitives."), GUILayout.Height(24)))
                RefreshSelection(loadFaces: true);

            if (GUILayout.Button(new GUIContent("Clear Conversion", "Keep these primitives with their original meshes in the export."), GUILayout.Height(24)))
                ClearConversion();

            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();
        }

        private void DrawOptions()
        {
            EditorGUILayout.Space(8);
            GUILayout.Label("Options", EditorStyles.boldLabel);

            bool includeChildren = EditorGUILayout.Toggle(new GUIContent("Include Child Primitives", "Apply to convertible primitives nested under the selected objects."), _includeChildren);
            if (includeChildren != _includeChildren)
            {
                _includeChildren = includeChildren;
                EditorPrefs.SetBool(PrefIncludeChildren, _includeChildren);
                RefreshSelection(loadFaces: true);
            }

            bool highlight = EditorGUILayout.Toggle(new GUIContent("Scene Highlight", "Outline primitives that are already converted, and show their applied quad faces in the Scene view."), _sceneHighlight);
            if (highlight != _sceneHighlight)
            {
                _sceneHighlight = highlight;
                EditorPrefs.SetBool(PrefSceneHighlight, _sceneHighlight);
                InvalidateHighlightCache();
                SceneView.RepaintAll();
            }

            EditorGUILayout.HelpBox("Conversion is compile only. The scene object keeps its original primitive mesh, but the exported schematic contains Quad primitives for the selected mesh faces. Triangular and curved faces are approximated with flat rectangles.", MessageType.None);
        }

        private void RefreshSelection(bool loadFaces)
        {
            List<PrimitiveObject> selected = GetSelectedCubes(_includeChildren);
            _selectionTypeFiltered = false;
            _ignoredTypeCount = 0;

            if (selected.Count > 0)
            {
                PrimitiveToyType type = ResolveSelectionType(selected);
                for (int i = selected.Count - 1; i >= 0; i--)
                {
                    if (selected[i].PrimitiveType == type)
                        continue;

                    selected.RemoveAt(i);
                    _ignoredTypeCount++;
                }

                _selectionTypeFiltered = _ignoredTypeCount > 0;
            }

            _selectedCubes = selected;
            _selectionMixed = false;
            UpdatePreviewShape();

            if (_selectedCubes.Count == 0)
            {
                if (loadFaces)
                    SetSelectedFaces(null);

                return;
            }

            PrimitiveObject first = _selectedCubes[0];
            List<int> firstFaces = PrimitiveMeshUtility.GetEffectiveFaceIndices(first, GetMeshFaces(first));
            foreach (PrimitiveObject cube in _selectedCubes)
            {
                if (cube.ConvertCubeToQuads != first.ConvertCubeToQuads)
                {
                    _selectionMixed = true;
                    break;
                }

                List<int> faces = PrimitiveMeshUtility.GetEffectiveFaceIndices(cube, GetMeshFaces(cube));
                if (!FaceSetsEqual(faces, firstFaces))
                {
                    _selectionMixed = true;
                    break;
                }
            }

            if (loadFaces && !_selectionMixed)
                SetSelectedFaces(firstFaces);
        }

        private void SetSelectedFaces(IEnumerable<int> faces)
        {
            _selectedFaces.Clear();
            if (faces != null)
            {
                foreach (int face in faces)
                {
                    if (face >= 0 && face < _previewFaces.Length)
                        _selectedFaces.Add(face);
                }
            }

            _selectionOverlayDirty = true;
        }

        private static bool FaceSetsEqual(IReadOnlyCollection<int> a, IReadOnlyCollection<int> b)
        {
            if (a.Count != b.Count)
                return false;

            HashSet<int> lookup = new(a);
            foreach (int value in b)
            {
                if (!lookup.Contains(value))
                    return false;
            }

            return true;
        }

        private static PrimitiveToyType ResolveSelectionType(List<PrimitiveObject> selected)
        {
            GameObject active = Selection.activeGameObject;
            if (active != null)
            {
                PrimitiveObject primitive = active.GetComponentInParent<PrimitiveObject>();
                if (primitive != null && selected.Contains(primitive))
                    return primitive.PrimitiveType;
            }

            return selected[0].PrimitiveType;
        }

        private void UpdatePreviewShape()
        {
            PrimitiveToyType type = _selectedCubes.Count > 0 ? _selectedCubes[0].PrimitiveType : PrimitiveToyType.Cube;
            Mesh mesh = PrimitiveMeshUtility.GetBuiltinMesh(type);
            bool changed = type != _previewType || _previewMesh != mesh;
            _previewType = type;

            if (!changed && _previewMesh != null)
                return;

            _previewMesh = mesh;
            _previewFaces = PrimitiveMeshUtility.GetFaces(mesh);
            _previewSize = mesh != null ? mesh.bounds.size : Vector3.one;
            _selectedFaces.RemoveWhere(index => index < 0 || index >= _previewFaces.Length);
            _selectionOverlayDirty = true;
            _hoverOverlayDirty = true;
            _hoverPreviewFaceIndex = NoFace;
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
            if (cube == null || !PrimitiveMeshUtility.SupportsQuadConversion(cube.PrimitiveType))
                return;

            if (!cube.gameObject.scene.IsValid())
                return;

            if (seen.Add(cube))
                result.Add(cube);
        }

        private void ApplyFacesToSelected()
        {
            if (_selectedCubes.Count == 0 || _selectedFaces.Count == 0)
                return;

            List<int> faces = new(_selectedFaces);
            faces.Sort();

            Object[] undoObjects = new Object[_selectedCubes.Count];
            for (int i = 0; i < _selectedCubes.Count; i++)
                undoObjects[i] = _selectedCubes[i];

            Undo.RecordObjects(undoObjects, "Apply Quad Export Faces");
            HashSet<Scene> scenes = new();

            foreach (PrimitiveObject cube in _selectedCubes)
            {
                cube.ConvertCubeToQuads = true;
                cube.QuadMeshFaces ??= new List<int>();
                cube.QuadMeshFaces.Clear();
                cube.QuadMeshFaces.AddRange(faces);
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

            Undo.RecordObjects(undoObjects, "Clear Quad Conversion");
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

            _materialFace = CreatePreviewMaterial(new Color(0.28f, 0.33f, 0.40f));
            _materialSelected = CreatePreviewMaterial(new Color(0.20f, 0.85f, 0.40f));
            _materialHover = CreatePreviewMaterial(new Color(1.00f, 0.82f, 0.20f));
            UpdatePreviewShape();
            UpdatePreviewCamera();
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

            DestroyImmediateSafe(_selectionOverlayMesh);
            DestroyImmediateSafe(_hoverOverlayMesh);
            DestroyImmediateSafe(_materialFace);
            DestroyImmediateSafe(_materialSelected);
            DestroyImmediateSafe(_materialHover);
            _previewMesh = null;
            _previewFaces = Array.Empty<PrimitiveMeshFace>();
            _selectionOverlayMesh = null;
            _hoverOverlayMesh = null;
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
                if (!IsConvertedPrimitive(cube))
                    continue;

                if (cube.GetComponentInParent<Builder>() == null)
                    continue;

                HighlightedCubes.Add(cube);
            }

            HighlightedSelection.Clear();
            foreach (GameObject selected in Selection.gameObjects)
            {
                if (selected == null)
                    continue;

                PrimitiveObject primitive = selected.GetComponentInParent<PrimitiveObject>();
                if (primitive != null && HighlightedCubes.Contains(primitive) && !HighlightedSelection.Contains(primitive))
                    HighlightedSelection.Add(primitive);
            }
        }

        private static bool IsConvertedPrimitive(PrimitiveObject primitive) =>
            primitive != null && PrimitiveMeshUtility.SupportsQuadConversion(primitive.PrimitiveType) && primitive.ConvertCubeToQuads && PrimitiveMeshUtility.GetEffectiveFaceIndices(primitive, GetMeshFaces(primitive)).Count > 0;

        private static void UpdateSceneHover(SceneView sceneView, Event e)
        {
            GameObject picked = HandleUtility.PickGameObject(e.mousePosition, false);
            PrimitiveObject cube = picked != null ? picked.GetComponentInParent<PrimitiveObject>() : null;

            if (cube == null || !IsConvertedPrimitive(cube) || cube.GetComponentInParent<Builder>() == null)
            {
                ClearSceneHover(sceneView);
                return;
            }

            Mesh mesh = PrimitiveMeshUtility.GetMesh(cube);
            Transform transform = cube.transform;
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            Ray localRay = new(transform.InverseTransformPoint(ray.origin), transform.InverseTransformDirection(ray.direction));
            if (!PrimitiveMeshUtility.TryPickFace(mesh, localRay, out int faceIndex))
            {
                ClearSceneHover(sceneView);
                return;
            }

            if (_hoverCube == cube && _hasHoverFace && _hoverSceneFaceIndex == faceIndex)
                return;

            _hoverCube = cube;
            _hoverSceneFaceIndex = faceIndex;
            _hasHoverFace = true;
            sceneView.Repaint();
        }

        private static void ClearSceneHover(SceneView sceneView)
        {
            if (_hoverCube == null && !_hasHoverFace)
                return;

            _hoverCube = null;
            _hasHoverFace = false;
            _hoverSceneFaceIndex = -1;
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
                    Mesh mesh = PrimitiveMeshUtility.GetMesh(cube);
                    PrimitiveMeshFace[] faces = PrimitiveMeshUtility.GetFaces(mesh);
                    List<int> selectedFaces = PrimitiveMeshUtility.GetEffectiveFaceIndices(cube, faces);
                    bool hoveredCube = cube == _hoverCube;
                    Color wireColor = hoveredCube ? ColCubeWireHover : ColCubeWire;

                    Handles.matrix = cubeTransform.localToWorldMatrix;
                    Handles.color = wireColor;
                    Handles.zTest = CompareFunction.Always;
                    Handles.DrawWireCube(Vector3.zero, mesh != null ? mesh.bounds.size : Vector3.one);
                    Handles.matrix = Matrix4x4.identity;
                    Handles.zTest = CompareFunction.LessEqual;

                    bool showFaces = hoveredCube || HighlightedSelection.Contains(cube) || cube.PrimitiveType == PrimitiveToyType.Cube;
                    if (!showFaces)
                        continue;

                    foreach (int faceIndex in selectedFaces)
                    {
                        bool hoveredFace = hoveredCube && _hasHoverFace && _hoverSceneFaceIndex == faceIndex;
                        DrawSceneFace(cube, faces[faceIndex], hoveredFace);
                    }

                    if (hoveredCube && _hasHoverFace && _hoverSceneFaceIndex >= 0 &&
                        _hoverSceneFaceIndex < faces.Length && !selectedFaces.Contains(_hoverSceneFaceIndex))
                        DrawSceneFace(cube, faces[_hoverSceneFaceIndex], true, unselected: true);
                }
            }
            finally
            {
                Handles.zTest = previousZTest;
                Handles.matrix = previousMatrix;
                Handles.color = previousColor;
            }
        }

        private static void DrawSceneFace(PrimitiveObject primitive, PrimitiveMeshFace face, bool hovered, bool unselected = false)
        {
            Transform cubeTransform = primitive.transform;
            Vector3 normal = cubeTransform.TransformDirection(face.Normal).normalized;
            Vector3[] world = new Vector3[face.Vertices.Length];
            float offset = HandleUtility.GetHandleSize(cubeTransform.position) * 0.002f;
            for (int i = 0; i < world.Length; i++)
                world[i] = cubeTransform.TransformPoint(face.Vertices[i]) + normal * offset;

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

            if (world.Length == 4)
            {
                Handles.DrawSolidRectangleWithOutline(world, fill, outline);
                return;
            }

            Handles.color = fill;
            Handles.DrawAAConvexPolygon(world);

            Vector3[] loop = new Vector3[world.Length + 1];
            world.CopyTo(loop, 0);
            loop[world.Length] = world[0];
            Handles.color = outline;
            Handles.DrawAAPolyLine(loop);
        }

        private static void DrawSceneTooltip(SceneView sceneView, Event e)
        {
            if (!_hasHoverFace || _hoverCube == null)
                return;

            PrimitiveMeshFace[] faces = GetMeshFaces(_hoverCube);
            if (_hoverSceneFaceIndex < 0 || _hoverSceneFaceIndex >= faces.Length)
                return;

            _sceneTooltipStyle ??= new GUIStyle(EditorStyles.helpBox)
            {
                richText = true,
                wordWrap = true,
                fontSize = 11,
                padding = new RectOffset(6, 6, 4, 4)
            };

            PrimitiveMeshFace face = faces[_hoverSceneFaceIndex];
            List<int> effective = PrimitiveMeshUtility.GetEffectiveFaceIndices(_hoverCube, faces);
            bool selected = effective.Contains(face.Index);
            string state = selected ? "Exports as a Quad" : "Not exported (face omitted)";
            string text = $"<b>{_hoverCube.name}</b> ({_hoverCube.PrimitiveType})\nFace {face.Index} ({PrimitiveMeshUtility.DescribeFace(face)}-facing): {state}\nSelected faces: {effective.Count}\n<i>Conversion is applied only in the exported schematic.</i>";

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