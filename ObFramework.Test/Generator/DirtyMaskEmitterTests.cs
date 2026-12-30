using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ObFramework.Generator.Shared;

namespace ObFramework.Test.Generator;

[TestFixture]
public sealed class DirtyMaskEmitterTests
{
    [Test]
    public void GeneratedMasksCoalesceAndClearIndependently()
    {
        var ui = new DirtyMaskEmitter("_ui", 65);
        var net = new DirtyMaskEmitter("_net", 1);
        var source = new StringBuilder("public class Example {");
        ui.EmitFields(source);
        net.EmitFields(source);
        source.AppendLine($$"""
            public bool Run()
            {
                {{ui.Mark(0)}}
                {{ui.Mark(63)}}
                {{ui.Mark(64)}}
                {{ui.Mark(64)}}
                {{net.Mark(0)}}
                if (!{{ui.IsMarked(63)}} || !{{ui.IsMarked(64)}}) return false;
                {{ui.Clear(64)}}
                if ({{ui.IsMarked(64)}} || !{{ui.IsMarked(0)}} || !{{ui.IsMarked(63)}}) return false;
                {{ui.Clear(0)}}
                if (!{{net.IsMarked(0)}} || {{ui.IsMarked(0)}}) return false;
                {{net.Clear(0)}}
                return !{{net.IsMarked(0)}} && {{ui.IsMarked(63)}};
            }
            }
            """);
        var tree = CSharpSyntaxTree.ParseText(source.ToString(), new CSharpParseOptions(LanguageVersion.CSharp9));
        var compilation = CSharpCompilation.Create("MaskExample", new[] { tree },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(bytes.ToArray()).GetType("Example")!;
        Assert.That(type.GetMethod("Run")!.Invoke(Activator.CreateInstance(type), null), Is.True);
    }

    [Test]
    public void RejectsInvalidLayoutsAndIndices()
    {
        Assert.Throws<ArgumentException>(() => new DirtyMaskEmitter("bad name", 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DirtyMaskEmitter("_flags", -1));
        var mask = new DirtyMaskEmitter("_flags", 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => mask.Mark(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => mask.Clear(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DirtyMaskEmitter("_empty", 0).IsMarked(0));
    }
}
