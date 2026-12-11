#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using Assets.Scripts.Components;
using Assets.Scripts.Components.Tools;
using Assets.Scripts.Yaml;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using CompressionLevel = System.IO.Compression.CompressionLevel;
using Assets.Scripts.Components.Objects;
using Assets.Scripts.Binary;
using Assets.Scripts.Enums;
using Assets.Scripts.Tools.CubeToQuad;
using Debug = UnityEngine.Debug;

namespace Assets.Scripts
{
    [ExecuteInEditMode]
    public class Builder : MonoBehaviour
    {
        [CustomEditor(typeof(Builder))]
        public class BuilderEditor : Editor
        {
            private static readonly GUIContent HeaderLabel = new("Schematic Data", "The data associated with this schematic.");
            private static readonly GUIContent QuadCountLabel = new("Quad Count", "Total number of quads in this schematic.");

            public override void OnInspectorGUI()
            {
                serializedObject.Update();
                DrawPropertiesExcluding(serializedObject, "m_Script");
                serializedObject.ApplyModifiedProperties();

                EditorGUILayout.Space(10);
                DrawSchematicData((Builder)target);
            }

            private void DrawSchematicData(Builder builder)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(HeaderLabel, EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(
                        QuadCountLabel,
                        new GUIContent(builder.CalculateQuadCount().ToString("N0"))
                    );
                }
            }
        }

        public static event Action<Builder, YamlSchematic> OnSchematicCompiled;

        private Config config;

        [Serializable]
        public class SchematicInfoEntry
        {
            public string Key;

            public string Value;
        }

        [field: SerializeField]
        public List<SchematicInfoEntry> Info { get; set; } = new();

        [field: SerializeField]
        public List<YamlLOD> LODSettings { get; set; } = new();

        public void SetInfo(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key))
                return;

            foreach (SchematicInfoEntry entry in Info)
            {
                if (entry == null || !string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase))
                    continue;

                entry.Key = key;
                entry.Value = value ?? string.Empty;
                return;
            }

            Info.Add(new SchematicInfoEntry { Key = key, Value = value ?? string.Empty });
        }

        public string GetInfo(string key)
        {
            foreach (SchematicInfoEntry entry in Info)
            {
                if (entry != null && string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase))
                    return entry.Value;
            }

            return null;
        }

        private Dictionary<string, string> CompileInfo()
        {
            Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);

            foreach (SchematicInfoEntry entry in Info)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.Key))
                    continue;

                result[entry.Key] = entry.Value ?? string.Empty;
            }

            return result;
        }


        private static readonly Color[] LodColors = new Color[]
        {
            Color.green,
            Color.yellow,
            Color.cyan,
            Color.magenta,
            Color.red,
            Color.white
        };

        private void OnDrawGizmosSelected()
        {
            int colorOffset = 0;

            if (LODSettings != null)
            {
                for (int i = 0; i < LODSettings.Count; i++)
                {
                    YamlLOD lod = LODSettings[i];
                    if (lod == null)
                        continue;

                    Color lodColor = LodColors[i % LodColors.Length];

                    Gizmos.color = lodColor;
                    Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, transform.lossyScale);
                    Gizmos.DrawWireCube(Vector3.zero, lod.Bounds);

                    if (lod.Primitives == null)
                        continue;

                    Gizmos.matrix = Matrix4x4.identity;

                    foreach (PrimitiveObject primitive in GetComponentsInChildren<PrimitiveObject>())
                    {
                        if (!lod.Primitives.Contains(primitive.PrimitiveType))
                            continue;

                        DrawCulledX(primitive.transform, lodColor);
                    }
                }

                colorOffset = LODSettings.Count;
            }

            DrawTriangleLodGizmos(colorOffset);
        }

        private void DrawTriangleLodGizmos(int colorOffset)
        {
            int index = 0;

            foreach ((string _, Vector3 bounds) in ParseTriangleLodEntries(GetInfo("trilodschm")))
            {
                if (bounds.x <= 0f || bounds.y <= 0f || bounds.z <= 0f)
                    continue;

                Gizmos.color = LodColors[(colorOffset + index) % LodColors.Length];
                Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, transform.lossyScale);
                Gizmos.DrawWireCube(Vector3.zero, bounds);

                index++;
            }
        }

        private static IEnumerable<(string Name, Vector3 Bounds)> ParseTriangleLodEntries(string info)
        {
            if (string.IsNullOrWhiteSpace(info))
                yield break;

            int cursor = 0;

            while (cursor < info.Length)
            {
                int open = info.IndexOf('[', cursor);
                if (open < 0)
                    yield break;

                int close = info.IndexOf(']', open + 1);
                if (close < 0)
                    yield break;

                string[] parts = info.Substring(open + 1, close - open - 1).Split(',');

                if (parts.Length >= 4 && float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float x) && float.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float y) && float.TryParse(parts[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                    yield return (parts[0].Trim(), new Vector3(x, y, z));

                cursor = close + 1;
            }
        }

        private static void DrawCulledX(Transform t, Color color)
        {
            Gizmos.color = color;

            Vector3 center = t.position;
            float size = Mathf.Max(t.lossyScale.x, t.lossyScale.y, t.lossyScale.z) * 0.3f;

            Vector3 right = t.right * size;
            Vector3 up = t.up * size;

            Gizmos.DrawLine(center - right - up, center + right + up);
            Gizmos.DrawLine(center + right - up, center - right + up);
        }

        public void CompileData()
        {
            if (SceneManager.GetActiveScene().isDirty)
            {
                Debug.Log("Saving scene before export...");
                EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            }

            AssetDatabase.SaveAssets();
            config = ConfigBuilder.LoadConfig();
            SetupOutput(out string directoryPath);

            (List<YamlCustomObject> objects, List<YamlCustomObject> serverObjects) = CompileAllObjects(directoryPath);

            YamlSchematic schematic = new()
            {
                RootObjectId = transform.gameObject.GetInstanceID(),
                FileName = name.Replace(' ', '_'),
                Rotation = transform.rotation.eulerAngles,
                Scale = transform.localScale,
                Objects = objects,
                ServerSideObjects = serverObjects,
                LOD = LODSettings,
                Info = CompileInfo()
            };

            if (config.ExportUsingBinary)
            {
                BinarySerializer.SerializeToFile(Path.Combine(directoryPath, $"{name}.bin"), schematic);
            }
            else
                File.WriteAllText(Path.Combine(directoryPath, $"{name}.yml"), YamlParser.Serializer.Serialize(schematic));

            OnSchematicCompiled?.Invoke(this, schematic);

            if (config.OpenExportAfterCompiling)
            {
                Process.Start(config.ExportPath);
            }

            if (config.CompressExport)
            {
                ZipFile.CreateFromDirectory(directoryPath, $"{directoryPath}.zip", CompressionLevel.Optimal, true);
                Directory.Delete(directoryPath, true);
            }
        }

        public (List<YamlCustomObject> Objects, List<YamlCustomObject> ServerSideObjects) CompileAllObjects(string directoryPath)
        {
            List<YamlCustomObject> objects = new();
            List<YamlCustomObject> serverObjects = new();

            ServerSide serverSide = GetComponentInChildren<ServerSide>();
            Dictionary<string, string> animationBundles = BuildAnimationBundles(directoryPath);

            ObjectBase[] blocks = GetComponentsInChildren<ObjectBase>(true);
            Transform[] transforms = GetComponentsInChildren<Transform>(true);
            HashSet<int> usedObjectIds = new(transforms.Length + 1);
            foreach (Transform child in transforms)
                usedObjectIds.Add(child.gameObject.GetInstanceID());

            usedObjectIds.Add(transform.gameObject.GetInstanceID());

            int nextSyntheticId = int.MinValue;
            int NewSyntheticId()
            {
                while (usedObjectIds.Contains(nextSyntheticId))
                    nextSyntheticId++;

                int id = nextSyntheticId++;
                usedObjectIds.Add(id);
                return id;
            }

            foreach (ObjectBase block in blocks)
            {
                if (block == null || GetOwningBuilder(block.transform) != this)
                    continue;

                bool isServerSide = block.TryGetComponent(out ServerSide _) || (serverSide != null && block.transform.IsChildOf(serverSide.transform));
                bool hasAnimator = block.TryGetComponent(out Animator animator) && animator.runtimeAnimatorController != null;
                bool hasTool = block.TryGetComponent(out ToolBase _);

                if (hasAnimator)
                {
                    RuntimeAnimatorController runtimeAnimatorController = animator.runtimeAnimatorController;
                    string controllerPath = AssetDatabase.GetAssetPath(runtimeAnimatorController);
                    block.AnimatorName = animationBundles.TryGetValue(controllerPath, out string animatorName) ? animatorName : runtimeAnimatorController.name;
                }
                else
                    block.AnimatorName = string.Empty;

                block.ServerSide = isServerSide || hasAnimator || hasTool;
                block.Compile(transform);

                List<YamlCustomObject> target = block.ServerSide ? serverObjects : objects;

                if (block is PrimitiveObject primitive && PrimitiveMeshUtility.SupportsQuadConversion(primitive.PrimitiveType) && primitive.ConvertCubeToQuads)
                {
                    Mesh primitiveMesh = PrimitiveMeshUtility.GetMesh(primitive);
                    PrimitiveMeshFace[] meshFaces = PrimitiveMeshUtility.GetFaces(primitiveMesh);
                    List<int> selectedFaces = PrimitiveMeshUtility.GetEffectiveFaceIndices(primitive, meshFaces);
                    if (selectedFaces.Count == 0)
                    {
                        Debug.LogWarning($"[Builder] {primitive.PrimitiveType} '{primitive.Name}' is marked for quad conversion but has no faces selected. Exporting it as a {primitive.PrimitiveType}.");
                    }
                    else
                    {
                        bool needsAnchor = hasAnimator || hasTool || HasObjectChildren(primitive);
                        if (primitive.PrimitiveType == PrimitiveToyType.Cube)
                        {
                            CubeFaces cubeFaces = PrimitiveMeshUtility.GetDirectionsForFaces(meshFaces, selectedFaces);
                            if (cubeFaces == CubeFaces.None)
                            {
                                Debug.LogWarning($"[Builder] Cube '{primitive.Name}' has no valid cube faces selected. Exporting it as a Cube.");
                            }
                            else
                            {
                                CompileCubeAsQuads(primitive, needsAnchor, target, NewSyntheticId, cubeFaces);
                                continue;
                            }
                        }
                        else
                        {
                            CompilePrimitiveAsQuads(primitive, primitiveMesh, meshFaces, selectedFaces, needsAnchor, target, NewSyntheticId);
                            continue;
                        }
                    }
                }

                target.Add(new YamlCustomObject
                {
                    ObjectId = block.ObjectId,
                    ParentId = block.ParentId,
                    Name = block.Name,
                    Position = block.Position,
                    Rotation = block.Rotation,
                    Scale = block.Scale,
                    IsStatic = block.Static,
                    MovementSmoothing = block.MovementSmoothing,
                    ObjectType = block.ObjectType,
                    AnimatorName = block.AnimatorName ?? string.Empty,
                    Values = block.Properties,
                    Tools = CompileTools(block)
                });
            }

            return (objects, serverObjects);
        }

        private static Builder GetOwningBuilder(Transform target)
        {
            for (Transform current = target; current != null; current = current.parent)
            {
                if (current.TryGetComponent(out Builder builder))
                    return builder;
            }

            return null;
        }

        private static bool HasObjectChildren(PrimitiveObject primitive)
        {
            foreach (Transform child in primitive.transform)
            {
                if (child.TryGetComponent(out ObjectBase _))
                    return true;
            }

            return false;
        }

        private void CompilePrimitiveAsQuads(PrimitiveObject primitive, Mesh mesh, PrimitiveMeshFace[] meshFaces, List<int> selectedFaces, bool needsAnchor, List<YamlCustomObject> target, Func<int> newSyntheticId)
        {
            int parentId = primitive.ParentId;

            if (needsAnchor)
            {
                target.Add(new YamlCustomObject
                {
                    ObjectId = primitive.ObjectId,
                    ParentId = primitive.ParentId,
                    Name = primitive.Name,
                    Position = primitive.Position,
                    Rotation = primitive.Rotation,
                    Scale = primitive.Scale,
                    IsStatic = primitive.Static,
                    MovementSmoothing = primitive.MovementSmoothing,
                    ObjectType = ObjectType.GameObject,
                    AnimatorName = primitive.AnimatorName ?? string.Empty,
                    Values = new Dictionary<string, object>(),
                    Tools = CompileTools(primitive)
                });

                parentId = primitive.ObjectId;
            }

            bool firstQuad = true;
            foreach (int faceIndex in selectedFaces)
            {
                PrimitiveMeshFace face = meshFaces[faceIndex];
                int subIndex = 0;
                foreach (PrimitiveQuad quad in PrimitiveMeshUtility.BuildQuads(mesh, face))
                {
                    (Vector3 position, Vector3 rotation, Vector3 scale) = PrimitiveMeshUtility.GetQuadTransform(primitive.transform, quad, needsAnchor);

                    Dictionary<string, object> values = primitive.Properties != null
                        ? new Dictionary<string, object>(primitive.Properties)
                        : new Dictionary<string, object>();

                    values["PrimitiveType"] = PrimitiveToyType.Quad;

                    int objectId = !needsAnchor && firstQuad ? primitive.ObjectId : newSyntheticId();
                    string faceLabel = subIndex == 0 ? $"Face {faceIndex}" : $"Face {faceIndex}.{subIndex}";

                    target.Add(new YamlCustomObject
                    {
                        ObjectId = objectId,
                        ParentId = parentId,
                        Name = $"{primitive.Name} [{faceLabel}]",
                        Position = position,
                        Rotation = rotation,
                        Scale = scale,
                        IsStatic = primitive.Static,
                        MovementSmoothing = primitive.MovementSmoothing,
                        ObjectType = ObjectType.Primitive,
                        AnimatorName = string.Empty,
                        Values = values,
                        Tools = new List<YamlTool>()
                    });

                    firstQuad = false;
                    subIndex++;
                }
            }
        }

        private void CompileCubeAsQuads(PrimitiveObject cube, bool needsAnchor, List<YamlCustomObject> target, Func<int> newSyntheticId, CubeFaces faces)
        {
            int parentId = cube.ParentId;

            if (needsAnchor)
            {
                target.Add(new YamlCustomObject
                {
                    ObjectId = cube.ObjectId,
                    ParentId = cube.ParentId,
                    Name = cube.Name,
                    Position = cube.Position,
                    Rotation = cube.Rotation,
                    Scale = cube.Scale,
                    IsStatic = cube.Static,
                    MovementSmoothing = cube.MovementSmoothing,
                    ObjectType = ObjectType.GameObject,
                    AnimatorName = cube.AnimatorName ?? string.Empty,
                    Values = new Dictionary<string, object>(),
                    Tools = CompileTools(cube)
                });

                parentId = cube.ObjectId;
            }

            bool firstQuad = true;
            foreach (CubeFaceInfo face in CubeFaceUtility.Enumerate(faces))
            {
                Vector3 position;
                Vector3 rotation;
                Vector3 scale;
                if (needsAnchor)
                {
                    (position, rotation, scale) = CubeFaceUtility.GetQuadTransformUnderCubeAnchor(face);
                }
                else
                    (position, rotation, scale) = CubeFaceUtility.GetQuadTransform(cube.transform, face);

                Dictionary<string, object> values = cube.Properties != null
                    ? new Dictionary<string, object>(cube.Properties)
                    : new Dictionary<string, object>();

                values["PrimitiveType"] = PrimitiveToyType.Quad;

                int objectId = !needsAnchor && firstQuad ? cube.ObjectId : newSyntheticId();

                target.Add(new YamlCustomObject
                {
                    ObjectId = objectId,
                    ParentId = parentId,
                    Name = $"{cube.Name} [{face.ShortName}]",
                    Position = position,
                    Rotation = rotation,
                    Scale = scale,
                    IsStatic = cube.Static,
                    MovementSmoothing = cube.MovementSmoothing,
                    ObjectType = ObjectType.Primitive,
                    AnimatorName = string.Empty,
                    Values = values,
                    Tools = new List<YamlTool>()
                });

                firstQuad = false;
            }
        }

        private Dictionary<string, string> BuildAnimationBundles(string directoryPath)
        {
            if (!Directory.Exists(directoryPath))
                Directory.CreateDirectory(directoryPath);

            Dictionary<string, string> animatorNamesByAssetPath = new(StringComparer.Ordinal);
            Dictionary<string, string> assetPathsByAnimatorName = new(StringComparer.OrdinalIgnoreCase);
            List<AssetBundleBuild> builds = new();

            foreach (ObjectBase block in GetComponentsInChildren<ObjectBase>())
            {
                if (!block.TryGetComponent(out Animator animator) || animator.runtimeAnimatorController == null)
                    continue;

                RuntimeAnimatorController controller = animator.runtimeAnimatorController;
                string controllerPath = AssetDatabase.GetAssetPath(controller);

                if (string.IsNullOrEmpty(controllerPath))
                {
                    Debug.LogWarning($"[Builder] Skipping animation '{controller.name}' on '{block.name}': the animator controller is not saved as an asset and cannot be exported in an asset bundle.");
                    continue;
                }

                if (animatorNamesByAssetPath.ContainsKey(controllerPath))
                    continue;

                string animatorName = GetUniqueAnimatorName(controller.name, controllerPath, assetPathsByAnimatorName);
                animatorNamesByAssetPath[controllerPath] = animatorName;

                builds.Add(new AssetBundleBuild
                {
                    assetBundleName = $"{name}-{animatorName}",
                    assetNames = new[] { controllerPath }
                });
            }

            if (builds.Count == 0)
                return animatorNamesByAssetPath;

            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                directoryPath,
                builds.ToArray(),
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle | BuildAssetBundleOptions.StrictMode,
                EditorUserBuildSettings.activeBuildTarget);

            if (manifest == null)
            {
                Debug.LogError($"[Builder] Failed to build animation bundles for '{name}'.");
                animatorNamesByAssetPath.Clear();
                return animatorNamesByAssetPath;
            }

            Dictionary<string, string> builtNamesByBundleName = new(StringComparer.OrdinalIgnoreCase);
            foreach (string builtName in manifest.GetAllAssetBundles())
                builtNamesByBundleName[builtName] = builtName;

            foreach (string animatorName in animatorNamesByAssetPath.Values)
            {
                string bundleName = $"{name}-{animatorName}";

                if (!builtNamesByBundleName.TryGetValue(bundleName, out string builtName))
                {
                    Debug.LogError($"[Builder] Animation bundle '{bundleName}' was not produced.");
                    continue;
                }

                RestoreBundleFileCase(directoryPath, builtName, bundleName);

                if (!File.Exists(Path.Combine(directoryPath, bundleName)))
                {
                    Debug.LogWarning($"[Builder] Built animation bundle '{builtName}' but could not rename it to '{bundleName}'.");
                    continue;
                }

                Debug.Log($"[Builder] Built animation bundle '{bundleName}'.");
            }

            return animatorNamesByAssetPath;
        }

        private static string GetUniqueAnimatorName(string controllerName, string controllerPath, Dictionary<string, string> assetPathsByAnimatorName)
        {
            string baseName = string.IsNullOrWhiteSpace(controllerName) ? "Animation" : controllerName.Trim();
            string animatorName = baseName;

            for (int suffix = 2; assetPathsByAnimatorName.TryGetValue(animatorName, out string existingPath) && existingPath != controllerPath; suffix++)
                animatorName = $"{baseName}_{suffix}";

            assetPathsByAnimatorName[animatorName] = controllerPath;
            return animatorName;
        }

        private static void RestoreBundleFileCase(string directoryPath, string builtName, string expectedName)
        {
            if (string.Equals(builtName, expectedName, StringComparison.Ordinal))
                return;

            RenameFile(directoryPath, builtName, expectedName);
        }

        private static void RenameFile(string directoryPath, string builtName, string expectedName)
        {
            string builtPath = Path.Combine(directoryPath, builtName);
            if (!File.Exists(builtPath))
                return;

            string expectedPath = Path.Combine(directoryPath, expectedName);
            string tempPath = $"{builtPath}.tme-tmp";

            if (File.Exists(tempPath))
                File.Delete(tempPath);

            File.Move(builtPath, tempPath);

            if (File.Exists(expectedPath))
                File.Delete(expectedPath);

            File.Move(tempPath, expectedPath);
        }

        public List<YamlTool> CompileTools(ObjectBase block)
        {
            List<YamlTool> tools = new();

            foreach (ToolBase toolBase in block.GetComponents<ToolBase>())
            {
                toolBase.Compile();
                YamlTool tool = new()
                {
                    ToolName = toolBase.ToolType.ToString(),
                    Properties = toolBase.Properties
                };
                
                tools.Add(tool);
            }

            return tools;
        }

        private string GetOutputDirectory()
        {
            string parentDirectoryPath = Directory.Exists(config.ExportPath) ? config.ExportPath : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "ThaumielMapEditor");
            return Path.Combine(parentDirectoryPath, name);
        }

        private void SetupOutput(out string directoryPath)
        {
            directoryPath = GetOutputDirectory();

            string parentDirectoryPath = Path.GetDirectoryName(directoryPath);
            if (!string.IsNullOrEmpty(parentDirectoryPath) && !Directory.Exists(parentDirectoryPath))
                Directory.CreateDirectory(parentDirectoryPath);

            if (Directory.Exists(directoryPath))
                DeleteDirectory(directoryPath);

            if (File.Exists($"{directoryPath}.zip"))
                File.Delete($"{directoryPath}.zip");

            Directory.CreateDirectory(directoryPath);
        }

        private static void DeleteDirectory(string path)
        {
            string[] files = Directory.GetFiles(path);
            string[] dirs = Directory.GetDirectories(path);

            foreach (string file in files)
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }

            foreach (string dir in dirs)
                DeleteDirectory(dir);

            Directory.Delete(path, false);
        }

        private int CalculateQuadCount()
        {
            int num = 0;
            foreach (PrimitiveObject prim in GetComponentsInChildren<PrimitiveObject>(true))
            {
                if (GetOwningBuilder(prim.transform) != this)
                    continue;

                switch (prim.PrimitiveType)
                {
                    case PrimitiveToyType.Cube:
                        num += 6;
                        break;

                    case PrimitiveToyType.Quad:
                        num += 1;
                        break;

                    case PrimitiveToyType.Plane:
                        num += 198;
                        break;

                    case PrimitiveToyType.Sphere:
                        num += 768;
                        break;

                    case PrimitiveToyType.Cylinder:
                        num += 78;
                        break;

                    case PrimitiveToyType.Capsule:
                        num += 828;
                        break;

                    case PrimitiveToyType.Triangle or PrimitiveToyType.Triangle90:
                        num += 1;
                        break;

                    case PrimitiveToyType.TriangleSolid or PrimitiveToyType.Triangle90Solid:
                        num += 2;
                        break;
                }
            }

            return num;
        }
    }
}
#endif