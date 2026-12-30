using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ObFramework.Generator.Integrated.CDE
{
    /// <summary>Builds the dependency graph only during generation. Setters emit flat notifications.</summary>
    internal sealed class CdeDependencies
    {
        private readonly Compilation _compilation;
        private readonly List<Diagnostic> _diagnostics;
        private readonly Dictionary<string, string> _backingFields;
        private readonly HashSet<string> _sources;
        private readonly Dictionary<string, List<IPropertySymbol>> _dependents = new(StringComparer.Ordinal);

        public CdeDependencies(Compilation compilation, Dictionary<string, string> propertyOwners, List<Diagnostic> diagnostics)
        {
            _compilation = compilation;
            _diagnostics = diagnostics;
            _backingFields = propertyOwners.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);
            _sources = new HashSet<string>(propertyOwners.Keys, StringComparer.Ordinal);
        }

        public void Analyze(List<IPropertySymbol> computed, IEnumerable<string> explicitTargets)
        {
            _sources.UnionWith(explicitTargets);
            _sources.UnionWith(computed.Select(property => property.Name));
            foreach (var property in computed)
            {
                var declaration = property.DeclaringSyntaxReferences[0].GetSyntax() as PropertyDeclarationSyntax;
                var expression = declaration?.ExpressionBody?.Expression
                    ?? declaration?.AccessorList?.Accessors.FirstOrDefault()?.ExpressionBody?.Expression;
                if (property.IsStatic || property.SetMethod != null || property.GetMethod == null ||
                    property.ExplicitInterfaceImplementations.Length != 0 || expression == null)
                {
                    _diagnostics.Add(Diagnostic.Create(CdeDiagnostics.ComputedPropertyInvalid,
                        CdeSymbols.GetLocation(property), property.Name));
                    continue;
                }

                var reader = new InputReader(this, _compilation.GetSemanticModel(expression.SyntaxTree));
                reader.Visit(expression);
                if (reader.Opaque != null)
                    _diagnostics.Add(Diagnostic.Create(CdeDiagnostics.ComputedPropertyOpaque, reader.Opaque, property.Name));

                foreach (var input in reader.Inputs)
                {
                    if (!_dependents.TryGetValue(input, out var targets))
                        _dependents.Add(input, targets = new List<IPropertySymbol>());
                    targets.Add(property);
                }
            }

            var visited = new HashSet<string>(StringComparer.Ordinal);
            var path = new List<string>();
            foreach (var property in computed)
                CheckCycles(property, visited, path);
        }

        private void CheckCycles(IPropertySymbol property, HashSet<string> visited, List<string> path)
        {
            if (!visited.Add(property.Name))
            {
                var start = path.IndexOf(property.Name);
                if (start >= 0)
                {
                    var cycle = path.Skip(start).Concat(new[] { property.Name }).Reverse();
                    _diagnostics.Add(Diagnostic.Create(CdeDiagnostics.ComputedPropertyCycle,
                        CdeSymbols.GetLocation(property), string.Join(" -> ", cycle)));
                }
                return;
            }

            path.Add(property.Name);
            if (_dependents.TryGetValue(property.Name, out var targets))
                foreach (var target in targets)
                    CheckCycles(target, visited, path);
            path.RemoveAt(path.Count - 1);
        }

        public void Expand(string source, List<string> targets)
        {
            var seen = new HashSet<string>(targets, StringComparer.Ordinal) { source };
            // Preserve the explicit targets first, then traverse the growing list breadth-first.
            for (var i = -1; i < targets.Count; i++)
            {
                if (!_dependents.TryGetValue(i < 0 ? source : targets[i], out var next))
                    continue;
                foreach (var property in next)
                    if (seen.Add(property.Name))
                        targets.Add(property.Name);
            }
        }

        private sealed class InputReader : CSharpSyntaxWalker
        {
            private readonly CdeDependencies _graph;
            private readonly SemanticModel _model;

            public InputReader(CdeDependencies graph, SemanticModel model)
            {
                _graph = graph;
                _model = model;
            }

            public HashSet<string> Inputs { get; } = new(StringComparer.Ordinal);
            public Location? Opaque { get; private set; }

            public override void VisitIdentifierName(IdentifierNameSyntax node)
            {
                if (node.Parent is NameColonSyntax or MemberBindingExpressionSyntax ||
                    node.Parent is MemberAccessExpressionSyntax access && access.Name == node &&
                    access.Expression is not ThisExpressionSyntax)
                    return;

                var symbol = _model.GetSymbolInfo(node).Symbol;
                var name = node.Identifier.ValueText;
                // Generated properties are absent from the input compilation. Only fall back to
                // their planned names on this View, never for a parameter or local of the same name.
                if (symbol == null || symbol is IPropertySymbol)
                {
                    if (_graph._sources.Contains(name))
                    {
                        Inputs.Add(name);
                        return;
                    }
                }
                if (symbol is IFieldSymbol field && !field.IsConst && _graph._backingFields.TryGetValue(name, out var property))
                    Inputs.Add(property);
                else if (symbol is IPropertySymbol or IFieldSymbol { IsConst: false })
                    Opaque ??= node.GetLocation();
            }

            public override void VisitInvocationExpression(InvocationExpressionSyntax node)
            {
                if (node.Expression is IdentifierNameSyntax { Identifier: { Text: "nameof" } } &&
                    _model.GetSymbolInfo(node).Symbol == null)
                    return;

                var info = _model.GetSymbolInfo(node);
                var method = (info.Symbol ?? info.CandidateSymbols.FirstOrDefault()) as IMethodSymbol;
                if (node.ArgumentList.Arguments.Count == 0 || method == null ||
                    !method.IsStatic && MayReadInstance(method))
                    Opaque ??= node.GetLocation();
                base.VisitInvocationExpression(node);
            }

            // An instance formatter that only uses its parameters is safe. Never infer additional
            // edges through a helper body; a hidden read requires an explicit declaration.
            private bool MayReadInstance(IMethodSymbol method)
            {
                if (method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not MethodDeclarationSyntax declaration)
                    return true;
                var body = (SyntaxNode?)declaration.Body ?? declaration.ExpressionBody?.Expression;
                if (body == null)
                    return true;
                var model = _graph._compilation.GetSemanticModel(body.SyntaxTree);
                foreach (var node in body.DescendantNodesAndSelf())
                {
                    if (node is ThisExpressionSyntax or BaseExpressionSyntax)
                        return true;
                    if (node is IdentifierNameSyntax name &&
                        model.GetSymbolInfo(name).Symbol is null or IFieldSymbol or IPropertySymbol or IMethodSymbol { IsStatic: false })
                        return true;
                }
                return false;
            }

            public override void VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
            {
                if (node.Expression is not ThisExpressionSyntax &&
                    (node.Parent is not InvocationExpressionSyntax call || call.Expression != node))
                {
                    if (_model.GetSymbolInfo(node).Symbol is not IFieldSymbol { IsConst: true } and not INamedTypeSymbol)
                        Opaque ??= node.GetLocation();
                }
                base.VisitMemberAccessExpression(node);
            }

            public override void VisitConditionalAccessExpression(ConditionalAccessExpressionSyntax node)
            {
                Opaque ??= node.GetLocation();
                base.VisitConditionalAccessExpression(node);
            }

            public override void VisitElementAccessExpression(ElementAccessExpressionSyntax node)
            {
                Opaque ??= node.GetLocation();
                base.VisitElementAccessExpression(node);
            }
        }
    }
}
