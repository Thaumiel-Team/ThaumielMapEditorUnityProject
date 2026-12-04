#if UNITY_EDITOR
#nullable enable

using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Assets.Scripts.Yaml;
using MessagePack;
using MessagePack.Resolvers;

namespace Assets.Scripts.Binary
{
    public static class BinarySerializer
    {
        private const uint Magic = 0x314B504Du;

        private const uint LegacyMagic = 0x314E4942u;

        private const int FormatVersion = 1;

        private static readonly MessagePackSerializerOptions Options =
            MessagePackSerializerOptions.Standard
                .WithResolver(CompositeResolver.Create(new IFormatterResolver[]
                {
                    BinaryFormatterResolver.Instance,
                    StandardResolver.Instance,
                    ContractlessStandardResolver.Instance,
                }))
                .WithSecurity(MessagePackSecurity.UntrustedData);

        public static void Refresh()
        {
            BinaryTypeNames.Refresh();
            LegacyBinarySerializer.Refresh();
        }

        public static byte[] Serialize<T>(T? value) => SerializeValue(value, typeof(T));

        public static byte[] Serialize(object? value) => SerializeValue(value, value?.GetType() ?? typeof(object));

        public static void Serialize<T>(Stream stream, T? value)
        {
            using BinaryWriter writer = new(stream, Encoding.UTF8, leaveOpen: true);
            Serialize(writer, value);
        }

        public static void Serialize<T>(BinaryWriter writer, T? value)
        {
            byte[] bytes = Serialize(value);
            writer.Write(bytes);
        }

        public static void WritePayload<T>(BinaryWriter writer, T? value)
            => writer.Write(SerializePayload(value, typeof(T)));

        public static void SerializeToFile<T>(string path, T? value)
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllBytes(path, Serialize(value));
        }

        public static async Task SerializeToFileAsync<T>(string path, T? value, CancellationToken ct = default)
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            await File.WriteAllBytesAsync(path, Serialize(value), ct).ConfigureAwait(false);
        }

        public static T? Deserialize<T>(byte[] bytes) => (T?)Deserialize(bytes, typeof(T));

        public static bool IsLegacyFormat(byte[] bytes) =>
            bytes is { Length: >= 4 } && ReadMagic(bytes) == LegacyMagic;

        public static T? Deserialize<T>(Stream stream) => (T?)Deserialize(ReadRemaining(stream), typeof(T));

        public static T? Deserialize<T>(BinaryReader reader) => (T?)Deserialize(ReadRemaining(reader.BaseStream), typeof(T));

        public static object? Deserialize(byte[] bytes, Type type)
        {
            if (bytes is null || bytes.Length < 4)
                throw new InvalidDataException("Truncated bin file (missing header).");

            uint magic = ReadMagic(bytes);
            if (magic == LegacyMagic)
                return LegacyBinarySerializer.Deserialize(bytes, type);

            if (magic != Magic)
                throw new InvalidDataException($"Invalid bin file (bad magic 0x{magic:X8}).");

            if (bytes.Length < 8)
                throw new InvalidDataException("Truncated bin file (missing version).");

            int version = bytes[4] | (bytes[5] << 8) | (bytes[6] << 16) | (bytes[7] << 24);
            if (version != FormatVersion)
                throw new InvalidDataException($"Unsupported bin version: {version}.");

            ReadOnlyMemory<byte> payload = new(bytes, 8, bytes.Length - 8);
            return DeserializePayload(payload, type);
        }

        public static T? ReadPayload<T>(BinaryReader reader) => 
            (T?)DeserializePayload(new ReadOnlyMemory<byte>(ReadRemaining(reader.BaseStream)), typeof(T));

        public static void ReadPayloadInto<T>(BinaryReader reader, T instance) where T : class
        {
            T? value = ReadPayload<T>(reader);

            if (value is null || ReferenceEquals(value, instance))
                return;

            foreach (PropertyInfo property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length != 0)
                    continue;

                property.SetValue(instance, property.GetValue(value));
            }

            foreach (FieldInfo field in typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (field.IsInitOnly || field.IsLiteral)
                    continue;

                field.SetValue(instance, field.GetValue(value));
            }
        }

        public static T? DeserializeFromFile<T>(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException($"Bin file not found: {path}", path);

            return Deserialize<T>(File.ReadAllBytes(path));
        }

        public static async Task<T?> DeserializeFromFileAsync<T>(string path, CancellationToken ct = default)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException($"Bin file not found: {path}", path);

            byte[] bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            return Deserialize<T>(bytes);
        }

        public static bool TryDeserializeFromFile<T>(string path, out T? value)
        {
            value = default;

            try
            {
                if (!File.Exists(path))
                    return false;

                value = Deserialize<T>(File.ReadAllBytes(path));
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static byte[] SerializeValue(object? value, Type declaredType)
        {
            using MemoryStream memoryStream = new();

            using (BinaryWriter writer = new(memoryStream, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(Magic);
                writer.Write(FormatVersion);
            }

            byte[] payload = SerializePayload(value, declaredType);
            memoryStream.Write(payload, 0, payload.Length);
            return memoryStream.ToArray();
        }

        private static byte[] SerializePayload(object? value, Type declaredType)
        {
            if (value is YamlSchematic schematic)
                return MessagePackSerializer.Serialize(BinaryFormat.ToPacked(schematic), Options);

            if (value is null)
                return new byte[] { 0xC0 };

            Type type = declaredType;

            if (type == typeof(object) || type.IsInterface || type.IsAbstract || !type.IsInstanceOfType(value))
                type = value.GetType();

            return MessagePackSerializer.Serialize(type, value, Options);
        }

        private static object? DeserializePayload(ReadOnlyMemory<byte> payload, Type type)
        {
            if (payload.Length == 0 || (payload.Length == 1 && payload.Span[0] == 0xC0))
                return null;

            if (type == typeof(YamlSchematic))
                return BinaryFormat.FromPacked(MessagePackSerializer.Deserialize<PackedSchematic>(payload, Options));

            return MessagePackSerializer.Deserialize(type, payload, Options);
        }

        private static uint ReadMagic(byte[] bytes) =>
            (uint)(bytes[0] | (bytes[1] << 8) | (bytes[2] << 16) | (bytes[3] << 24));

        private static byte[] ReadRemaining(Stream stream)
        {
            using MemoryStream memoryStream = new();
            stream.CopyTo(memoryStream);
            return memoryStream.ToArray();
        }
    }
}
#endif