using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using NuGet.Versioning;
using ObFramework.Cli.Deployment;

namespace ObFramework.Cli.Commands.Init;

internal sealed class ManagedTestScaffold
{
    internal const string BusinessDirectoryName = "ObFrameworkCore";
    internal const string SettingsFile = "Tests/ObFramework.Managed.props";
    internal const string CoreProject = "Tests/Game.Core/Game.Core.csproj";
    internal const string TestProject = "Tests/Game.Core.Tests/Game.Core.Tests.csproj";
    private const string SettingsLabel = "ObFrameworkManagedTestScaffold";

    private readonly string _root;
    private readonly string _businessDirectory;
    private readonly string _relativeBusinessDirectory;

    public ManagedTestScaffold(string root, string businessDirectory)
    {
        _root = root;
        _businessDirectory = businessDirectory;
        _relativeBusinessDirectory = Path.GetRelativePath(At("Tests"), businessDirectory).Replace('\\', '/');

        if (File.Exists(At(SettingsFile)))
            _ = GetSettings(XDocument.Load(At(SettingsFile)));
        else if (File.Exists(At(CoreProject)) || File.Exists(At(TestProject)))
            throw new InvalidOperationException("An existing .NET project occupies an ObFramework scaffold path under Tests/.");
    }

    public void InstallBusinessSource() => WriteText(Path.Combine(_businessDirectory, "GameApplication.cs"), Application);

    public void InstallTests(InitContext context, string? installedVersion = null)
    {
        var path = At(SettingsFile);
        var document = File.Exists(path)
            ? XDocument.Load(path)
            : new XDocument(new XElement("Project", new XElement("PropertyGroup", new XAttribute("Label", SettingsLabel),
                new XElement("ObFrameworkBusinessSource", _relativeBusinessDirectory))));
        var settings = GetSettings(document);
        var previous = (string?)settings.Element("ObFrameworkPackageVersion");
        var packageVersion = installedVersion ?? (context.HasExplicitPackageVersion ? null : previous) ?? context.PackageVersion;
        if (ReadVersion(packageVersion) is not { } version)
            throw new ArgumentException($"Invalid ObFramework package version '{packageVersion}'.");

        settings.SetElementValue("ObFrameworkPackageVersion", $"[{version}]");
        if (context.Source is { } source)
            settings.SetElementValue("RestoreAdditionalProjectSources", $"$(RestoreAdditionalProjectSources);{source}");
        WriteText(path, document.ToString(), overwrite: true);

        var payload = EmbeddedDeployableFileSource.CreateDefault();
        if (!payload.TryRead("Analyzers/ObFramework.Generator.dll", out var generator))
            throw new InvalidOperationException("The embedded ObFramework source generator was not found.");
        WriteFile(At("Tests/Analyzers/ObFramework.Generator.dll"), generator, overwrite: true);
        WriteText(At(CoreProject), CoreProjectText);
        WriteText(At(TestProject), TestProjectText);
        WriteText(At("Tests/Game.Core.Tests/GameApplicationTests.cs"), StartupTest);

        Console.WriteLine($"Init: engine-independent .NET tests ready. Run dotnet test {TestProject}");
    }

    internal static string? ReadVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (NuGetVersion.TryParse(value, out var version)) return version.ToNormalizedString();
        if (VersionRange.TryParse(value, out var range) && range is { IsMinInclusive: true, IsMaxInclusive: true } &&
            range.MinVersion is { } exact && exact == range.MaxVersion) return exact.ToNormalizedString();
        return null;
    }

    internal static string? ReadRestoredRuntimeVersion(string projectPath)
    {
        var assets = Path.Combine(Path.GetDirectoryName(projectPath)!, "obj", "project.assets.json");
        if (!File.Exists(assets)) return null;

        using var document = JsonDocument.Parse(File.ReadAllText(assets));
        if (!document.RootElement.TryGetProperty("libraries", out var libraries)) return null;
        const string prefix = "ObFramework/";
        foreach (var library in libraries.EnumerateObject())
            if (library.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                library.Value.GetProperty("type").GetString() == "package")
                return ReadVersion(library.Name[prefix.Length..]);
        return null;
    }

    internal static void WriteText(string path, string text, bool overwrite = false) =>
        WriteFile(path, Encoding.UTF8.GetBytes(text.TrimEnd() + Environment.NewLine), overwrite);

    private static void WriteFile(string path, byte[] bytes, bool overwrite)
    {
        if (File.Exists(path) && (!overwrite || File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))) return;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite);
        }
        catch (IOException) when (!overwrite && File.Exists(path)) { }
        finally { File.Delete(temporary); }
    }

    private string At(string path) => Path.Combine(_root, path);

    private XElement GetSettings(XDocument document)
    {
        var settings = document.Root?.Elements("PropertyGroup")
            .FirstOrDefault(group => (string?)group.Attribute("Label") == SettingsLabel);
        if (settings == null || (string?)settings.Element("ObFrameworkBusinessSource") != _relativeBusinessDirectory)
            throw new InvalidOperationException($"'{At(SettingsFile)}' does not belong to the scaffold for '{_businessDirectory}'.");
        return settings;
    }

    private const string CoreProjectText = """
        <Project Sdk="Microsoft.NET.Sdk">
          <Import Project="../ObFramework.Managed.props" />
          <PropertyGroup>
            <TargetFramework>net8.0</TargetFramework>
            <LangVersion>12.0</LangVersion>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
            <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
            <BusinessDirectory>$([MSBuild]::NormalizePath('$(MSBuildThisFileDirectory)', '..', '$(ObFrameworkBusinessSource)'))</BusinessDirectory>
          </PropertyGroup>
          <ItemGroup>
            <Compile Include="$(BusinessDirectory)/**/*.cs" Link="%(RecursiveDir)%(Filename)%(Extension)" />
            <PackageReference Include="ObFramework" Version="$(ObFrameworkPackageVersion)" />
            <Analyzer Include="../Analyzers/ObFramework.Generator.dll" />
          </ItemGroup>
        </Project>
        """;

    private const string TestProjectText = """
        <Project Sdk="Microsoft.NET.Sdk">
          <Import Project="../ObFramework.Managed.props" />
          <PropertyGroup>
            <TargetFramework>net8.0</TargetFramework>
            <LangVersion>12.0</LangVersion>
            <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
            <IsTestProject>true</IsTestProject>
            <IsPackable>false</IsPackable>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.11.0" />
            <PackageReference Include="NUnit" Version="5.0.0" />
            <PackageReference Include="NUnit3TestAdapter" Version="6.3.1" PrivateAssets="all" />
            <ProjectReference Include="../Game.Core/Game.Core.csproj" />
          </ItemGroup>
        </Project>
        """;

    private const string Application = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using ObFramework.Core;
        using ObFramework.Core.Plugins;

        namespace ObFrameworkGame
        {
            public sealed class GameApplication : PluginApplication
            {
                private readonly IPlugin[] _plugins;

                public GameApplication() : this(Array.Empty<IPlugin>()) { }

                public GameApplication(IPlugin[] plugins)
                {
                    _plugins = plugins ?? throw new ArgumentNullException(nameof(plugins));
                }

                protected override IPlugin[] CreatePlugins() => _plugins;

                protected override IArchitecture CreateArchitecture(IPluginContext plugins)
                {
                    GameArchitecture.InitInterface(plugins);
                    return GameArchitecture.Interface;
                }

                protected override Task EnterGameAsync(CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    return Task.CompletedTask;
                }
            }

            public sealed class GameArchitecture : AArchitecture<GameArchitecture>
            {
                protected override void Init() { }
            }
        }
        """;

    private const string StartupTest = """
        using System.Threading.Tasks;
        using NUnit.Framework;
        using ObFrameworkGame;

        namespace Game.Tests;

        public class GameApplicationTests
        {
            [Test]
            public async Task StartsAndStopsBusinessArchitecture()
            {
                var application = new GameApplication();
                await application.StartAsync();
                var architecture = (GameArchitecture)application.Architecture;
                try
                {
                    Assert.That(architecture.Initialized, Is.True);
                }
                finally
                {
                    await application.StopAsync();
                }

                Assert.That(architecture.Initialized, Is.False);
            }
        }
        """;
}
