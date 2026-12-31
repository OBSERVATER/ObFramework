using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using static ObFramework.Generator.Binding.EngineBinding;

namespace ObFramework.Generator.Binding
{
    internal static partial class UIBindingEmitter
    {
        private const string BindingNamespace = "global::" + Controls;

        private static void EmitLifecycleHooks(StringBuilder sb, UIBindingPlan plan)
        {
            const string binding = BindingNamespace + ".IGeneratedUIBinding";
            sb.Append(Indent2).Append("void ").Append(binding)
                .AppendLine(".Attach(global::ObFramework.Plugins.UI.AUIView view)");
            sb.Append(Indent2).AppendLine("{");
            sb.Append(Indent3).AppendLine("if (global::System.Object.ReferenceEquals(__view, view))");
            sb.Append(Indent4).AppendLine("return;");
            sb.Append(Indent3).AppendLine("__ReleaseBindings();");
            sb.Append(Indent3).Append("__view = (").Append(plan.ViewTypeExpression).AppendLine(")view;");
            sb.Append(Indent2).AppendLine("}");
            sb.Append(Indent2).Append("void ").Append(binding).AppendLine(".SuspendBindings() => __ReleaseBindings();");
            sb.Append(Indent2).Append("void ").Append(binding).AppendLine(".Detach()");
            sb.Append(Indent2).AppendLine("{");
            sb.Append(Indent3).AppendLine("try { __ReleaseBindings(); }");
            sb.Append(Indent3).AppendLine("finally { __view = null; }");
            sb.Append(Indent2).AppendLine("}");
            sb.AppendLine();
        }

        private static void EmitSubscriptionFields(StringBuilder sb, UIBindingPlan plan)
        {
            sb.Append(Indent2).AppendLine("private readonly global::System.Collections.Generic.List<global::System.Action> __uiUnsubscribe = new();");
        }

        private static void EmitSubscribe(StringBuilder sb, UIBindingPlan plan)
        {
            sb.Append(Indent4).AppendLine("try");
            sb.Append(Indent4).AppendLine("{");
            if (plan.Data.Any(item => item.NeedsInputCycle))
                sb.Append(Indent4).AppendLine("    var inputCycle = __uiCycle;");
            foreach (var binding in plan.Data.Where(item => item.TwoWay))
            {
                var handler = binding.NeedsInputCycle
                    ? "value => { if (inputCycle == __uiCycle) " + binding.HandlerMethod + "(value); }"
                    : binding.HandlerMethod!;
                EmitSubscription(sb, binding.FieldName, handler, "BindChange");
            }
            foreach (var binding in plan.Commands)
                EmitSubscription(sb, binding.FieldName, binding.HandlerMethod, "BindCommand");
            sb.Append(Indent4).AppendLine("}");
            sb.Append(Indent4).AppendLine("catch");
            sb.Append(Indent4).AppendLine("{");
            sb.Append(Indent4).AppendLine("    __ReleaseBindings();");
            sb.Append(Indent4).AppendLine("    throw;");
            sb.Append(Indent4).AppendLine("}");
        }

        private static void EmitUnsubscribe(StringBuilder sb, UIBindingPlan plan)
        {
            sb.Append(Indent3).AppendLine("foreach (var __unsubscribe in __uiUnsubscribe)");
            sb.Append(Indent3).AppendLine("{");
            sb.Append(Indent4).AppendLine("try { __unsubscribe(); }");
            sb.Append(Indent4).Append("catch (global::System.Exception __error) { ").Append(Runtime).AppendLine(".Report(__error); }");
            sb.Append(Indent3).AppendLine("}");
            sb.Append(Indent3).AppendLine("__uiUnsubscribe.Clear();");
        }

        private static void EmitSubscription(StringBuilder sb, string field, string handler, string method)
        {
            sb.Append(Indent4).Append("    if (").Append(Runtime).Append(".IsValid(").Append(field)
                .Append(")) __uiUnsubscribe.Add(").Append(Runtime).Append('.').Append(method).Append('(')
                .Append(field).Append(", ").Append(handler).AppendLine("));");
        }

        private const string InvalidNativeTarget = "!" + Runtime + ".IsValid(__obfNative)";

        private static void EmitControlGuard(StringBuilder sb, string field)
        {
            sb.Append(Indent3).Append("if (!__uiBound || __view == null || !").Append(Runtime).Append(".IsValid(").Append(field).AppendLine("))");
        }

        private static void EmitSetValue(StringBuilder sb, DataBindingPlan binding, string field, string access, string display, bool precomputed = false)
        {
            var value = precomputed || binding.Transform.UsesRawVariable
                ? access
                : binding.Source switch
                {
                    ValueSourceKind.Bool => binding.IsBindable ? "(__source != null && __source.Value)" : access,
                    ValueSourceKind.Float => binding.IsBindable
                        ? "(__source == null ? 0f : (float)__source.Value)"
                        : "(float)" + access,
                    _ => binding.IsBindable ? display : display + " ?? string.Empty",
                };
            sb.Append(Indent3).AppendLine("__uiUpdating++;");
            sb.Append(Indent3).Append("try { ").Append(Runtime).Append(".SetValue(")
                .Append(field).Append(", ").Append(value).AppendLine("); }");
            sb.Append(Indent3).AppendLine("finally { __uiUpdating--; }");
        }

        private static void EmitInteractable(StringBuilder sb, string field)
        {
            sb.Append(Indent3).Append(Runtime).Append(".SetInteractable(").Append(field).AppendLine(", __canExecute);");
        }

        private static void EmitUpdateGuard(StringBuilder sb, bool requireView)
        {
            sb.Append(Indent3).Append("if (!__uiBound || __uiUpdating > 0").AppendLine(requireView ? " || __view == null)" : ")");
        }

        private static string? CurrentControlValueExpression(CommandBindingPlan binding, string field)
        {
            switch (binding.Source)
            {
                case ValueSourceKind.Bool:
                case ValueSourceKind.Float:
                    return Runtime + ".GetValue(" + field + ")";
                default:
                    return null;
            }
        }

    }
}
