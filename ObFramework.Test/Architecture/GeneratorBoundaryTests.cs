using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ObFramework.Test.Boundaries;

[TestFixture]
public sealed class GeneratorBoundaryTests
{
    // Native names can appear as metadata lookups and emitted source, not just C# references.
    // Namespace boundaries keep the legacy diagnostic category "UnityUIBinding" valid.
    private static readonly Regex NativeType = new(
        @"(?<![\w.])(?:UnityEngine|UnityEditor|TMPro|Godot|UnrealSharp|ObFramework\.(?:Adapter|Plugins|Generator)\.(?:Unity|Godot|UnrealSharp))\.",
        RegexOptions.CultureInvariant);

    [Test]
    public void SharedGeneratorHasNoNativeControlMappingsOrEngineSwitches()
    {
        foreach (var file in ProjectBoundaryTests.Sources("ObFramework.Generator"))
        {
            var unit = SyntaxFactory.ParseCompilationUnit(File.ReadAllText(file));
            foreach (var node in unit.DescendantNodes(descendIntoTrivia: true))
            {
                var value = node switch
                {
                    LiteralExpressionSyntax literal when literal.Kind() == SyntaxKind.StringLiteralExpression =>
                        literal.Token.ValueText,
                    InterpolatedStringTextSyntax text => text.TextToken.ValueText,
                    QualifiedNameSyntax name => name.ToString(),
                    MemberAccessExpressionSyntax access => access.ToString(),
                    _ => null
                };
                if (value != null && NativeType.IsMatch(value))
                    Assert.Fail($"Native type in {file} at {node.GetLocation().GetLineSpan().StartLinePosition}: {value}");
                if (node is ConditionalDirectiveTriviaSyntax directive)
                    Assert.That(directive.Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                        .Where(n => n.Identifier.ValueText is "OBF_GODOT" or "OBF_UNREAL" or "OBF_UNITY"),
                        Is.Empty, file);
            }
        }
    }
}
