using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ObFramework.Generator.Binding
{
    internal enum DisplayTransformKind
    {
        None = 0,
        Invert,
        BoolMap,
        EnumMap,
        Method,
    }

    internal sealed class DisplayTransformPlan
    {
        public DisplayTransformKind Kind;
        public bool Invert;
        public bool SourceIsNullable;
        public string? TrueLiteral;
        public string? FalseLiteral;
        public string? DefaultLiteral;
        public List<(string Pattern, string ValueLiteral)>? EnumArms;
        public string? MethodQualifier;
        public string? MethodName;
        public string? ParameterCastExpression;
        public bool CastToFloat;
        public bool UsesRawVariable => Kind != DisplayTransformKind.None;
    }

    internal sealed class BindingTransformOptions
    {
        public bool Invert;
        public bool HasTrueValue;
        public TypedConstant TrueValue;
        public bool HasFalseValue;
        public TypedConstant FalseValue;
        public bool HasMap;
        public TypedConstant Map;
        public bool HasDefaultValue;
        public TypedConstant DefaultValue;
        public bool HasConverter;
        public string? Converter;
        public bool HasConvertBack;
        public string? ConvertBack;
        public bool HasConverterType;
        public INamedTypeSymbol? ConverterType;
        public bool HasFormat;
        public string? Format;
    }

    internal static class UIBindingTransforms
    {
        internal static bool TryReadOptions(AttributeData attribute, INamedTypeSymbol controller, IFieldSymbol field,
            List<Diagnostic> diagnostics, Location location, out BindingTransformOptions options)
        {
            options = new BindingTransformOptions();
            foreach (var named in attribute.NamedArguments)
            {
                var key = named.Key;
                var value = named.Value;
                if (value.Kind == TypedConstantKind.Error &&
                    key is "Invert" or "TrueValue" or "FalseValue" or "Map" or "DefaultValue" or
                        "Converter" or "ConvertBack" or "ConverterType" or "Format")
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                        $"[UIBindData] on '{controller.Name}.{field.Name}' has an invalid '{key}' constant expression.");
                    return false;
                }

                switch (key)
                {
                    case "Invert":
                        options.Invert = value.Value is bool b && b;
                        break;
                    case "TrueValue":
                        options.HasTrueValue = true;
                        options.TrueValue = value;
                        break;
                    case "FalseValue":
                        options.HasFalseValue = true;
                        options.FalseValue = value;
                        break;
                    case "Map":
                        options.HasMap = true;
                        options.Map = value;
                        break;
                    case "DefaultValue":
                        options.HasDefaultValue = true;
                        options.DefaultValue = value;
                        break;
                    case "Converter":
                        options.HasConverter = true;
                        options.Converter = value.Value as string;
                        break;
                    case "ConvertBack":
                        options.HasConvertBack = true;
                        options.ConvertBack = value.Value as string;
                        break;
                    case "ConverterType":
                        options.HasConverterType = true;
                        if (value.IsNull)
                        {
                            options.ConverterType = null;
                        }
                        else if (value.Value is INamedTypeSymbol namedType && namedType.TypeKind != TypeKind.Error && !namedType.IsUnboundGenericType)
                        {
                            options.ConverterType = namedType;
                        }
                        else
                        {
                            Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                                $"[UIBindData] on '{controller.Name}.{field.Name}' requires ConverterType to be a concrete non-generic type.");
                            return false;
                        }
                        break;
                    case "Format":
                        if (value.Value is string fmt)
                        {
                            options.HasFormat = true;
                            options.Format = fmt;
                        }
                        break;
                }
            }

            if (options.HasConverter && (string.IsNullOrWhiteSpace(options.Converter) || options.Converter != options.Converter!.Trim() || !SyntaxFacts.IsValidIdentifier(options.Converter)))
            {
                if (options.Converter == null)
                {
                    options.HasConverter = false;
                }
                else
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                        $"[UIBindData] on '{controller.Name}.{field.Name}' requires Converter to be a valid method identifier.");
                    return false;
                }
            }

            if (options.HasConvertBack && (string.IsNullOrWhiteSpace(options.ConvertBack) || options.ConvertBack != options.ConvertBack!.Trim() || !SyntaxFacts.IsValidIdentifier(options.ConvertBack)))
            {
                if (options.ConvertBack == null)
                {
                    options.HasConvertBack = false;
                }
                else
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                        $"[UIBindData] on '{controller.Name}.{field.Name}' requires ConvertBack to be a valid method identifier.");
                    return false;
                }
            }

            if (options.HasConverterType && options.ConverterType != null && !options.HasConverter && !options.HasConvertBack)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                    $"[UIBindData] on '{controller.Name}.{field.Name}' specifies ConverterType without Converter or ConvertBack.");
                return false;
            }

            var hasBoolMap = options.HasTrueValue || options.HasFalseValue;
            var hasEnumMap = options.HasMap && !options.Map.IsNull;
            if (options.HasMap && options.Map.IsNull)
                options.HasMap = false;

            if (options.HasConverter && (options.Invert || hasBoolMap || hasEnumMap))
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                    $"[UIBindData] on '{controller.Name}.{field.Name}' cannot combine Converter with Invert, TrueValue/FalseValue, or Map.");
                return false;
            }

            if (hasEnumMap && (options.Invert || hasBoolMap))
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                    $"[UIBindData] on '{controller.Name}.{field.Name}' cannot combine Map with Invert or TrueValue/FalseValue.");
                return false;
            }

            if (options.HasDefaultValue && !hasEnumMap && !hasBoolMap)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                    $"[UIBindData] on '{controller.Name}.{field.Name}' specifies DefaultValue without Map or TrueValue/FalseValue.");
                return false;
            }

            return true;
        }

        internal static bool HasAnyDisplayTransform(BindingTransformOptions options) =>
            options.Invert || options.HasTrueValue || options.HasFalseValue || options.HasMap || options.HasConverter;

        internal static bool TryBuildDisplayTransform(
            Compilation compilation,
            INamedTypeSymbol controller,
            INamedTypeSymbol view,
            IFieldSymbol field,
            string propertyName,
            ITypeSymbol propertyType,
            ITypeSymbol effectiveTargetType,
            bool hasExplicitTarget,
            ControlKind control,
            BindingTransformOptions options,
            List<Diagnostic> diagnostics,
            Location location,
            out DisplayTransformPlan plan)
        {
            plan = new DisplayTransformPlan();
            var hasBoolMap = options.HasTrueValue || options.HasFalseValue;
            var hasEnumMap = options.HasMap;
            var formatted = options.HasFormat;
            var stringType = compilation.GetSpecialType(SpecialType.System_String);
            var objectType = compilation.GetSpecialType(SpecialType.System_Object);
            var mappingTargetType = formatted ? objectType : effectiveTargetType;

            if (options.HasConverter)
            {
                if (!TryResolveForwardConverter(compilation, controller, field, view, propertyName, propertyType,
                        effectiveTargetType, formatted, options, diagnostics, location, out var method))
                {
                    return false;
                }

                plan.Kind = DisplayTransformKind.Method;
                plan.MethodQualifier = FormatMethodQualifier(controller, options.ConverterType, method!, out var qualifierError, field.Name, "Converter");
                if (qualifierError != null)
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location, qualifierError);
                    return false;
                }
                plan.MethodName = UIBindingPlanner.EscapeIdentifier(method!.Name);
                plan.ParameterCastExpression = "(" + UIBindingPlanner.Qualified(method.Parameters[0].Type) + ")";
                plan.CastToFloat = !hasExplicitTarget && !formatted && control == ControlKind.Slider &&
                    method.ReturnType.SpecialType != SpecialType.System_Single;
                return true;
            }

            if (hasBoolMap)
            {
                UnwrapNullable(propertyType, out var underlying, out var isNullable);
                if (underlying.SpecialType != SpecialType.System_Boolean)
                {
                    Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                        $"TrueValue/FalseValue on '{controller.Name}.{field.Name}' requires a bool source property, but '{view.Name}.{propertyName}' is '{propertyType}'.");
                    return false;
                }

                if (options.HasDefaultValue && !isNullable)
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                        $"DefaultValue on '{controller.Name}.{field.Name}' with TrueValue/FalseValue requires a nullable bool source.");
                    return false;
                }

                if (!TryCheckFormattedTarget(compilation, formatted, stringType, effectiveTargetType, controller, field, view, propertyName, diagnostics, location))
                    return false;

                var trueLit = options.HasTrueValue
                    ? FormatCheckedConstant(compilation, options.TrueValue, mappingTargetType, "TrueValue", controller, field, diagnostics, location)
                    : DefaultFallbackLiteral(mappingTargetType, formatted);
                if (trueLit == null) return false;

                var falseLit = options.HasFalseValue
                    ? FormatCheckedConstant(compilation, options.FalseValue, mappingTargetType, "FalseValue", controller, field, diagnostics, location)
                    : DefaultFallbackLiteral(mappingTargetType, formatted);
                if (falseLit == null) return false;

                string? defaultLit = null;
                if (isNullable)
                {
                    defaultLit = options.HasDefaultValue
                        ? FormatCheckedConstant(compilation, options.DefaultValue, mappingTargetType, "DefaultValue", controller, field, diagnostics, location)
                        : DefaultFallbackLiteral(mappingTargetType, formatted);
                    if (defaultLit == null) return false;
                }

                plan.Kind = DisplayTransformKind.BoolMap;
                plan.Invert = options.Invert;
                plan.SourceIsNullable = isNullable;
                plan.TrueLiteral = CastLiteral(trueLit, mappingTargetType);
                plan.FalseLiteral = CastLiteral(falseLit, mappingTargetType);
                plan.DefaultLiteral = defaultLit != null ? CastLiteral(defaultLit, mappingTargetType) : null;
                return true;
            }

            if (hasEnumMap)
            {
                UnwrapNullable(propertyType, out var underlying, out var isNullable);
                if (underlying.TypeKind != TypeKind.Enum)
                {
                    Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                        $"Map on '{controller.Name}.{field.Name}' requires an enum source property, but '{view.Name}.{propertyName}' is '{propertyType}'.");
                    return false;
                }

                var values = options.Map.Values;
                if (values.IsDefaultOrEmpty || values.Length % 2 != 0)
                {
                    Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                        $"[UIBindData] Map on '{controller.Name}.{field.Name}' must contain a non-empty even number of alternating (enumKey, value) elements.");
                    return false;
                }

                if (!TryCheckFormattedTarget(compilation, formatted, stringType, effectiveTargetType, controller, field, view, propertyName, diagnostics, location))
                    return false;

                var arms = new List<(string Pattern, string ValueLiteral)>(values.Length / 2);
                var seenKeys = new HashSet<ulong>();
                var seenNullKey = false;
                for (var i = 0; i < values.Length; i += 2)
                {
                    var keyConst = values[i];
                    var valConst = values[i + 1];
                    string pattern;
                    if (keyConst.IsNull)
                    {
                        if (!isNullable)
                        {
                            Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                                $"Map on '{controller.Name}.{field.Name}' contains a null key, but '{view.Name}.{propertyName}' is non-nullable enum '{propertyType}'.");
                            return false;
                        }
                        if (seenNullKey)
                        {
                            Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                                $"Map on '{controller.Name}.{field.Name}' contains duplicate null key.");
                            return false;
                        }
                        seenNullKey = true;
                        pattern = "null";
                    }
                    else
                    {
                        if (keyConst.Type == null || !ViewSourceModel.Same(keyConst.Type, underlying))
                        {
                            Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                                $"Map key at index {i} on '{controller.Name}.{field.Name}' has type '{keyConst.Type}', expected '{underlying}'.");
                            return false;
                        }
                        var bits = EnumValueBits(keyConst.Value);
                        if (!seenKeys.Add(bits))
                        {
                            Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                                $"Map on '{controller.Name}.{field.Name}' contains duplicate enum key '{keyConst.Value}'.");
                            return false;
                        }
                        pattern = FormatEnumLiteral(underlying, keyConst.Value!);
                    }

                    var valLit = FormatCheckedConstant(compilation, valConst, mappingTargetType, $"Map[{i + 1}]", controller, field, diagnostics, location);
                    if (valLit == null)
                        return false;
                    arms.Add((pattern, CastLiteral(valLit, mappingTargetType)));
                }

                var fallbackLit = options.HasDefaultValue
                    ? FormatCheckedConstant(compilation, options.DefaultValue, mappingTargetType, "DefaultValue", controller, field, diagnostics, location)
                    : DefaultFallbackLiteral(mappingTargetType, formatted);
                if (fallbackLit == null)
                    return false;

                plan.Kind = DisplayTransformKind.EnumMap;
                plan.SourceIsNullable = isNullable;
                plan.EnumArms = arms;
                plan.DefaultLiteral = CastLiteral(fallbackLit, mappingTargetType);
                return true;
            }

            if (options.Invert)
            {
                if (propertyType.SpecialType != SpecialType.System_Boolean)
                {
                    Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                        $"Invert on '{controller.Name}.{field.Name}' requires a bool source property, but '{view.Name}.{propertyName}' is '{propertyType}'.");
                    return false;
                }

                if (!formatted && !IsImplicitlyConvertible(compilation, compilation.GetSpecialType(SpecialType.System_Boolean), effectiveTargetType) &&
                    !(!hasExplicitTarget && (control == ControlKind.Text || control == ControlKind.InputField)))
                {
                    Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                        $"Binding target on '{controller.Name}.{field.Name}' of type '{effectiveTargetType}' cannot accept bool from Invert.");
                    return false;
                }

                if (!TryCheckFormattedTarget(compilation, formatted, stringType, effectiveTargetType, controller, field, view, propertyName, diagnostics, location))
                    return false;

                plan.Kind = DisplayTransformKind.Invert;
                plan.Invert = true;
                return true;
            }

            plan.Kind = DisplayTransformKind.None;
            return true;
        }

        internal static bool TryBuildReverseConverter(
            Compilation compilation,
            INamedTypeSymbol controller,
            IFieldSymbol field,
            INamedTypeSymbol view,
            string propertyName,
            ITypeSymbol controlValueType,
            ITypeSymbol propertyType,
            BindingTransformOptions options,
            List<Diagnostic> diagnostics,
            Location location,
            out ValueConversion? conversion)
        {
            conversion = null;
            var owner = options.ConverterType ?? controller;
            var external = options.ConverterType != null;
            if (external && !compilation.IsSymbolAccessibleWithin(owner, controller))
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"ConverterType '{owner}' on '{controller.Name}.{field.Name}' is not accessible from '{controller.Name}'.");
                return false;
            }

            var name = options.ConvertBack!;
            var candidates = FindMethodCandidates(compilation, controller, owner, name, external, out var hasNonMethod, out var hasInaccessibleOrInstanceOnly);
            if (candidates.Count == 0)
            {
                var detail = hasInaccessibleOrInstanceOnly
                    ? $"must be an accessible {(external ? "static " : "")}method"
                    : hasNonMethod
                        ? "conflicts with a non-method member of the same name"
                        : "was not found";
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"ConvertBack method '{name}' on '{owner.Name}' for '{controller.Name}.{field.Name}' {detail}.");
                return false;
            }

            var matched = new List<(IMethodSymbol Method, bool IsTryParse, int Rank)>();
            foreach (var method in candidates)
            {
                if (method.Arity != 0)
                    continue;

                var parameters = method.Parameters;
                if (parameters.Length == 1 &&
                    parameters[0].RefKind == RefKind.None &&
                    !parameters[0].IsParams &&
                    !method.ReturnsVoid)
                {
                    if (TryMatchRank(compilation, controlValueType, parameters[0].Type, out var inRank) &&
                        TryMatchRank(compilation, method.ReturnType, propertyType, out var outRank))
                    {
                        matched.Add((method, false, inRank + outRank));
                    }
                }
                else if (parameters.Length == 2 &&
                         parameters[0].RefKind == RefKind.None &&
                         !parameters[0].IsParams &&
                         parameters[1].RefKind == RefKind.Out &&
                         method.ReturnType.SpecialType == SpecialType.System_Boolean)
                {
                    if (TryMatchRank(compilation, controlValueType, parameters[0].Type, out var inRank) &&
                        TryMatchRank(compilation, parameters[1].Type, propertyType, out var outRank))
                    {
                        matched.Add((method, true, inRank + outRank));
                    }
                }
            }

            if (matched.Count == 0)
            {
                Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                    $"ConvertBack method '{owner.Name}.{name}' on '{controller.Name}.{field.Name}' has no compatible signature; expected '{propertyType} {name}({controlValueType})' or 'bool {name}({controlValueType}, out {propertyType})'.");
                return false;
            }

            // Pick the best match on the most derived declaring type (respecting hiding/overriding).
            var best = PickBestCandidate(matched, m => m.Method, m => m.Rank, out var ambiguous);
            if (ambiguous)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"ConvertBack method '{owner.Name}.{name}' on '{controller.Name}.{field.Name}' has ambiguous matching overloads.");
                return false;
            }

            var selected = best.Method;
            var qualifier = FormatMethodQualifier(controller, options.ConverterType, selected, out var qualifierError, field.Name, "ConvertBack");
            if (qualifierError != null)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location, qualifierError);
                return false;
            }
            var callName = qualifier + "." + UIBindingPlanner.EscapeIdentifier(selected.Name);
            var inputArg = "(" + UIBindingPlanner.Qualified(selected.Parameters[0].Type) + ")__value";
            if (best.IsTryParse)
            {
                var outType = UIBindingPlanner.Qualified(selected.Parameters[1].Type);
                conversion = new ValueConversion
                {
                    TargetType = propertyType,
                    Parsed = true,
                    Expression = "__converted",
                    ParseDeclaration = outType + " __converted;",
                    ParseCondition = "!" + callName + "(" + inputArg + ", out __converted)",
                };
            }
            else
            {
                conversion = new ValueConversion
                {
                    TargetType = propertyType,
                    Parsed = false,
                    Expression = callName + "(" + inputArg + ")",
                };
            }
            return true;
        }

        private static bool TryResolveForwardConverter(
            Compilation compilation,
            INamedTypeSymbol controller,
            IFieldSymbol field,
            INamedTypeSymbol view,
            string propertyName,
            ITypeSymbol propertyType,
            ITypeSymbol effectiveTargetType,
            bool formatted,
            BindingTransformOptions options,
            List<Diagnostic> diagnostics,
            Location location,
            out IMethodSymbol? selected)
        {
            selected = null;
            var owner = options.ConverterType ?? controller;
            var external = options.ConverterType != null;
            if (external && !compilation.IsSymbolAccessibleWithin(owner, controller))
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"ConverterType '{owner}' on '{controller.Name}.{field.Name}' is not accessible from '{controller.Name}'.");
                return false;
            }

            var stringType = compilation.GetSpecialType(SpecialType.System_String);
            if (!TryCheckFormattedTarget(compilation, formatted, stringType, effectiveTargetType, controller, field, view, propertyName, diagnostics, location))
                return false;

            var name = options.Converter!;
            var candidates = FindMethodCandidates(compilation, controller, owner, name, external, out var hasNonMethod, out var hasInaccessibleOrInstanceOnly);
            if (candidates.Count == 0)
            {
                var detail = hasInaccessibleOrInstanceOnly
                    ? $"must be an accessible {(external ? "static " : "")}method"
                    : hasNonMethod
                        ? "conflicts with a non-method member of the same name"
                        : "was not found";
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"Converter method '{name}' on '{owner.Name}' for '{controller.Name}.{field.Name}' {detail}.");
                return false;
            }

            var matchedParams = new List<(IMethodSymbol Method, int InRank)>();
            foreach (var method in candidates)
            {
                if (method.Arity != 0 || method.Parameters.Length != 1)
                    continue;
                var param = method.Parameters[0];
                if (param.RefKind != RefKind.None || param.IsParams)
                    continue;
                if (TryMatchRank(compilation, propertyType, param.Type, out var inRank))
                    matchedParams.Add((method, inRank));
            }

            if (matchedParams.Count == 0)
            {
                Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                    $"Converter method '{owner.Name}.{name}' on '{controller.Name}.{field.Name}' has no overload accepting '{propertyType}'.");
                return false;
            }

            var returnMatches = new List<(IMethodSymbol Method, int Rank)>();
            foreach (var item in matchedParams)
            {
                if (item.Method.ReturnsVoid)
                    continue;
                if (formatted)
                {
                    if (IsImplicitlyConvertible(compilation, item.Method.ReturnType, compilation.GetSpecialType(SpecialType.System_Object)))
                        returnMatches.Add((item.Method, item.InRank));
                }
                else if (TryMatchRank(compilation, item.Method.ReturnType, effectiveTargetType, out var outRank))
                {
                    returnMatches.Add((item.Method, item.InRank + outRank));
                }
            }

            if (returnMatches.Count == 0)
            {
                var retDesc = string.Join(", ", matchedParams.Select(m => m.Method.ReturnsVoid ? "void" : m.Method.ReturnType.ToDisplayString()).Distinct());
                Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                    $"Converter method '{owner.Name}.{name}' on '{controller.Name}.{field.Name}' returns '{retDesc}', which is incompatible with target type '{effectiveTargetType}'.");
                return false;
            }

            var best = PickBestCandidate(returnMatches, m => m.Method, m => m.Rank, out var ambiguous);
            if (ambiguous)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidDeclaration, location,
                    $"Converter method '{owner.Name}.{name}' on '{controller.Name}.{field.Name}' has ambiguous matching overloads.");
                return false;
            }

            selected = best.Method;
            return true;
        }

        private static List<IMethodSymbol> FindMethodCandidates(
            Compilation compilation,
            INamedTypeSymbol controller,
            INamedTypeSymbol owner,
            string name,
            bool requireStatic,
            out bool hasNonMethod,
            out bool hasInaccessibleOrInstanceOnly)
        {
            hasNonMethod = false;
            hasInaccessibleOrInstanceOnly = false;
            var result = new List<IMethodSymbol>();
            for (var current = owner; current != null; current = current.BaseType)
            {
                foreach (var member in current.GetMembers(name))
                {
                    if (member is not IMethodSymbol method || method.MethodKind != MethodKind.Ordinary)
                    {
                        if (compilation.IsSymbolAccessibleWithin(member, controller, throughType: owner))
                            hasNonMethod = true;
                        continue;
                    }
                    if (!compilation.IsSymbolAccessibleWithin(method, controller, throughType: owner))
                    {
                        hasInaccessibleOrInstanceOnly = true;
                        continue;
                    }
                    if (requireStatic && !method.IsStatic)
                    {
                        hasInaccessibleOrInstanceOnly = true;
                        continue;
                    }
                    result.Add(method);
                }
            }
            return result;
        }

        private static T PickBestCandidate<T>(List<T> candidates, Func<T, IMethodSymbol> getMethod, Func<T, int> getRank, out bool ambiguous)
        {
            ambiguous = false;
            if (candidates.Count == 1)
                return candidates[0];

            // Prefer most derived declaring type when signatures are identical (hiding/override).
            var distinct = new List<T>();
            foreach (var candidate in candidates)
            {
                var method = getMethod(candidate);
                var hidden = candidates.Any(other =>
                {
                    var om = getMethod(other);
                    if (ViewSourceModel.Same(om, method))
                        return false;
                    if (method.Parameters.Length != om.Parameters.Length)
                        return false;
                    for (var i = 0; i < method.Parameters.Length; i++)
                    {
                        if (!ViewSourceModel.Same(method.Parameters[i].Type, om.Parameters[i].Type) ||
                            method.Parameters[i].RefKind != om.Parameters[i].RefKind)
                            return false;
                    }
                    return ViewSourceModel.DerivesFrom(om.ContainingType, method.ContainingType) &&
                           !ViewSourceModel.Same(om.ContainingType, method.ContainingType);
                });
                if (!hidden)
                    distinct.Add(candidate);
            }

            if (distinct.Count == 1)
                return distinct[0];

            var bestRank = distinct.Min(getRank);
            var winners = distinct.Where(c => getRank(c) == bestRank).ToList();
            if (winners.Count != 1)
            {
                ambiguous = true;
                return winners[0];
            }
            return winners[0];
        }

        private static bool TryMatchRank(Compilation compilation, ITypeSymbol from, ITypeSymbol to, out int rank)
        {
            rank = 0;
            if (from.TypeKind == TypeKind.Error || to.TypeKind == TypeKind.Error)
                return false;
            if (ViewSourceModel.Same(from, to))
            {
                rank = 0;
                return true;
            }
            var conversion = compilation.ClassifyConversion(from, to);
            if (!conversion.Exists || !conversion.IsImplicit)
                return false;
            rank = 1;
            return true;
        }

        private static bool TryCheckFormattedTarget(
            Compilation compilation,
            bool formatted,
            ITypeSymbol stringType,
            ITypeSymbol effectiveTargetType,
            INamedTypeSymbol controller,
            IFieldSymbol field,
            INamedTypeSymbol view,
            string propertyName,
            List<Diagnostic> diagnostics,
            Location location)
        {
            if (!formatted)
                return true;
            if (IsImplicitlyConvertible(compilation, stringType, effectiveTargetType))
                return true;
            Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                $"Binding target of type '{effectiveTargetType}' on '{controller.Name}.{field.Name}' cannot accept formatted string from '{view.Name}.{propertyName}'.");
            return false;
        }

        private static bool IsImplicitlyConvertible(Compilation compilation, ITypeSymbol from, ITypeSymbol to)
        {
            if (from.TypeKind == TypeKind.Error || to.TypeKind == TypeKind.Error)
                return false;
            var conversion = compilation.ClassifyConversion(from, to);
            return conversion.Exists && conversion.IsImplicit;
        }

        private static void UnwrapNullable(ITypeSymbol type, out ITypeSymbol underlying, out bool isNullable)
        {
            if (type is INamedTypeSymbol named &&
                named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                named.TypeArguments.Length == 1)
            {
                underlying = named.TypeArguments[0];
                isNullable = true;
                return;
            }
            underlying = type;
            isNullable = false;
        }

        private static string? FormatMethodQualifier(
            INamedTypeSymbol controller,
            INamedTypeSymbol? converterType,
            IMethodSymbol method,
            out string? error,
            string fieldName,
            string role)
        {
            error = null;
            if (method.IsStatic)
                return UIBindingPlanner.Qualified(method.ContainingType);
            if (ViewSourceModel.Same(method.ContainingType, controller))
                return "this";

            // A derived controller (or intermediate base) may declare another overload with the same
            // name; C# member lookup stops there before reaching the selected base method.
            var hasHiding = false;
            for (var current = controller; current != null && !ViewSourceModel.Same(current, method.ContainingType); current = current.BaseType)
            {
                if (current.GetMembers(method.Name).OfType<IMethodSymbol>().Any(m => m.MethodKind == MethodKind.Ordinary))
                {
                    hasHiding = true;
                    break;
                }
            }
            if (!hasHiding)
                return "this";

            // Check whether `base.` reaches the exact selected declaring type cleanly (no intermediate hiding).
            var firstBaseMatch = (INamedTypeSymbol?)null;
            for (var current = controller.BaseType; current != null; current = current.BaseType)
            {
                if (current.GetMembers(method.Name).OfType<IMethodSymbol>().Any(m => m.MethodKind == MethodKind.Ordinary))
                {
                    firstBaseMatch = current;
                    break;
                }
            }
            if (firstBaseMatch == null || ViewSourceModel.Same(firstBaseMatch, method.ContainingType))
                return "base";

            error = $"{role} method '{method.Name}' on '{method.ContainingType.Name}' for '{controller.Name}.{fieldName}' is hidden by '{firstBaseMatch.Name}.{method.Name}' and cannot be invoked unambiguously.";
            return null;
        }

        private static string? FormatCheckedConstant(
            Compilation compilation,
            TypedConstant constant,
            ITypeSymbol targetType,
            string label,
            INamedTypeSymbol controller,
            IFieldSymbol field,
            List<Diagnostic> diagnostics,
            Location location)
        {
            if (constant.Kind == TypedConstantKind.Error)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                    $"[UIBindData] {label} on '{controller.Name}.{field.Name}' is not a valid constant.");
                return null;
            }

            if (constant.Kind == TypedConstantKind.Array)
            {
                Add(diagnostics, UIBindingDiagnostics.InvalidArgument, location,
                    $"[UIBindData] {label} on '{controller.Name}.{field.Name}' cannot be an array constant.");
                return null;
            }

            if (constant.IsNull)
            {
                if (targetType.IsReferenceType ||
                    targetType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
                {
                    return "null";
                }
                Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                    $"[UIBindData] {label} on '{controller.Name}.{field.Name}' cannot be null for non-nullable target type '{targetType}'.");
                return null;
            }

            if (constant.Type == null || !IsImplicitlyConvertible(compilation, constant.Type, targetType))
            {
                Add(diagnostics, UIBindingDiagnostics.IncompatibleValue, location,
                    $"[UIBindData] {label} on '{controller.Name}.{field.Name}' of type '{constant.Type}' cannot be assigned to '{targetType}'.");
                return null;
            }

            var literal = FormatConstantValue(constant);
            // Small integral literals otherwise become boxed Int32 when mapped to object.
            return constant.Type.SpecialType is SpecialType.System_Byte or SpecialType.System_SByte
                or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_UInt32
                or SpecialType.System_Int64 or SpecialType.System_UInt64
                ? CastLiteral("(" + literal + ")", constant.Type)
                : literal;
        }

        private static string FormatConstantValue(TypedConstant constant)
        {
            if (constant.IsNull)
                return "null";
            if (constant.Kind == TypedConstantKind.Enum && constant.Type != null)
                return FormatEnumLiteral(constant.Type, constant.Value!);
            if (constant.Kind == TypedConstantKind.Type && constant.Value is ITypeSymbol type)
                return "typeof(" + UIBindingPlanner.Qualified(type) + ")";
            var value = constant.Value!;
            switch (value)
            {
                case float f:
                    if (float.IsNaN(f)) return "float.NaN";
                    if (float.IsPositiveInfinity(f)) return "float.PositiveInfinity";
                    if (float.IsNegativeInfinity(f)) return "float.NegativeInfinity";
                    return f.ToString("R", CultureInfo.InvariantCulture) + "f";
                case double d:
                    if (double.IsNaN(d)) return "double.NaN";
                    if (double.IsPositiveInfinity(d)) return "double.PositiveInfinity";
                    if (double.IsNegativeInfinity(d)) return "double.NegativeInfinity";
                    return d.ToString("R", CultureInfo.InvariantCulture) + "d";
                default:
                    return SymbolDisplay.FormatPrimitive(value, quoteStrings: true, useHexadecimalNumbers: false);
            }
        }

        private static string FormatEnumLiteral(ITypeSymbol enumType, object rawValue)
        {
            var qualified = UIBindingPlanner.Qualified(enumType);
            var literal = SymbolDisplay.FormatPrimitive(rawValue, quoteStrings: false, useHexadecimalNumbers: false);
            if (literal.StartsWith("-", StringComparison.Ordinal))
                return "(" + qualified + ")(" + literal + ")";
            return "(" + qualified + ")" + literal;
        }

        private static string DefaultFallbackLiteral(ITypeSymbol targetType, bool formatted)
        {
            if (formatted || targetType.SpecialType == SpecialType.System_String)
                return "string.Empty";
            return "default(" + UIBindingPlanner.Qualified(targetType) + ")";
        }

        private static string CastLiteral(string literal, ITypeSymbol targetType) =>
            "(" + UIBindingPlanner.Qualified(targetType) + ")" + literal;

        private static ulong EnumValueBits(object? value)
        {
            switch (value)
            {
                case sbyte v: return unchecked((ulong)(long)v);
                case byte v: return v;
                case short v: return unchecked((ulong)(long)v);
                case ushort v: return v;
                case int v: return unchecked((ulong)(long)v);
                case uint v: return v;
                case long v: return unchecked((ulong)v);
                case ulong v: return v;
                default: return 0UL;
            }
        }

        internal static string BuildDisplayValueExpression(DisplayTransformPlan transform, string rawExpr, string? formatLiteral)
        {
            string value;
            switch (transform.Kind)
            {
                case DisplayTransformKind.Invert:
                    value = "!" + rawExpr;
                    break;
                case DisplayTransformKind.BoolMap:
                    if (transform.SourceIsNullable)
                    {
                        var cond = transform.Invert ? "!" + rawExpr + ".Value" : rawExpr + ".Value";
                        value = "(" + rawExpr + ".HasValue ? (" + cond + " ? " + transform.TrueLiteral + " : " + transform.FalseLiteral + ") : " + transform.DefaultLiteral + ")";
                    }
                    else
                    {
                        var cond = transform.Invert ? "!" + rawExpr : rawExpr;
                        value = "(" + cond + " ? " + transform.TrueLiteral + " : " + transform.FalseLiteral + ")";
                    }
                    break;
                case DisplayTransformKind.EnumMap:
                    var arms = string.Join(", ", transform.EnumArms!.Select(a => a.Pattern + " => " + a.ValueLiteral));
                    value = "(" + rawExpr + " switch { " + arms + ", _ => " + transform.DefaultLiteral + " })";
                    break;
                case DisplayTransformKind.Method:
                    value = transform.MethodQualifier + "." + transform.MethodName + "(" + transform.ParameterCastExpression + rawExpr + ")";
                    if (transform.CastToFloat)
                        value = "(float)(" + value + ")";
                    break;
                default:
                    value = rawExpr;
                    break;
            }

            if (formatLiteral != null)
                return "global::System.String.Format(" + formatLiteral + ", (object)(" + value + "))";
            return value;
        }

        private static void Add(List<Diagnostic> diagnostics, DiagnosticDescriptor descriptor, Location location, string message) =>
            diagnostics.Add(Diagnostic.Create(descriptor, location, message));
    }
}
