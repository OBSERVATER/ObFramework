using System.IO.Compression;
using ObFramework.Core;
using ObFramework.Core.Plugins.Ini;
using ObFramework.Utility.Enums;

namespace ObFramework.Cli.Commands.Plugin;

public static class PluginInstaller
{
    public static PluginManifest Add(PluginContext ctx, string sourcePath, bool installDisabled = false)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("Source path is required.", nameof(sourcePath));

        string fullSource = Path.GetFullPath(sourcePath);
        string? tempExtractDir = null;

        try
        {
            string pluginSourceDir = ResolveSourceDirectory(fullSource, out tempExtractDir);
            string manifestPath = Path.Combine(pluginSourceDir, PluginCatalog.ManifestFileName);
            if (!File.Exists(manifestPath))
                throw new FileNotFoundException($"'{PluginCatalog.ManifestFileName}' not found in '{pluginSourceDir}'.", manifestPath);

            var manifest = PluginCatalog.ParseManifest(File.ReadAllText(manifestPath), manifestPath);
            ValidateInstallPreconditions(ctx, manifest, pluginSourceDir, installDisabled);

            string destRoot = installDisabled ? ctx.DisabledPluginsDir : ctx.ActivePluginsDir;
            string destDir = Path.Combine(destRoot, manifest.Id);

            if (IsSameOrChildPath(destDir, pluginSourceDir))
                throw new InvalidOperationException("Cannot install a plugin from inside its own target directory.");
            if (Directory.Exists(destDir))
                throw new IOException($"Target plugin directory already exists: {destDir}");

            Directory.CreateDirectory(destRoot);
            try
            {
                CopyDirectory(pluginSourceDir, destDir);
                // 校验整图并重新生成 plugins.ini 与 GeneratedPluginRegistry.g.cs
                var updatedItems = PluginCatalog.Scan(ctx, includeIncompatible: false);
                var orderedEnabled = PluginGraph.SortEnabled(updatedItems);
                PluginGenerator.GenerateAll(ctx, updatedItems, orderedEnabled);
            }
            catch
            {
                TryDeleteDirectoryWithMeta(destDir, ctx.Engine == EEngineKind.Unity);
                throw;
            }

            return manifest;
        }
        finally
        {
            if (tempExtractDir != null && Directory.Exists(tempExtractDir))
                Directory.Delete(tempExtractDir, recursive: true);
        }
    }

    public static void Remove(PluginContext ctx, string pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            throw new ArgumentException("Plugin id is required.", nameof(pluginId));

        // 扫描全部插件（含不兼容项），允许清理误放入目录的外置插件
        var allItems = PluginCatalog.Scan(ctx, includeIncompatible: true);
        var matches = allItems.Where(x =>
            string.Equals(x.Manifest.Id, pluginId, StringComparison.OrdinalIgnoreCase)).ToList();
        var target = matches.SingleOrDefault(x => x.IsCompatible);
        if (target == null)
        {
            var external = matches.Where(x => !x.IsBuiltin).ToList();
            if (external.Count > 1)
                throw new InvalidOperationException($"Multiple incompatible external plugins match '{pluginId}'. Removal is ambiguous.");
            target = external.SingleOrDefault() ?? matches.FirstOrDefault();
        }

        if (target == null)
            throw new InvalidOperationException($"Plugin '{pluginId}' not found.");

        if (target.IsCompatible && target.Manifest.Required != PluginRequirement.Optional)
            throw new InvalidOperationException($"Cannot remove '{target.Manifest.Id}': it is required ({target.Manifest.Required}).");

        if (target.IsBuiltin)
            throw new InvalidOperationException(
                $"Cannot remove built-in plugin '{target.Manifest.Id}'. Use 'ob plugin disable {target.Manifest.Id}' instead.");

        if (target.IsCompatible && target.IsEnabled)
        {
            var compatibleItems = allItems.Where(x => x.IsCompatible).ToList();
            var dependents = PluginGraph.FindEnabledDependents(compatibleItems, target.Manifest.Id);
            if (dependents.Count > 0)
                throw new InvalidOperationException(
                    $"Cannot remove '{target.Manifest.Id}': required by enabled plugins [{string.Join(", ", dependents)}].");
        }

        string targetDir = target.DirectoryPath
            ?? throw new InvalidOperationException($"External plugin '{target.Manifest.Id}' has no directory path.");

        var remaining = allItems.Where(x => x.IsCompatible && x != target).ToList();
        var orderedEnabled = PluginGraph.SortEnabled(remaining);
        PluginConfig.ValidateExisting(ctx, remaining);
        TryDeleteDirectoryWithMeta(targetDir, syncUnityMeta: ctx.Engine == EEngineKind.Unity);

        PluginGenerator.GenerateAll(ctx, remaining, orderedEnabled);
    }

    private static string ResolveSourceDirectory(string fullSource, out string? tempExtractDir)
    {
        tempExtractDir = null;

        if (Directory.Exists(fullSource))
            return fullSource;

        if (File.Exists(fullSource) && fullSource.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            tempExtractDir = Path.Combine(Path.GetTempPath(), "obf-plugin-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempExtractDir);
            ZipFile.ExtractToDirectory(fullSource, tempExtractDir);

            if (File.Exists(Path.Combine(tempExtractDir, PluginCatalog.ManifestFileName)))
                return tempExtractDir;

            // 兼容常见打包结构：zip 顶层包了一层同名目录
            var topDirs = Directory.GetDirectories(tempExtractDir);
            var topFiles = Directory.GetFiles(tempExtractDir);
            if (topFiles.Length == 0 && topDirs.Length == 1 &&
                File.Exists(Path.Combine(topDirs[0], PluginCatalog.ManifestFileName)))
            {
                return topDirs[0];
            }

            return tempExtractDir;
        }

        throw new FileNotFoundException($"Plugin source must be an existing directory or .zip file: {fullSource}");
    }

    private static void ValidateInstallPreconditions(
        PluginContext ctx,
        PluginManifest manifest,
        string sourceDir,
        bool installDisabled)
    {
        ValidateSafePluginId(manifest.Id);
        if (installDisabled && manifest.Required != PluginRequirement.Optional)
            throw new InvalidOperationException($"Cannot install required plugin '{manifest.Id}' disabled ({manifest.Required}).");

        if (!PluginCatalog.IsCompatible(manifest, ctx.Engine))
            throw new InvalidOperationException($"Plugin '{manifest.Id}' targets '{manifest.Engine}', which is incompatible with current project engine '{ctx.Engine}'.");

        var existingAll = PluginCatalog.Scan(ctx, includeIncompatible: true);
        if (existingAll.Any(x => x.IsCompatible && string.Equals(x.Manifest.Id, manifest.Id, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Plugin '{manifest.Id}' already exists. Remove it first before reinstalling.");

        PluginDllValidator.ValidateInDirectory(sourceDir, manifest);

        if (!installDisabled)
        {
            var enabledIds = existingAll
                .Where(x => x is { IsCompatible: true, IsEnabled: true })
                .Select(x => x.Manifest.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var missingDeps = manifest.Dependencies
                .Select(d => d.Trim())
                .Where(d => !string.IsNullOrEmpty(d) && !enabledIds.Contains(d))
                .ToList();

            if (missingDeps.Count > 0)
                throw new InvalidOperationException($"Cannot install '{manifest.Id}' as enabled: missing or disabled dependencies [{string.Join(", ", missingDeps)}]. Install/enable dependencies first, or pass --disabled.");
        }
    }

    private static void ValidateSafePluginId(string id)
    {
        if (id.Contains("..", StringComparison.Ordinal) ||
            id.Any(c => !(char.IsLetterOrDigit(c) || c is '.' or '_' or '-')))
        {
            throw new FormatException($"Plugin id '{id}' contains invalid characters. Allowed: letters, digits, '.', '_', '-'.");
        }
    }

    internal static void CopyDirectory(string sourceDir, string destDir)
    {
        if (File.GetAttributes(sourceDir).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException($"Cannot copy linked plugin directory '{sourceDir}'.");
        Directory.CreateDirectory(destDir);

        foreach (string file in Directory.EnumerateFiles(sourceDir))
        {
            string name = Path.GetFileName(file);
            if (name.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase))
                continue;

            if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"Cannot copy linked plugin file '{file}'.");
            File.Copy(file, Path.Combine(destDir, name), overwrite: false);
        }

        foreach (string subDir in Directory.EnumerateDirectories(sourceDir))
        {
            string name = Path.GetFileName(subDir);
            if (name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                continue;

            CopyDirectory(subDir, Path.Combine(destDir, name));
        }
    }

    private static void TryDeleteDirectoryWithMeta(string dirPath, bool syncUnityMeta)
    {
        string trimmed = Path.TrimEndingDirectorySeparator(dirPath);
        if (Directory.Exists(trimmed))
            Directory.Delete(trimmed, recursive: true);

        if (syncUnityMeta)
        {
            string metaPath = $"{trimmed}.meta";
            if (File.Exists(metaPath))
                File.Delete(metaPath);
        }
    }

    internal static bool IsSameOrChildPath(string candidatePath, string baseDir)
    {
        string normalizedCandidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidatePath));
        string normalizedBase = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDir));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        return normalizedCandidate.Equals(normalizedBase, comparison) ||
               normalizedCandidate.StartsWith(normalizedBase + Path.DirectorySeparatorChar, comparison);
    }
}
