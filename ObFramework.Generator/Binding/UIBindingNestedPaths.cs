using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ObFramework.Generator.Binding
{
    internal static partial class UIBindingEmitter
    {
        private static string NotificationOwnerType(PathSegmentPlan segment) => segment.OwnerIsAuiView
            ? "global::ObFramework.Plugins.UI.AUIView"
            : "global::System.ComponentModel.INotifyPropertyChanged";

        private static void EmitNestedPathFields(StringBuilder sb, DataBindingPlan binding)
        {
            foreach (var segment in binding.PathSegments)
            {
                if (segment.NeedsOwnerSync)
                {
                    var ownerType = NotificationOwnerType(segment);
                    var handlerType = segment.OwnerIsAuiView
                        ? "global::System.Action<string>"
                        : "global::System.ComponentModel.PropertyChangedEventHandler";
                    sb.Append(Indent2).Append("private ").Append(ownerType)
                        .Append(' ').Append(segment.OwnerField).AppendLine(";");
                    sb.Append(Indent2).Append("private ").Append(handlerType)
                        .Append(' ').Append(segment.OwnerHandlerField).AppendLine(";");
                }

                if (segment.IsBindable)
                {
                    var valueType = UIBindingPlanner.Qualified(segment.ValueType);
                    sb.Append(Indent2).Append("private ").Append(segment.BindableInterfaceExpression)
                        .Append(' ').Append(segment.BindableSourceField).AppendLine(";");
                    sb.Append(Indent2).Append("private global::System.Action<").Append(valueType)
                        .Append("> ").Append(segment.BindableHandlerField).AppendLine(";");
                    if (segment.BindableWriteFlagField != null)
                    {
                        sb.Append(Indent2).Append("private bool ").Append(segment.BindableWriteFlagField).AppendLine(";");
                        sb.Append(Indent2).Append("private ").Append(valueType)
                            .Append(' ').Append(segment.BindableWrittenValueField).AppendLine(";");
                    }
                }
            }
        }

        private static void EmitNestedPathRelease(StringBuilder sb, DataBindingPlan binding, string indent = Indent3)
        {
            for (var i = binding.PathSegments.Count - 1; i >= 0; i--)
            {
                var segment = binding.PathSegments[i];
                if (segment.IsBindable)
                    sb.Append(indent).Append(segment.BindableSyncMethod).AppendLine("(null);");
                if (segment.NeedsOwnerSync)
                    sb.Append(indent).Append(segment.OwnerSyncMethod).AppendLine("(null);");
            }
        }

        private static void EmitNestedPathRefresh(StringBuilder sb, DataBindingPlan binding, string field)
        {
            var segments = binding.PathSegments;
            var leaf = segments[segments.Count - 1];
            var leafType = UIBindingPlanner.Qualified(leaf.ValueType);

            sb.Append(Indent3).AppendLine("bool __missing = false;");
            sb.Append(Indent3).Append(leafType).Append(" __raw = default(").Append(leafType).AppendLine(");");

            for (var i = 0; i < segments.Count; i++)
            {
                var segment = segments[i];
                var isLeaf = i == segments.Count - 1;
                var ownerExpr = i == 0 ? "__view" : "__n" + (i - 1);
                var resultVar = isLeaf ? "__raw" : "__n" + i;
                var resultType = isLeaf
                    ? leafType
                    : UIBindingPlanner.Qualified(segment.UnwrappedValueType ?? segment.ValueType);

                if (!isLeaf)
                    sb.Append(Indent3).Append(resultType).Append(' ').Append(resultVar)
                        .Append(" = default(").Append(resultType).AppendLine(");");

                if (i == 0)
                {
                    EmitSegmentReadBody(sb, Indent3, segment, ownerExpr, resultVar, isLeaf);
                }
                else
                {
                    var prev = segments[i - 1];
                    var prevIsRef = !(prev.UnwrappedValueType ?? prev.ValueType).IsValueType;
                    sb.Append(Indent3).Append("if (__missing");
                    if (prevIsRef)
                        sb.Append(" || global::System.Object.ReferenceEquals(").Append(ownerExpr).Append(", null)");
                    sb.AppendLine(")");
                    sb.Append(Indent3).AppendLine("{");
                    sb.Append(Indent4).AppendLine("__missing = true;");
                    if (segment.NeedsOwnerSync)
                        sb.Append(Indent4).Append(segment.OwnerSyncMethod).AppendLine("(null);");
                    if (segment.IsBindable)
                        sb.Append(Indent4).Append(segment.BindableSyncMethod).AppendLine("(null);");
                    sb.Append(Indent3).AppendLine("}");
                    sb.Append(Indent3).AppendLine("else");
                    sb.Append(Indent3).AppendLine("{");
                    if (segment.NeedsOwnerSync)
                        sb.Append(Indent4).Append(segment.OwnerSyncMethod).Append('(').Append(ownerExpr).AppendLine(");");
                    EmitSegmentReadBody(sb, Indent4, segment, ownerExpr, resultVar, isLeaf);
                    sb.Append(Indent3).AppendLine("}");
                }
            }

            if (binding.HasExplicitTarget)
            {
                var targetType = binding.TargetTypeExpression;
                var empty = binding.TargetType!.SpecialType == SpecialType.System_String
                    ? "string.Empty"
                    : "default(" + targetType + ")";
                var validValue = binding.Transform.UsesRawVariable
                    ? UIBindingTransforms.BuildDisplayValueExpression(binding.Transform, "__raw", binding.FormatLiteral)
                    : (binding.FormatLiteral != null
                        ? "global::System.String.Format(" + binding.FormatLiteral + ", __raw)"
                        : "__raw");

                sb.Append(Indent3).Append(targetType).AppendLine(" __value;");
                sb.Append(Indent3).Append("if (__missing) __value = ").Append(empty).AppendLine(";");
                sb.Append(Indent3).Append("else __value = ").Append(validValue).AppendLine(";");
                EmitExplicitMemberWrite(sb, binding, field);
                return;
            }

            var displayType = binding.Control switch
            {
                ControlKind.Toggle => "bool",
                ControlKind.Slider => "float",
                _ => "string",
            };
            var emptyDisplay = binding.Control switch
            {
                ControlKind.Toggle => "false",
                ControlKind.Slider => "0f",
                _ => "string.Empty",
            };
            string validDisplay;
            if (binding.Transform.UsesRawVariable)
            {
                validDisplay = UIBindingTransforms.BuildDisplayValueExpression(binding.Transform, "__raw", binding.FormatLiteral);
                if (binding.Control != ControlKind.Toggle && binding.Control != ControlKind.Slider)
                {
                    if (binding.FormatLiteral == null && binding.Transform.Kind == DisplayTransformKind.Invert)
                        validDisplay = "global::System.Convert.ToString(" + validDisplay + ")";
                    validDisplay = "(" + validDisplay + ") ?? string.Empty";
                }
                else if (binding.Control == ControlKind.Slider && binding.Transform.Kind != DisplayTransformKind.Method)
                {
                    validDisplay = "(float)(" + validDisplay + ")";
                }
            }
            else if (binding.Control == ControlKind.Toggle)
            {
                validDisplay = "__raw";
            }
            else if (binding.Control == ControlKind.Slider)
            {
                validDisplay = leaf.ValueType.SpecialType == SpecialType.System_Single ? "__raw" : "(float)__raw";
            }
            else
            {
                validDisplay = binding.FormatLiteral != null
                    ? "global::System.String.Format(" + binding.FormatLiteral + ", __raw) ?? string.Empty"
                    : "global::System.Convert.ToString(__raw) ?? string.Empty";
            }

            sb.Append(Indent3).Append(displayType).AppendLine(" __display;");
            sb.Append(Indent3).Append("if (__missing) __display = ").Append(emptyDisplay).AppendLine(";");
            sb.Append(Indent3).Append("else __display = ").Append(validDisplay).AppendLine(";");
            EmitSetValue(sb, binding, field, "__display", "__display", precomputed: true);
        }

        private static void EmitSegmentReadBody(StringBuilder sb, string indent, PathSegmentPlan segment,
            string ownerExpr, string resultVar, bool isLeaf)
        {
            var access = ownerExpr + "." + segment.EscapedName;
            var unwrapNullable = !isLeaf && segment.ValueIsNullableStruct;
            var assignInner = unwrapNullable
                ? indent + "    var __opt" + segment.Index + " = "
                : indent + "    " + resultVar + " = ";

            if (segment.IsBindable)
            {
                var sourceVar = "__b" + segment.Index;
                sb.Append(indent).Append(segment.BindableInterfaceExpression).Append(' ').Append(sourceVar)
                    .Append(" = ").Append(access).AppendLine(";");
                sb.Append(indent).Append(segment.BindableSyncMethod).Append('(').Append(sourceVar).AppendLine(");");
                sb.Append(indent).Append("if (global::System.Object.ReferenceEquals(").Append(sourceVar).AppendLine(", null))");
                sb.Append(indent).AppendLine("    __missing = true;");
                sb.Append(indent).AppendLine("else");
                if (unwrapNullable)
                {
                    sb.Append(indent).AppendLine("{");
                    sb.Append(assignInner).Append(sourceVar).AppendLine(".Value;");
                    sb.Append(indent).Append("    if (!__opt").Append(segment.Index).AppendLine(".HasValue) __missing = true;");
                    sb.Append(indent).Append("    else ").Append(resultVar).Append(" = __opt").Append(segment.Index).AppendLine(".Value;");
                    sb.Append(indent).AppendLine("}");
                }
                else
                {
                    sb.Append(assignInner).Append(sourceVar).AppendLine(".Value;");
                }
                return;
            }

            if (unwrapNullable)
            {
                var optVar = "__opt" + segment.Index;
                sb.Append(indent).Append("var ").Append(optVar).Append(" = ").Append(access).AppendLine(";");
                sb.Append(indent).Append("if (!").Append(optVar).AppendLine(".HasValue) __missing = true;");
                sb.Append(indent).Append("else ").Append(resultVar).Append(" = ").Append(optVar).AppendLine(".Value;");
            }
            else
            {
                sb.Append(indent).Append(resultVar).Append(" = ").Append(access).AppendLine(";");
            }
        }

        private static void EmitNestedPathHelpers(StringBuilder sb, DataBindingPlan binding)
        {
            foreach (var segment in binding.PathSegments)
            {
                if (segment.NeedsOwnerSync)
                    EmitOwnerSyncHelper(sb, segment, binding.RefreshMethod);

                if (segment.IsBindable)
                {
                    EmitBindableSyncHelper(
                        sb,
                        segment.BindableInterfaceExpression!,
                        UIBindingPlanner.Qualified(segment.ValueType),
                        segment.BindableSourceField!,
                        segment.BindableHandlerField!,
                        segment.BindableSyncMethod!,
                        binding.RefreshMethod,
                        segment.BindableWriteFlagField,
                        segment.BindableWrittenValueField,
                        twoWay: segment.BindableWriteFlagField != null);
                }
            }
        }

        private static void EmitOwnerSyncHelper(StringBuilder sb, PathSegmentPlan segment, string refreshMethod)
        {
            var ownerType = NotificationOwnerType(segment);
            var handlerType = segment.OwnerIsAuiView
                ? "global::System.Action<string>"
                : "global::System.ComponentModel.PropertyChangedEventHandler";
            var source = segment.OwnerField!;
            var handler = segment.OwnerHandlerField!;
            var propertyLiteral = SymbolDisplay.FormatLiteral(segment.Name, quote: true);

            sb.Append(Indent2).Append("private void ").Append(segment.OwnerSyncMethod)
                .Append('(').Append(ownerType).AppendLine(" __next)");
            sb.Append(Indent2).AppendLine("{");
            sb.Append(Indent3).Append("if (global::System.Object.ReferenceEquals(").Append(source).AppendLine(", __next)) return;");
            sb.Append(Indent3).Append("var previous = ").Append(source).AppendLine(";");
            sb.Append(Indent3).Append("var previousHandler = ").Append(handler).AppendLine(";");
            sb.Append(Indent3).Append(source).AppendLine(" = null;");
            sb.Append(Indent3).Append(handler).AppendLine(" = null;");
            sb.Append(Indent3).AppendLine("if (previous != null && previousHandler != null)");
            sb.Append(Indent4).AppendLine("previous.PropertyChanged -= previousHandler;");
            sb.Append(Indent3).AppendLine("if (__next != null)");
            sb.Append(Indent3).AppendLine("{");
            sb.Append(Indent4).Append(handlerType).AppendLine(" current = null;");
            sb.Append(Indent4).AppendLine("void RefreshCurrent()");
            sb.Append(Indent4).AppendLine("{");
            sb.Append(Indent4).Append("    if (global::ObFramework.Plugins.UI.UIBindingDispatch.IsMainThread && __uiBound && global::System.Object.ReferenceEquals(current, ")
                .Append(handler).AppendLine("))");
            sb.Append(Indent4).Append("        ").Append(refreshMethod).AppendLine("();");
            sb.Append(Indent4).AppendLine("}");

            if (segment.OwnerIsAuiView)
            {
                sb.Append(Indent4).AppendLine("current = __propertyName =>");
                sb.Append(Indent4).AppendLine("{");
                sb.Append(Indent4).Append("    if (__propertyName != ").Append(propertyLiteral).AppendLine(") return;");
            }
            else
            {
                sb.Append(Indent4).AppendLine("current = (_, __args) =>");
                sb.Append(Indent4).AppendLine("{");
                sb.Append(Indent4).Append("    if (__args != null && !string.IsNullOrEmpty(__args.PropertyName) && __args.PropertyName != ")
                    .Append(propertyLiteral).AppendLine(") return;");
            }

            sb.Append(Indent4).AppendLine("    if (!global::ObFramework.Plugins.UI.UIBindingDispatch.IsMainThread)");
            sb.Append(Indent4).AppendLine("    {");
            sb.Append(Indent4).AppendLine("        global::ObFramework.Plugins.UI.UIBindingDispatch.Post(RefreshCurrent);");
            sb.Append(Indent4).AppendLine("        return;");
            sb.Append(Indent4).AppendLine("    }");
            sb.Append(Indent4).Append("    if (!__uiBound || !global::System.Object.ReferenceEquals(current, ")
                .Append(handler).AppendLine(")) return;");
            sb.Append(Indent4).Append("    ").Append(refreshMethod).AppendLine("();");
            sb.Append(Indent4).AppendLine("};");
            sb.Append(Indent4).AppendLine("__next.PropertyChanged += current;");
            sb.Append(Indent4).Append(source).AppendLine(" = __next;");
            sb.Append(Indent4).Append(handler).AppendLine(" = current;");
            sb.Append(Indent3).AppendLine("}");
            sb.Append(Indent2).AppendLine("}");
            sb.AppendLine();
        }

        private static void EmitNestedPathWriteback(StringBuilder sb, DataBindingPlan binding, ValueConversion conversion)
        {
            var segments = binding.PathSegments;
            var ownerExpr = "__view";
            for (var i = 0; i < segments.Count - 1; i++)
            {
                var segment = segments[i];
                var varName = "__w" + i;
                if (segment.IsBindable)
                {
                    var holder = "__wb" + i;
                    sb.Append(Indent3).Append(segment.BindableInterfaceExpression).Append(" ").Append(holder).Append(" = ").Append(ownerExpr).Append('.')
                        .Append(segment.EscapedName).AppendLine(";");
                    sb.Append(Indent3).Append("if (global::System.Object.ReferenceEquals(").Append(holder).AppendLine(", null)) return;");
                    sb.Append(Indent3).Append("var ").Append(varName).Append(" = ").Append(holder).AppendLine(".Value;");
                }
                else
                {
                    sb.Append(Indent3).Append("var ").Append(varName).Append(" = ").Append(ownerExpr).Append('.')
                        .Append(segment.EscapedName).AppendLine(";");
                }
                sb.Append(Indent3).Append("if (global::System.Object.ReferenceEquals(").Append(varName).AppendLine(", null)) return;");
                ownerExpr = varName;
            }

            var leaf = segments[segments.Count - 1];
            if (leaf.IsBindable)
            {
                sb.Append(Indent3).Append(leaf.BindableInterfaceExpression).Append(" __source = ")
                    .Append(ownerExpr).Append('.').Append(leaf.EscapedName).AppendLine(";");
                sb.Append(Indent3).AppendLine("if (global::System.Object.ReferenceEquals(__source, null)) return;");
                sb.Append(Indent3).Append(leaf.BindableSyncMethod).AppendLine("(__source);");
                sb.Append(Indent3).Append(leaf.BindableWrittenValueField).Append(" = ").Append(conversion.Expression).AppendLine(";");
                sb.Append(Indent3).Append(leaf.BindableWriteFlagField).AppendLine(" = true;");
                sb.Append(Indent3).AppendLine("try");
                sb.Append(Indent3).AppendLine("{");
                sb.Append(Indent4).Append("__source.Value = ").Append(leaf.BindableWrittenValueField).AppendLine(";");
                sb.Append(Indent3).AppendLine("}");
                sb.Append(Indent3).AppendLine("finally");
                sb.Append(Indent3).AppendLine("{");
                sb.Append(Indent4).Append(leaf.BindableWriteFlagField).AppendLine(" = false;");
                sb.Append(Indent4).Append(leaf.BindableWrittenValueField).AppendLine(" = default;");
                sb.Append(Indent3).AppendLine("}");
            }
            else
            {
                sb.Append(Indent3).Append(ownerExpr).Append('.').Append(leaf.EscapedName)
                    .Append(" = ").Append(conversion.Expression).AppendLine(";");
            }
        }
    }
}
