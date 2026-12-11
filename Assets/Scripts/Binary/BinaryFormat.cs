#if UNITY_EDITOR
#nullable enable

using System.Collections.Generic;
using Assets.Scripts.Enums;
using Assets.Scripts.Yaml;
using UnityEngine;

namespace Assets.Scripts.Binary
{
    internal static class BinaryFormat
    {
        public static PackedSchematic ToPacked(YamlSchematic schematic)
        {
            PackedSchematic packed = new()
            {
                RootObjectId = schematic.RootObjectId,
                FileName = schematic.FileName ?? string.Empty,
                Rotation = Quaternion.Euler(schematic.Rotation),
                Scale = schematic.Scale,
                Info = schematic.Info
            };

            foreach (YamlCustomObject obj in schematic.Objects)
            {
                if (obj is not null)
                    packed.Objects.Add(ToPacked(obj));
            }

            foreach (YamlCustomObject obj in schematic.ServerSideObjects)
            {
                if (obj is not null)
                    packed.ServerSideObjects.Add(ToPacked(obj));
            }

            foreach (YamlLOD lod in schematic.LOD)
            {
                if (lod is null)
                    continue;

                packed.Lod.Add(ToPacked(lod));
            }

            return packed;
        }

        public static PackedObject ToPacked(YamlCustomObject obj)
        {
            PackedObject packed = new()
            {
                ObjectId = obj.ObjectId,
                ParentId = obj.ParentId,
                Name = obj.Name ?? string.Empty,
                Position = obj.Position,
                Scale = obj.Scale,
                Rotation = Quaternion.Euler(obj.Rotation),
                IsStatic = obj.IsStatic,
                MovementSmoothing = obj.MovementSmoothing,
                ObjectType = (int)obj.ObjectType,
                AnimatorName = obj.AnimatorName ?? string.Empty,
            };

            if (obj.Values is not null)
            {
                foreach (KeyValuePair<string, object> pair in obj.Values)
                    packed.Values[pair.Key] = pair.Value;
            }

            if (obj.Tools is not null)
            {
                foreach (YamlTool tool in obj.Tools)
                {
                    if (tool is null)
                        continue;

                    packed.Tools.Add(ToPacked(tool));
                }
            }

            return packed;
        }

        public static PackedTool ToPacked(YamlTool tool)
        {
            PackedTool packed = new()
            {
                ToolName = tool.ToolName ?? string.Empty,
            };

            if (tool.Properties is not null)
            {
                foreach (KeyValuePair<string, object> pair in tool.Properties)
                    packed.Properties[pair.Key] = pair.Value;
            }

            return packed;
        }

        public static PackedLod ToPacked(YamlLOD lod)
        {
            PackedLod packed = new()
            {
                Bounds = lod.Bounds,
            };

            if (lod.Primitives is not null)
            {
                foreach (PrimitiveToyType primitive in lod.Primitives)
                    packed.Primitives.Add((int)primitive);
            }

            return packed;
        }

        public static YamlSchematic FromPacked(PackedSchematic packed)
        {
            YamlSchematic schematic = new()
            {
                RootObjectId = packed.RootObjectId,
                FileName = packed.FileName ?? string.Empty,
                Rotation = packed.Rotation.eulerAngles,
                Scale = packed.Scale,
                Info = packed.Info
            };

            foreach (PackedObject obj in packed.Objects)
            {
                if (obj is not null)
                    schematic.Objects.Add(FromPacked(obj));
            }

            foreach (PackedObject obj in packed.ServerSideObjects)
            {
                if (obj is not null)
                    schematic.ServerSideObjects.Add(FromPacked(obj));
            }

            foreach (PackedLod lod in packed.Lod)
            {
                if (lod is not null)
                    schematic.LOD.Add(FromPacked(lod));
            }

            return schematic;
        }

        public static YamlCustomObject FromPacked(PackedObject packed)
        {
            YamlCustomObject obj = new()
            {
                ObjectId = packed.ObjectId,
                ParentId = packed.ParentId,
                Name = packed.Name ?? string.Empty,
                Position = packed.Position,
                Scale = packed.Scale,
                Rotation = packed.Rotation.eulerAngles,
                IsStatic = packed.IsStatic,
                MovementSmoothing = packed.MovementSmoothing,
                ObjectType = (ObjectType)packed.ObjectType,
                Values = new Dictionary<string, object>(),
                Tools = new List<YamlTool>(),
                AnimatorName = packed.AnimatorName ?? string.Empty,
            };

            foreach (KeyValuePair<string, object?> pair in packed.Values)
                obj.Values[pair.Key] = pair.Value!;

            foreach (PackedTool tool in packed.Tools)
            {
                if (tool is not null)
                    obj.Tools.Add(FromPacked(tool));
            }

            return obj;
        }

        public static YamlTool FromPacked(PackedTool packed)
        {
            YamlTool tool = new()
            {
                ToolName = packed.ToolName ?? string.Empty,
                Properties = new Dictionary<string, object>(),
            };

            foreach (KeyValuePair<string, object?> pair in packed.Properties)
                tool.Properties[pair.Key] = pair.Value!;

            return tool;
        }

        public static YamlLOD FromPacked(PackedLod packed)
        {
            YamlLOD lod = new()
            {
                Bounds = packed.Bounds,
                Primitives = new List<PrimitiveToyType>(),
            };

            foreach (int primitive in packed.Primitives)
                lod.Primitives.Add((PrimitiveToyType)primitive);

            return lod;
        }
    }
}
#endif