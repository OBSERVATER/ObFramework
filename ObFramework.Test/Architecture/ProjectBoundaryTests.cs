using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ObFramework.Test.Boundaries;

[TestFixture]
public sealed class ProjectBoundaryTests
{
    internal static readonly string Root = FindRoot();

    private static string FindRoot([CallerFilePath] string source = "")
    {
        foreach (var start in new[] { Path.GetDirectoryName(source), Directory.GetCurrentDirectory(),
                     TestContext.CurrentContext.TestDirectory })
        for (var dir = new DirectoryInfo(start!); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "ObFramework.All.sln")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Run the architecture tests from a source checkout.");
    }

    private static readonly string[] Engines = { "Unity", "Godot", "UnrealSharp" };
    private static readonly Dictionary<string, string> Packages = new()
    {
        ["ObFramework"] = "ObFramework",
        ["ObFramework.Plugins.Core"] = "ObFramework.Plugins.Core",
        ["ObFramework.Plugins.Unity"] = "ObFramework.Unity",
        ["ObFramework.Plugins.Godot"] = "ObFramework.Godot",
        ["ObFramework.Plugins.UnrealSharp"] = "ObFramework.UnrealSharp",
        ["ObFramework.Cli"] = "ObFramework.Cli"
    };

    // Include projects outside the solutions too, without traversing documentation or editor submodules.
    private static IEnumerable<string> SourceFiles(string directory, string pattern)
    {
        foreach (var file in Directory.EnumerateFiles(directory, pattern))
            yield return file;
        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (Path.GetFileName(child) is "bin" or "obj" or "artifacts" or "TestResults" ||
                Path.GetFileName(child).StartsWith('.') ||
                directory == Root && Path.GetFileName(child) is "Docs" or "Packages" or "examples")
                continue;
            foreach (var file in SourceFiles(child, pattern))
                yield return file;
        }
    }

    internal static IEnumerable<string> Sources(string folder) => SourceFiles(Path.Combine(Root, folder), "*.cs");

    private static IEnumerable<string> Projects()
    {
        var solutionProjects = Directory.EnumerateFiles(Root, "*.sln").SelectMany(File.ReadLines)
            .Where(line => line.StartsWith("Project(", StringComparison.Ordinal))
            .Select(line => line.Split('"')[5].Replace('\\', '/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var project in SourceFiles(Root, "*.csproj"))
        {
            var relative = Path.GetRelativePath(Root, project).Replace('\\', '/');
            if (solutionProjects.Contains(relative) || relative.Split('/')[0] is "Framework" or "Plugins" ||
                relative.StartsWith("ObFramework.", StringComparison.Ordinal) || !relative.Contains('/'))
                yield return project;
        }
    }

    [Test]
    public void IntegratedTypesBelongToTheirOwningAssemblies()
    {
        var runtime = typeof(ObFramework.Core.IArchitecture).Assembly;
        var plugins = typeof(ObFramework.Plugins.Save.SavePlugin).Assembly;
        Assert.That(typeof(ObFramework.Plugins.Config.IConfig).Assembly, Is.SameAs(plugins));
        Assert.That(typeof(ObFramework.Plugins.Save.FileSaveStore).Assembly, Is.SameAs(plugins));
        Assert.That(typeof(ObFramework.Plugins.Random.SystemRandomSource).Assembly, Is.SameAs(plugins));
        Assert.That(typeof(ObFramework.Core.Random.IRandomSource).Assembly, Is.SameAs(runtime));
        Assert.That(typeof(ObFramework.Core.ViewBinding.BindViewAttribute).Assembly, Is.SameAs(runtime));
        Assert.That(typeof(ObFramework.Utility.Pooling.IObjectPool<>).Assembly, Is.SameAs(runtime));
        Assert.That(runtime.GetExportedTypes().Select(t => t.Namespace), Has.None.StartsWith("ObFramework.Integrated."));
    }

    [Test]
    public void OnlyReleaseProjectsOptInToPacking()
    {
        var actual = new Dictionary<string, string>();
        var defaults = XDocument.Load(Path.Combine(Root, "Directory.Build.props"));
        Assert.That(defaults.Descendants("IsPackable").Single().Value, Is.EqualTo("false").IgnoreCase);
        foreach (var file in Projects())
        {
            var project = XDocument.Load(file);
            if (project.Descendants("IsPackable").Any(x => bool.Parse(x.Value)))
                actual.Add(Path.GetFileNameWithoutExtension(file),
                    project.Descendants("PackageId").SingleOrDefault()?.Value ?? Path.GetFileNameWithoutExtension(file));
        }
        Assert.That(actual, Is.EquivalentTo(Packages));
    }

    [Test]
    public void BuildInputsStayWithinTheirLayerAndDoNotRequireEditorSources()
    {
        var projects = Projects().ToDictionary(
            file => Path.GetDirectoryName(file)!, file => Path.GetFileNameWithoutExtension(file),
            StringComparer.OrdinalIgnoreCase);
        foreach (var (directory, owner) in projects)
        {
            if (owner != "ObFramework" && !owner.StartsWith("ObFramework.")) continue;
            var file = Path.Combine(directory, owner + ".csproj");
            // Read declarations, including conditional targets, without loading native engine SDKs.
            var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["MSBuildProjectDirectory"] = directory,
                ["SolutionDir"] = Root + "/"
            };
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Inspect(string document)
            {
                if (!File.Exists(document) || !visited.Add(document)) return;
                string Expand(string value) => Regex.Replace(value, @"\$\(([\w.]+)\)", m =>
                    m.Groups[1].Value == "MSBuildThisFileDirectory" ? Path.GetDirectoryName(document) + "/" :
                    properties.GetValueOrDefault(m.Groups[1].Value, m.Value)).Replace('\\', '/');
                foreach (var node in XDocument.Load(document).Descendants())
                {
                    if (node.Parent?.Name.LocalName == "PropertyGroup" && !node.HasElements)
                        properties[node.Name.LocalName] = Expand(node.Value);
                    // Inspect the physical Include even when the virtual Link has a local-looking name.
                    var inputs = node.Attributes().Where(a => a.Name.LocalName is
                            "Include" or "Link" or "Project" or "Projects" or "SourceFiles" or "HintPath")
                        .Select(a => a.Value);
                    if (node.Name.LocalName is "HintPath" or "Link")
                        inputs = inputs.Append(node.Value);
                    foreach (var input in inputs.SelectMany(x => Expand(x).Split(';', StringSplitOptions.TrimEntries)))
                    {
                        if (node.Name.LocalName is "PackageReference" or "Reference")
                            CheckName(owner, input.Split(',')[0], document);
                        if (input.StartsWith("@(") || input.StartsWith("$(") || input.Length == 0)
                            continue;
                        var path = Path.GetFullPath(input.Split('*')[0], node.Name.LocalName == "Import"
                            ? Path.GetDirectoryName(document)! : directory);
                        if (node.Name.LocalName == "Import") Inspect(path);
                        var relative = Path.GetRelativePath(Root, path).Replace('\\', '/');
                        Assert.That(relative.Split('/')[0], Is.Not.EqualTo("Packages").IgnoreCase,
                            $"{owner} requires editor submodule input {input}");
                        for (var parent = path; parent != null; parent = Path.GetDirectoryName(parent))
                        {
                            if (!projects.TryGetValue(parent, out var dependency)) continue;
                            if (dependency != owner)
                                CheckName(owner, dependency, $"{document} ({input})");
                            break;
                        }
                    }
                }
            }

            Inspect(Path.Combine(Root, "Directory.Build.props"));
            Inspect(Path.Combine(directory, "Directory.Build.props"));
            Inspect(file);
            Inspect(Path.Combine(directory, "Directory.Build.targets"));
            Inspect(Path.Combine(Root, "Directory.Build.targets"));
        }
    }

    [Test]
    public void RuntimeImportsRespectPluginAndEngineBoundaries()
    {
        foreach (var project in Projects())
        {
            var owner = Path.GetFileNameWithoutExtension(project);
            if (owner != "ObFramework" && !owner.StartsWith("ObFramework.Adapter.") && !owner.StartsWith("ObFramework.Plugins."))
                continue;
            foreach (var file in Sources(Path.GetDirectoryName(project)!))
            {
                var unit = SyntaxFactory.ParseCompilationUnit(File.ReadAllText(file));
                foreach (var directive in unit.DescendantNodes().OfType<UsingDirectiveSyntax>())
                    if (directive.Name != null)
                        CheckName(owner, directive.Name.ToString().Replace("global::", ""), file);
            }
        }
    }

    [TestCase("ObFramework")]
    [TestCase("ObFramework.Plugins.Core")]
    [TestCase("ObFramework.Generator")]
    [TestCase("ObFramework.Generator.Unity")]
    [TestCase("ObFramework.Generator.Godot")]
    [TestCase("ObFramework.Generator.UnrealSharp")]
    public void CompiledReferencesRespectBoundaries(string owner)
    {
        foreach (var reference in Assembly.Load(new AssemblyName(owner)).GetReferencedAssemblies())
            CheckName(owner, reference.Name!, owner + ".dll");
    }

    private static void CheckName(string owner, string name, string source)
    {
        if (owner is "ObFramework.Cli" or "ObFramework.Test") return;
        bool Matches(string prefix) => name.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase);
        var error = $"{owner} depends on {name} in {source}";
        if (!owner.StartsWith("ObFramework.Plugins.") &&
            (Matches("ObFramework.Plugins") || Engines.Any(engine => Matches("ObFramework." + engine))))
            Assert.Fail(error);
        if (Matches("ObFramework.Adapter") &&
            !Engines.Any(engine => owner == "ObFramework.Plugins." + engine || owner == "ObFramework.Adapter." + engine))
            Assert.Fail(error);
        foreach (var engine in Engines)
        {
            if (owner.EndsWith("." + engine, StringComparison.Ordinal)) continue;
            if (Matches($"ObFramework.Adapter.{engine}") || Matches($"ObFramework.Plugins.{engine}") ||
                Matches($"ObFramework.Generator.{engine}") || Matches($"ObFramework.{engine}") ||
                engine == "Godot" && (Matches("Godot") || Matches("GodotSharp")) ||
                engine == "Unity" && (Matches("UnityEngine") || Matches("UnityEditor") || Matches("TMPro")) ||
                engine == "UnrealSharp" && Matches("UnrealSharp"))
                Assert.Fail(error);
        }
    }
}
