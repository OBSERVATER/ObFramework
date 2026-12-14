using System.Text;
using System.Xml.Linq;
using ObFramework.Core;
using ObFramework.Utility.Enums;

namespace ObFramework.Cli.Commands.Plugin;

public sealed record MissingMsBuildImport(string CsprojPath, string ImportElementXml);

public static class PluginMsBuildIntegrator
{
    public const string PropsFileName = "ObFramework.Plugins.g.props";

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// 供 Godot / UnrealSharp 的初始化步骤调用：定位项目主 .csproj 并幂等注入一次条件 Import。
    /// 返回本次实际写入修改的 .csproj 路径列表。
    /// </summary>
    public static IReadOnlyList<string> EnsureProjectImports(string projectRoot, EEngineKind engine)
    {
        if (engine is not (EEngineKind.Godot or EEngineKind.UnrealSharp))
            return Array.Empty<string>();

        string propsPath = Path.Combine(projectRoot, ".obf", PropsFileName);
        var modified = new List<string>();

        foreach (string csprojPath in FindHostCsprojPaths(projectRoot, engine))
        {
            if (EnsureImport(csprojPath, propsPath))
                modified.Add(csprojPath);
        }

        return modified;
    }

    /// <summary>
    /// 幂等向单个 .csproj 注入条件 Import。已存在时直接返回 false 且不写文件。
    /// </summary>
    public static bool EnsureImport(string csprojPath, string propsPath)
    {
        string raw = File.ReadAllText(csprojPath);
        var doc = XDocument.Parse(raw, LoadOptions.PreserveWhitespace);
        var projectNode = doc.Root
            ?? throw new FormatException($"Invalid .csproj file (missing root element): {csprojPath}");

        if (HasPropsImport(projectNode))
            return false;

        string relPropsPath = GetRelativePropsPath(csprojPath, propsPath);
        string newLine = raw.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        XNamespace ns = projectNode.Name.Namespace;

        var importElement = new XElement(
            ns + "Import",
            new XAttribute("Project", relPropsPath),
            new XAttribute("Condition", $"Exists('{relPropsPath}')"));

        // 保持与原有 .csproj 一致的换行与缩进，插在 </Project> 之前
        if (projectNode.LastNode is XText trailingWs && string.IsNullOrWhiteSpace(trailingWs.Value))
        {
            trailingWs.AddBeforeSelf(new XText($"{newLine}  "), importElement);
        }
        else
        {
            projectNode.Add(new XText($"{newLine}  "), importElement, new XText(newLine));
        }

        File.WriteAllText(csprojPath, doc.ToString(SaveOptions.DisableFormatting), Utf8NoBom);
        return true;
    }

    /// <summary>
    /// 供插件命令在生成产物后只读检查：找出尚未导入 ObFramework.Plugins.g.props 的宿主 .csproj。
    /// </summary>
    public static IReadOnlyList<MissingMsBuildImport> FindMissingImports(PluginContext ctx)
    {
        if (ctx.Engine is not (EEngineKind.Godot or EEngineKind.UnrealSharp))
            return Array.Empty<MissingMsBuildImport>();

        var missing = new List<MissingMsBuildImport>();
        foreach (string csprojPath in FindHostCsprojPaths(ctx.ProjectRoot, ctx.Engine))
        {
            var doc = XDocument.Load(csprojPath, LoadOptions.None);
            if (doc.Root == null || HasPropsImport(doc.Root))
                continue;

            string relPath = GetRelativePropsPath(csprojPath, ctx.MsBuildPropsPath);
            string snippet = $"<Import Project=\"{relPath}\" Condition=\"Exists('{relPath}')\" />";
            missing.Add(new MissingMsBuildImport(csprojPath, snippet));
        }

        return missing;
    }

    public static IReadOnlyList<string> FindHostCsprojPaths(string projectRoot, EEngineKind engine)
    {
        if (!Directory.Exists(projectRoot))
            return [];

        return engine switch
        {
            EEngineKind.Godot => Directory
                .EnumerateFiles(projectRoot, "*.csproj", SearchOption.TopDirectoryOnly)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList(),

            EEngineKind.UnrealSharp => FindUnrealScriptCsprojs(Path.Combine(projectRoot, "Script")),

            _ => Array.Empty<string>()
        };
    }

    private static IReadOnlyList<string> FindUnrealScriptCsprojs(string scriptDir)
    {
        if (!Directory.Exists(scriptDir))
            return Array.Empty<string>();

        var results = new List<string>();
        foreach (string path in Directory.EnumerateFiles(scriptDir, "*.csproj", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(scriptDir, path);
            string[] segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            // 跳过 bin/obj/ObFramework 自身及外置插件子目录里的临时工程文件
            if (segments.Any(s =>
                    s.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                    s.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                    s.Equals("ObFramework", StringComparison.OrdinalIgnoreCase) ||
                    s.StartsWith('.')))
            {
                continue;
            }

            results.Add(path);
        }

        results.Sort(StringComparer.OrdinalIgnoreCase);
        return results;
    }

    private static bool HasPropsImport(XElement projectNode)
    {
        foreach (var element in projectNode.Elements())
        {
            if (!element.Name.LocalName.Equals("Import", StringComparison.OrdinalIgnoreCase))
                continue;

            string? projectAttr = element.Attribute("Project")?.Value;
            if (string.IsNullOrWhiteSpace(projectAttr))
                continue;

            string normalized = projectAttr.Replace('\\', '/').Trim();
            if (normalized.Equals(PropsFileName, StringComparison.OrdinalIgnoreCase) ||
                normalized.EndsWith("/" + PropsFileName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetRelativePropsPath(string csprojPath, string propsPath)
    {
        string csprojDir = Path.GetDirectoryName(Path.GetFullPath(csprojPath))
            ?? throw new InvalidOperationException($"Cannot resolve directory for: {csprojPath}");

        return Path.GetRelativePath(csprojDir, Path.GetFullPath(propsPath)).Replace('\\', '/');
    }
}