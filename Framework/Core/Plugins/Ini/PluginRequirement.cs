using System;
using Newtonsoft.Json;

namespace ObFramework.Core.Plugins.Ini
{
    /// <summary>The installation requirement declared by a plugin manifest.</summary>
    [JsonConverter(typeof(PluginRequirementConverter))]
    public readonly struct PluginRequirement : IEquatable<PluginRequirement>
    {
        private enum Level : byte { Optional, Editor, Runtime }
        private readonly Level _level;

        private PluginRequirement(Level level) => _level = level;

        /// <summary>May be enabled or disabled for either build purpose.</summary>
        public static PluginRequirement Optional => default;
        /// <summary>Required during development and excluded from distribution.</summary>
        public static PluginRequirement Editor => new PluginRequirement(Level.Editor);
        /// <summary>Required during both development and distribution.</summary>
        public static PluginRequirement Runtime => new PluginRequirement(Level.Runtime);

        // Preserve source compatibility with manifests created before build purposes existed.
        public static implicit operator PluginRequirement(bool required) => required ? Runtime : Optional;

        /// <summary>Legacy development-only check. Distribution must explicitly exclude Editor.</summary>
        public static implicit operator bool(PluginRequirement requirement) => requirement != Optional;

        public bool Equals(PluginRequirement other) => _level == other._level;
        public override bool Equals(object? obj) => obj is PluginRequirement other && Equals(other);
        public override int GetHashCode() => (int)_level;
        public override string ToString() => _level.ToString();
        public static bool operator ==(PluginRequirement left, PluginRequirement right) => left.Equals(right);
        public static bool operator !=(PluginRequirement left, PluginRequirement right) => !left.Equals(right);
        // A legacy comparison against true must agree with the boolean conversion for Editor.
        public static bool operator ==(PluginRequirement left, bool right) => (bool)left == right;
        public static bool operator !=(PluginRequirement left, bool right) => (bool)left != right;
        public static bool operator ==(bool left, PluginRequirement right) => left == (bool)right;
        public static bool operator !=(bool left, PluginRequirement right) => left != (bool)right;
    }

    internal sealed class PluginRequirementConverter : JsonConverter<PluginRequirement>
    {
        public override PluginRequirement ReadJson(JsonReader reader, Type objectType,
            PluginRequirement existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Boolean)
                return (bool)reader.Value!;
            if (reader.TokenType == JsonToken.String)
            {
                switch (reader.Value)
                {
                    case nameof(PluginRequirement.Optional): return PluginRequirement.Optional;
                    case nameof(PluginRequirement.Editor): return PluginRequirement.Editor;
                    case nameof(PluginRequirement.Runtime): return PluginRequirement.Runtime;
                }
            }

            throw new JsonSerializationException(
                $"Invalid Required value '{reader.Value ?? reader.TokenType}' at '{reader.Path}'. Expected Optional, Editor, Runtime or a legacy boolean.");
        }

        public override void WriteJson(JsonWriter writer, PluginRequirement value, JsonSerializer serializer)
            => writer.WriteValue(value.ToString());
    }
}
