using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static ObFramework.Generator.Binding.EngineBinding;

namespace ObFramework.Generator.Binding
{
    internal static class UIComponentEventSurface
    {
        public const string AttributeName = Controls + ".UIBindComponentEventAttribute";
        public const string BindViewAttributeName = "ObFramework.Core.ViewBinding.BindViewAttribute";
        public const string GeneratedViewBindingName = "ObFramework.Core.ViewBinding.IGeneratedViewBinding`1";
        public const string AUIViewName = "ObFramework.Plugins.UI.AUIView";
        public const string UIComponentInterfaceName = "ObFramework.Plugins.UI.IUIComponent";
        public const string UIWindowInterfaceName = "ObFramework.Plugins.UI.IUIWindow";
        public const string EventBinderInterfaceName = "ObFramework.Plugins.UI.IUIComponentEventBinder";
    }

    internal sealed class ComponentEventBindingPlan
    {
        public string FieldName = string.Empty;
        public INamedTypeSymbol ChildView = null!;
        public string EventName = string.Empty;
        public INamedTypeSymbol EventDelegateType = null!;
        public bool IsStandardAction;
        public ITypeSymbol? EventArgType;
        public string CommandTypeExpression = string.Empty;
        public bool Async;
        public bool TakesView;
        public bool PassesArg;
    }

    internal sealed class UIComponentEventPlan
    {
        public INamedTypeSymbol Controller = null!;
        public INamedTypeSymbol ParentView = null!;
        public string ParentViewTypeExpression = string.Empty;
        public readonly List<ComponentEventBindingPlan> Events = new List<ComponentEventBindingPlan>();
    }

    internal sealed class UIComponentEventPlanResult
    {
        public UIComponentEventPlan? Plan;
        public bool HasErrors => Diagnostics.Count > 0;
        public readonly List<Diagnostic> Diagnostics = new List<Diagnostic>();
    }

    /// <summary>
    /// Validates <c>[UIBindComponentEvent]</c> declarations on a parent controller and produces a
    /// strongly-typed plan forwarding child View events to nested parent View commands.
    /// </summary>
    internal static class UIComponentEventPlanner
    {
        public static UIComponentEventPlanResult Plan(
            Compilation compilation,
            INamedTypeSymbol controller,
            INamedTypeSymbol parentView,
            CancellationToken cancellationToken)
        {
            var result = new UIComponentEventPlanResult();
            var attributeSymbol = compilation.GetTypeByMetadataName(UIComponentEventSurface.AttributeName);
            if (attributeSymbol == null)
                return result;

            var fields = new List<(IFieldSymbol Field, List<AttributeData> Attributes)>();
            foreach (var member in controller.GetMembers())
            {
                if (member is not IFieldSymbol field)
                    continue;
                var attributes = FindAttributes(field, attributeSymbol);
                if (attributes.Count > 0)
                    fields.Add((field, attributes));
            }

            if (fields.Count == 0)
                return result;

            var fallbackLocation = AttributeLocation(fields[0].Attributes[0], FieldLocation(fields[0].Field), cancellationToken);
            if (controller.ContainingType != null || controller.Arity != 0 || controller.IsAbstract ||
                controller.DeclaringSyntaxReferences.Any(reference =>
                    reference.GetSyntax(cancellationToken) is not ClassDeclarationSyntax declaration ||
                    !declaration.Modifiers.Any(SyntaxKind.PartialKeyword)))
            {
                Add(result, UIBindingDiagnostics.InvalidDeclaration, fallbackLocation,
                    $"'{controller}' must be a concrete, top-level, non-generic partial class to bind child component events.");
                return result;
            }

            var uiComponentInterface = compilation.GetTypeByMetadataName(UIComponentEventSurface.UIComponentInterfaceName);
            if (uiComponentInterface == null || !ViewSourceModel.DerivesFrom(controller, uiComponentInterface))
            {
                Add(result, UIBindingDiagnostics.InvalidDeclaration, fallbackLocation,
                    $"Parent controller '{controller}' must implement '{UIComponentEventSurface.UIComponentInterfaceName}' to bind child component events.");
                return result;
            }

            var binderInterface = compilation.GetTypeByMetadataName(UIComponentEventSurface.EventBinderInterfaceName);
            if (binderInterface != null && controller.AllInterfaces.Any(item => ViewSourceModel.Same(item, binderInterface)))
            {
                Add(result, UIBindingDiagnostics.InvalidDeclaration, fallbackLocation,
                    $"'{controller}' already implements '{binderInterface.Name}'; generated component event forwarding cannot be added.");
                return result;
            }

            var auiView = compilation.GetTypeByMetadataName(UIComponentEventSurface.AUIViewName);
            if (auiView == null || !ViewSourceModel.DerivesFrom(parentView, auiView))
            {
                Add(result, UIBindingDiagnostics.InvalidDeclaration, fallbackLocation,
                    $"Business view '{parentView}' must derive from '{UIComponentEventSurface.AUIViewName}' to receive child component events.");
                return result;
            }

            var parentModel = ViewSourceModel.Analyze(compilation, parentView, cancellationToken);
            if (!parentModel.HasSource)
            {
                Add(result, UIBindingDiagnostics.MissingDeclaration, fallbackLocation,
                    $"Business view '{parentView}' has no source declarations in this compilation; child component events validate [RelayCommand] and nested command signatures.");
                return result;
            }

            var uiWindowInterface = compilation.GetTypeByMetadataName(UIComponentEventSurface.UIWindowInterfaceName);
            var bindViewAttribute = compilation.GetTypeByMetadataName(UIComponentEventSurface.BindViewAttributeName);
            var generatedViewBinding = compilation.GetTypeByMetadataName(UIComponentEventSurface.GeneratedViewBindingName);
            var plan = new UIComponentEventPlan
            {
                Controller = controller,
                ParentView = parentView,
                ParentViewTypeExpression = UIBindingPlanner.Qualified(parentView),
            };

            var seen = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var (field, attributes) in fields)
            {
                var fieldLocation = FieldLocation(field);
                if (field.IsStatic || field.IsConst)
                {
                    Add(result, UIBindingDiagnostics.InvalidDeclaration, fieldLocation,
                        $"Child component field '{controller.Name}.{field.Name}' must be an instance field.");
                    continue;
                }

                if (field.Type is not INamedTypeSymbol childType || childType.TypeKind == TypeKind.Error || childType.IsUnboundGenericType)
                {
                    Add(result, UIBindingDiagnostics.UnsupportedControl, fieldLocation,
                        $"Child component field '{controller.Name}.{field.Name}' has unsupported type '{field.Type}'.");
                    continue;
                }

                if (!ViewSourceModel.DerivesFrom(childType, uiComponentInterface))
                {
                    Add(result, UIBindingDiagnostics.UnsupportedControl, fieldLocation,
                        $"Child component field '{controller.Name}.{field.Name}' of type '{childType}' must implement '{UIComponentEventSurface.UIComponentInterfaceName}'.");
                    continue;
                }

                if (uiWindowInterface != null && ViewSourceModel.DerivesFrom(childType, uiWindowInterface))
                {
                    Add(result, UIBindingDiagnostics.UnsupportedControl, fieldLocation,
                        $"Child component field '{controller.Name}.{field.Name}' of type '{childType}' implements IUIWindow; windows cannot be bound as child components.");
                    continue;
                }

                var childView = ResolveChildView(childType, bindViewAttribute, generatedViewBinding, auiView,
                    result.Diagnostics, fieldLocation, controller, field);
                if (childView == null)
                    continue;

                if (!seen.TryGetValue(field.Name, out var boundEvents))
                {
                    boundEvents = new HashSet<string>(StringComparer.Ordinal);
                    seen.Add(field.Name, boundEvents);
                }

                foreach (var attribute in attributes)
                {
                    var location = AttributeLocation(attribute, fieldLocation, cancellationToken);
                    var eventPlan = BuildEventBinding(compilation, controller, parentModel, field, childView,
                        attribute, boundEvents, result.Diagnostics, location, cancellationToken);
                    if (eventPlan != null)
                        plan.Events.Add(eventPlan);
                }
            }

            if (!result.HasErrors && plan.Events.Count > 0)
                result.Plan = plan;
            return result;
        }

        private static INamedTypeSymbol? ResolveChildView(
            INamedTypeSymbol childType,
            INamedTypeSymbol? bindViewAttribute,
            INamedTypeSymbol? generatedViewBinding,
            INamedTypeSymbol auiView,
            List<Diagnostic> diagnostics,
            Location location,
            INamedTypeSymbol controller,
            IFieldSymbol field)
        {
            INamedTypeSymbol? childView = null;
            if (bindViewAttribute != null)
            {
                var bindView = childType.GetAttributes().FirstOrDefault(item => ViewSourceModel.Same(item.AttributeClass, bindViewAttribute));
                if (bindView != null && bindView.ConstructorArguments.Length == 2 &&
                    bindView.ConstructorArguments[0].Value is INamedTypeSymbol declaredView)
                {
                    childView = declaredView;
                }
            }

            if (childView == null && generatedViewBinding != null)
            {
                var matches = new List<INamedTypeSymbol>();
                foreach (var iface in childType.AllInterfaces)
                {
                    if (ViewSourceModel.Same(iface.OriginalDefinition, generatedViewBinding) &&
                        iface.TypeArguments.Length == 1 &&
                        iface.TypeArguments[0] is INamedTypeSymbol arg &&
                        !matches.Any(existing => ViewSourceModel.Same(existing, arg)))
                    {
                        matches.Add(arg);
                    }
                }

                if (matches.Count > 1)
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                        $"Child component '{childType}' on '{controller.Name}.{field.Name}' implements multiple IGeneratedViewBinding<T> contracts.");
                    return null;
                }

                if (matches.Count == 1)
                    childView = matches[0];
            }

            if (childView == null)
            {
                Add(diagnostics, UIBindingDiagnostics.UnsupportedControl, location,
                    $"Child component '{childType}' on '{controller.Name}.{field.Name}' must declare [BindView(typeof(ChildView), typeof(Contract))] or implement IGeneratedViewBinding<ChildView>.");
                return null;
            }

            if (childView.TypeKind == TypeKind.Error || !ViewSourceModel.DerivesFrom(childView, auiView))
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"Child component '{childType}' View type '{childView}' must derive from '{UIComponentEventSurface.AUIViewName}'.");
                return null;
            }

            return childView;
        }

        private static ComponentEventBindingPlan? BuildEventBinding(
            Compilation compilation,
            INamedTypeSymbol controller,
            ViewSourceModel parentModel,
            IFieldSymbol field,
            INamedTypeSymbol childView,
            AttributeData attribute,
            HashSet<string> boundEvents,
            List<Diagnostic> diagnostics,
            Location location,
            CancellationToken cancellationToken)
        {
            var eventName = ViewSourceModel.ArgumentName(attribute, 0, cancellationToken);
            if (string.IsNullOrEmpty(eventName))
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                    $"[UIBindComponentEvent] on '{controller.Name}.{field.Name}' needs a non-empty child View event name.");
                return null;
            }

            var commandTypeName = ViewSourceModel.ArgumentName(attribute, 1, cancellationToken);
            if (string.IsNullOrEmpty(commandTypeName) || commandTypeName!.Length <= "Command".Length ||
                !commandTypeName.EndsWith("Command", StringComparison.Ordinal))
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                    $"[UIBindComponentEvent] on '{controller.Name}.{field.Name}' needs a parent nested command type name ending in 'Command', for example nameof(ParentView.SelectCommand).");
                return null;
            }

            if (!boundEvents.Add(eventName!))
            {
                Add(diagnostics, UIBindingDiagnostics.DuplicateTarget, location,
                    $"Field '{controller.Name}.{field.Name}' binds child event '{childView.Name}.{eventName}' more than once.");
                return null;
            }

            var eventInfo = ResolveChildEvent(compilation, controller, childView, eventName!, diagnostics, location);
            if (eventInfo == null)
                return null;

            var diagnosticsBefore = diagnostics.Count;
            var command = parentModel.FindCommand(controller, compilation, commandTypeName!, diagnostics, location);
            if (command == null)
            {
                if (diagnostics.Count == diagnosticsBefore)
                {
                    Add(diagnostics, UIBindingDiagnostics.MissingDeclaration, location,
                        $"Business view '{parentModel.View.Name}' declares neither a [RelayCommand] method generating '{commandTypeName}' nor a nested hand-written command type with that name.");
                }
                return null;
            }

            if (!TryMatchSignature(compilation, controller, childView, eventName!, eventInfo.ArgType, parentModel.View,
                    commandTypeName!, command, out var takesView, out var passesArg, diagnostics, location))
            {
                return null;
            }

            var commandType = UIBindingPlanner.Qualified(parentModel.View) + "." + commandTypeName;
            if (!command.Generated && parentModel.View.GetTypeMembers(commandTypeName!, 0)
                    .Any(type => type.InstanceConstructors.Length > 1))
            {
                // Let C# choose the best overload using the same static types as the generated call.
                var args = new List<string>();
                if (takesView) args.Add("default(" + UIBindingPlanner.Qualified(parentModel.View) + ")");
                if (passesArg) args.Add("default(" + UIBindingPlanner.Qualified(eventInfo.ArgType!) + ")");
                var call = SyntaxFactory.ParseExpression($"new {commandType}({string.Join(", ", args)})");
                var model = compilation.GetSemanticModel(location.SourceTree!);
                var resolved = model.GetSpeculativeSymbolInfo(location.SourceSpan.Start, call, SpeculativeBindingOption.BindAsExpression);
                if (resolved.Symbol == null)
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                        $"Child event '{childView.Name}.{eventName}' cannot resolve a unique constructor for '{commandType}'.");
                    return null;
                }
            }

            return new ComponentEventBindingPlan
            {
                FieldName = UIBindingPlanner.EscapeIdentifier(field.Name),
                ChildView = childView,
                EventName = eventName!,
                EventDelegateType = eventInfo.DelegateType,
                IsStandardAction = eventInfo.IsStandardAction,
                EventArgType = eventInfo.ArgType,
                CommandTypeExpression = commandType,
                Async = command.Async,
                TakesView = takesView,
                PassesArg = passesArg,
            };
        }

        private sealed class ResolvedEvent
        {
            public INamedTypeSymbol DelegateType = null!;
            public bool IsStandardAction;
            public ITypeSymbol? ArgType;
        }

        private static ResolvedEvent? ResolveChildEvent(
            Compilation compilation,
            INamedTypeSymbol controller,
            INamedTypeSymbol childView,
            string eventName,
            List<Diagnostic> diagnostics,
            Location location)
        {
            IEventSymbol? found = null;
            for (var current = childView; current != null; current = current.BaseType)
            {
                var matches = current.GetMembers(eventName);
                if (matches.Length == 0)
                    continue;
                if (matches.Length > 1)
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                        $"Child event '{childView.Name}.{eventName}' is ambiguous.");
                    return null;
                }
                found = matches[0] as IEventSymbol;
                break;
            }

            if (found == null)
            {
                Add(diagnostics, UIBindingDiagnostics.MissingDeclaration, location,
                    $"Child View '{childView.Name}' declares no event named '{eventName}'.");
                return null;
            }

            if (found.IsStatic)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"Child event '{childView.Name}.{eventName}' must be an instance event.");
                return null;
            }

            if (found.AddMethod == null || found.RemoveMethod == null ||
                !compilation.IsSymbolAccessibleWithin(found, controller, throughType: childView) ||
                !compilation.IsSymbolAccessibleWithin(found.AddMethod, controller, throughType: childView) ||
                !compilation.IsSymbolAccessibleWithin(found.RemoveMethod, controller, throughType: childView))
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"Child event '{childView.Name}.{eventName}' must expose accessible add and remove accessors to '{controller.Name}'.");
                return null;
            }

            if (found.Type is not INamedTypeSymbol delegateType || delegateType.TypeKind != TypeKind.Delegate ||
                delegateType.DelegateInvokeMethod == null)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"Child event '{childView.Name}.{eventName}' has unsupported non-delegate type '{found.Type}'.");
                return null;
            }

            if (!compilation.IsSymbolAccessibleWithin(delegateType, controller))
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"Child event '{childView.Name}.{eventName}' delegate type '{delegateType}' is not accessible to '{controller.Name}'.");
                return null;
            }

            var invoke = delegateType.DelegateInvokeMethod;
            if (!invoke.ReturnsVoid)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"Child event '{childView.Name}.{eventName}' must return void; got '{invoke.ReturnType}'.");
                return null;
            }

            if (invoke.Parameters.Length > 1)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"Child event '{childView.Name}.{eventName}' must take zero or one parameter (use Action or Action<T>); got {invoke.Parameters.Length} parameters.");
                return null;
            }

            ITypeSymbol? argType = null;
            if (invoke.Parameters.Length == 1)
            {
                var param = invoke.Parameters[0];
                if (param.RefKind != RefKind.None || param.Type.IsRefLikeType ||
                    param.Type.TypeKind == TypeKind.Pointer || param.Type.TypeKind == TypeKind.FunctionPointer ||
                    param.Type.TypeKind == TypeKind.Error)
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                        $"Child event '{childView.Name}.{eventName}' parameter '{param.Name}' of type '{param.Type}' cannot be forwarded to a UI command.");
                    return null;
                }
                if (!compilation.IsSymbolAccessibleWithin(param.Type, controller))
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                        $"Child event '{childView.Name}.{eventName}' parameter type '{param.Type}' is not accessible to '{controller.Name}'.");
                    return null;
                }
                argType = param.Type;
            }

            var standardAction = invoke.Parameters.Length == 0
                ? compilation.GetTypeByMetadataName("System.Action")
                : compilation.GetTypeByMetadataName("System.Action`1");
            var isStandardAction = standardAction != null && ViewSourceModel.Same(
                invoke.Parameters.Length == 0 ? delegateType : delegateType.OriginalDefinition,
                standardAction);

            return new ResolvedEvent
            {
                DelegateType = delegateType,
                IsStandardAction = isStandardAction,
                ArgType = argType,
            };
        }

        private static bool TryMatchSignature(
            Compilation compilation,
            INamedTypeSymbol controller,
            INamedTypeSymbol childView,
            string eventName,
            ITypeSymbol? eventArgType,
            INamedTypeSymbol parentView,
            string commandTypeName,
            ViewCommandInfo command,
            out bool takesView,
            out bool passesArg,
            List<Diagnostic> diagnostics,
            Location location)
        {
            takesView = false;
            passesArg = false;

            if (eventArgType == null)
            {
                if (command.HasViewConstructor)
                {
                    takesView = true;
                    return true;
                }
                if (command.HasParameterlessConstructor)
                {
                    return true;
                }

                Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                    $"Child event '{childView.Name}.{eventName}' has no parameters, but command '{parentView.Name}.{command.TypeName}' requires a value parameter of type '{command.ValueType}'.");
                return false;
            }

            if (command.HasViewValueConstructor &&
                HasCompatibleConstructor(compilation, controller, parentView, commandTypeName, command,
                    eventArgType, withView: true, command.ViewValueConstructorType!))
            {
                takesView = true;
                passesArg = true;
                return true;
            }

            if (command.HasValueConstructor &&
                HasCompatibleConstructor(compilation, controller, parentView, commandTypeName, command,
                    eventArgType, withView: false, command.ValueConstructorType!))
            {
                passesArg = true;
                return true;
            }

            if (command.HasViewValueConstructor || command.HasValueConstructor)
            {
                Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                    $"Child event '{childView.Name}.{eventName}' parameter type '{eventArgType}' is incompatible with the value constructors of command '{parentView.Name}.{command.TypeName}'.");
                return false;
            }

            if (command.HasViewConstructor)
            {
                takesView = true;
                return true;
            }

            if (command.HasParameterlessConstructor)
            {
                return true;
            }

            Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                $"Command '{parentView.Name}.{command.TypeName}' has no public constructor compatible with child event '{childView.Name}.{eventName}' ({eventArgType}).");
            return false;
        }

        private static bool HasCompatibleConstructor(
            Compilation compilation,
            INamedTypeSymbol controller,
            INamedTypeSymbol parentView,
            string commandTypeName,
            ViewCommandInfo command,
            ITypeSymbol eventArgType,
            bool withView,
            ITypeSymbol primaryParameterType)
        {
            var primary = compilation.ClassifyConversion(eventArgType, primaryParameterType);
            if (primary.Exists && primary.IsImplicit)
                return true;
            if (command.Generated)
                return false;

            // ViewCommandInfo only keeps the first value constructor on hand-written commands; inspect
            // remaining public overloads directly so a second matching constructor is accepted.
            var commandType = parentView.GetTypeMembers(commandTypeName).FirstOrDefault(t => t.TypeKind == TypeKind.Class);
            if (commandType == null)
                return false;
            foreach (var ctor in commandType.InstanceConstructors)
            {
                if (ctor.IsStatic || ctor.DeclaredAccessibility != Accessibility.Public ||
                    !compilation.IsSymbolAccessibleWithin(ctor, controller))
                    continue;
                if (withView && ctor.Parameters.Length == 2 &&
                    ctor.Parameters[0].RefKind == RefKind.None && ctor.Parameters[1].RefKind == RefKind.None &&
                    ViewSourceModel.DerivesFrom(parentView, ctor.Parameters[0].Type as INamedTypeSymbol))
                {
                    var conv = compilation.ClassifyConversion(eventArgType, ctor.Parameters[1].Type);
                    if (conv.Exists && conv.IsImplicit)
                        return true;
                }
                else if (!withView && ctor.Parameters.Length == 1 && ctor.Parameters[0].RefKind == RefKind.None)
                {
                    var conv = compilation.ClassifyConversion(eventArgType, ctor.Parameters[0].Type);
                    if (conv.Exists && conv.IsImplicit)
                        return true;
                }
            }
            return false;
        }

        private static List<AttributeData> FindAttributes(ISymbol member, INamedTypeSymbol attribute)
        {
            var result = new List<AttributeData>();
            foreach (var item in member.GetAttributes())
            {
                if (ViewSourceModel.Same(item.AttributeClass, attribute))
                    result.Add(item);
            }
            return result;
        }

        private static Location FieldLocation(IFieldSymbol field) =>
            field.Locations.FirstOrDefault(item => item.IsInSource) ?? Location.None;

        private static Location AttributeLocation(AttributeData attribute, Location fallback, CancellationToken cancellationToken) =>
            attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken).GetLocation() ?? fallback;

        private static void Add(List<Diagnostic> diagnostics, DiagnosticDescriptor descriptor, Location location, string message) =>
            diagnostics.Add(Diagnostic.Create(descriptor, location, message));

        private static void Add(UIComponentEventPlanResult result, DiagnosticDescriptor descriptor, Location location, string message) =>
            Add(result.Diagnostics, descriptor, location, message);
    }

    internal static class UIComponentEventEmitter
    {
        public static string Build(UIComponentEventPlan plan)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine("#nullable disable");
            var space = plan.Controller.ContainingNamespace;
            var hasNamespace = space != null && !space.IsGlobalNamespace;
            if (hasNamespace)
            {
                sb.Append("namespace ").Append(space!.ToDisplayString()).AppendLine();
                sb.AppendLine("{");
            }

            var controller = "@" + plan.Controller.Name;
            sb.Append("    partial class ").Append(controller)
                .Append(" : global::").Append(UIComponentEventSurface.EventBinderInterfaceName).AppendLine();
            sb.AppendLine("    {");
            sb.Append("        void global::").Append(UIComponentEventSurface.EventBinderInterfaceName)
                .AppendLine(".BindComponentEvents(global::ObFramework.Plugins.UI.Controls.IGeneratedUIBinding __child, global::ObFramework.Plugins.UI.UIComponentBinding __binding)");
            sb.AppendLine("        {");

            var fieldOrder = new List<string>();
            var grouped = new Dictionary<string, List<ComponentEventBindingPlan>>(StringComparer.Ordinal);
            foreach (var item in plan.Events)
            {
                if (!grouped.TryGetValue(item.FieldName, out var list))
                {
                    list = new List<ComponentEventBindingPlan>();
                    grouped.Add(item.FieldName, list);
                    fieldOrder.Add(item.FieldName);
                }
                list.Add(item);
            }

            foreach (var fieldName in fieldOrder)
            {
                sb.Append("            if (global::System.Object.ReferenceEquals(__child, this.").Append(fieldName).AppendLine("))");
                sb.AppendLine("            {");
                foreach (var item in grouped[fieldName])
                    EmitRegistration(sb, plan.ParentViewTypeExpression, item);
                sb.AppendLine("                return;");
                sb.AppendLine("            }");
            }

            sb.AppendLine("        }");
            sb.AppendLine("    }");
            if (hasNamespace)
                sb.AppendLine("}");
            return sb.ToString();
        }

        private static void EmitRegistration(StringBuilder sb, string parentType, ComponentEventBindingPlan item)
        {
            var childType = UIBindingPlanner.Qualified(item.ChildView);
            var eventMember = UIBindingPlanner.EscapeIdentifier(item.EventName);
            var dispatcher = item.Async ? "SendAsync" : "Send";
            var arguments = new List<string>();
            if (item.TakesView)
                arguments.Add("__parent");
            if (item.PassesArg)
                arguments.Add("__arg");
            var createCommand = "new " + item.CommandTypeExpression + "(" + string.Join(", ", arguments) + ")";
            var hasArg = item.EventArgType != null;

            sb.Append("                __binding.OnViewEvent<").Append(childType).Append(", ").Append(parentType);
            if (hasArg)
                sb.Append(", ").Append(UIBindingPlanner.Qualified(item.EventArgType!));
            sb.AppendLine(">(");
            sb.Append("                    static (__view, __handler) => { ");
            EmitDelegateSubscription(sb, item, eventMember);
            sb.AppendLine(" },");
            sb.Append(hasArg ? "                    (__parent, __arg) => " : "                    __parent => ")
                .Append(Runtime).Append('.').Append(dispatcher)
                .Append("(this, __parent, ").Append(createCommand).AppendLine("));");
        }

        private static void EmitDelegateSubscription(StringBuilder sb, ComponentEventBindingPlan item, string eventMember)
        {
            if (item.IsStandardAction)
            {
                sb.Append("__view.").Append(eventMember).Append(" += __handler; return () => __view.")
                    .Append(eventMember).Append(" -= __handler;");
                return;
            }

            var delegateType = UIBindingPlanner.Qualified(item.EventDelegateType);
            sb.Append(delegateType).Append(" __delegate = __handler.Invoke; __view.").Append(eventMember)
                .Append(" += __delegate; return () => __view.").Append(eventMember).Append(" -= __delegate;");
        }
    }

    internal static class UIComponentEventPipeline
    {
        public static void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var fields = context.SyntaxProvider
                .ForAttributeWithMetadataName(
                    UIComponentEventSurface.AttributeName,
                    static (node, _) => node is VariableDeclaratorSyntax,
                    static (item, ct) => item.TargetSymbol is IFieldSymbol field
                        ? field.ContainingType
                        : null)
                .Where(static type => type != null)
                .Collect();

            var results = fields
                .Combine(context.CompilationProvider)
                .SelectMany(static (pair, ct) => AnalyzeAll(pair.Right, pair.Left, ct));

            context.RegisterSourceOutput(results, static (output, result) =>
            {
                if (result.Source != null)
                    output.AddSource($"{result.Name}.UIComponentEvents.g.cs", SourceText.From(result.Source, Encoding.UTF8));
                foreach (var diagnostic in result.Diagnostics)
                    output.ReportDiagnostic(diagnostic.ToDiagnostic());
            });
        }

        private static ImmutableArray<EventGenerationResult> AnalyzeAll(
            Compilation compilation,
            ImmutableArray<INamedTypeSymbol?> rawControllers,
            CancellationToken ct)
        {
            if (rawControllers.IsDefaultOrEmpty)
                return ImmutableArray<EventGenerationResult>.Empty;

            var nativeController = compilation.GetTypeByMetadataName(NativeController);
            if (nativeController == null)
                return ImmutableArray<EventGenerationResult>.Empty;

            var bindViewAttribute = compilation.GetTypeByMetadataName(UIComponentEventSurface.BindViewAttributeName);
            var eventAttribute = compilation.GetTypeByMetadataName(UIComponentEventSurface.AttributeName);
            if (eventAttribute == null)
                return ImmutableArray<EventGenerationResult>.Empty;

            var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            var results = ImmutableArray.CreateBuilder<EventGenerationResult>();
            foreach (var controller in rawControllers)
            {
                if (controller == null || !seen.Add(controller))
                    continue;
                if (!ViewSourceModel.DerivesFrom(controller, nativeController))
                    continue;

                var bindView = bindViewAttribute == null
                    ? null
                    : controller.GetAttributes().FirstOrDefault(item => ViewSourceModel.Same(item.AttributeClass, bindViewAttribute));
                if (bindView == null)
                {
                    var firstAttr = controller.GetMembers().OfType<IFieldSymbol>()
                        .SelectMany(field => field.GetAttributes())
                        .FirstOrDefault(attr => ViewSourceModel.Same(attr.AttributeClass, eventAttribute));
                    var location = firstAttr?.ApplicationSyntaxReference?.GetSyntax(ct).GetLocation();
                    results.Add(new EventGenerationResult(
                        controller.ToDisplayString(),
                        null,
                        ImmutableArray.Create(EventDiagnostic.Create(
                            UIBindingDiagnostics.MissingBindView,
                            location,
                            $"'{controller}' declares [UIBindComponentEvent] fields but has no [BindView(typeof(View), typeof(Contract))] attribute, so no component event forwarding is generated."))));
                    continue;
                }

                if (bindView.ConstructorArguments.Length != 2 ||
                    bindView.ConstructorArguments[0].Value is not INamedTypeSymbol parentView)
                {
                    continue;
                }

                var planned = UIComponentEventPlanner.Plan(compilation, controller, parentView, ct);
                var diagnostics = planned.Diagnostics.Select(EventDiagnostic.From).ToImmutableArray();
                var source = planned.Plan != null ? UIComponentEventEmitter.Build(planned.Plan) : null;
                if (source != null || diagnostics.Length > 0)
                    results.Add(new EventGenerationResult(controller.ToDisplayString(), source, diagnostics));
            }

            return results.ToImmutable();
        }

        private sealed class EventGenerationResult : IEquatable<EventGenerationResult>
        {
            public readonly string Name;
            public readonly string? Source;
            public readonly ImmutableArray<EventDiagnostic> Diagnostics;

            public EventGenerationResult(string name, string? source, ImmutableArray<EventDiagnostic> diagnostics)
            {
                Name = name;
                Source = source;
                Diagnostics = diagnostics;
            }

            public bool Equals(EventGenerationResult? other) =>
                other != null && Name == other.Name && Source == other.Source && Diagnostics.SequenceEqual(other.Diagnostics);

            public override bool Equals(object? other) => Equals(other as EventGenerationResult);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = Name.GetHashCode();
                    hash = hash * 31 + (Source?.GetHashCode() ?? 0);
                    foreach (var diagnostic in Diagnostics)
                        hash = hash * 31 + diagnostic.GetHashCode();
                    return hash;
                }
            }
        }

        private readonly struct EventDiagnostic : IEquatable<EventDiagnostic>
        {
            private readonly DiagnosticDescriptor _descriptor;
            private readonly string _message;
            private readonly string? _path;
            private readonly TextSpan _span;
            private readonly LinePositionSpan _lineSpan;

            private EventDiagnostic(DiagnosticDescriptor descriptor, string message, Location? location)
            {
                _descriptor = descriptor;
                _message = message;
                if (location != null && location.IsInSource)
                {
                    var span = location.GetLineSpan();
                    _path = span.Path;
                    _span = location.SourceSpan;
                    _lineSpan = span.Span;
                }
                else
                {
                    _path = null;
                    _span = default;
                    _lineSpan = default;
                }
            }

            public static EventDiagnostic Create(DiagnosticDescriptor descriptor, Location? location, string message) =>
                new EventDiagnostic(descriptor, message, location);

            public static EventDiagnostic From(Diagnostic diagnostic) =>
                new EventDiagnostic(diagnostic.Descriptor, diagnostic.GetMessage(), diagnostic.Location);

            public Diagnostic ToDiagnostic() => Diagnostic.Create(_descriptor,
                _path == null ? Location.None : Location.Create(_path, _span, _lineSpan), _message);

            public bool Equals(EventDiagnostic other) =>
                _descriptor.Id == other._descriptor.Id && _message == other._message &&
                _path == other._path && _span.Equals(other._span) && _lineSpan.Equals(other._lineSpan);

            public override bool Equals(object? other) => other is EventDiagnostic otherResult && Equals(otherResult);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = _descriptor.Id.GetHashCode();
                    hash = hash * 31 + _message.GetHashCode();
                    hash = hash * 31 + (_path?.GetHashCode() ?? 0);
                    hash = hash * 31 + _span.GetHashCode();
                    return hash * 31 + _lineSpan.GetHashCode();
                }
            }
        }
    }
}
