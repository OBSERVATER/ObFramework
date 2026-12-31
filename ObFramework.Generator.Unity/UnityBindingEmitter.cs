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

        private static void EmitSubscriptionFields(StringBuilder sb, UIBindingPlan plan)
        {
            foreach (var binding in plan.Data.Where(item => item.NeedsInputCycle))
            {
                var type = InputType(binding);
                sb.Append(Indent2).Append("private global::UnityEngine.Events.UnityAction<").Append(type)
                    .Append("> __input_").Append(binding.MemberName).AppendLine(";");
            }
        }

        private static void EmitLifecycleHooks(StringBuilder sb, UIBindingPlan plan)
        {
            if (ViewBindingPipeline.IsChildComponent(plan.Controller))
            {
                const string component = "global::ObFramework.Plugins.UI.Controls.IGeneratedUIBinding";
                sb.Append(Indent2).AppendLine("private bool __parentActive;");
                sb.Append(Indent2).Append("void ").Append(component).AppendLine(".Attach(global::ObFramework.Plugins.UI.AUIView view)");
                sb.Append(Indent2).AppendLine("{");
                sb.Append(Indent3).AppendLine("__SuspendComponent();");
                sb.Append(Indent3).Append("__view = (").Append(plan.ViewTypeExpression).AppendLine(")view;");
                sb.Append(Indent2).AppendLine("}");
                sb.Append(Indent2).Append("void ").Append(component).AppendLine(".RefreshBindings()");
                sb.Append(Indent2).AppendLine("{");
                sb.Append(Indent3).AppendLine("__parentActive = true;");
                sb.Append(Indent3).AppendLine("if (isActiveAndEnabled) __RefreshBindings();");
                sb.Append(Indent2).AppendLine("}");
                sb.Append(Indent2).Append("void ").Append(component).AppendLine(".SuspendBindings() => __SuspendComponent();");
                sb.Append(Indent2).Append("void ").Append(component).AppendLine(".Detach() => __DetachComponent();");
                sb.Append(Indent2).AppendLine("private void __SuspendComponent() { __parentActive = false; __ReleaseBindings(); }");
                sb.Append(Indent2).AppendLine("private void __DetachComponent() { try { __SuspendComponent(); } finally { __view = null; } }");
                sb.Append(Indent2).AppendLine("private void OnEnable() { if (__parentActive) __RefreshBindings(); }");
                sb.Append(Indent2).AppendLine("private void OnDisable() => __ReleaseBindings();");
                sb.Append(Indent2).AppendLine("private void OnDestroy() => __DetachComponent();");
                return;
            }

            sb.Append(Indent2).Append("partial void __UIBindingCreated(").Append(plan.ViewTypeExpression)
                .AppendLine(" view)");
            sb.Append(Indent2).AppendLine("{");
            sb.Append(Indent3).AppendLine("__ReleaseBindings();");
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
            sb.Append(Indent3).AppendLine("try { __ReleaseBindings(); }");
            sb.Append(Indent3).AppendLine("finally { __view = null; }");
            sb.Append(Indent2).AppendLine("}");
            sb.AppendLine();
        }

        private static void EmitSubscribe(StringBuilder sb, UIBindingPlan plan)
        {
            if (plan.Data.Any(item => item.NeedsInputCycle))
                sb.Append(Indent4).AppendLine("var inputCycle = __uiCycle;");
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
                var handler = binding.HandlerMethod!;
                if (binding.NeedsInputCycle)
                {
                    handler = "__input_" + binding.MemberName;
                    if (subscribe)
                        yield return handler + " = value => { if (inputCycle == __uiCycle) " + binding.HandlerMethod + "(value); };";
                }
                yield return SubscribeLine(binding.FieldName, member, handler, subscribe);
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


        private const string InvalidNativeTarget = "__obfNative == null";

        private static void EmitControlGuard(StringBuilder sb, string field)
        {
            sb.Append(Indent3).Append("if (!__uiBound || __view == null || ").Append(field).AppendLine(" == null)");
        }

        private static void EmitSetValue(StringBuilder sb, DataBindingPlan binding, string field, string access, string display, bool precomputed = false)
        {
            switch (binding.Control)
            {
                case ControlKind.Text:
                    sb.Append(Indent3).Append("var __text = ").Append(display).AppendLine(";");
                    sb.Append(Indent3).Append("if (").Append(field).AppendLine(".text != __text)");
                    sb.Append(Indent4).Append(field).AppendLine(".text = __text;");
                    break;
                case ControlKind.InputField:
                    sb.Append(Indent3).AppendLine("__uiUpdating++;");
                    sb.Append(Indent3).AppendLine("try");
                    sb.Append(Indent3).AppendLine("{");
                    sb.Append(Indent4).Append("var __text = ").Append(display).AppendLine(";");
                    sb.Append(Indent4).Append("if (").Append(field).AppendLine(".text != __text)");
                    sb.Append(Indent4).Append(Indent1).Append(field).AppendLine(".text = __text;");
                    sb.Append(Indent3).AppendLine("}");
                    sb.Append(Indent3).AppendLine("finally");
                    sb.Append(Indent3).AppendLine("{");
                    sb.Append(Indent4).AppendLine("__uiUpdating--;");
                    sb.Append(Indent3).AppendLine("}");
                    break;
                case ControlKind.Toggle:
                    var toggleValue = precomputed || binding.Transform.UsesRawVariable
                        ? access
                        : binding.IsBindable ? "__source != null && __source.Value" : access;
                    sb.Append(Indent3).Append("var __value = ").Append(toggleValue).AppendLine(";");
                    sb.Append(Indent3).Append("if (").Append(field).AppendLine(".isOn != __value)");
                    sb.Append(Indent3).AppendLine("{");
                    sb.Append(Indent4).AppendLine("__uiUpdating++;");
                    sb.Append(Indent4).AppendLine("try");
                    sb.Append(Indent4).AppendLine("{");
                    sb.Append(Indent4).Append(Indent1).Append(field).AppendLine(".isOn = __value;");
                    sb.Append(Indent4).AppendLine("}");
                    sb.Append(Indent4).AppendLine("finally");
                    sb.Append(Indent4).AppendLine("{");
                    sb.Append(Indent4).Append(Indent1).AppendLine("__uiUpdating--;");
                    sb.Append(Indent4).AppendLine("}");
                    sb.Append(Indent3).AppendLine("}");
                    break;
                case ControlKind.Slider:
                    var sliderValue = access;
                    if (!precomputed && !binding.Transform.UsesRawVariable)
                    {
                        if (binding.PropertyType.SpecialType != SpecialType.System_Single)
                            sliderValue = "(float)" + sliderValue;
                        if (binding.IsBindable)
                            sliderValue = "__source == null ? 0f : " + sliderValue;
                    }
                    sb.Append(Indent3).Append("var __value = ").Append(sliderValue).AppendLine(";");
                    sb.Append(Indent3).Append("if (").Append(field).AppendLine(".value != __value)");
                    sb.Append(Indent3).AppendLine("{");
                    sb.Append(Indent4).AppendLine("__uiUpdating++;");
                    sb.Append(Indent4).AppendLine("try");
                    sb.Append(Indent4).AppendLine("{");
                    sb.Append(Indent4).Append(Indent1).Append(field).AppendLine(".value = __value;");
                    sb.Append(Indent4).AppendLine("}");
                    sb.Append(Indent4).AppendLine("finally");
                    sb.Append(Indent4).AppendLine("{");
                    sb.Append(Indent4).Append(Indent1).AppendLine("__uiUpdating--;");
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
            sb.Append(Indent3).Append("if (!__uiBound || __uiUpdating > 0").AppendLine(requireView ? " || __view == null)" : ")");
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
