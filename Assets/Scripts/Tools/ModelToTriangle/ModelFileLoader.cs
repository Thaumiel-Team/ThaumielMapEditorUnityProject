#if UNITY_EDITOR
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Assets.Scripts.Tools.ModelToTriangle
{
    public sealed class ModelMaterial
    {
        public Color Color = Color.white;
        public bool Transparent;
        public byte[] TextureBytes;
    }

    public struct ModelTriangle
    {
        public Vector3 A, B, C;
        public Vector2 UvA, UvB, UvC;
        public ModelMaterial Material;
    }

    public sealed class ModelNode
    {
        public string Name;

        public Vector3 Position;
        public Quaternion Rotation = Quaternion.identity;
        public Vector3 Scale = Vector3.one;

        public readonly List<ModelNode> Children = new();
        public readonly List<ModelTriangle> Triangles = new();

        public ModelNode(string name)
        {
            Name = string.IsNullOrWhiteSpace(name) ? "GameObject" : name;
        }

        public Matrix4x4 LocalMatrix =>
            Matrix4x4.TRS(Position, Rotation, Scale);
    }

    public sealed class ModelData
    {
        public readonly ModelNode Root = new("Model");
        public readonly List<string> Warnings = new();
    }

    public static class ModelFileLoader
    {
        public const string Extensions = "obj,stl,glb,gltf";

        public static ModelData Load(string path)
        {
            ModelData data = new()
            {
                Root = { Name = Path.GetFileNameWithoutExtension(path) }
            };

            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".obj":
                    LoadObj(path, data);
                    break;

                case ".stl":
                    LoadStl(path, data);
                    break;

                case ".glb" or ".gltf":
                    LoadGltf(path, data);
                    break;

                default:
                    throw new NotSupportedException("Only OBJ, STL, GLB and glTF files are supported. For FBX or .blend, export as GLB from Blender.");
            }

            return data;
        }

        private static float Number(string text) => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

        private static string[] Split(string line) => line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

        private static void LoadObj(string path, ModelData data)
        {
            string folder = Path.GetDirectoryName(path);
            List<Vector3> positions = new();
            List<Vector2> uvs = new();
            Dictionary<string, ModelMaterial> materials = new();
            ModelMaterial material = null;
            ModelNode currentObject = data.Root;
            ModelNode currentNode = data.Root;
            List<int> face = new();
            List<int> faceUvs = new();
            int objectIndex = 0;
            int groupIndex = 0;

            foreach (string raw in File.ReadLines(path))
            {
                string line = raw.Trim();
                string[] parts = Split(line);
                if (parts.Length < 2)
                    continue;

                switch (parts[0])
                {
                    case "v":
                        positions.Add(new Vector3(Number(parts[1]), Number(parts[2]), Number(parts[3])));
                        break;

                    case "vt":
                        uvs.Add(new Vector2(Number(parts[1]), parts.Length > 2 ? Number(parts[2]) : 0f));
                        break;

                    case "mtllib":
                        string library = Path.Combine(folder, line.Substring(6).Trim());
                        if (File.Exists(library))
                        {
                            LoadMtl(library, materials, data);
                        }
                        else
                            data.Warnings.Add($"Material file not found: {Path.GetFileName(library)}");

                        break;

                    case "usemtl":
                        materials.TryGetValue(line.Substring(6).Trim(), out material);
                        break;

                    case "f":
                        face.Clear();
                        faceUvs.Clear();
                        for (int i = 1; i < parts.Length; i++)
                        {
                            string[] indices = parts[i].Split('/');
                            face.Add(ObjIndex(indices[0], positions.Count));
                            faceUvs.Add(indices.Length > 1 && indices[1].Length > 0 ? ObjIndex(indices[1], uvs.Count) : -1);
                        }

                        foreach ((int a, int b, int c) in Triangulate(positions, face))
                        {
                            currentNode.Triangles.Add(new ModelTriangle
                            {
                                A = positions[face[a]],
                                B = positions[face[b]],
                                C = positions[face[c]],
                                UvA = faceUvs[a] >= 0 ? uvs[faceUvs[a]] : Vector2.zero,
                                UvB = faceUvs[b] >= 0 ? uvs[faceUvs[b]] : Vector2.zero,
                                UvC = faceUvs[c] >= 0 ? uvs[faceUvs[c]] : Vector2.zero,
                                Material = material
                            });
                        }

                        break;

                    case "o":
                        {
                            string objectName = line.Substring(2).Trim();

                            if (string.IsNullOrEmpty(objectName))
                                objectName = $"Object {objectIndex}";

                            currentObject = new ModelNode(objectName);
                            data.Root.Children.Add(currentObject);

                            currentNode = currentObject;
                            objectIndex++;
                            groupIndex = 0;
                            break;
                        }

                    case "g":
                        {
                            string groupName = line.Substring(2).Trim();

                            if (string.IsNullOrEmpty(groupName))
                                groupName = $"Group {groupIndex}";

                            ModelNode group = new(groupName);
                            currentObject.Children.Add(group);

                            currentNode = group;
                            groupIndex++;
                            break;
                        }
                }
            }
        }

        private static int ObjIndex(string text, int count)
        {
            int index = int.Parse(text, CultureInfo.InvariantCulture);
            return index < 0 ? count + index : index - 1;
        }

        private static IEnumerable<(int, int, int)> Triangulate(List<Vector3> positions, List<int> face)
        {
            List<int> remaining = new();
            for (int i = 0; i < face.Count; i++)
                remaining.Add(i);

            Vector3 normal = Vector3.zero;
            for (int i = 0; i < face.Count; i++)
                normal += Vector3.Cross(positions[face[i]] - positions[face[0]], positions[face[(i + 1) % face.Count]] - positions[face[0]]);

            while (remaining.Count > 3)
            {
                int ear = -1;
                for (int i = 0; i < remaining.Count && ear < 0; i++)
                {
                    int ia = remaining[(i + remaining.Count - 1) % remaining.Count];
                    int ib = remaining[i];
                    int ic = remaining[(i + 1) % remaining.Count];
                    Vector3 a = positions[face[ia]], b = positions[face[ib]], c = positions[face[ic]];
                    if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) <= 0f)
                        continue;

                    bool blocked = false;
                    foreach (int other in remaining)
                    {
                        if (other == ia || other == ib || other == ic)
                            continue;

                        Vector3 p = positions[face[other]];
                        if (Vector3.Dot(Vector3.Cross(b - a, p - a), normal) >= 0f && Vector3.Dot(Vector3.Cross(c - b, p - b), normal) >= 0f && Vector3.Dot(Vector3.Cross(a - c, p - c), normal) >= 0f)
                        {
                            blocked = true;
                            break;
                        }
                    }

                    if (!blocked)
                        ear = i;
                }

                if (ear < 0)
                    ear = 0;

                yield return (remaining[(ear + remaining.Count - 1) % remaining.Count], remaining[ear], remaining[(ear + 1) % remaining.Count]);
                remaining.RemoveAt(ear);
            }

            if (remaining.Count == 3)
                yield return (remaining[0], remaining[1], remaining[2]);
        }

        private static void LoadMtl(string path, Dictionary<string, ModelMaterial> materials, ModelData data)
        {
            string folder = Path.GetDirectoryName(path);
            ModelMaterial material = null;

            foreach (string raw in File.ReadLines(path))
            {
                string line = raw.Trim();
                string[] parts = Split(line);
                if (parts.Length < 2)
                    continue;

                if (parts[0] == "newmtl")
                {
                    material = materials[line.Substring(6).Trim()] = new ModelMaterial();
                    continue;
                }

                if (material == null)
                    continue;

                switch (parts[0])
                {
                    case "Kd" when parts.Length >= 4:
                        material.Color = new Color(Number(parts[1]), Number(parts[2]), Number(parts[3]), material.Color.a);
                        break;

                    case "d" or "Tr":
                        float value = Number(parts[parts.Length - 1]);
                        material.Color.a = parts[0] == "d" ? value : 1f - value;
                        material.Transparent = material.Color.a < 1f;
                        break;

                    case "map_Kd":
                        string file = parts[1].StartsWith("-") ? parts[parts.Length - 1] : line.Substring(6).Trim();
                        string texture = Path.Combine(folder, file);
                        if (File.Exists(texture))
                        {
                            material.TextureBytes = File.ReadAllBytes(texture);
                        }
                        else
                            data.Warnings.Add($"Texture not found: {file}");

                        break;
                }
            }
        }

        private static void LoadStl(string path, ModelData data)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 84 && 84L + BitConverter.ToUInt32(bytes, 80) * 50L == bytes.Length)
            {
                uint count = BitConverter.ToUInt32(bytes, 80);
                for (int i = 0; i < count; i++)
                {
                    int offset = 84 + i * 50 + 12;
                    data.Root.Triangles.Add(new ModelTriangle
                    {
                        A = ReadVector(bytes, offset),
                        B = ReadVector(bytes, offset + 12),
                        C = ReadVector(bytes, offset + 24)
                    });
                }

                return;
            }

            List<Vector3> corners = new(3);
            foreach (string line in File.ReadLines(path))
            {
                string[] parts = Split(line);
                if (parts.Length < 4 || parts[0] != "vertex")
                    continue;

                corners.Add(new Vector3(Number(parts[1]), Number(parts[2]), Number(parts[3])));
                if (corners.Count < 3)
                    continue;

                data.Root.Triangles.Add(new ModelTriangle { A = corners[0], B = corners[1], C = corners[2] });
                corners.Clear();
            }
        }

        private static Vector3 ReadVector(byte[] bytes, int offset) =>
            new(BitConverter.ToSingle(bytes, offset), BitConverter.ToSingle(bytes, offset + 4), BitConverter.ToSingle(bytes, offset + 8));

        private sealed class Gltf
        {
            public JObject Json;
            public string Folder;
            public byte[] BinaryChunk;
            public readonly Dictionary<int, byte[]> Buffers = new();
            public readonly Dictionary<int, ModelMaterial> Materials = new();
        }

        private static void LoadGltf(string path, ModelData data)
        {
            Gltf gltf = new() { Folder = Path.GetDirectoryName(path) };
            byte[] bytes = File.ReadAllBytes(path);

            if (bytes.Length >= 20 && BitConverter.ToUInt32(bytes, 0) == 0x46546C67)
            {
                int offset = 12;
                while (offset + 8 <= bytes.Length)
                {
                    int length = BitConverter.ToInt32(bytes, offset);
                    uint type = BitConverter.ToUInt32(bytes, offset + 4);
                    if (type == 0x4E4F534A)
                    {
                        gltf.Json = JObject.Parse(Encoding.UTF8.GetString(bytes, offset + 8, length));
                    }
                    else if (type == 0x004E4942)
                    {
                        gltf.BinaryChunk = new byte[length];
                        Array.Copy(bytes, offset + 8, gltf.BinaryChunk, 0, length);
                    }

                    offset += 8 + length;
                }
            }
            else
                gltf.Json = JObject.Parse(File.ReadAllText(path));

            if (gltf.Json == null)
                throw new InvalidDataException("The file has no glTF data.");

            if (gltf.Json["extensionsRequired"] is JArray required)
            {
                foreach (JToken extension in required)
                {
                    string name = (string)extension;
                    if (name is "KHR_draco_mesh_compression" or "EXT_meshopt_compression" or "KHR_mesh_quantization")
                        throw new NotSupportedException($"This file uses {name}. Export it again with compression turned off.");
                }
            }

            JArray nodes = gltf.Json["nodes"] as JArray ?? new JArray();
            List<int> roots = new();

            if (gltf.Json["scenes"] is JArray scenes && scenes.Count > 0)
            {
                int sceneIndex = (int?)gltf.Json["scene"] ?? 0;

                if (sceneIndex < 0 || sceneIndex >= scenes.Count)
                    throw new InvalidDataException("The selected glTF scene does not exist.");

                if (scenes[sceneIndex]["nodes"] is JArray sceneNodes)
                {
                    foreach (JToken node in sceneNodes)
                        roots.Add((int)node);
                }
            }
            else
            {
                HashSet<int> childNodes = new();

                for (int i = 0; i < nodes.Count; i++)
                {
                    if (nodes[i]["children"] is not JArray children)
                        continue;

                    foreach (JToken child in children)
                        childNodes.Add((int)child);
                }

                for (int i = 0; i < nodes.Count; i++)
                {
                    if (!childNodes.Contains(i))
                        roots.Add(i);
                }
            }

            foreach (int root in roots)
            {
                AddNode(gltf, root, data.Root, Matrix4x4.identity, data, 0);
            }
        }

        private static void AddNode(Gltf gltf, int index, ModelNode parentNode, Matrix4x4 parentMatrix, ModelData data, int depth)
        {
            if (depth > 256)
                throw new InvalidDataException("The node hierarchy is too deep or loops.");

            JToken node = gltf.Json["nodes"][index];

            Vector3 position;
            Quaternion rotation;
            Vector3 scale;

            Matrix4x4 local;

            if (node["matrix"] is JArray m)
            {
                local = Matrix4x4.identity;

                for (int i = 0; i < 16; i++)
                    local[i] = (float)m[i];

                DecomposeMatrix(local, out position, out rotation, out scale);
            }
            else
            {
                JToken t = node["translation"];
                JToken r = node["rotation"];
                JToken s = node["scale"];

                position = t == null
                    ? Vector3.zero
                    : new Vector3((float)t[0], (float)t[1], (float)t[2]);

                rotation = r == null
                    ? Quaternion.identity
                    : new Quaternion(
                        (float)r[0],
                        (float)r[1],
                        (float)r[2],
                        (float)r[3]
                    );

                scale = s == null
                    ? Vector3.one
                    : new Vector3(
                        (float)s[0],
                        (float)s[1],
                        (float)s[2]
                    );

                local = Matrix4x4.TRS(position, rotation, scale);
            }

            Matrix4x4 world = parentMatrix * local;

            ModelNode modelNode = new((string)node["name"] ?? $"Node {index}")
            {
                Position = position,
                Rotation = rotation,
                Scale = scale
            };

            parentNode.Children.Add(modelNode);

            bool mirrored = world.determinant < 0f;

            int? mesh = (int?)node["mesh"];

            if (mesh.HasValue)
            {
                foreach (JToken primitive in gltf.Json["meshes"][mesh.Value]["primitives"])
                {
                    AddPrimitive(gltf, primitive, modelNode, mirrored, data);
                }
            }

            if (node["children"] is JArray children)
            {
                foreach (JToken child in children)
                {
                    AddNode(
                        gltf,
                        (int)child,
                        modelNode,
                        world,
                        data,
                        depth + 1
                    );
                }
            }
        }

        private static void DecomposeMatrix(Matrix4x4 matrix, out Vector3 position, out Quaternion rotation, out Vector3 scale)
        {
            position = new Vector3(
                matrix.m03,
                matrix.m13,
                matrix.m23
            );

            Vector4 columnX = matrix.GetColumn(0);
            Vector4 columnY = matrix.GetColumn(1);
            Vector4 columnZ = matrix.GetColumn(2);

            Vector3 x = new(columnX.x, columnX.y, columnX.z);
            Vector3 y = new(columnY.x, columnY.y, columnY.z);
            Vector3 z = new(columnZ.x, columnZ.y, columnZ.z);

            scale = new Vector3(
                x.magnitude,
                y.magnitude,
                z.magnitude
            );

            if (matrix.determinant < 0f)
                scale.x = -scale.x;

            float sx = Mathf.Abs(scale.x) > 0.000001f ? scale.x : 1f;
            float sy = Mathf.Abs(scale.y) > 0.000001f ? scale.y : 1f;
            float sz = Mathf.Abs(scale.z) > 0.000001f ? scale.z : 1f;

            y /= sy;
            z /= sz;

            rotation = y.sqrMagnitude > 0.000001f && z.sqrMagnitude > 0.000001f
                ? Quaternion.LookRotation(z, y)
                : Quaternion.identity;
        }

        private static void AddPrimitive(Gltf gltf, JToken primitive, ModelNode node, bool mirrored, ModelData data)
        {
            int mode = (int?)primitive["mode"] ?? 4;
            int? positionAccessor = (int?)primitive["attributes"]["POSITION"];

            if (mode < 4 || !positionAccessor.HasValue)
                return;

            float[][] positions = ReadAccessor(gltf, positionAccessor.Value);

            ModelMaterial material = GetMaterial(
                gltf,
                (int?)primitive["material"],
                data,
                out int uvSet
            );

            int? uvAccessor = (int?)primitive["attributes"][$"TEXCOORD_{uvSet}"];
            float[][] uvs = uvAccessor.HasValue
                ? ReadAccessor(gltf, uvAccessor.Value)
                : null;

            int[] indices;

            int? indexAccessor = (int?)primitive["indices"];

            if (indexAccessor.HasValue)
            {
                float[][] values = ReadAccessor(gltf, indexAccessor.Value);
                indices = new int[values.Length];

                for (int i = 0; i < values.Length; i++)
                    indices[i] = (int)values[i][0];
            }
            else
            {
                indices = new int[positions.Length];

                for (int i = 0; i < indices.Length; i++)
                    indices[i] = i;
            }

            int count = mode == 4
                ? indices.Length / 3
                : indices.Length - 2;

            for (int i = 0; i < count; i++)
            {
                int a, b, c;

                if (mode == 4)
                {
                    (a, b, c) = (
                        indices[i * 3],
                        indices[i * 3 + 1],
                        indices[i * 3 + 2]
                    );
                }
                else if (mode == 5)
                {
                    (a, b, c) = (
                        indices[i],
                        indices[i + 1 + i % 2],
                        indices[i + 2 - i % 2]
                    );
                }
                else
                {
                    (a, b, c) = (
                        indices[i + 1],
                        indices[i + 2],
                        indices[0]
                    );
                }

                if (mirrored)
                    (b, c) = (c, b);

                node.Triangles.Add(new ModelTriangle
                {
                    A = Point(positions[a]),
                    B = Point(positions[b]),
                    C = Point(positions[c]),

                    UvA = Uv(uvs, a),
                    UvB = Uv(uvs, b),
                    UvC = Uv(uvs, c),

                    Material = material
                });
            }
        }

        private static Vector3 Point(float[] v) =>
            new(v[0], v[1], v[2]);

        private static Vector3 Point(Matrix4x4 matrix, float[] v) => matrix.MultiplyPoint3x4(new Vector3(v[0], v[1], v[2]));

        private static Vector2 Uv(float[][] uvs, int i) => uvs == null ? Vector2.zero : new Vector2(uvs[i][0], 1f - uvs[i][1]);

        private static float[][] ReadAccessor(Gltf gltf, int index)
        {
            JToken accessor = gltf.Json["accessors"][index];
            if (accessor["sparse"] != null || accessor["bufferView"] == null)
                throw new NotSupportedException("Sparse accessors are not supported.");

            JToken view = gltf.Json["bufferViews"][(int)accessor["bufferView"]];
            byte[] buffer = GetBuffer(gltf, (int)view["buffer"]);

            int type = (int)accessor["componentType"];
            int size = type is 5120 or 5121 ? 1 : type is 5122 or 5123 ? 2 : 4;
            int components = (string)accessor["type"] switch
            {
                "SCALAR" => 1,
                "VEC2" => 2,
                "VEC3" => 3,
                "VEC4" => 4,
                _ => throw new NotSupportedException("Unexpected accessor type.")
            };
            bool normalized = (bool?)accessor["normalized"] ?? false;
            int stride = (int?)view["byteStride"] ?? size * components;
            int start = ((int?)view["byteOffset"] ?? 0) + ((int?)accessor["byteOffset"] ?? 0);

            float[][] result = new float[(int)accessor["count"]][];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = new float[components];
                for (int c = 0; c < components; c++)
                {
                    int at = start + i * stride + c * size;
                    result[i][c] = type switch
                    {
                        5120 => normalized ? Mathf.Max((sbyte)buffer[at] / 127f, -1f) : (sbyte)buffer[at],
                        5121 => normalized ? buffer[at] / 255f : buffer[at],
                        5122 => normalized ? Mathf.Max(BitConverter.ToInt16(buffer, at) / 32767f, -1f) : BitConverter.ToInt16(buffer, at),
                        5123 => normalized ? BitConverter.ToUInt16(buffer, at) / 65535f : BitConverter.ToUInt16(buffer, at),
                        5125 => BitConverter.ToUInt32(buffer, at),
                        _ => BitConverter.ToSingle(buffer, at)
                    };
                }
            }

            return result;
        }

        private static byte[] GetBuffer(Gltf gltf, int index)
        {
            if (!gltf.Buffers.TryGetValue(index, out byte[] buffer))
            {
                string uri = (string)gltf.Json["buffers"][index]["uri"];
                gltf.Buffers[index] = buffer = uri == null ? gltf.BinaryChunk : ReadUri(gltf, uri);
            }

            return buffer ?? throw new InvalidDataException("A buffer is missing.");
        }

        private static byte[] ReadUri(Gltf gltf, string uri) => uri.StartsWith("data:")
            ? Convert.FromBase64String(uri.Substring(uri.IndexOf(',') + 1))
            : File.ReadAllBytes(Path.Combine(gltf.Folder, Uri.UnescapeDataString(uri)));

        private static ModelMaterial GetMaterial(Gltf gltf, int? index, ModelData data, out int uvSet)
        {
            uvSet = 0;
            if (!index.HasValue)
                return null;

            JToken json = gltf.Json["materials"][index.Value];
            JToken pbr = json["pbrMetallicRoughness"];
            uvSet = (int?)pbr?["baseColorTexture"]?["texCoord"] ?? 0;

            if (gltf.Materials.TryGetValue(index.Value, out ModelMaterial material))
                return material;

            material = gltf.Materials[index.Value] = new ModelMaterial
            {
                Transparent = (string)json["alphaMode"] is "BLEND" or "MASK"
            };

            if (pbr?["baseColorFactor"] is JArray f)
            {
                material.Color = new Color(
                    Mathf.LinearToGammaSpace((float)f[0]),
                    Mathf.LinearToGammaSpace((float)f[1]),
                    Mathf.LinearToGammaSpace((float)f[2]),
                    (float)f[3]
                );
            }

            int? texture = (int?)pbr?["baseColorTexture"]?["index"];
            int? source = texture.HasValue ? (int?)gltf.Json["textures"][texture.Value]["source"] : null;
            if (!source.HasValue)
                return material;

            JToken image = gltf.Json["images"][source.Value];
            try
            {
                if (image["bufferView"] != null)
                {
                    JToken view = gltf.Json["bufferViews"][(int)image["bufferView"]];
                    material.TextureBytes = new byte[(int)view["byteLength"]];
                    Array.Copy(GetBuffer(gltf, (int)view["buffer"]), (int?)view["byteOffset"] ?? 0, material.TextureBytes, 0, material.TextureBytes.Length);
                }
                else
                    material.TextureBytes = ReadUri(gltf, (string)image["uri"]);
            }
            catch (IOException)
            {
                data.Warnings.Add($"Texture not found: {(string)image["uri"]}");
            }

            return material;
        }
    }
}
#endif