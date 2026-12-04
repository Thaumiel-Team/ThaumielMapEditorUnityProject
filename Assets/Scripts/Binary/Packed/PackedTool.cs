#if UNITY_EDITOR
#nullable enable

using System.Collections.Generic;
using MessagePack;

namespace Assets.Scripts.Binary
{
    [MessagePackObject]
    public sealed class PackedTool
    {
        [Key(0)]
        public string ToolName { get; set; } = string.Empty;

        [Key(1)]
        public Dictionary<string, object?> Properties { get; set; } = new();
    }
}
#endif