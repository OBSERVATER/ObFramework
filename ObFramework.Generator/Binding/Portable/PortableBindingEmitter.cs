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

        static partial void EmitSubscriptionFields(StringBuilder sb)
        {
            sb.Append(Indent2).AppendLine("private readonly global::System.Collections.Generic.List<global::System.Action> __uiUnsubscribe = new();");
            sb.Append(Indent2).AppendLine("private int __uiCycle;");
        }

        static partial void EmitEndCycle(StringBuilder sb)
        {
            sb.Append(Indent3).AppendLine("global::System.Threading.Interlocked.Increment(ref __uiCycle);");
        }

        private static void EmitSubscribe(StringBuilder sb, UIBindingPlan plan)
        {
            sb.Append(Indent4).AppendLine("try");
            sb.Append(Indent4).AppendLine("{");
            foreach (var binding in plan.Data.Where(item => item.TwoWay))
                EmitSubscription(sb, binding.FieldName, binding.HandlerMethod!, "BindChange");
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

        private static void EmitMainThreadGuard(StringBuilder sb, string repostCall)
        {
            sb.Append(Indent3).AppendLine("if (!global::ObFramework.Plugins.UI.UIBindingDispatch.IsMainThread)");
            sb.Append(Indent3).AppendLine("{");
            sb.Append(Indent4).AppendLine("var __cycle = global::System.Threading.Volatile.Read(ref __uiCycle);");
            sb.Append(Indent4).Append("global::ObFramework.Plugins.UI.UIBindingDispatch.Post(() => { if (__uiBound && __cycle == __uiCycle) ")
                .Append(repostCall).AppendLine("; });");
            sb.Append(Indent3).AppendLine("    return;");
            sb.Append(Indent3).AppendLine("}");
        }

        private static void EmitControlGuard(StringBuilder sb, string field)
        {
            sb.Append(Indent3).Append("if (!__uiBound || __view == null || !").Append(Runtime).Append(".IsValid(").Append(field).AppendLine("))");
        }

        private static void EmitSetValue(StringBuilder sb, DataBindingPlan binding, string field, string access, string display)
        {
            var value = binding.Source switch
            {
                ValueSourceKind.Bool => access,
                ValueSourceKind.Float => "(float)" + access,
                _ => display + " ?? string.Empty",
            };
            sb.Append(Indent3).AppendLine("__uiUpdating = true;");
            sb.Append(Indent3).Append("try { ").Append(Runtime).Append(".SetValue(")
                .Append(field).Append(", ").Append(value).AppendLine("); }");
            sb.Append(Indent3).AppendLine("finally { __uiUpdating = false; }");
        }

        private static void EmitInteractable(StringBuilder sb, string field)
        {
            sb.Append(Indent3).Append(Runtime).Append(".SetInteractable(").Append(field).AppendLine(", __canExecute);");
        }

        private static void EmitUpdateGuard(StringBuilder sb, bool requireView)
        {
            sb.Append(Indent3).Append("if (!__uiBound || __uiUpdating").AppendLine(requireView ? " || __view == null)" : ")");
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
