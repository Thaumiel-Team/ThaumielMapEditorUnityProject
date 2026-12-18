#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Assets.Scripts.Components.Objects;
using Assets.Scripts.Components.Tools;
using Assets.Scripts.Binary;
using Assets.Scripts.Enums;
using Assets.Scripts.Yaml;
using UnityEditor;
using UnityEngine;
using PhysicsTool = Assets.Scripts.Components.Tools.Physics;

namespace Assets.Scripts
{
    public static class Decompiler
    {
        public static event Action<YamlSchematic> OnSchematicDecompiled;

        private const string PartsFolder = "Assets/Parts";

        private static readonly Dictionary<string, GameObject> _prefabCache = new();

        private static readonly Dictionary<int, Transform> _instanceMap = new();

        public static void DecompileData()
        {
            _instanceMap.Clear();

            string schematicPath = EditorUtility.OpenFilePanel("Select Schematic", "", "yml,yaml,bin");
            if (string.IsNullOrEmpty(schematicPath))
                return;

            YamlSchematic schematic = LoadSchematic(schematicPath);

            string bundleDir = Path.GetDirectoryName(schematicPath);
            string schematicFileName = Path.GetFileNameWithoutExtension(schematicPath);
            Dictionary<string, AssetBundle> bundleCache = new();

            GameObject root = new(schematic.FileName);
            root.transform.rotation = Quaternion.Euler(schematic.Rotation);
            root.transform.localScale = schematic.Scale;
            Builder builder = root.AddComponent<Builder>();

            Undo.RegisterCreatedObjectUndo(root, $"Decompile {schematic.FileName}");

            foreach (YamlCustomObject obj in schematic.Objects)
            {
                GameObject prefab = GetPrefabForObject(obj);
                if (prefab == null)
                {
                    Debug.LogWarning($"[Decompiler] No prefab mapped for ObjectType '{obj.ObjectType}', skipping '{obj.Name}'.");
                    continue;
                }

                GameObject instance = UnityEngine.Object.Instantiate(prefab);
                instance.name = obj.Name;

                Transform parent = obj.ParentId == schematic.RootObjectId ? root.transform : _instanceMap.TryGetValue(obj.ParentId, out Transform p) ? p : root.transform;
                instance.transform.SetParent(parent, true);

                if (instance.TryGetComponent(out ObjectBase block))
                {
                    block.Name = obj.Name;
                    block.Static = obj.IsStatic;
                    block.MovementSmoothing = obj.MovementSmoothing;
                    block.ObjectType = obj.ObjectType;
                    block.Properties = obj.Values;

                    block.Decompile(root.transform);
                    RestoreAnimator(instance, block, obj.AnimatorName, schematicFileName, bundleDir, bundleCache);
                }

                instance.transform.SetLocalPositionAndRotation(obj.Position, Quaternion.Euler(obj.Rotation));
                instance.transform.localScale = obj.Scale;

                _instanceMap[obj.ObjectId] = instance.transform;
                Undo.RegisterCreatedObjectUndo(instance, $"Decompile {obj.Name}");
            }

            _instanceMap.Clear();
            foreach (YamlCustomObject obj in schematic.ServerSideObjects)
            {
                GameObject prefab = GetPrefabForObject(obj);
                if (prefab == null)
                {
                    Debug.LogWarning($"[Decompiler] No prefab mapped for ObjectType '{obj.ObjectType}', skipping '{obj.Name}'.");
                    continue;
                }

                GameObject instance = UnityEngine.Object.Instantiate(prefab);
                instance.name = obj.Name;

                Transform parent;
                if (_instanceMap.TryGetValue(obj.ParentId, out Transform mappedParent))
                {
                    parent = mappedParent;
                }
                else
                    parent = builder.gameObject.transform;

                instance.transform.SetParent(parent, true);

                if (instance.TryGetComponent(out ObjectBase block))
                {
                    block.Name = obj.Name;
                    block.Static = obj.IsStatic;
                    block.MovementSmoothing = obj.MovementSmoothing;
                    block.ObjectType = obj.ObjectType;
                    block.Properties = obj.Values;

                    block.Decompile(root.transform);
                    RestoreAnimator(instance, block, obj.AnimatorName, schematicFileName, bundleDir, bundleCache);
                }

                instance.transform.SetLocalPositionAndRotation(obj.Position, Quaternion.Euler(obj.Rotation));
                instance.transform.localScale = obj.Scale;

                _instanceMap[obj.ObjectId] = instance.transform;
                Undo.RegisterCreatedObjectUndo(instance, $"Decompile {obj.Name}");

                if (obj.Tools != null && obj.Tools.Count > 0)
                {
                    foreach (YamlTool tool in obj.Tools)
                    {
                        if (!Enum.TryParse<ToolType>(tool.ToolName, true, out var result))
                            continue;

                        switch (result)
                        {
                            case ToolType.Health:
                                Health health = block.gameObject.AddComponent<Health>();
                                health.Properties = tool.Properties;
                                health.Decompile();
                                break;

                            case ToolType.Physics:
                                PhysicsTool physics = block.gameObject.AddComponent<PhysicsTool>();
                                physics.Properties = tool.Properties;
                                physics.Decompile();
                                break;

                            case ToolType.Doorlink:
                                DoorLink doorlink = block.gameObject.AddComponent<DoorLink>();
                                doorlink.Properties = tool.Properties;
                                doorlink.Decompile();
                                break;

                            case ToolType.ColliderTrigger:
                                ColliderTrigger collider = block.gameObject.AddComponent<ColliderTrigger>();
                                collider.Properties = tool.Properties;
                                collider.Decompile();
                                break;

                            case ToolType.InteractableTrigger:
                                InteractableTrigger interactable = block.gameObject.AddComponent<InteractableTrigger>();
                                interactable.Properties = tool.Properties;
                                interactable.Decompile();
                                break;

                            case ToolType.BlockyRuntime:
                                BlockyRuntime blocky = block.gameObject.AddComponent<BlockyRuntime>();
                                blocky.Properties = tool.Properties;
                                blocky.Decompile();
                                break;
#if TME_BLOCKY
                            case ToolType.DoorRuntime:
                                DoorRuntime doorBlocky = block.gameObject.AddComponent<DoorRuntime>();
                                doorBlocky.Properties = tool.Properties;
                                doorBlocky.Decompile();
                                break;

                            case ToolType.AnimationRuntime:
                                AnimationRuntime animationBlocky = block.gameObject.AddComponent<AnimationRuntime>();
                                animationBlocky.Properties = tool.Properties;
                                animationBlocky.Decompile();
                                break;
#endif
                        }
                    }
                }
            }

            foreach (AssetBundle bundle in bundleCache.Values)
            {
                if (bundle != null)
                    bundle.Unload(false);
            }

            bundleCache.Clear();

            Selection.activeGameObject = root;
            Debug.Log($"[Decompiler] Decompiled schematic '{schematic.FileName}' with {schematic.Objects.Count} objects.");
            OnSchematicDecompiled?.Invoke(schematic);
        }

        private static YamlSchematic LoadSchematic(string path)
        {
            if (string.Equals(Path.GetExtension(path), ".bin", StringComparison.OrdinalIgnoreCase))
            {
                byte[] bytes = File.ReadAllBytes(path);
                YamlSchematic schematic = BinarySerializer.Deserialize<YamlSchematic>(bytes) ?? throw new InvalidDataException($"Binary schematic '{path}' is empty.");

                if (BinarySerializer.IsLegacyFormat(bytes))
                {
                    try
                    {
                        BinarySerializer.SerializeToFile(path, schematic);
                        Debug.Log($"[Decompiler] Converted '{path}' to the new binary format.");
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[Decompiler] Failed to convert '{path}' to the new binary format: {ex.Message}");
                    }
                }

                return schematic;
            }

            return YamlParser.Deserializer.Deserialize<YamlSchematic>(File.ReadAllText(path));
        }

        private static void RestoreAnimator(GameObject instance, ObjectBase block, string animatorName, string schematicFileName, string bundleDir, Dictionary<string, AssetBundle> bundleCache)
        {
            if (block == null || string.IsNullOrEmpty(animatorName))
                return;

            block.AnimatorName = animatorName;

            if (string.IsNullOrEmpty(bundleDir))
                return;

            try
            {
                string bundleFileName = $"{schematicFileName}-{animatorName}";

                if (!bundleCache.TryGetValue(bundleFileName, out AssetBundle bundle) || bundle == null)
                {
                    string path = Path.Combine(bundleDir, bundleFileName);

                    if (!File.Exists(path))
                    {
                        string lowerPath = Path.Combine(bundleDir, bundleFileName.ToLowerInvariant());
                        if (File.Exists(lowerPath))
                            path = lowerPath;
                    }

                    if (!File.Exists(path))
                    {
                        string legacyPath = Path.Combine(bundleDir, animatorName);
                        if (File.Exists(legacyPath))
                            path = legacyPath;
                    }

                    if (!File.Exists(path))
                    {
                        Debug.LogWarning($"[Decompiler] Animation bundle '{bundleFileName}' not found next to the schematic. Animator left unassigned on '{instance.name}'.");
                        return;
                    }

                    bundle = AssetBundle.LoadFromFile(path);
                    if (bundle == null)
                    {
                        Debug.LogWarning($"[Decompiler] Failed to load animation bundle at '{path}'.");
                        return;
                    }

                    bundleCache[bundleFileName] = bundle;
                }

                RuntimeAnimatorController controller = null;
                foreach (RuntimeAnimatorController c in bundle.LoadAllAssets<RuntimeAnimatorController>())
                {
                    if (c == null)
                        continue;
                        
                    controller = controller != null ? controller : c;
                    if (c.name == animatorName)
                    {
                        controller = c;
                        break;
                    }
                }

                if (controller == null)
                {
                    Debug.LogWarning($"[Decompiler] Animation bundle '{animatorName}' contains no animator controller.");
                    return;
                }

                if (!instance.TryGetComponent(out Animator animator))
                    animator = Undo.AddComponent<Animator>(instance);

                Undo.RecordObject(animator, $"Restore {animatorName} Controller");
                animator.runtimeAnimatorController = controller;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Decompiler] Failed to restore animation '{animatorName}' on '{instance.name}': {ex.Message}");
            }
        }

        private static GameObject LoadPartPrefab(string relativePath)
        {
            string path = $"{PartsFolder}/{relativePath}";
            if (_prefabCache.TryGetValue(path, out GameObject cached))
                return cached;

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                Debug.LogWarning($"[Decompiler] prefab not found at '{path}'.");

            _prefabCache[path] = prefab;
            return prefab;
        }

        public static GameObject GetPrefabForObject(YamlCustomObject obj)
        {
            return obj.ObjectType switch
            {
                ObjectType.Primitive => GetPrimitivePrefab(obj),
                ObjectType.Door => GetDoorPrefab(obj),
                ObjectType.Camera => GetCameraPrefab(obj),
                ObjectType.Clutter => GetClutterPrefab(obj),
                ObjectType.Locker => GetLockerPrefab(obj),
                ObjectType.Target => GetTargetPrefab(obj),
                ObjectType.TextToy => LoadPartPrefab("Text.prefab"),
                ObjectType.Capybara => LoadPartPrefab("Capybara.prefab"),
                ObjectType.Light => LoadPartPrefab("Area Light.prefab"),
                ObjectType.Workstation => LoadPartPrefab("Work Station.prefab"),
                ObjectType.Interactable => LoadPartPrefab("Interactable.prefab"),
                ObjectType.Waypoint => LoadPartPrefab("Waypoint.prefab"),
                ObjectType.Pickup => LoadPartPrefab("Pickup.prefab"),
                ObjectType.Teleporter => LoadPartPrefab("Teleporter.prefab"),
                ObjectType.GameObject => LoadPartPrefab("Empty GameObject.prefab"),
                ObjectType.PlayerSpawnPoint => LoadPartPrefab("Player Spawn Point.prefab"),
                ObjectType.RagdollSpawner => LoadPartPrefab("Ragdoll Spawner.prefab"),
                ObjectType.CullingParent => LoadPartPrefab("CullableParent.prefab"),
                ObjectType.Tesla => LoadPartPrefab("Tesla.prefab"),
                ObjectType.BarbedWire => LoadPartPrefab("Barbed Wire.prefab"),
                ObjectType.Phone => LoadPartPrefab("Phone.prefab"),
                ObjectType.Generator => LoadPartPrefab("Generator.prefab"),
                ObjectType.MetalDetector => LoadPartPrefab("MetalDetector.prefab"),
                _ => null
            };
        }

        public static GameObject GetPrimitivePrefab(YamlCustomObject obj)
        {
            if (!obj.Values.TryGetValue("PrimitiveType", out object primitiveType))
                return null;

            return Enum.Parse<PrimitiveToyType>(Convert.ToString(primitiveType)) switch
            {
                PrimitiveToyType.Sphere => LoadPartPrefab("Primitives/Sphere.prefab"),
                PrimitiveToyType.Cube => LoadPartPrefab("Primitives/Cube.prefab"),
                PrimitiveToyType.Cylinder => LoadPartPrefab("Primitives/Cylinder.prefab"),
                PrimitiveToyType.Capsule => LoadPartPrefab("Primitives/Capsule.prefab"),
                PrimitiveToyType.Plane => LoadPartPrefab("Primitives/Plane.prefab"),
                PrimitiveToyType.Quad => LoadPartPrefab("Primitives/Quad.prefab"),
                PrimitiveToyType.Triangle => LoadPartPrefab("Primitives/Triangle.prefab"),
                PrimitiveToyType.Triangle90 => LoadPartPrefab("Primitives/Triangle90.prefab"),
                PrimitiveToyType.Triangle90Solid => LoadPartPrefab("Primitives/Triangle90Solid.prefab"),
                PrimitiveToyType.TriangleSolid => LoadPartPrefab("Primitives/TriangleSolid.prefab"),
                PrimitiveToyType.Cone => LoadPartPrefab("Primitives/Cone.prefab"),
                _ => null
            };
        }

        public static GameObject GetDoorPrefab(YamlCustomObject obj)
        {
            if (!obj.Values.TryGetValue("DoorType", out object doorType))
                return null;

            return Enum.Parse<DoorType>(Convert.ToString(doorType)) switch
            {
                DoorType.Lcz => LoadPartPrefab("Doors/LCZ BreakableDoor.prefab"),
                DoorType.Hcz => LoadPartPrefab("Doors/HCZ BreakableDoor.prefab"),
                DoorType.Ez => LoadPartPrefab("Doors/EZ BreakableDoor.prefab"),
                DoorType.Gate => LoadPartPrefab("Doors/Spawnable Unsecured Pryable GateDoor.prefab"),
                DoorType.BulkHead => LoadPartPrefab("Doors/HCZ BulkDoor.prefab"),
                DoorType.GarageDoorWhite => LoadPartPrefab("Doors/Garage Door White.prefab"),
                DoorType.GarageDoorWhiteTall => LoadPartPrefab("Doors/Garage Door White Tall.prefab"),
                DoorType.GarageDoorYellow => LoadPartPrefab("Doors/Garage Door Yellow.prefab"),
                DoorType.SurfaceDoubleDoor => LoadPartPrefab("Doors/Surface Double Door.prefab"),
                DoorType.SurfaceExteriorDoor => LoadPartPrefab("Doors/Surface Exterior Door.prefab"),
                DoorType.SurfaceInteriorDoor => LoadPartPrefab("Doors/Surface Interior Door.prefab"),
                _ => null
            };
        }

        public static GameObject GetCameraPrefab(YamlCustomObject obj)
        {
            if (!obj.Values.TryGetValue("CameraType", out object cameraType))
                return null;

            return Enum.Parse<Enums.CameraType>(Convert.ToString(cameraType)) switch
            {
                Enums.CameraType.Lcz => LoadPartPrefab("Cameras/LczCameraToy.prefab"),
                Enums.CameraType.Hcz => LoadPartPrefab("Cameras/HczCameraToy.prefab"),
                Enums.CameraType.Ez => LoadPartPrefab("Cameras/EzCameraToy.prefab"),
                Enums.CameraType.EzArm => LoadPartPrefab("Cameras/EzArmCameraToy.prefab"),
                Enums.CameraType.Sz => LoadPartPrefab("Cameras/SzCameraToy.prefab"),
                _ => null
            };
        }

        public static GameObject GetClutterPrefab(YamlCustomObject obj)
        {
            if (!obj.Values.TryGetValue("ClutterType", out object clutterType))
                return null;

            return Enum.Parse<ClutterType>(Convert.ToString(clutterType)) switch
            {
                ClutterType.SimpleBoxes => LoadPartPrefab("Clutter/Simple Boxes Open Connector.prefab"),
                ClutterType.PipesShort => LoadPartPrefab("Clutter/Pipes Short Open Connector.prefab"),
                ClutterType.BoxesLadder => LoadPartPrefab("Clutter/Boxes Ladder Open Connector.prefab"),
                ClutterType.TankSupportedShelf => LoadPartPrefab("Clutter/Tank-Supported Shelf Open Connector.prefab"),
                ClutterType.AngledFences => LoadPartPrefab("Clutter/Angled Fences Open Connector.prefab"),
                ClutterType.HugeOrangePipes => LoadPartPrefab("Clutter/Huge Orange Pipes Open Connector.prefab"),
                ClutterType.PipesLongOpen => LoadPartPrefab("Clutter/Pipes Long Open Connector.prefab"),
                ClutterType.BrokenElectricalBox => LoadPartPrefab("Clutter/Broken Electrical Box Open Connector.prefab"),
                _ => null
            };
        }

        public static GameObject GetLockerPrefab(YamlCustomObject obj)
        {
            if (!obj.Values.TryGetValue("LockerType", out object lockerType))
                return null;

            return Enum.Parse<LockerType>(Convert.ToString(lockerType)) switch
            {
                LockerType.PedestalRounded => LoadPartPrefab("Lockers/PedestalRounded.prefab"),
                LockerType.Pedestal => LoadPartPrefab("Lockers/Pedestal.prefab"),
                LockerType.LargeGun => LoadPartPrefab("Lockers/Large Locker.prefab"),
                LockerType.RifleRack => LoadPartPrefab("Lockers/Rifle Rack.prefab"),
                LockerType.Misc => LoadPartPrefab("Lockers/Locker.prefab"),
                LockerType.Medkit => LoadPartPrefab("Lockers/MedKit.prefab"),
                LockerType.Adrenaline => LoadPartPrefab("Lockers/Adrenaline Medkit Locker.prefab"),
                LockerType.ExperimentalWeapon => LoadPartPrefab("Lockers/Experimental Weapon Locker.prefab"),
                _ => null
            };
        }

        public static GameObject GetTargetPrefab(YamlCustomObject obj)
        {
            if (!obj.Values.TryGetValue("TargetType", out object targetType))
                return null;

            return Enum.Parse<TargetType>(Convert.ToString(targetType)) switch
            {
                TargetType.Binary => LoadPartPrefab("Targets/binaryTargetPrefab.prefab"),
                TargetType.ClassD => LoadPartPrefab("Targets/dboyTargetPrefab.prefab"),
                TargetType.Sport => LoadPartPrefab("Targets/sportTargetPrefab.prefab"),
                _ => null
            };
        }
    }
}
#endif