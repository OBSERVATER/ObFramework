using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ObFramework.Generator.Integrated.CDE;

namespace ObFramework.Generator.Binding
{
    internal static class UIBindingDiagnostics
    {
        // Keep the original diagnostic category for existing rulesets.
        private static DiagnosticDescriptor Error(string id, string title) =>
            new DiagnosticDescriptor(id, title, "{0}", "UnityUIBinding", DiagnosticSeverity.Error, isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor UnsupportedControl =
            Error("OBFU101", "Unsupported binding control");

        public static readonly DiagnosticDescriptor MissingDeclaration =
            Error("OBFU102", "Missing View source declaration");

        public static readonly DiagnosticDescriptor UnsupportedMode =
            Error("OBFU103", "Unsupported binding mode");

        public static readonly DiagnosticDescriptor IncompatibleValue =
            Error("OBFU104", "Incompatible binding value conversion");

        public static readonly DiagnosticDescriptor DuplicateTarget =
            Error("OBFU105", "Duplicate binding target");

        public static readonly DiagnosticDescriptor MissingBindView =
            Error("OBFU106", "Missing BindView attribute");

        public static readonly DiagnosticDescriptor InvalidArgument =
            Error("OBFU107", "Invalid binding attribute argument");

        public static readonly DiagnosticDescriptor InvalidDeclaration =
            Error("OBFU108", "Invalid binding declaration");

        public static readonly DiagnosticDescriptor NonObservablePathMember =
            new DiagnosticDescriptor("OBFU109", "Non-observable binding path member", "{0}", "UnityUIBinding",
                DiagnosticSeverity.Warning, isEnabledByDefault: true);
    }

    internal enum ControlKind
    {
        None = 0,
        Button,
        Text,
        InputField,
        Toggle,
        Slider,
    }

    internal enum ValueSourceKind
    {
        None = 0,
        String,
        Bool,
        Float,
    }

    internal sealed class UIBindingSurface
    {
        public const string DataAttributeName = EngineBinding.Controls + ".UIBindDataAttribute";
        public const string CommandAttributeName = EngineBinding.Controls + ".UIBindCommandAttribute";
        public const string GeneratedBindingInterfaceName = EngineBinding.Controls + ".IGeneratedUIBinding";

        public INamedTypeSymbol? DataAttribute;
        public INamedTypeSymbol? CommandAttribute;
        public INamedTypeSymbol? GeneratedBindingInterface;

        public bool Available => DataAttribute != null && CommandAttribute != null && GeneratedBindingInterface != null;

        public static UIBindingSurface Resolve(Compilation compilation)
        {
            return new UIBindingSurface
            {
                DataAttribute = compilation.GetTypeByMetadataName(DataAttributeName),
                CommandAttribute = compilation.GetTypeByMetadataName(CommandAttributeName),
                GeneratedBindingInterface = compilation.GetTypeByMetadataName(GeneratedBindingInterfaceName),
            };
        }
    }

    internal sealed class ViewPropertyInfo
    {
        public string Name = string.Empty;
        public ITypeSymbol Type = null!;
        public bool Writable;
        public bool Generated;
        public bool IsBindable;
        public ITypeSymbol? SourceType;
        public INamedTypeSymbol? BindableInterfaceType;
    }

    internal sealed class PathSegmentPlan
    {
        public int Index;
        public string Name = string.Empty;
        public string EscapedName = string.Empty;
        public ITypeSymbol OwnerType = null!;
        public bool OwnerIsValueType;
        public bool OwnerIsNullableStruct;
        public bool OwnerIsAuiView;
        public bool OwnerHasInpc;
        public bool IsBindable;
        public INamedTypeSymbol? BindableInterfaceType;
        public string? BindableInterfaceExpression;
        public ITypeSymbol MemberType = null!;
        public ITypeSymbol ValueType = null!;
        public bool ValueIsValueType;
        public bool ValueIsNullableStruct;
        public ITypeSymbol? UnwrappedValueType;
        public bool Writable;
        public bool IsGeneratedObservable;

        public string? OwnerField;
        public string? OwnerHandlerField;
        public string? OwnerSyncMethod;
        public string? BindableSourceField;
        public string? BindableHandlerField;
        public string? BindableSyncMethod;
        public string? BindableWriteFlagField;
        public string? BindableWrittenValueField;

        public bool NeedsOwnerSync => Index > 0 && (OwnerIsAuiView || OwnerHasInpc);
        public bool IsNonObservable => !IsBindable && !OwnerIsAuiView && !OwnerHasInpc;
    }

    internal sealed class ViewCommandInfo
    {
        public string TypeName = string.Empty;
        public bool Generated;
        public bool Async;
        public bool IsUICommand;
        public bool HasValue;
        public ITypeSymbol? ValueType;
        public bool HasViewConstructor;
        public bool HasParameterlessConstructor;
        public bool HasViewValueConstructor;
        public ITypeSymbol? ViewValueConstructorType;
        public bool HasValueConstructor;
        public ITypeSymbol? ValueConstructorType;
    }

    internal sealed class ViewSourceModel
    {
        private static readonly string ObservablePropertyName = "ObFramework.Plugins.UI.ObservablePropertyAttribute";
        private static readonly string RelayCommandName = "ObFramework.Plugins.UI.RelayCommandAttribute";
        private static readonly string ReadonlyBindablePropertyName = "ObFramework.Core.IReadonlyBindableProperty`1";
        private static readonly string BindablePropertyName = "ObFramework.Core.IBindableProperty`1";

        public INamedTypeSymbol View = null!;
        public bool HasSource;
        public readonly Dictionary<string, ViewPropertyInfo> ObservableProperties =
            new Dictionary<string, ViewPropertyInfo>(StringComparer.Ordinal);
        public readonly Dictionary<string, ViewCommandInfo> GeneratedCommands =
            new Dictionary<string, ViewCommandInfo>(StringComparer.Ordinal);

        public static ViewSourceModel Analyze(Compilation compilation, INamedTypeSymbol view, CancellationToken cancellationToken)
        {
            var model = new ViewSourceModel { View = view, HasSource = view.DeclaringSyntaxReferences.Length > 0 };
            if (!model.HasSource)
                return model;

            var observableAttribute = compilation.GetTypeByMetadataName(ObservablePropertyName);
            var relayCommandAttribute = compilation.GetTypeByMetadataName(RelayCommandName);

            foreach (var member in view.GetMembers())
            {
                if (member is IFieldSymbol field)
                {
                    if (!HasAttribute(field, observableAttribute))
                        continue;
                    var propertyName = PropertyNameFor(field.Name);
                    if (propertyName.Length == 0)
                        continue;
                    model.ObservableProperties[propertyName] = new ViewPropertyInfo
                    {
                        Name = propertyName,
                        Type = field.Type,
                        Writable = true,
                        Generated = true,
                    };
                }
                else if (member is IPropertySymbol property && HasAttribute(property, observableAttribute) &&
                    !property.IsStatic && !property.IsIndexer && property.GetMethod != null)
                {
                    model.ObservableProperties[property.Name] = new ViewPropertyInfo
                    {
                        Name = property.Name,
                        Type = property.Type,
                        Writable = false,
                        Generated = true,
                    };
                }
                else if (member is IMethodSymbol method && HasAttribute(method, relayCommandAttribute))
                {
                    var command = AnalyzeGeneratedCommand(method);
                    if (command != null)
                        model.GeneratedCommands[command.TypeName] = command;
                }
            }

            return model;
        }

        private static ViewCommandInfo? AnalyzeGeneratedCommand(IMethodSymbol method)
        {
            if (method.IsStatic || method.MethodKind != MethodKind.Ordinary)
                return null;

            var valueCount = 0;
            ITypeSymbol? valueType = null;
            foreach (var parameter in method.Parameters)
            {
                if (parameter.RefKind != RefKind.None || IsCancellationToken(parameter.Type))
                    continue;
                valueCount++;
                if (valueCount > 1)
                    return null;
                valueType = parameter.Type;
            }

            return new ViewCommandInfo
            {
                TypeName = CommandTypeNameFor(method.Name),
                Generated = true,
                Async = IsAsyncReturn(method.ReturnType),
                IsUICommand = true,
                HasValue = valueType != null,
                ValueType = valueType,
                HasViewConstructor = valueType == null,
                HasViewValueConstructor = valueType != null,
                ViewValueConstructorType = valueType,
            };
        }

        /// <summary>Resolves a View property for a [UIBindData] attribute argument.</summary>
        public ViewPropertyInfo? FindProperty(string name, Compilation compilation, INamedTypeSymbol controller,
            List<Diagnostic> diagnostics, Location location, out bool reported)
        {
            reported = false;
            if (ObservableProperties.TryGetValue(name, out var generated))
            {
                if (!generated.Writable)
                {
                    var prop = View.GetMembers(name).OfType<IPropertySymbol>()
                        .FirstOrDefault(p => !p.IsStatic && !p.IsIndexer);
                    if (prop == null || !IsAccessible(compilation, prop.GetMethod, controller))
                        return null;
                }
                return ResolveBindableInfo(name, generated.Type, generated: true, fallbackWritable: generated.Writable, generated,
                    compilation, diagnostics, location, out reported);
            }

            foreach (var member in View.GetMembers(name))
            {
                if (member is IPropertySymbol property)
                {
                    if (property.IsStatic || !IsAccessible(compilation, property.GetMethod, controller))
                        continue;
                    var setter = property.SetMethod;
                    var writable = setter != null && !setter.IsInitOnly && IsAccessible(compilation, setter, controller);
                    return ResolveBindableInfo(name, property.Type, generated: false, fallbackWritable: writable,
                        fallback: null, compilation, diagnostics, location, out reported);
                }

                if (member is IFieldSymbol field && !field.IsStatic && !field.IsConst &&
                    compilation.IsSymbolAccessibleWithin(field, controller))
                {
                    return ResolveBindableInfo(name, field.Type, generated: false, fallbackWritable: !field.IsReadOnly,
                        fallback: null, compilation, diagnostics, location, out reported);
                }
            }

            return null;
        }

        private ViewPropertyInfo? ResolveBindableInfo(string name, ITypeSymbol memberType, bool generated,
            bool fallbackWritable, ViewPropertyInfo? fallback, Compilation compilation, List<Diagnostic> diagnostics,
            Location location, out bool reported)
        {
            reported = false;
            if (!TryResolveBindableProperty(compilation, memberType, out var bindableInterface, out var valueType,
                    out var bindableWritable, out var error))
            {
                return fallback ?? new ViewPropertyInfo
                {
                    Name = name,
                    Type = memberType,
                    Writable = fallbackWritable,
                    Generated = generated,
                };
            }

            if (error != null)
            {
                diagnostics.Add(Diagnostic.Create(UIBindingDiagnostics.InvalidDeclaration, location,
                    $"Binding source '{View.Name}.{name}' has ambiguous BindableProperty interfaces: {error}"));
                reported = true;
                return null;
            }

            return new ViewPropertyInfo
            {
                Name = name,
                Type = valueType!,
                SourceType = memberType,
                BindableInterfaceType = bindableInterface,
                Writable = bindableWritable,
                Generated = generated,
                IsBindable = true,
            };
        }

        public static bool TryResolveBindableProperty(Compilation compilation, ITypeSymbol type,
            out INamedTypeSymbol? bindableInterface, out ITypeSymbol? valueType, out bool writable, out string? error)
        {
            bindableInterface = null;
            valueType = null;
            writable = false;
            error = null;

            var readonlyDef = compilation.GetTypeByMetadataName(ReadonlyBindablePropertyName);
            var writableDef = compilation.GetTypeByMetadataName(BindablePropertyName);
            if (readonlyDef == null && writableDef == null)
                return false;

            INamedTypeSymbol? matchedWritable = null;
            INamedTypeSymbol? matchedReadonly = null;
            // AllInterfaces already contains each inherited interface once.
            var candidates = type.AllInterfaces;
            if (type is INamedTypeSymbol named && named.TypeKind == TypeKind.Interface)
                candidates = candidates.Add(named);

            foreach (var iface in candidates)
            {
                var def = iface.OriginalDefinition;
                if (writableDef != null && Same(def, writableDef) && iface.TypeArguments.Length == 1)
                {
                    if (matchedWritable != null && !Same(matchedWritable.TypeArguments[0], iface.TypeArguments[0]))
                    {
                        error = $"implements both '{matchedWritable}' and '{iface}'.";
                        return true;
                    }
                    matchedWritable ??= iface;
                }
                else if (readonlyDef != null && Same(def, readonlyDef) && iface.TypeArguments.Length == 1)
                {
                    if (matchedReadonly != null && !Same(matchedReadonly.TypeArguments[0], iface.TypeArguments[0]))
                    {
                        error = $"implements both '{matchedReadonly}' and '{iface}'.";
                        return true;
                    }
                    matchedReadonly ??= iface;
                }
            }

            if (matchedWritable == null && matchedReadonly == null)
                return false;

            if (matchedWritable != null && matchedReadonly != null &&
                !Same(matchedWritable.TypeArguments[0], matchedReadonly.TypeArguments[0]))
            {
                error = $"implements both '{matchedWritable}' and '{matchedReadonly}'.";
                return true;
            }

            if (matchedWritable != null)
            {
                bindableInterface = matchedWritable;
                valueType = matchedWritable.TypeArguments[0];
                writable = true;
            }
            else
            {
                bindableInterface = matchedReadonly;
                valueType = matchedReadonly!.TypeArguments[0];
                writable = false;
            }
            return true;
        }

        /// <summary>
        /// Resolves a View command for a [UIBindCommand] attribute argument. Generated commands come
        /// from the [RelayCommand] source convention; otherwise a nested hand-written command type is
        /// inspected with the convention constructor shapes.
        /// </summary>
        public ViewCommandInfo? FindCommand(INamedTypeSymbol controller, Compilation compilation, string typeName,
            List<Diagnostic> diagnostics, Location? location)
        {
            if (GeneratedCommands.TryGetValue(typeName, out var generated))
                return generated;

            var nested = View.GetTypeMembers(typeName).FirstOrDefault(type => type.TypeKind == TypeKind.Class);
            if (nested == null || !compilation.IsSymbolAccessibleWithin(nested, controller))
                return null;

            var result = AnalyzeHandWrittenCommand(nested, compilation, controller);
            if (result == null)
            {
                diagnostics.Add(Diagnostic.Create(UIBindingDiagnostics.InvalidDeclaration, location,
                    $"Hand-written command '{typeName}' must derive from ObFramework.Plugins.UI.AUICommand or AUIAsyncCommand " +
                    "(and expose a public convention constructor); a plain ICommand implementation cannot be dispatched by the UI plugin."));
                return null;
            }

            return result;
        }

        private static ViewCommandInfo? AnalyzeHandWrittenCommand(INamedTypeSymbol command, Compilation compilation,
            INamedTypeSymbol controller)
        {
            var asyncInterface = compilation.GetTypeByMetadataName("ObFramework.Core.IAsyncCommand");
            var uiCommand = compilation.GetTypeByMetadataName("ObFramework.Plugins.UI.AUICommand");
            var uiAsyncCommand = compilation.GetTypeByMetadataName("ObFramework.Plugins.UI.AUIAsyncCommand");

            var isAsync = DerivesFrom(command, asyncInterface) || DerivesFrom(command, uiAsyncCommand);
            // Generated dispatch can only send framework UI commands (AUICommand/AUIAsyncCommand);
            // a plain ICommand/IAsyncCommand implementation compiles but cannot be dispatched by
            // AUIPlugin, so reject it here with a clear diagnostic instead of emitting CS1503 code.
            var isUIAsync = DerivesFrom(command, uiAsyncCommand);
            var isUISync = !isUIAsync && DerivesFrom(command, uiCommand);
            if (!isUIAsync && !isUISync)
                return null;

            var view = command.ContainingType;
            if (view == null)
                return null;

            var info = new ViewCommandInfo
            {
                TypeName = command.Name,
                Generated = false,
                Async = isUIAsync || isAsync,
                IsUICommand = true,
            };

            foreach (var constructor in command.InstanceConstructors)
            {
                if (constructor.IsStatic || constructor.DeclaredAccessibility != Accessibility.Public ||
                    !compilation.IsSymbolAccessibleWithin(constructor, controller))
                    continue;
                var parameters = constructor.Parameters;
                if (parameters.Any(parameter => parameter.RefKind != RefKind.None))
                    continue;

                if (parameters.Length == 0)
                {
                    info.HasParameterlessConstructor = true;
                }
                else if (parameters.Length == 1)
                {
                    if (IsViewParameter(parameters[0].Type, view))
                    {
                        info.HasViewConstructor = true;
                    }
                    else
                    {
                        info.HasValueConstructor = true;
                        info.ValueConstructorType ??= parameters[0].Type;
                    }
                }
                else if (parameters.Length == 2 && IsViewParameter(parameters[0].Type, view))
                {
                    info.HasViewValueConstructor = true;
                    info.ViewValueConstructorType ??= parameters[1].Type;
                }
            }

            if (info.HasViewValueConstructor)
                info.ValueType = info.ViewValueConstructorType;
            else if (info.HasValueConstructor)
                info.ValueType = info.ValueConstructorType;
            else
                info.ValueType = null;
            info.HasValue = info.ValueType != null;
            return info;
        }

        private static bool IsViewParameter(ITypeSymbol parameterType, INamedTypeSymbol view) =>
            Same(parameterType, view) || DerivesFrom(view, parameterType as INamedTypeSymbol);

        private static bool IsAccessible(Compilation compilation, IMethodSymbol? method, INamedTypeSymbol within) =>
            method != null && method.DeclaredAccessibility != Accessibility.Private &&
            compilation.IsSymbolAccessibleWithin(method, within);

        private static bool IsCancellationToken(ITypeSymbol type) =>
            type is INamedTypeSymbol named && named.Name == "CancellationToken" &&
            named.ContainingNamespace.ToDisplayString() == "System.Threading";

        internal static bool IsAsyncReturn(ITypeSymbol type) =>
            type is INamedTypeSymbol named &&
            (named.Name == "Task" || named.Name == "ValueTask") &&
            named.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks";

        internal static string PropertyNameFor(string fieldName)
        {
            // Single shared rule with the CDE generator (linked source, see CdeSourceRules) so a
            // declaration such as `m__state` always generates `State` in both pipelines.
            return CdeSourceRules.GetPropertyName(fieldName) ?? string.Empty;
        }

        internal static string CommandTypeNameFor(string methodName)
        {
            // Same shared command type rule as the CDE generator (`Save`/`SaveAsync` -> `SaveCommand`).
            return CdeSourceRules.GetCommandTypeName(methodName);
        }

        internal static bool HasAttribute(ISymbol member, INamedTypeSymbol? attribute) =>
            attribute != null && member.GetAttributes().Any(item => Same(item.AttributeClass, attribute));

        internal static bool Same(ISymbol? left, ISymbol? right) =>
            left != null && right != null && SymbolEqualityComparer.Default.Equals(left, right);

        internal static bool DerivesFrom(ITypeSymbol? type, INamedTypeSymbol? baseType)
        {
            if (type == null || baseType == null)
                return false;
            if (Same(type, baseType))
                return true;
            for (var current = type as INamedTypeSymbol; current != null; current = current.BaseType)
            {
                if (Same(current, baseType))
                    return true;
            }
            return baseType.TypeKind == TypeKind.Interface && type.AllInterfaces.Any(item => Same(item, baseType));
        }

        internal static string? ArgumentName(AttributeData attribute, int index, CancellationToken cancellationToken)
        {
            if (attribute.ConstructorArguments.Length > index)
            {
                var value = attribute.ConstructorArguments[index].Value as string;
                if (!string.IsNullOrEmpty(value))
                    return value;
            }

            if (attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken) is not AttributeSyntax syntax ||
                syntax.ArgumentList == null || syntax.ArgumentList.Arguments.Count <= index)
                return null;
            return NameFromExpression(syntax.ArgumentList.Arguments[index].Expression);
        }

        internal static string? NameFromExpression(ExpressionSyntax expression)
        {
            if (expression is InvocationExpressionSyntax invocation &&
                invocation.Expression is IdentifierNameSyntax identifier &&
                identifier.Identifier.Text == "nameof" &&
                invocation.ArgumentList.Arguments.Count == 1)
            {
                expression = invocation.ArgumentList.Arguments[0].Expression;
            }

            if (expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
                return literal.Token.ValueText;

            var text = expression.ToString().Trim();
            if (text.Length == 0)
                return null;
            var dot = text.LastIndexOf('.');
            if (dot >= 0 && dot + 1 < text.Length)
                text = text.Substring(dot + 1);
            return text.Length == 0 ? null : text;
        }
    }

    internal sealed class ValueConversion
    {
        public ITypeSymbol TargetType = null!;
        public bool Parsed;
        public string Expression = string.Empty;
        public string? ParseDeclaration;
        public string? ParseCondition;

        public string TargetTypeExpression => TargetType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        public static ValueConversion? Create(ValueSourceKind source, ITypeSymbol? target)
        {
            if (target == null || target.TypeKind == TypeKind.Error)
                return null;

            switch (source)
            {
                case ValueSourceKind.String:
                    switch (target.SpecialType)
                    {
                        case SpecialType.System_String:
                        case SpecialType.System_Object:
                            return Direct(target, "__value");
                        case SpecialType.System_Int32:
                            return Parse(target, "global::System.Int32");
                        case SpecialType.System_Int64:
                            return Parse(target, "global::System.Int64");
                        case SpecialType.System_Single:
                            return Parse(target, "global::System.Single");
                        case SpecialType.System_Double:
                            return Parse(target, "global::System.Double");
                        case SpecialType.System_Decimal:
                            return Parse(target, "global::System.Decimal");
                    }
                    return null;
                case ValueSourceKind.Bool:
                    return target.SpecialType == SpecialType.System_Boolean || target.SpecialType == SpecialType.System_Object
                        ? Direct(target, "__value")
                        : null;
                case ValueSourceKind.Float:
                    switch (target.SpecialType)
                    {
                        case SpecialType.System_Single:
                        case SpecialType.System_Double:
                        case SpecialType.System_Object:
                            return Direct(target, "__value");
                        case SpecialType.System_Int32:
                            return Direct(target, "(int)global::System.Math.Round(__value)");
                        case SpecialType.System_Int64:
                            return Direct(target, "(long)global::System.Math.Round(__value)");
                    }
                    return null;
                default:
                    return null;
            }
        }

        private static ValueConversion Direct(ITypeSymbol target, string expression) =>
            new ValueConversion { TargetType = target, Expression = expression };

        private static ValueConversion Parse(ITypeSymbol target, string parserType) =>
            new ValueConversion
            {
                TargetType = target,
                Parsed = true,
                Expression = "__converted",
                ParseDeclaration = target.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + " __converted;",
                ParseCondition = "!" + parserType + ".TryParse(__value, out __converted)",
            };
    }

    internal sealed class DataBindingPlan
    {
        public IFieldSymbol Field = null!;
        public string FieldName = string.Empty;
        public string MemberName = string.Empty;
        public ControlKind Control;
        public string TargetName = string.Empty;
        public bool HasExplicitTarget;
        public ITypeSymbol? TargetType;
        public bool TargetReadable;
        public bool FieldIsNativeObject;
        public string PropertyName = string.Empty;
        public string PropertyPath = string.Empty;
        public ITypeSymbol PropertyType = null!;
        public bool TwoWay;
        public bool IsBindable;
        public string? BindableInterfaceExpression;
        public readonly List<PathSegmentPlan> PathSegments = new List<PathSegmentPlan>();
        public bool IsNestedPath => PathSegments.Count > 1;
        public bool NeedsInputCycle => TwoWay && (IsBindable || IsNestedPath);
        public string? FormatLiteral;
        public DisplayTransformPlan Transform = new DisplayTransformPlan();
        public ValueSourceKind Source;
        public ValueConversion? WriteConversion;
        public string RefreshMethod = string.Empty;
        public string? HandlerMethod;

        public string? BindableSourceField;
        public string? BindableHandlerField;
        public string? BindableSyncMethod;
        public string? BindableWriteFlagField;
        public string? BindableWrittenValueField;

        public string TargetTypeExpression =>
            (TargetType ?? throw new InvalidOperationException("Target type is not set."))
            .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    }

    internal sealed class CommandBindingPlan
    {
        public IFieldSymbol Field = null!;
        public string FieldName = string.Empty;
        public string MemberName = string.Empty;
        public ControlKind Control;
        public ValueSourceKind Source;
        public string CommandTypeName = string.Empty;
        public string CommandTypeExpression = string.Empty;
        public bool Async;
        public bool IsUICommand;
        public bool DispatchTakesView;
        public bool DispatchNeedsValue;
        public bool RefreshTakesView;
        public bool RefreshNeedsValue;
        public bool HasStoredValue;
        public bool HasCanExecute;
        public bool HasRunningCheck;
        public ValueConversion? Conversion;
        public ITypeSymbol? StoredValueType;
        public string StoredValueFieldName = string.Empty;
        public string HandlerMethod = string.Empty;
        public string RefreshMethod = string.Empty;
        public bool RefreshOnAnyCommandStateChange;

        public string StoredValueTypeExpression =>
            (StoredValueType ?? throw new InvalidOperationException("Stored value type is not set."))
            .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    }

    internal sealed class UIBindingPlan
    {
        public INamedTypeSymbol Controller = null!;
        public INamedTypeSymbol View = null!;
        public string ViewTypeExpression = string.Empty;
        public readonly List<DataBindingPlan> Data = new List<DataBindingPlan>();
        public readonly List<CommandBindingPlan> Commands = new List<CommandBindingPlan>();
    }

    internal sealed class UIBindingPlanResult
    {
        public UIBindingPlan? Plan;
        public bool HasErrors => Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        public readonly List<Diagnostic> Diagnostics = new List<Diagnostic>();
    }

    internal static class UIBindingPlanner
    {
        private const int OneWayMode = 0;
        private const int TwoWayMode = 1;
        private static readonly string AUIViewName = "ObFramework.Plugins.UI.AUIView";

        public static UIBindingPlanResult Plan(Compilation compilation, INamedTypeSymbol controller, INamedTypeSymbol view,
            UIBindingSurface surface, CancellationToken cancellationToken)
        {
            var result = new UIBindingPlanResult();
            var fields = new List<IFieldSymbol>();
            foreach (var member in controller.GetMembers())
            {
                if (member is IFieldSymbol field && HasSurfaceAttribute(field, surface))
                    fields.Add(field);
            }

            if (fields.Count == 0)
                return result;

            var controllerLocation = fields[0].Locations.FirstOrDefault(location => location.IsInSource) ?? Location.None;
            var auiView = compilation.GetTypeByMetadataName(AUIViewName);
            if (auiView == null || !ViewSourceModel.DerivesFrom(view, auiView))
            {
                Add(result, UIBindingDiagnostics.InvalidDeclaration, controllerLocation,
                    $"Business view '{view}' must derive from '{AUIViewName}' to participate in engine control bindings.");
                return result;
            }

            if (surface.GeneratedBindingInterface != null &&
                controller.AllInterfaces.Any(item => ViewSourceModel.Same(item, surface.GeneratedBindingInterface)))
            {
                Add(result, UIBindingDiagnostics.InvalidDeclaration, controllerLocation,
                    $"'{controller}' already implements '{surface.GeneratedBindingInterface.Name}'; the generated engine binding cannot be added.");
                return result;
            }

            var model = ViewSourceModel.Analyze(compilation, view, cancellationToken);
            if (!model.HasSource)
            {
                Add(result, UIBindingDiagnostics.MissingDeclaration, controllerLocation,
                    $"Business view '{view}' has no source declarations in this compilation; engine bindings validate [ObservableProperty]/[RelayCommand] source conventions.");
                return result;
            }

            var plan = new UIBindingPlan
            {
                Controller = controller,
                View = view,
                ViewTypeExpression = Qualified(view),
            };

            var twoWayProperties = new HashSet<string>(StringComparer.Ordinal);
            var memberNames = new HashSet<string>(StringComparer.Ordinal);
            var nativeObject = compilation.GetTypeByMetadataName(EngineBinding.NativeObject);

            foreach (var field in fields)
            {
                var fieldLocation = field.Locations.FirstOrDefault(item => item.IsInSource) ?? controllerLocation;
                var dataAttributes = FindAttributes(field, surface.DataAttribute);
                var commandAttribute = FindAttribute(field, surface.CommandAttribute);

                if (field.IsStatic || field.IsConst)
                {
                    Add(result, UIBindingDiagnostics.InvalidDeclaration, fieldLocation,
                        $"Binding field '{controller.Name}.{field.Name}' must be an instance field.");
                    continue;
                }

                if (field.Type is not INamedTypeSymbol)
                {
                    Add(result, UIBindingDiagnostics.UnsupportedControl, fieldLocation,
                        $"Binding field '{controller.Name}.{field.Name}' has unsupported control type '{field.Type}'.");
                    continue;
                }

                var (control, controlType) = ResolveControl(field.Type);

                if (commandAttribute != null && dataAttributes.Count == 1 && !HasTargetArgument(dataAttributes[0]))
                {
                    var conflictLocation = AttributeLocation(dataAttributes[0], fieldLocation, cancellationToken);
                    Add(result, UIBindingDiagnostics.DuplicateTarget, conflictLocation,
                        $"Field '{controller.Name}.{field.Name}' cannot declare both [UIBindData] and [UIBindCommand].");
                    continue;
                }

                CommandBindingPlan? commandBinding = null;
                if (commandAttribute != null)
                {
                    var commandLocation = AttributeLocation(commandAttribute, fieldLocation, cancellationToken);
                    var commandMemberName = UniqueMemberName(field.Name, memberNames);
                    commandBinding = BuildCommandBinding(compilation, controller, model, field, commandAttribute, control,
                        commandMemberName, result.Diagnostics, commandLocation, cancellationToken);
                    if (commandBinding != null)
                        plan.Commands.Add(commandBinding);
                }

                if (dataAttributes.Count == 0)
                    continue;

                var fieldTargets = new HashSet<string>(StringComparer.Ordinal);
                var interactableTarget = commandBinding != null && commandBinding.HasCanExecute
                    ? EngineBinding.InteractableTargetFor(control)
                    : null;

                foreach (var dataAttribute in dataAttributes)
                {
                    var attrLocation = AttributeLocation(dataAttribute, fieldLocation, cancellationToken);
                    if (commandAttribute != null && !HasTargetArgument(dataAttribute))
                    {
                        Add(result, UIBindingDiagnostics.DuplicateTarget, attrLocation,
                            $"Field '{controller.Name}.{field.Name}' cannot combine a default [UIBindData] binding with [UIBindCommand]; specify an explicit Target or use separate fields.");
                        continue;
                    }

                    if (!TryReadTarget(dataAttribute, out var explicitTarget,
                            result.Diagnostics, attrLocation, controller, field))
                    {
                        continue;
                    }

                    var targetKey = explicitTarget ?? EngineBinding.DefaultTargetFor(control);
                    if (targetKey != null && !fieldTargets.Add(targetKey))
                    {
                        Add(result, UIBindingDiagnostics.DuplicateTarget, attrLocation,
                            $"Field '{controller.Name}.{field.Name}' binds target '{targetKey}' more than once.");
                        continue;
                    }

                    if (explicitTarget != null && interactableTarget != null && targetKey == interactableTarget)
                    {
                        Add(result, UIBindingDiagnostics.DuplicateTarget, attrLocation,
                            $"Field '{controller.Name}.{field.Name}' cannot bind target '{targetKey}' together with [UIBindCommand({commandBinding!.CommandTypeName})] because the command already controls interactability.");
                        continue;
                    }

                    var rawMemberName = explicitTarget != null ? field.Name + "_" + targetKey : field.Name;
                    var memberName = UniqueMemberName(rawMemberName, memberNames);
                    var binding = BuildDataBinding(compilation, controller, model, field, dataAttribute, control, controlType,
                        explicitTarget, nativeObject,
                        memberName, result.Diagnostics, attrLocation, cancellationToken);
                    if (binding == null)
                        continue;
                    if (binding.TwoWay && !twoWayProperties.Add(binding.PropertyPath))
                    {
                        var targetLabel = string.IsNullOrEmpty(binding.TargetName) ? "default" : binding.TargetName;
                        Add(result, UIBindingDiagnostics.DuplicateTarget, attrLocation,
                            $"TwoWay bindings for '{view.Name}.{binding.PropertyPath}' are ambiguous (conflict at '{controller.Name}.{field.Name}' target '{targetLabel}'); only one control target may write that property.");
                        continue;
                    }
                    plan.Data.Add(binding);
                }
            }

            if (!result.HasErrors)
                result.Plan = plan;
            return result;
        }

        private sealed class TargetMemberInfo
        {
            public string Name = string.Empty;
            public ITypeSymbol Type = null!;
            public bool Readable;
            public ISymbol Symbol = null!;
        }

        private static DataBindingPlan? BuildDataBinding(Compilation compilation, INamedTypeSymbol controller,
            ViewSourceModel model, IFieldSymbol field, AttributeData attribute, ControlKind control,
            INamedTypeSymbol? controlType, string? explicitTarget, INamedTypeSymbol? nativeObject,
            string memberName, List<Diagnostic> diagnostics, Location location, CancellationToken cancellationToken)
        {
            var rawPath = ViewSourceModel.ArgumentName(attribute, 0, cancellationToken);
            if (!TryParsePropertyPath(rawPath, controller, field, diagnostics, location, out var segments))
                return null;

            var propertyPath = string.Join(".", segments);
            var rootPropertyName = segments[0];
            var isNestedPath = segments.Length > 1;

            if (!TryReadMode(attribute, out var mode, out var modeReported))
            {
                if (modeReported)
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                        $"[UIBindData] on '{controller.Name}.{field.Name}' declares an invalid UIBindMode value.");
                }
                return null;
            }

            var hasExplicitTarget = explicitTarget != null;
            TargetMemberInfo? targetMember = null;
            var defaultTarget = EngineBinding.DefaultTargetFor(control);
            if (!hasExplicitTarget)
            {
                if (control == ControlKind.None)
                {
                    Add(diagnostics, UIBindingDiagnostics.UnsupportedControl, location,
                        $"Field '{controller.Name}.{field.Name}' has unsupported control type '{field.Type}'. Use a supported label, text input, check box or slider.");
                    return null;
                }

                if (control == ControlKind.Button)
                {
                    Add(diagnostics, UIBindingDiagnostics.UnsupportedControl, location,
                        $"Field '{controller.Name}.{field.Name}' is a Button; buttons raise commands, use [UIBindCommand] instead of [UIBindData].");
                    return null;
                }

                if (control == ControlKind.Text && mode == TwoWayMode)
                {
                    Add(diagnostics, UIBindingDiagnostics.UnsupportedMode, location,
                        $"Field '{controller.Name}.{field.Name}' binds display-only '{Describe(control)}' control as TwoWay; use UIBindMode.OneWay.");
                    return null;
                }
            }
            else
            {
                if (!TryResolveTargetMember(compilation, controller, field, explicitTarget!, out targetMember, out var targetError))
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location, targetError!);
                    return null;
                }

                var supportsTwoWay = (control == ControlKind.InputField || control == ControlKind.Toggle || control == ControlKind.Slider)
                    && defaultTarget != null
                    && string.Equals(targetMember!.Name, defaultTarget, StringComparison.Ordinal)
                    && IsDefaultControlMember(targetMember.Symbol, controlType)
                    && IsEventPayloadCompatible(compilation, SourceFor(control), targetMember.Type);
                if (mode == TwoWayMode && !supportsTwoWay)
                {
                    Add(diagnostics, UIBindingDiagnostics.UnsupportedMode, location,
                        $"Field '{controller.Name}.{field.Name}' binds target '{field.Type.Name}.{targetMember!.Name}' as TwoWay, but that target has no supported change event; use UIBindMode.OneWay.");
                    return null;
                }
            }

            List<PathSegmentPlan> pathSegments = new List<PathSegmentPlan>();
            ViewPropertyInfo? property;
            if (!isNestedPath)
            {
                property = model.FindProperty(rootPropertyName, compilation, controller, diagnostics, location, out var reported);
                if (property == null)
                {
                    if (!reported)
                    {
                        Add(diagnostics, UIBindingDiagnostics.MissingDeclaration, location,
                            $"Business view '{model.View.Name}' has no [ObservableProperty] source field generating property '{rootPropertyName}' and no readable member with that name.");
                    }
                    return null;
                }
            }
            else
            {
                if (!TryResolveNestedPath(compilation, controller, model, field, propertyPath, segments, memberName,
                        out pathSegments, out property, diagnostics, location))
                {
                    return null;
                }
            }

            var twoWay = mode == TwoWayMode;
            if (!UIBindingTransforms.TryReadOptions(attribute, controller, field, diagnostics, location, out var options))
                return null;

            if (options.HasConvertBack && !twoWay)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                    $"[UIBindData] ConvertBack on '{controller.Name}.{field.Name}' is only valid when Mode = UIBindMode.TwoWay.");
                return null;
            }

            if (twoWay && isNestedPath)
            {
                for (var i = 0; i < pathSegments.Count - 1; i++)
                {
                    if (pathSegments[i].ValueIsValueType)
                    {
                        Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                            $"TwoWay nested binding '{model.View.Name}.{propertyPath}' cannot write through value-type segment '{pathSegments[i].Name}' of type '{pathSegments[i].ValueType}'; use UIBindMode.OneWay or expose a reference type.");
                        return null;
                    }
                }
            }

            if (twoWay && !property!.Writable)
            {
                var message = property.IsBindable
                    ? $"TwoWay binding target '{model.View.Name}.{propertyPath}' is a read-only BindableProperty ('{property.SourceType}'); use UIBindMode.OneWay or expose IBindableProperty<T>."
                    : $"TwoWay binding target '{model.View.Name}.{propertyPath}' has no accessible setter.";
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location, message);
                return null;
            }

            var resolvedProperty = property!;
            var propertyName = propertyPath;

            var hasBoolMap = options.HasTrueValue || options.HasFalseValue;
            var hasEnumMap = options.HasMap;
            var hasDisplayTransform = UIBindingTransforms.HasAnyDisplayTransform(options);

            ValueConversion? writeConversion = null;
            var source = hasExplicitTarget && !twoWay ? ValueSourceKind.None : SourceFor(control);
            if (twoWay)
            {
                if (options.HasConvertBack)
                {
                    var controlValueType = compilation.GetSpecialType(source switch
                    {
                        ValueSourceKind.String => SpecialType.System_String,
                        ValueSourceKind.Bool => SpecialType.System_Boolean,
                        ValueSourceKind.Float => SpecialType.System_Single,
                        _ => SpecialType.System_Object,
                    });
                    if (!UIBindingTransforms.TryBuildReverseConverter(compilation, controller, field, model.View,
                            propertyName!, controlValueType, resolvedProperty.Type, options, diagnostics, location, out writeConversion))
                    {
                        return null;
                    }
                }
                else if (hasBoolMap || hasEnumMap || options.HasConverter)
                {
                    Add(diagnostics, UIBindingDiagnostics.UnsupportedMode, location,
                        $"TwoWay binding on '{controller.Name}.{field.Name}' uses a one-way display transform without ConvertBack; use UIBindMode.OneWay or specify ConvertBack.");
                    return null;
                }
                else if (options.Invert)
                {
                    if (source != ValueSourceKind.Bool || resolvedProperty.Type.SpecialType != SpecialType.System_Boolean)
                    {
                        Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                            $"TwoWay binding with Invert on '{controller.Name}.{field.Name}' requires a bool Toggle and bool property '{model.View.Name}.{propertyName}'.");
                        return null;
                    }
                    writeConversion = new ValueConversion { TargetType = resolvedProperty.Type, Expression = "!__value" };
                }
                else
                {
                    writeConversion = ValueConversion.Create(source, resolvedProperty.Type);
                    if (writeConversion == null)
                    {
                        Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                            $"TwoWay binding target '{model.View.Name}.{propertyName}' of type '{resolvedProperty.Type}' cannot be written from '{Describe(control)}' value '{Describe(source)}'.");
                        return null;
                    }
                }
            }

            var format = options.HasFormat ? options.Format : null;
            DisplayTransformPlan transform;
            if (!hasExplicitTarget)
            {
                var effectiveTargetType = control switch
                {
                    ControlKind.Toggle => compilation.GetSpecialType(SpecialType.System_Boolean),
                    ControlKind.Slider => compilation.GetSpecialType(SpecialType.System_Single),
                    _ => compilation.GetSpecialType(SpecialType.System_String),
                };

                if (hasDisplayTransform)
                {
                    if (!UIBindingTransforms.TryBuildDisplayTransform(compilation, controller, model.View, field,
                            propertyName!, resolvedProperty.Type, effectiveTargetType, hasExplicitTarget: false, control,
                            options, diagnostics, location, out transform))
                    {
                        return null;
                    }
                }
                else
                {
                    transform = new DisplayTransformPlan();
                    if (control == ControlKind.Toggle && resolvedProperty.Type.SpecialType != SpecialType.System_Boolean)
                    {
                        Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                            $"Toggle binding target '{model.View.Name}.{propertyName}' must be bool, but is '{resolvedProperty.Type}'.");
                        return null;
                    }

                    if (control == ControlKind.Slider && resolvedProperty.Type.SpecialType != SpecialType.System_Single &&
                        resolvedProperty.Type.SpecialType != SpecialType.System_Int32 && resolvedProperty.Type.SpecialType != SpecialType.System_Double &&
                        resolvedProperty.Type.SpecialType != SpecialType.System_Int64)
                    {
                        Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                            $"Slider binding target '{model.View.Name}.{propertyName}' must be float or int, but is '{resolvedProperty.Type}'.");
                        return null;
                    }

                    if (format != null && (control == ControlKind.Toggle || control == ControlKind.Slider))
                    {
                        Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                            $"Binding target on '{controller.Name}.{field.Name}' of type '{effectiveTargetType}' cannot accept formatted string from '{model.View.Name}.{propertyName}'.");
                        return null;
                    }
                }
            }
            else
            {
                var targetType = targetMember!.Type;
                if (hasDisplayTransform)
                {
                    if (!UIBindingTransforms.TryBuildDisplayTransform(compilation, controller, model.View, field,
                            propertyName!, resolvedProperty.Type, targetType, hasExplicitTarget: true, control,
                            options, diagnostics, location, out transform))
                    {
                        return null;
                    }
                }
                else
                {
                    transform = new DisplayTransformPlan();
                    var effectiveSourceType = format != null
                        ? compilation.GetSpecialType(SpecialType.System_String)
                        : resolvedProperty.Type;
                    if (effectiveSourceType.TypeKind == TypeKind.Error || targetType.TypeKind == TypeKind.Error)
                    {
                        Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                            $"Binding target '{field.Type.Name}.{targetMember.Name}' of type '{targetType}' on '{controller.Name}.{field.Name}' cannot accept '{effectiveSourceType}' from '{model.View.Name}.{propertyName}'.");
                        return null;
                    }

                    var conversion = compilation.ClassifyConversion(effectiveSourceType, targetType);
                    if (!conversion.Exists || !conversion.IsImplicit)
                    {
                        var sourceDesc = format != null ? "formatted string" : $"type '{resolvedProperty.Type}'";
                        Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                            $"Binding target '{field.Type.Name}.{targetMember.Name}' of type '{targetType}' on '{controller.Name}.{field.Name}' cannot accept {sourceDesc} from '{model.View.Name}.{propertyName}'.");
                        return null;
                    }
                }
            }

            var isBindable = resolvedProperty.IsBindable;
            if (isNestedPath)
            {
                var leafSegment = pathSegments[pathSegments.Count - 1];
                if (twoWay && leafSegment.IsBindable)
                {
                    leafSegment.BindableWriteFlagField = "__writing" + memberName;
                    leafSegment.BindableWrittenValueField = "__written" + memberName;
                }
                ReportNonObservableSegments(propertyPath, pathSegments, controller, field, diagnostics, location);
            }

            var resultPlan = new DataBindingPlan
            {
                Field = field,
                FieldName = EscapeIdentifier(field.Name),
                MemberName = memberName,
                Control = control,
                TargetName = hasExplicitTarget ? targetMember!.Name : (defaultTarget ?? string.Empty),
                HasExplicitTarget = hasExplicitTarget,
                TargetType = hasExplicitTarget ? targetMember!.Type : null,
                TargetReadable = hasExplicitTarget && targetMember!.Readable,
                FieldIsNativeObject = nativeObject != null && ViewSourceModel.DerivesFrom(field.Type, nativeObject),
                PropertyName = rootPropertyName,
                PropertyPath = propertyPath,
                PropertyType = resolvedProperty.Type,
                TwoWay = twoWay,
                IsBindable = isBindable,
                BindableInterfaceExpression = isBindable ? Qualified(resolvedProperty.BindableInterfaceType!) : null,
                FormatLiteral = format == null ? null : SymbolDisplay.FormatLiteral(format, quote: true),
                Transform = transform,
                Source = source,
                WriteConversion = writeConversion,
                RefreshMethod = "__RefreshData" + memberName,
                HandlerMethod = twoWay && source != ValueSourceKind.None ? "__OnData" + memberName + "ValueChanged" : null,
                BindableSourceField = !isNestedPath && isBindable ? "__bindableSource_" + memberName : null,
                BindableHandlerField = !isNestedPath && isBindable ? "__bindableHandler_" + memberName : null,
                BindableSyncMethod = !isNestedPath && isBindable ? "__SyncBindable" + memberName : null,
                BindableWriteFlagField = !isNestedPath && isBindable && twoWay ? "__writing" + memberName : null,
                BindableWrittenValueField = !isNestedPath && isBindable && twoWay ? "__written" + memberName : null,
            };
            resultPlan.PathSegments.AddRange(pathSegments);
            return resultPlan;
        }

        private static bool TryParsePropertyPath(string? rawPath, INamedTypeSymbol controller, IFieldSymbol field,
            List<Diagnostic> diagnostics, Location location, out string[] segments)
        {
            segments = Array.Empty<string>();
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                    $"[UIBindData] on '{controller.Name}.{field.Name}' needs a non-empty View property name or dot-separated path, for example nameof(MyView.Title) or \"SelectedItem.Name\".");
                return false;
            }

            if (rawPath!.IndexOf('?') >= 0)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                    $"[UIBindData] path '{rawPath}' on '{controller.Name}.{field.Name}' must use dot-separated syntax (for example \"SelectedItem.Name\") instead of '?.'; null intermediates automatically clear the display.");
                return false;
            }

            if (rawPath.IndexOf('.') < 0)
            {
                segments = new[] { rawPath };
                return true;
            }

            var parts = rawPath.Split('.');
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (part.Length == 0 || part != part.Trim() || !SyntaxFacts.IsValidIdentifier(part))
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                        $"[UIBindData] nested path '{rawPath}' on '{controller.Name}.{field.Name}' contains invalid segment '{part}'; use dot-separated C# member identifiers such as \"SelectedItem.Stats.Name\".");
                    return false;
                }
            }

            segments = parts;
            return true;
        }

        private static bool TryResolveNestedPath(Compilation compilation, INamedTypeSymbol controller,
            ViewSourceModel model, IFieldSymbol field, string propertyPath, string[] segments, string memberName,
            out List<PathSegmentPlan> planSegments, out ViewPropertyInfo? leafInfo,
            List<Diagnostic> diagnostics, Location location)
        {
            planSegments = new List<PathSegmentPlan>(segments.Length);
            leafInfo = null;

            var auiView = compilation.GetTypeByMetadataName(AUIViewName);
            var inpc = compilation.GetTypeByMetadataName("System.ComponentModel.INotifyPropertyChanged");

            var rootName = segments[0];
            var root = model.FindProperty(rootName, compilation, controller, diagnostics, location, out var rootReported);
            if (root == null)
            {
                if (!rootReported)
                {
                    Add(diagnostics, UIBindingDiagnostics.MissingDeclaration, location,
                        $"Nested binding path '{model.View.Name}.{propertyPath}' failed at segment '{rootName}' on type '{model.View.Name}': no [ObservableProperty] member or readable instance member with that name was found.");
                }
                return false;
            }

            var rootMemberType = root.IsBindable ? root.SourceType! : root.Type;
            if (!IsSupportedPathType(rootMemberType, out var typeReason) || !IsSupportedPathType(root.Type, out typeReason))
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"Nested binding path '{model.View.Name}.{propertyPath}' uses unsupported {typeReason} type at segment '{rootName}'.");
                return false;
            }

            UnwrapNullableStruct(root.Type, out var rootUnwrapped, out var rootIsNullableStruct);
            var rootSegment = new PathSegmentPlan
            {
                Index = 0,
                Name = rootName,
                EscapedName = EscapeIdentifier(rootName),
                OwnerType = model.View,
                OwnerIsValueType = false,
                OwnerIsNullableStruct = false,
                OwnerIsAuiView = true,
                OwnerHasInpc = false,
                IsBindable = root.IsBindable,
                BindableInterfaceType = root.BindableInterfaceType,
                BindableInterfaceExpression = root.IsBindable ? Qualified(root.BindableInterfaceType!) : null,
                MemberType = rootMemberType,
                ValueType = root.Type,
                ValueIsValueType = root.Type.IsValueType,
                ValueIsNullableStruct = rootIsNullableStruct,
                UnwrappedValueType = rootIsNullableStruct ? rootUnwrapped : null,
                Writable = root.Writable,
                IsGeneratedObservable = root.Generated,
            };
            if (rootSegment.IsBindable)
            {
                rootSegment.BindableSourceField = "__pathBindable_" + memberName + "_0";
                rootSegment.BindableHandlerField = "__pathBindableHandler_" + memberName + "_0";
                rootSegment.BindableSyncMethod = "__SyncPathBindable_" + memberName + "_0";
            }
            planSegments.Add(rootSegment);

            for (var i = 1; i < segments.Length; i++)
            {
                var prev = planSegments[i - 1];
                var ownerType = prev.UnwrappedValueType ?? prev.ValueType;
                if (ownerType is not INamedTypeSymbol namedOwner)
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                        $"Nested binding path '{model.View.Name}.{propertyPath}' cannot traverse segment '{segments[i]}' on non-named type '{ownerType}'.");
                    return false;
                }

                var segName = segments[i];
                var ownerIsValueType = namedOwner.IsValueType;
                var ownerIsAuiView = !ownerIsValueType && auiView != null && ViewSourceModel.DerivesFrom(namedOwner, auiView);
                ITypeSymbol memberType;
                bool memberWritable;
                string resolvedName;
                if (ownerIsAuiView && TryFindGeneratedObservableOnView(compilation, controller, namedOwner, auiView!, segName,
                        out var genType, out var genWritable, out var genName))
                {
                    memberType = genType!;
                    memberWritable = genWritable;
                    resolvedName = genName!;
                }
                else
                {
                    var found = FindAccessibleTargetSymbol(compilation, controller, namedOwner, segName, out var ambiguous);
                    if (ambiguous)
                    {
                        Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                            $"Nested binding path '{model.View.Name}.{propertyPath}' is ambiguous at segment '{segName}' on type '{namedOwner}'.");
                        return false;
                    }

                    if (found == null)
                    {
                        Add(diagnostics, UIBindingDiagnostics.MissingDeclaration, location,
                            $"Nested binding path '{model.View.Name}.{propertyPath}' failed at segment '{segName}' on type '{namedOwner}': no accessible readable instance property or field named '{segName}' was found.");
                        return false;
                    }

                    resolvedName = found.Name;
                    if (found is IPropertySymbol prop)
                    {
                        if (prop.IsIndexer || prop.IsStatic)
                        {
                            Add(diagnostics, UIBindingDiagnostics.MissingDeclaration, location,
                                $"Nested binding path '{model.View.Name}.{propertyPath}' segment '{segName}' on type '{namedOwner}' must be a non-indexer instance property or field.");
                            return false;
                        }
                        var getter = EffectiveAccessor(prop, getter: true);
                        if (getter == null || !compilation.IsSymbolAccessibleWithin(getter, controller, throughType: namedOwner))
                        {
                            Add(diagnostics, UIBindingDiagnostics.MissingDeclaration, location,
                                $"Nested binding path '{model.View.Name}.{propertyPath}' segment '{segName}' on type '{namedOwner}' has no accessible getter.");
                            return false;
                        }
                        var setter = EffectiveAccessor(prop, getter: false);
                        memberType = prop.Type;
                        memberWritable = setter != null && !setter.IsInitOnly &&
                            compilation.IsSymbolAccessibleWithin(setter, controller, throughType: namedOwner);
                    }
                    else if (found is IFieldSymbol fld)
                    {
                        if (fld.IsStatic || fld.IsConst)
                        {
                            Add(diagnostics, UIBindingDiagnostics.MissingDeclaration, location,
                                $"Nested binding path '{model.View.Name}.{propertyPath}' segment '{segName}' on type '{namedOwner}' must be an instance property or field.");
                            return false;
                        }
                        memberType = fld.Type;
                        memberWritable = !fld.IsReadOnly;
                    }
                    else
                    {
                        Add(diagnostics, UIBindingDiagnostics.MissingDeclaration, location,
                            $"Nested binding path '{model.View.Name}.{propertyPath}' segment '{segName}' on type '{namedOwner}' must be a readable instance property or field.");
                        return false;
                    }
                }

                if (!IsSupportedPathType(memberType, out typeReason))
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                        $"Nested binding path '{model.View.Name}.{propertyPath}' uses unsupported {typeReason} type '{memberType}' at segment '{segName}'.");
                    return false;
                }

                var isBindable = ViewSourceModel.TryResolveBindableProperty(compilation, memberType,
                    out var bindableInterface, out var bindableValueType, out var bindableWritable, out var bindableError);
                if (isBindable && bindableError != null)
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                        $"Nested binding path '{model.View.Name}.{propertyPath}' has ambiguous BindableProperty interfaces at segment '{segName}': {bindableError}");
                    return false;
                }

                var valueType = isBindable ? bindableValueType! : memberType;
                if (isBindable && !IsSupportedPathType(valueType, out typeReason))
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                        $"Nested binding path '{model.View.Name}.{propertyPath}' uses unsupported {typeReason} type '{valueType}' at segment '{segName}'.");
                    return false;
                }

                UnwrapNullableStruct(valueType, out var unwrapped, out var isNullableStruct);
                var ownerHasInpc = !ownerIsValueType && !ownerIsAuiView && inpc != null &&
                    ViewSourceModel.DerivesFrom(namedOwner, inpc);

                var segPlan = new PathSegmentPlan
                {
                    Index = i,
                    Name = resolvedName,
                    EscapedName = EscapeIdentifier(resolvedName),
                    OwnerType = namedOwner,
                    OwnerIsValueType = ownerIsValueType,
                    OwnerIsNullableStruct = prev.ValueIsNullableStruct,
                    OwnerIsAuiView = ownerIsAuiView,
                    OwnerHasInpc = ownerHasInpc,
                    IsBindable = isBindable,
                    BindableInterfaceType = bindableInterface,
                    BindableInterfaceExpression = isBindable ? Qualified(bindableInterface!) : null,
                    MemberType = memberType,
                    ValueType = valueType,
                    ValueIsValueType = valueType.IsValueType,
                    ValueIsNullableStruct = isNullableStruct,
                    UnwrappedValueType = isNullableStruct ? unwrapped : null,
                    Writable = isBindable ? bindableWritable : memberWritable,
                };
                if (segPlan.NeedsOwnerSync)
                {
                    segPlan.OwnerField = "__pathOwner_" + memberName + "_" + i;
                    segPlan.OwnerHandlerField = "__pathOwnerHandler_" + memberName + "_" + i;
                    segPlan.OwnerSyncMethod = "__SyncPathOwner_" + memberName + "_" + i;
                }
                if (segPlan.IsBindable)
                {
                    segPlan.BindableSourceField = "__pathBindable_" + memberName + "_" + i;
                    segPlan.BindableHandlerField = "__pathBindableHandler_" + memberName + "_" + i;
                    segPlan.BindableSyncMethod = "__SyncPathBindable_" + memberName + "_" + i;
                }
                planSegments.Add(segPlan);
            }

            var leaf = planSegments[planSegments.Count - 1];
            leafInfo = new ViewPropertyInfo
            {
                Name = propertyPath,
                Type = leaf.ValueType,
                SourceType = leaf.IsBindable ? leaf.MemberType : null,
                BindableInterfaceType = leaf.BindableInterfaceType,
                Writable = leaf.Writable,
                Generated = false,
                IsBindable = leaf.IsBindable,
            };
            return true;
        }

        private static bool TryFindGeneratedObservableOnView(Compilation compilation, INamedTypeSymbol controller,
            INamedTypeSymbol owner, INamedTypeSymbol auiView, string propertyName,
            out ITypeSymbol? memberType, out bool writable, out string? resolvedName)
        {
            memberType = null;
            writable = false;
            resolvedName = null;
            var observableAttribute = compilation.GetTypeByMetadataName("ObFramework.Plugins.UI.ObservablePropertyAttribute");
            if (observableAttribute == null)
                return false;

            for (var current = owner; current != null && ViewSourceModel.DerivesFrom(current, auiView); current = current.BaseType)
            {
                if (current.DeclaringSyntaxReferences.Length == 0)
                    continue;
                foreach (var member in current.GetMembers())
                {
                    if (member is IFieldSymbol field && !field.IsStatic && !field.IsConst && !field.IsReadOnly &&
                        ViewSourceModel.HasAttribute(field, observableAttribute) &&
                        ViewSourceModel.PropertyNameFor(field.Name) == propertyName)
                    {
                        memberType = field.Type;
                        writable = true;
                        resolvedName = propertyName;
                        return true;
                    }
                    if (member is IPropertySymbol property && !property.IsStatic && !property.IsIndexer &&
                        property.Name == propertyName && ViewSourceModel.HasAttribute(property, observableAttribute) &&
                        property.GetMethod != null &&
                        compilation.IsSymbolAccessibleWithin(property.GetMethod, controller, throughType: owner))
                    {
                        memberType = property.Type;
                        writable = false;
                        resolvedName = property.Name;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsSupportedPathType(ITypeSymbol type, out string reason)
        {
            if (type.TypeKind == TypeKind.Error)
            {
                reason = "error";
                return false;
            }
            if (type.TypeKind == TypeKind.Pointer || type.TypeKind == TypeKind.FunctionPointer)
            {
                reason = "pointer";
                return false;
            }
            if (type.TypeKind == TypeKind.Dynamic)
            {
                reason = "dynamic";
                return false;
            }
            if (type.IsRefLikeType)
            {
                reason = "ref-like";
                return false;
            }
            reason = string.Empty;
            return true;
        }

        private static void UnwrapNullableStruct(ITypeSymbol type, out ITypeSymbol? underlying, out bool isNullableStruct)
        {
            if (type is INamedTypeSymbol named &&
                named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                named.TypeArguments.Length == 1)
            {
                underlying = named.TypeArguments[0];
                isNullableStruct = true;
                return;
            }
            underlying = null;
            isNullableStruct = false;
        }

        private static void ReportNonObservableSegments(string propertyPath, List<PathSegmentPlan> segments,
            INamedTypeSymbol controller, IFieldSymbol field, List<Diagnostic> diagnostics, Location location)
        {
            List<string>? plain = null;
            for (var i = 1; i < segments.Count; i++)
            {
                var segment = segments[i];
                if (!segment.IsNonObservable)
                    continue;
                var label = segment.OwnerIsValueType
                    ? $"{segment.OwnerType.Name}.{segment.Name} (value type)"
                    : $"{segment.OwnerType.Name}.{segment.Name}";
                (plain ??= new List<string>()).Add(label);
            }
            if (plain == null)
                return;

            Add(diagnostics, UIBindingDiagnostics.NonObservablePathMember, location,
                $"Nested binding path '{propertyPath}' on '{controller.Name}.{field.Name}' traverses non-observable member(s): {string.Join(", ", plain)}. " +
                "In-place changes will not update the control automatically; refresh explicitly by replacing an observed ancestor, raising PropertyChanged, implementing INotifyPropertyChanged, exposing IReadonlyBindableProperty<T>/IBindableProperty<T>, or calling RefreshBindings().");
        }

        private static CommandBindingPlan? BuildCommandBinding(Compilation compilation, INamedTypeSymbol controller,
            ViewSourceModel model, IFieldSymbol field, AttributeData attribute, ControlKind control, string memberName,
            List<Diagnostic> diagnostics, Location location, CancellationToken cancellationToken)
        {
            var typeName = ViewSourceModel.ArgumentName(attribute, 0, cancellationToken);
            if (string.IsNullOrEmpty(typeName) || typeName!.Length <= "Command".Length ||
                !typeName.EndsWith("Command", StringComparison.Ordinal))
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                    $"[UIBindCommand] on '{controller.Name}.{field.Name}' needs a nested command type name ending in 'Command', for example nameof(MyView.SubmitCommand).");
                return null;
            }

            if (control == ControlKind.None || control == ControlKind.Text)
            {
                Add(diagnostics, UIBindingDiagnostics.UnsupportedControl, location,
                    $"Field '{controller.Name}.{field.Name}' of type '{field.Type}' cannot raise command events. Supported command controls: {EngineBinding.CommandControls}.");
                return null;
            }

            var source = SourceFor(control);
            var command = model.FindCommand(controller, compilation, typeName!, diagnostics, location);
            if (command == null)
            {
                Add(diagnostics, UIBindingDiagnostics.MissingDeclaration, location,
                    $"Business view '{model.View.Name}' declares neither a [RelayCommand] method generating '{typeName}' nor a nested hand-written command type with that name.");
                return null;
            }

            var plan = new CommandBindingPlan
            {
                Field = field,
                FieldName = EscapeIdentifier(field.Name),
                MemberName = memberName,
                Control = control,
                Source = source,
                CommandTypeName = typeName!,
                CommandTypeExpression = Qualified(model.View) + "." + typeName,
                Async = command.Async,
                IsUICommand = command.IsUICommand,
                HasCanExecute = command.IsUICommand,
                HasRunningCheck = command.IsUICommand && command.Async,
                HandlerMethod = "__OnCommand" + memberName,
                RefreshMethod = "__RefreshCommand" + memberName,
                RefreshOnAnyCommandStateChange = !command.Generated && command.IsUICommand,
            };

            if (command.Generated)
            {
                if (source == ValueSourceKind.None && command.HasValue)
                {
                    Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                        $"Button-bound command '{model.View.Name}.{typeName}' takes a value parameter, but a button click has no event value.");
                    return null;
                }

                if (command.HasValue)
                {
                    var conversion = ValueConversion.Create(source, command.ValueType);
                    if (conversion == null)
                    {
                        Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                            $"Command '{model.View.Name}.{typeName}' parameter of type '{command.ValueType}' cannot accept a '{Describe(source)}' event value from '{Describe(control)}'.");
                        return null;
                    }
                    plan.Conversion = conversion;
                    plan.DispatchTakesView = true;
                    plan.DispatchNeedsValue = true;
                    plan.RefreshTakesView = true;
                    plan.RefreshNeedsValue = true;
                    plan.HasStoredValue = true;
                    plan.StoredValueType = conversion.TargetType;
                    plan.StoredValueFieldName = "__value" + memberName;
                }
                else
                {
                    plan.DispatchTakesView = true;
                    plan.DispatchNeedsValue = false;
                    plan.RefreshTakesView = true;
                    plan.RefreshNeedsValue = false;
                }
                return plan;
            }

            return BuildHandWrittenCommandBinding(plan, command, diagnostics, location);
        }

        private static CommandBindingPlan? BuildHandWrittenCommandBinding(CommandBindingPlan plan, ViewCommandInfo command,
            List<Diagnostic> diagnostics, Location location)
        {
            var source = plan.Source;
            ValueConversion? conversion = null;

            if (source == ValueSourceKind.None)
            {
                if (command.HasViewConstructor)
                {
                    plan.DispatchTakesView = true;
                }
                else if (command.HasParameterlessConstructor)
                {
                    plan.DispatchTakesView = false;
                }
                else
                {
                    Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                        $"Hand-written command '{plan.CommandTypeName}' has no public constructor compatible with a button click; expected (View) or () .");
                    return null;
                }
            }
            else
            {
                if (command.HasViewValueConstructor)
                {
                    conversion = ValueConversion.Create(source, command.ViewValueConstructorType);
                }

                if (conversion != null)
                {
                    plan.DispatchTakesView = true;
                    plan.DispatchNeedsValue = true;
                    plan.RefreshTakesView = true;
                    plan.RefreshNeedsValue = true;
                    plan.HasStoredValue = true;
                    plan.StoredValueType = conversion.TargetType;
                    plan.StoredValueFieldName = "__value" + plan.MemberName;
                }
                else if (command.HasValueConstructor && (conversion = ValueConversion.Create(source, command.ValueConstructorType)) != null)
                {
                    plan.DispatchNeedsValue = true;
                    plan.RefreshNeedsValue = true;
                    plan.HasStoredValue = true;
                    plan.StoredValueType = conversion.TargetType;
                    plan.StoredValueFieldName = "__value" + plan.MemberName;
                }
                else if (command.HasViewConstructor)
                {
                    plan.DispatchTakesView = true;
                }
                else if (command.HasParameterlessConstructor)
                {
                    plan.DispatchNeedsValue = false;
                }
                else
                {
                    Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                        $"Hand-written command '{plan.CommandTypeName}' has no public constructor accepting a '{Describe(source)}' event value.");
                    return null;
                }
            }

            plan.Conversion = conversion;

            if (!plan.IsUICommand)
                return plan;

            // Interactable refresh needs a command instance; prefer a constructor that needs no value.
            if (command.HasViewConstructor || command.HasParameterlessConstructor)
            {
                plan.RefreshNeedsValue = false;
                plan.RefreshTakesView = command.HasViewConstructor;
                return plan;
            }

            if (plan.HasStoredValue && plan.DispatchNeedsValue)
                return plan;

            Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                $"Hand-written command '{plan.CommandTypeName}' exposes CanExecute state but cannot be constructed without an event value, so interactable refresh is not possible.");
            return null;
        }

        private static ValueSourceKind SourceFor(ControlKind control)
        {
            switch (control)
            {
                case ControlKind.InputField:
                    return ValueSourceKind.String;
                case ControlKind.Toggle:
                    return ValueSourceKind.Bool;
                case ControlKind.Slider:
                    return ValueSourceKind.Float;
                default:
                    return ValueSourceKind.None;
            }
        }

        private static bool HasSurfaceAttribute(IFieldSymbol field, UIBindingSurface surface) =>
            ViewSourceModel.HasAttribute(field, surface.DataAttribute) ||
            ViewSourceModel.HasAttribute(field, surface.CommandAttribute);

        private static List<AttributeData> FindAttributes(ISymbol member, INamedTypeSymbol? attribute)
        {
            var result = new List<AttributeData>();
            if (attribute == null)
                return result;
            foreach (var item in member.GetAttributes())
            {
                if (ViewSourceModel.Same(item.AttributeClass, attribute))
                    result.Add(item);
            }
            return result;
        }

        private static Location AttributeLocation(AttributeData attribute, Location fallback, CancellationToken cancellationToken) =>
            attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken).GetLocation() ?? fallback;

        private static bool HasTargetArgument(AttributeData attribute)
        {
            foreach (var named in attribute.NamedArguments)
            {
                if (named.Key == "Target" &&
                    (named.Value.Kind == TypedConstantKind.Error || named.Value.Value != null))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TryReadTarget(AttributeData attribute, out string? target,
            List<Diagnostic> diagnostics, Location location, INamedTypeSymbol controller, IFieldSymbol field)
        {
            target = null;
            foreach (var named in attribute.NamedArguments)
            {
                if (named.Key != "Target")
                    continue;
                if (named.Value.Kind == TypedConstantKind.Error)
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                        $"[UIBindData] on '{controller.Name}.{field.Name}' has an invalid Target constant expression.");
                    return false;
                }
                if (named.Value.Value == null)
                    return true;
                if (named.Value.Value is not string raw || string.IsNullOrWhiteSpace(raw) ||
                    raw != raw.Trim() || !SyntaxFacts.IsValidIdentifier(raw))
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                        $"[UIBindData] on '{controller.Name}.{field.Name}' requires Target to be a valid property or field identifier.");
                    return false;
                }
                target = raw;
            }
            return true;
        }

        private static bool TryResolveTargetMember(Compilation compilation, INamedTypeSymbol controller,
            IFieldSymbol field, string targetName, out TargetMemberInfo? info, out string? error)
        {
            info = null;
            error = null;
            var named = (INamedTypeSymbol)field.Type;
            var found = FindAccessibleTargetSymbol(compilation, controller, named, targetName, out var ambiguous);
            if (ambiguous)
            {
                error = $"Binding target '{named.Name}.{targetName}' on '{controller.Name}.{field.Name}' is ambiguous across inherited interfaces.";
                return false;
            }
            if (found == null)
            {
                error = $"Binding target '{named.Name}.{targetName}' on '{controller.Name}.{field.Name}' was not found or is not accessible.";
                return false;
            }

            if (found is IPropertySymbol property)
            {
                if (property.IsIndexer)
                {
                    error = $"Binding target '{named.Name}.{targetName}' on '{controller.Name}.{field.Name}' must be a non-indexer property or field.";
                    return false;
                }
                if (property.IsStatic)
                {
                    error = $"Binding target '{named.Name}.{targetName}' on '{controller.Name}.{field.Name}' must be an instance member.";
                    return false;
                }
                var setter = EffectiveAccessor(property, getter: false);
                if (setter == null || setter.IsInitOnly || !compilation.IsSymbolAccessibleWithin(setter, controller, throughType: named))
                {
                    error = $"Binding target '{named.Name}.{targetName}' on '{controller.Name}.{field.Name}' is not writable (no accessible setter).";
                    return false;
                }
                if (named.IsValueType && field.IsReadOnly)
                {
                    error = $"Binding target '{named.Name}.{targetName}' on readonly value-type field '{controller.Name}.{field.Name}' is not writable.";
                    return false;
                }
                var getter = EffectiveAccessor(property, getter: true);
                var readable = getter != null &&
                    compilation.IsSymbolAccessibleWithin(getter, controller, throughType: named) &&
                    SupportsEqualityComparer(property.Type);
                info = new TargetMemberInfo
                {
                    Name = property.Name,
                    Type = property.Type,
                    Readable = readable,
                    Symbol = property,
                };
                return true;
            }

            if (found is IFieldSymbol targetField)
            {
                if (targetField.IsStatic || targetField.IsConst)
                {
                    error = $"Binding target '{named.Name}.{targetName}' on '{controller.Name}.{field.Name}' must be an instance member.";
                    return false;
                }
                if (targetField.IsReadOnly || (named.IsValueType && field.IsReadOnly))
                {
                    error = $"Binding target '{named.Name}.{targetName}' on '{controller.Name}.{field.Name}' is read-only.";
                    return false;
                }
                info = new TargetMemberInfo
                {
                    Name = targetField.Name,
                    Type = targetField.Type,
                    Readable = SupportsEqualityComparer(targetField.Type),
                    Symbol = targetField,
                };
                return true;
            }

            error = $"Binding target '{named.Name}.{targetName}' on '{controller.Name}.{field.Name}' must be a writable instance property or field.";
            return false;
        }

        private static ISymbol? FindAccessibleTargetSymbol(Compilation compilation, INamedTypeSymbol controller,
            INamedTypeSymbol fieldType, string name, out bool ambiguous)
        {
            ambiguous = false;
            for (var current = fieldType; current != null; current = current.BaseType)
            {
                foreach (var member in current.GetMembers(name))
                {
                    if (member is IMethodSymbol { MethodKind: not MethodKind.Ordinary })
                        continue;
                    if (compilation.IsSymbolAccessibleWithin(member, controller, throughType: fieldType))
                        return member;
                }
            }

            if (fieldType.TypeKind != TypeKind.Interface)
                return null;

            var matches = new List<(INamedTypeSymbol Interface, ISymbol Member)>();
            foreach (var iface in fieldType.AllInterfaces)
            {
                foreach (var member in iface.GetMembers(name))
                {
                    if (member is IMethodSymbol { MethodKind: not MethodKind.Ordinary })
                        continue;
                    if (compilation.IsSymbolAccessibleWithin(member, controller, throughType: fieldType))
                    {
                        matches.Add((iface, member));
                        break;
                    }
                }
            }

            if (matches.Count == 0)
                return null;

            // Drop base interface matches that are hidden by a more-derived interface in matches.
            var unhidden = matches.Where(candidate =>
                !matches.Any(other =>
                    !ViewSourceModel.Same(other.Interface, candidate.Interface) &&
                    other.Interface.AllInterfaces.Any(baseIface => ViewSourceModel.Same(baseIface, candidate.Interface)))).ToList();
            if (unhidden.Count > 1)
            {
                ambiguous = true;
                return null;
            }
            return unhidden[0].Member;
        }

        private static IMethodSymbol? EffectiveAccessor(IPropertySymbol property, bool getter)
        {
            for (var current = property; current != null; current = current.OverriddenProperty)
            {
                var accessor = getter ? current.GetMethod : current.SetMethod;
                if (accessor != null)
                    return accessor;
            }
            return null;
        }

        private static AttributeData? FindAttribute(ISymbol member, INamedTypeSymbol? attribute)
        {
            if (attribute == null)
                return null;
            foreach (var item in member.GetAttributes())
            {
                if (ViewSourceModel.Same(item.AttributeClass, attribute))
                    return item;
            }
            return null;
        }

        private static bool TryReadMode(AttributeData attribute, out int mode, out bool reported)
        {
            mode = OneWayMode;
            reported = false;
            foreach (var named in attribute.NamedArguments)
            {
                if (named.Key != "Mode")
                    continue;
                if (named.Value.Value is not int raw || (raw != OneWayMode && raw != TwoWayMode))
                {
                    reported = true;
                    return false;
                }
                mode = raw;
            }
            return true;
        }

        private static bool SupportsEqualityComparer(ITypeSymbol type) =>
            !type.IsRefLikeType && type.TypeKind != TypeKind.Pointer && type.TypeKind != TypeKind.FunctionPointer;

        private static bool IsDefaultControlMember(ISymbol member, INamedTypeSymbol? controlType)
        {
            if (controlType == null)
                return false;
            if (member is IPropertySymbol property)
            {
                // Walk overrides so an overridden base property still maps to the native event,
                // while a hiding `new` property declared on a subclass is rejected.
                for (var current = property; current != null; current = current.OverriddenProperty)
                {
                    if (ViewSourceModel.DerivesFrom(controlType, current.ContainingType))
                        return true;
                }
                return false;
            }
            return ViewSourceModel.DerivesFrom(controlType, member.ContainingType);
        }

        private static bool IsEventPayloadCompatible(Compilation compilation, ValueSourceKind source, ITypeSymbol targetType)
        {
            var special = source switch
            {
                ValueSourceKind.String => SpecialType.System_String,
                ValueSourceKind.Bool => SpecialType.System_Boolean,
                ValueSourceKind.Float => SpecialType.System_Single,
                _ => SpecialType.None,
            };
            if (special == SpecialType.None || targetType.TypeKind == TypeKind.Error)
                return false;
            var payload = compilation.GetSpecialType(special);
            var conversion = compilation.ClassifyConversion(payload, targetType);
            return conversion.Exists && conversion.IsImplicit;
        }

        private static (ControlKind Kind, INamedTypeSymbol? ControlType) ResolveControl(ITypeSymbol type)
        {
            for (var current = type as INamedTypeSymbol; current != null; current = current.BaseType)
            {
                var kind = EngineBinding.ControlKindFor(FullName(current));
                if (kind != ControlKind.None)
                    return (kind, current);
            }
            return (ControlKind.None, null);
        }

        private static string FullName(INamedTypeSymbol type)
        {
            var name = type.Name;
            for (var current = type.ContainingType; current != null; current = current.ContainingType)
                name = current.Name + "." + name;
            var space = type.ContainingNamespace;
            if (space == null || space.IsGlobalNamespace)
                return name;
            return space.ToDisplayString() + "." + name;
        }

        private static string UniqueMemberName(string fieldName, HashSet<string> used)
        {
            var name = fieldName ?? string.Empty;
            while (name.Length > 1 && name[0] == '_')
                name = name.Substring(1);
            if (name.StartsWith("m_", StringComparison.Ordinal) && name.Length > 2)
                name = name.Substring(2);
            if (name.Length == 0)
                name = "Binding";
            if (!char.IsLetter(name[0]))
                name = "Value" + name;
            var candidate = name;
            var index = 2;
            while (!used.Add(candidate))
                candidate = name + index++;
            return candidate;
        }

        internal static string EscapeIdentifier(string name)
        {
            switch (SyntaxFacts.GetKeywordKind(name))
            {
                case SyntaxKind.None:
                    return name;
                default:
                    return "@" + name;
            }
        }

        internal static string Qualified(ITypeSymbol type) =>
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        internal static string Describe(ControlKind control)
        {
            switch (control)
            {
                case ControlKind.Button: return "Button";
                case ControlKind.Text: return "Text";
                case ControlKind.InputField: return "InputField";
                case ControlKind.Toggle: return "Toggle";
                case ControlKind.Slider: return "Slider";
                default: return "unknown";
            }
        }

        internal static string Describe(ValueSourceKind source)
        {
            switch (source)
            {
                case ValueSourceKind.String: return "string";
                case ValueSourceKind.Bool: return "bool";
                case ValueSourceKind.Float: return "float";
                default: return "none";
            }
        }

        private static void Add(List<Diagnostic> diagnostics, DiagnosticDescriptor descriptor, Location? location,
            string message) => diagnostics.Add(Diagnostic.Create(descriptor, location, message));

        private static void Add(UIBindingPlanResult result, DiagnosticDescriptor descriptor, Location? location,
            string message) => Add(result.Diagnostics, descriptor, location, message);
    }
}
