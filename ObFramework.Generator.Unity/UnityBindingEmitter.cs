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
            sb.Append(Indent2).Append("partial void __UIBindingCreated(").Append(plan.ViewTypeExpression)
                .AppendLine(" view)");
            sb.Append(Indent2).AppendLine("{");
            sb.Append(Indent3).AppendLine("__view = view;");
            sb.Append(Indent3).AppendLine("if (isActiveAndEnabled)");
            sb.Append(Indent4).AppendLine("__RefreshBindings();");
            sb.Append(Indent2).AppendLine("}");
            sb.AppendLine();

            sb.Append(Indent2).AppendLine("partial void __OnUIBindingEnabled()");
            sb.Append(Indent2).AppendLine("{");
            sb.Append(Indent3).AppendLine("__RefreshBindings();");
            sb.Append(Indent2).AppendLine("}");
            sb.AppendLine();

            sb.Append(Indent2).AppendLine("partial void __OnUIBindingDisabled()");
            sb.Append(Indent2).AppendLine("{");
            sb.Append(Indent3).AppendLine("__ReleaseBindings();");
            sb.Append(Indent2).AppendLine("}");
            sb.AppendLine();

            sb.Append(Indent2).AppendLine("partial void __OnUIBindingDestroyed()");
            sb.Append(Indent2).AppendLine("{");
            sb.Append(Indent3).AppendLine("__ReleaseBindings();");
            sb.Append(Indent2).AppendLine("}");
            sb.AppendLine();
        }

        private static void EmitSubscribe(StringBuilder sb, UIBindingPlan plan)
        {
            foreach (var line in SubscribeLines(plan, subscribe: true))
                sb.Append(Indent4).AppendLine(line);
        }

        private static void EmitUnsubscribe(StringBuilder sb, UIBindingPlan plan)
        {
            foreach (var line in SubscribeLines(plan, subscribe: false))
                sb.Append(Indent3).AppendLine(line);
        }

        private static IEnumerable<string> SubscribeLines(UIBindingPlan plan, bool subscribe)
        {
            foreach (var binding in plan.Data)
            {
                if (!binding.TwoWay || binding.HandlerMethod == null)
                    continue;
                var member = EventMember(binding.Control);
                if (member == null)
                    continue;
                yield return SubscribeLine(binding.FieldName, member, binding.HandlerMethod!, subscribe);
            }
            foreach (var binding in plan.Commands)
            {
                var member = CommandEventMember(binding.Control);
                if (member == null)
                    continue;
                yield return SubscribeLine(binding.FieldName, member, binding.HandlerMethod, subscribe);
            }
        }

        private static string SubscribeLine(string field, string member, string handler, bool subscribe)
        {
            var method = subscribe ? "AddListener" : "RemoveListener";
            return "if (" + field + " != null) " + field + "." + member + "." + method + "(" + handler + ");";
        }

        private static string? EventMember(ControlKind control)
        {
            switch (control)
            {
                case ControlKind.InputField:
                case ControlKind.Toggle:
                case ControlKind.Slider:
                    return "onValueChanged";
                default:
                    return null;
            }
        }

        private static string? CommandEventMember(ControlKind control)
        {
            switch (control)
            {
                case ControlKind.Button:
                    return "onClick";
                case ControlKind.InputField:
                    return "onEndEdit";
                case ControlKind.Toggle:
                case ControlKind.Slider:
                    return "onValueChanged";
                default:
                    return null;
            }
        }


        private static void EmitMainThreadGuard(StringBuilder sb, string repostCall)
        {
            sb.Append(Indent3).AppendLine("if (!global::ObFramework.Plugins.UI.UIBindingDispatch.IsMainThread)");
            sb.Append(Indent3).AppendLine("{");
            sb.Append(Indent4).Append("global::ObFramework.Plugins.UI.UIBindingDispatch.Post(() => ")
                .Append(repostCall).AppendLine(");");
            sb.Append(Indent3).AppendLine("    return;");
            sb.Append(Indent3).AppendLine("}");
        }

        private static void EmitControlGuard(StringBuilder sb, string field)
        {
            sb.Append(Indent3).Append("if (__view == null || ").Append(field).AppendLine(" == null)");
        }

        private static void EmitSetValue(StringBuilder sb, DataBindingPlan binding, string field, string access, string display)
        {
            switch (binding.Control)
            {
                case ControlKind.Text:
                    sb.Append(Indent3).Append("var __text = ").Append(display).AppendLine(";");
                    sb.Append(Indent3).Append("if (").Append(field).AppendLine(".text != __text)");
                    sb.Append(Indent4).Append(field).AppendLine(".text = __text;");
                    break;
                case ControlKind.InputField:
                    sb.Append(Indent3).AppendLine("__uiUpdating = true;");
                    sb.Append(Indent3).AppendLine("try");
                    sb.Append(Indent3).AppendLine("{");
                    sb.Append(Indent4).Append("var __text = ").Append(display).AppendLine(";");
                    sb.Append(Indent4).Append("if (").Append(field).AppendLine(".text != __text)");
                    sb.Append(Indent4).Append(Indent1).Append(field).AppendLine(".text = __text;");
                    sb.Append(Indent3).AppendLine("}");
                    sb.Append(Indent3).AppendLine("finally");
                    sb.Append(Indent3).AppendLine("{");
                    sb.Append(Indent4).AppendLine("__uiUpdating = false;");
                    sb.Append(Indent3).AppendLine("}");
                    break;
                case ControlKind.Toggle:
                    sb.Append(Indent3).Append("var __value = ").Append(access).AppendLine(";");
                    sb.Append(Indent3).Append("if (").Append(field).AppendLine(".isOn != __value)");
                    sb.Append(Indent3).AppendLine("{");
                    sb.Append(Indent4).AppendLine("__uiUpdating = true;");
                    sb.Append(Indent4).AppendLine("try");
                    sb.Append(Indent4).AppendLine("{");
                    sb.Append(Indent4).Append(Indent1).Append(field).AppendLine(".isOn = __value;");
                    sb.Append(Indent4).AppendLine("}");
                    sb.Append(Indent4).AppendLine("finally");
                    sb.Append(Indent4).AppendLine("{");
                    sb.Append(Indent4).Append(Indent1).AppendLine("__uiUpdating = false;");
                    sb.Append(Indent4).AppendLine("}");
                    sb.Append(Indent3).AppendLine("}");
                    break;
                case ControlKind.Slider:
                    var sliderValue = binding.PropertyType.SpecialType == SpecialType.System_Single
                        ? access
                        : "(float)" + access;
                    sb.Append(Indent3).Append("var __value = ").Append(sliderValue).AppendLine(";");
                    sb.Append(Indent3).Append("if (").Append(field).AppendLine(".value != __value)");
                    sb.Append(Indent3).AppendLine("{");
                    sb.Append(Indent4).AppendLine("__uiUpdating = true;");
                    sb.Append(Indent4).AppendLine("try");
                    sb.Append(Indent4).AppendLine("{");
                    sb.Append(Indent4).Append(Indent1).Append(field).AppendLine(".value = __value;");
                    sb.Append(Indent4).AppendLine("}");
                    sb.Append(Indent4).AppendLine("finally");
                    sb.Append(Indent4).AppendLine("{");
                    sb.Append(Indent4).Append(Indent1).AppendLine("__uiUpdating = false;");
                    sb.Append(Indent4).AppendLine("}");
                    sb.Append(Indent3).AppendLine("}");
                    break;
            }
        }

        private static void EmitInteractable(StringBuilder sb, string field)
        {
            sb.Append(Indent3).Append("if (").Append(field).AppendLine(".interactable != __canExecute)");
            sb.Append(Indent4).Append(field).AppendLine(".interactable = __canExecute;");
        }

        private static void EmitUpdateGuard(StringBuilder sb, bool requireView)
        {
            sb.Append(Indent3).Append("if (__uiUpdating").AppendLine(requireView ? " || __view == null)" : ")");
        }

        private static string? CurrentControlValueExpression(CommandBindingPlan binding, string field)
        {
            switch (binding.Source)
            {
                case ValueSourceKind.Bool:
                    return field + ".isOn";
                case ValueSourceKind.Float:
                    return field + ".value";
                default:
                    return null;
            }
        }

    }
}
