using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace ObFramework.Generator.Integrated.Communication
{
    /// <summary>Binds source handlers to physical protocol types in the consuming compilation.</summary>
    [Generator]
    public sealed class CommunicationGenerator : IIncrementalGenerator
    {
        private const string Prefix = "ObFramework.Plugins.Communication.";
        private static DiagnosticDescriptor Error(string id, string title, string message) =>
            new DiagnosticDescriptor(id, title, message, "ObFramework.Communication", DiagnosticSeverity.Error, true);

        private static readonly DiagnosticDescriptor Declaration = Error("OBF150", "Unsupported message handler",
            "'{0}' must be an accessible ordinary non-generic method on an accessible non-generic class");
        private static readonly DiagnosticDescriptor Parameters = Error("OBF151", "Invalid handler parameters",
            "'{0}' must take a message by value and optionally a trailing CancellationToken by value");
        private static readonly DiagnosticDescriptor Message = Error("OBF152", "Invalid message identity",
            "'{0}' requires a concrete IMessage with a non-empty public const string Id");
        private static readonly DiagnosticDescriptor Result = Error("OBF153", "Invalid message response",
            "'{0}' must return void for a message or the declared response for a request, synchronously or via Task or ValueTask (async void is unsupported)");
        private static readonly DiagnosticDescriptor Ambiguous = Error("OBF154", "Ambiguous message handler",
            "'{0}' must have a unique method name and its message must have at most one IRequest<T> contract");
        private static readonly DiagnosticDescriptor Duplicate = Error("OBF155", "Duplicate message handler",
            "'{0}' duplicates the handler for protocol ID '{1}'");

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var methods = context.SyntaxProvider.ForAttributeWithMetadataName(
                Prefix + "MessageHandlerAttribute",
                static (_, _) => true,
                static (ctx, _) => ctx.TargetSymbol as IMethodSymbol)
                .Where(static method => method != null)
                .Select(static (method, _) => method!);

            context.RegisterSourceOutput(methods.Collect().Combine(context.CompilationProvider),
                static (output, input) => Generate(output, input.Left, input.Right));
        }

        private static void Generate(SourceProductionContext output, ImmutableArray<IMethodSymbol> methods, Compilation compilation)
        {
            if (methods.IsDefaultOrEmpty) return;

            var messageType = compilation.GetTypeByMetadataName(Prefix + "IMessage");
            var requestType = compilation.GetTypeByMetadataName(Prefix + "IRequest`1");
            var tokenType = compilation.GetTypeByMetadataName("System.Threading.CancellationToken");
            var instances = new SortedSet<string>(StringComparer.Ordinal);
            var bindings = new SortedDictionary<string, (IMethodSymbol Method, string? Reply, string Kind)>(StringComparer.Ordinal);

            bool IsMessage(INamedTypeSymbol type) =>
                !type.IsAbstract && !type.IsGenericType && type.TypeKind == TypeKind.Class &&
                type.AllInterfaces.Any(i => Same(i, messageType)) &&
                compilation.IsSymbolAccessibleWithin(type, compilation.Assembly);

            foreach (var method in methods)
            {
                output.CancellationToken.ThrowIfCancellationRequested();
                void Report(DiagnosticDescriptor rule) =>
                    output.ReportDiagnostic(Diagnostic.Create(rule, method.Locations.FirstOrDefault(), method.Name));

                var owner = method.ContainingType;
                if (method.MethodKind != MethodKind.Ordinary || method.IsGenericMethod || method.IsAbstract ||
                    method.IsExtensionMethod || method.IsVararg || method.ReturnsByRef || method.ReturnsByRefReadonly ||
                    owner.TypeKind != TypeKind.Class || owner.IsGenericType ||
                    !compilation.IsSymbolAccessibleWithin(method, compilation.Assembly))
                {
                    Report(Declaration);
                    continue;
                }

                var args = method.Parameters;
                if (args.Length is < 1 or > 2 || args.Any(a => a.RefKind != RefKind.None || a.IsParams) ||
                    (args.Length == 2 && !Same(args[1].Type, tokenType)))
                {
                    Report(Parameters);
                    continue;
                }

                if (args[0].Type is not INamedTypeSymbol message || !IsMessage(message) ||
                    message.GetMembers("Id").OfType<IFieldSymbol>().FirstOrDefault() is not
                        { IsConst: true, DeclaredAccessibility: Accessibility.Public, ConstantValue: string id } ||
                    string.IsNullOrWhiteSpace(id))
                {
                    Report(Message);
                    continue;
                }

                var requests = message.AllInterfaces.Where(i => Same(i.OriginalDefinition, requestType)).ToArray();
                if (requests.Length > 1 || owner.GetMembers(method.Name).OfType<IMethodSymbol>().Count() != 1)
                {
                    Report(Ambiguous);
                    continue;
                }

                var response = requests.FirstOrDefault()?.TypeArguments[0];
                var kind = ReturnKind(compilation, method, response);
                if (kind == null || response != null && (response is not INamedTypeSymbol reply || !IsMessage(reply)))
                {
                    Report(Result);
                    continue;
                }

                if (bindings.ContainsKey(id))
                {
                    output.ReportDiagnostic(Diagnostic.Create(Duplicate, method.Locations.FirstOrDefault(), method.Name, id));
                    continue;
                }

                bindings.Add(id, (method, response == null ? null : Name(response), kind));
                if (!method.IsStatic) instances.Add(Name(owner));
            }

            if (bindings.Count != methods.Length) return;
            var targets = instances.Select((name, index) => (Name: name, Parameter: "instance" + index)).ToArray();
            var source = new StringBuilder(@"// <auto-generated/>
namespace ObFramework.Generated
{
    internal static class CommunicationRegistry
    {
        public static void RegisterAll(global::ObFramework.Plugins.Communication.CommunicationHandlers handlers");
            foreach (var target in targets)
                source.Append(", ").Append(target.Name).Append(' ').Append(target.Parameter);
            source.AppendLine(")").AppendLine("        {");
            foreach (var name in new[] { "handlers" }.Concat(targets.Select(t => t.Parameter)))
                source.Append("            if (").Append(name)
                    .Append(" is null) throw new global::System.ArgumentNullException(nameof(").Append(name).AppendLine("));");

            foreach (var (method, reply, kind) in bindings.Values)
            {
                string owner = Name(method.ContainingType);
                string target = method.IsStatic ? owner : targets.First(t => t.Name == owner).Parameter;
                string type = Name(method.Parameters[0].Type);
                string call = target + ".@" + method.Name + (method.Parameters.Length == 2 ? "(message, ct)" : "(message)");
                // Closed On<T> / On<T,R> instantiate the runtime's typed MessagePack read and write paths.
                source.Append("            handlers.On<").Append(type);
                if (reply != null) source.Append(", ").Append(reply);
                source.Append(">(").Append(type).Append(".Id, (message, ct) => ");
                source.Append(kind switch
                {
                    "Task" => call,
                    "ValueTask" => call + ".AsTask()",
                    _ when reply != null => "global::System.Threading.Tasks.Task.FromResult(" + call + ")",
                    _ => "{ " + call + "; return global::System.Threading.Tasks.Task.CompletedTask; }"
                }).AppendLine(");");
            }

            source.AppendLine("        }").AppendLine("    }").AppendLine("}");
            output.AddSource("CommunicationRegistry.g.cs", SourceText.From(source.ToString(), Encoding.UTF8));
        }

        private static string? ReturnKind(Compilation compilation, IMethodSymbol method, ITypeSymbol? response)
        {
            if (response == null ? method.ReturnsVoid && !method.IsAsync : Same(method.ReturnType, response))
                return "Sync";
            if (method.ReturnType is not INamedTypeSymbol result) return null;
            foreach (var kind in new[] { "Task", "ValueTask" })
            {
                var metadata = "System.Threading.Tasks." + kind + (response == null ? "" : "`1");
                if (Same(result.OriginalDefinition, compilation.GetTypeByMetadataName(metadata)) &&
                    (response == null || Same(result.TypeArguments[0], response)))
                    return kind;
            }
            return null;
        }

        private static bool Same(ISymbol left, ISymbol? right) => SymbolEqualityComparer.Default.Equals(left, right);
        private static string Name(ISymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    }
}
