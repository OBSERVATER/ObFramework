using System.Diagnostics;

namespace ObFramework.Test.Generator;

[TestFixture]
public sealed class AnalyzerConsumerTest
{
    [TestCase("Unity")]
    [TestCase("Godot")]
    [TestCase("UnrealSharp")]
    public async Task CoreAndEngineAnalyzersLoadFromAnIsolatedSdkProject(string engine)
    {
        var project = Directory.CreateTempSubdirectory("ObfAnalyzer-");
        try
        {
            // Supply only the two analyzer assets and runtime references a consumer sees.
            foreach (var file in new[] { "ObFramework.dll", "ObFramework.Plugins.Core.dll",
                         "ObFramework.Generator.dll", $"ObFramework.Generator.{engine}.dll" })
                File.Copy(Path.Combine(TestContext.CurrentContext.TestDirectory, file), Path.Combine(project.FullName, file));

            void Write(string file, string content) => File.WriteAllText(Path.Combine(project.FullName, file), content);
            Write("Consumer.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net8.0</TargetFramework>
                    <LangVersion>9</LangVersion>
                    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
                    <CompilerGeneratedFilesOutputPath>obj/generated</CompilerGeneratedFilesOutputPath>
                    <WarningsAsErrors>CS8032;CS8784;CS8785;CS9057</WarningsAsErrors>
                    <NuGetAudit>false</NuGetAudit>
                  </PropertyGroup>
                  <ItemGroup>
                    <Reference Include="ObFramework.dll" />
                    <Reference Include="ObFramework.Plugins.Core.dll" />
                    <Analyzer Include="ObFramework.Generator*.dll" />
                  </ItemGroup>
                </Project>
                """);
            if (engine == "Unity")
            {
                Write("Unity.cs", UnityBindingTestHarness.SurfaceSource);
                Write("Shop.cs", UnityBindingGeneratorTest.BehaviorSource);
            }
            else
                Write("Shop.cs", NativeControlBindingTest.WindowSource(engine));

            var start = new ProcessStartInfo("dotnet", "build --nologo -v:q -p:UseSharedCompilation=false")
            {
                WorkingDirectory = project.FullName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            using var build = Process.Start(start)!;
            var output = build.StandardOutput.ReadToEndAsync();
            var error = build.StandardError.ReadToEndAsync();
            await build.WaitForExitAsync();
            Assert.That(build.ExitCode, Is.Zero, await output + await error);

            var generated = project.GetFiles("*.g.cs", SearchOption.AllDirectories);
            foreach (var suffix in new[] { ".CDE.g.cs", ".ViewBinding.g.cs", ".UIBinding.g.cs" })
                Assert.That(generated.Count(file => file.Name.EndsWith(suffix, StringComparison.Ordinal)), Is.EqualTo(1), suffix);
        }
        finally
        {
            project.Delete(recursive: true);
        }
    }
}
