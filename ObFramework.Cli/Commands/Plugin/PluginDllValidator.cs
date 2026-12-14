using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using ObFramework.Core.Plugins.Ini;
using ObFramework.Utility.Enums;

namespace ObFramework.Cli.Commands.Plugin;

public static class PluginDllValidator
{
    public static void ValidateInDirectory(string pluginDir, PluginManifest manifest)
    {
        if (manifest.PayloadType != EPayloadType.DLL)
            return;

        string fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pluginDir));
        string dllPath = Path.GetFullPath(Path.Combine(fullRoot, manifest.Assembly));
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        if (!dllPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, cmp))
            throw new FormatException($"Assembly path '{manifest.Assembly}' declared by '{manifest.Id}' escapes plugin directory.");

        Validate(dllPath, manifest.EntryType, manifest.Id);
    }
    public static void Validate(string dllPath, string expectedEntryType, string pluginId)
    {
        if (!File.Exists(dllPath))
            throw new FileNotFoundException($"DLL payload for plugin '{pluginId}' not found: '{dllPath}'.", dllPath);

        if (!dllPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            throw new FormatException($"DLL payload for plugin '{pluginId}' must have a .dll extension: '{dllPath}'.");

        try
        {
            using var stream = File.OpenRead(dllPath);
            using var peReader = new PEReader(stream);

            if (!peReader.HasMetadata)
                throw new FormatException($"File '{dllPath}' declared by plugin '{pluginId}' is not a valid managed .NET assembly.");

            var reader = peReader.GetMetadataReader();
            if (!ContainsType(reader, expectedEntryType.Trim()))
            {
                throw new FormatException($"EntryType '{expectedEntryType}' declared by plugin '{pluginId}' was not found in '{Path.GetFileName(dllPath)}'.");
            }
        }
        catch (BadImageFormatException error)
        {
            // A native or truncated file must fail the plugin pipeline with the plugin id and path,
            // not escape as a raw reflection exception.
            throw new FormatException(
                $"File '{dllPath}' declared by plugin '{pluginId}' is not a valid managed .NET assembly.", error);
        }
    }

    private static bool ContainsType(MetadataReader reader, string expectedFullName)
    {
        foreach (var handle in reader.TypeDefinitions)
        {
            var def = reader.GetTypeDefinition(handle);
            string fullName = GetFullTypeName(reader, def);
            if (string.Equals(fullName, expectedFullName, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static string GetFullTypeName(MetadataReader reader, TypeDefinition def)
    {
        string name = reader.GetString(def.Name);
        if (def.IsNested)
        {
            var declaring = reader.GetTypeDefinition(def.GetDeclaringType());
            return $"{GetFullTypeName(reader, declaring)}.{name}";
        }

        string ns = reader.GetString(def.Namespace);
        return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
    }
}