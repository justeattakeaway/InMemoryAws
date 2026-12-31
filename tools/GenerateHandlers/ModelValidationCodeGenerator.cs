using System.Text;
using System.Text.Json;

namespace GenerateHandlers;

/// <summary>
/// Writes <c>{Service}RequestValidation.g.cs</c> for a JSON service whose models come from
/// <see cref="InternalTypeGenerator"/>: <c>Validate_{Shape}</c> per request structure, checking the
/// model's constraints (required, length, range, pattern, enum) as AWS's request validation does,
/// with its <c>1 validation error detected: ...</c> clauses, members in the order AWS reports them
/// (<see cref="ShapeJsonCodeGenerator.InValidationOrder"/>), and <c>Render_{Shape}</c>, a structure
/// as AWS's Java models print one (<c>Target(id=a, arn=b, ...)</c>).
/// </summary>
/// <remarks>
/// <see cref="InternalTypeGenerator"/> starts every list and map as empty, so an absent optional
/// list reads as an empty one: its minimum length is only checked once it has elements.
/// </remarks>
internal sealed class ModelValidationCodeGenerator
{
    private readonly string _serviceName;
    private readonly string _modelNamespace;
    private readonly JsonElement _shapes;
    private readonly Dictionary<string, string> _classNames = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _structures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _patternFields = new(StringComparer.Ordinal);
    private readonly IReadOnlySet<string> _uncheckedPatterns;

    /// <summary>Shapes of text whose longest length the service checks in a way of its own.</summary>
    public IReadOnlySet<string> UncheckedMaxima { get; init; } = new HashSet<string>();

    /// <summary>Whether <c>\w</c> and <c>\d</c> match ASCII alone, as they do in the Java AWS checks patterns with.</summary>
    public bool AsciiClasses { get; init; }

    private readonly IReadOnlyDictionary<string, string[]> _enumOrder;
    private int _lambda;

    /// <summary>The operations whose input is validated, by name, with their input shape.</summary>
    public IReadOnlyDictionary<string, string> ValidatedOperations { get; }

    /// <summary>The class whose <c>Missing</c> and <c>Clause</c> word a broken constraint.</summary>
    public string ClausesClass { get; init; } = "AwsValidation";

    /// <param name="serviceChecked">
    /// Operations the service validates in its own way (EventBridge's PutEvents fails an entry in
    /// place rather than refusing the request), whose input gets no generated validation.
    /// </param>
    /// <param name="uncheckedPatterns">
    /// String shapes whose model pattern the service does not enforce (EventBridge accepts a
    /// non-ASCII <c>HeaderValue</c>, which its published pattern excludes).
    /// </param>
    /// <param name="enumOrder">
    /// Enums whose value set the service's message lists in an order of its own, not the model's
    /// (EventBridge words <c>IncludeDetail</c>'s as <c>[FULL, NONE]</c>).
    /// </param>
    /// <param name="extraStructures">
    /// Structures to write a <c>Validate_{Shape}</c> for although no validated operation reaches
    /// them, for the service's own checks to call (EventBridge's <c>PutEventsRequestEntry</c>, whose
    /// model constraints refuse a PutEvents request whole).
    /// </param>
    public ModelValidationCodeGenerator(
        string serviceName,
        string modelNamespace,
        JsonElement shapes,
        JsonElement operations,
        IReadOnlySet<string> serviceChecked,
        IReadOnlySet<string> uncheckedPatterns,
        IReadOnlyDictionary<string, string[]> enumOrder,
        IReadOnlyCollection<string>? extraStructures = null)
    {
        _serviceName = serviceName;
        _uncheckedPatterns = uncheckedPatterns;
        _enumOrder = enumOrder;
        _modelNamespace = modelNamespace;
        _shapes = shapes;
        var validated = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var operation in operations.EnumerateObject())
        {
            // The class names InternalTypeGenerator gives operation inputs and outputs.
            if (operation.Value.TryGetProperty("input", out var input))
            {
                var inputShape = input.GetProperty("shape").GetString()!;
                _classNames[inputShape] = $"{operation.Name}Request";
                if (!serviceChecked.Contains(operation.Name))
                {
                    validated[operation.Name] = inputShape;
                }
            }

            if (operation.Value.TryGetProperty("output", out var output))
            {
                _classNames[output.GetProperty("shape").GetString()!] = $"{operation.Name}Response";
            }
        }

        ValidatedOperations = validated;
        foreach (var inputShape in validated.Values)
        {
            Collect(inputShape);
        }

        foreach (var structure in extraStructures ?? [])
        {
            Collect(structure);
        }
    }

    private JsonElement Shape(string name) => _shapes.GetProperty(name);

    private string TypeOf(string name) => Shape(name).GetProperty("type").GetString()!;

    private string ClassName(string shapeName) => _classNames.TryGetValue(shapeName, out var name) ? name : PascalCase(shapeName);

    private static IEnumerable<(string Name, string Shape)> Members(JsonElement structure) =>
        structure.TryGetProperty("members", out var members)
            ? members.EnumerateObject().Select(m => (m.Name, m.Value.GetProperty("shape").GetString()!))
            : [];

    private static HashSet<string> Required(JsonElement structure) =>
        structure.TryGetProperty("required", out var required)
            ? required.EnumerateArray().Select(r => r.GetString()!).ToHashSet(StringComparer.Ordinal)
            : [];

    private string ListMember(string list) => Shape(list).GetProperty("member").GetProperty("shape").GetString()!;

    private string MapKey(string map) => Shape(map).GetProperty("key").GetProperty("shape").GetString()!;

    private string MapValue(string map) => Shape(map).GetProperty("value").GetProperty("shape").GetString()!;

    private static string LowerCamel(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    private static string PascalCase(string name) => char.IsUpper(name[0]) ? name : char.ToUpperInvariant(name[0]) + name[1..];

    private static bool IsValueType(string type) => type is "integer" or "long" or "double" or "float" or "boolean" or "timestamp";

    private void Collect(string shapeName)
    {
        switch (TypeOf(shapeName))
        {
            case "structure":
                if (_structures.Add(shapeName))
                {
                    foreach (var (_, member) in Members(Shape(shapeName)))
                    {
                        Collect(member);
                    }
                }

                break;
            case "list":
                Collect(ListMember(shapeName));
                break;
            case "map":
                Collect(MapValue(shapeName));
                break;
        }
    }

    public string Generate()
    {
        var code = new StringBuilder();
        var body = new StringBuilder();
        foreach (var structure in _structures)
        {
            GenerateValidator(body, structure);
        }

        foreach (var structure in _structures)
        {
            GenerateRenderer(body, structure);
        }

        code.AppendLine("// <auto-generated/>");
        code.AppendLine($"// Generated request validation for {_serviceName}: the model's constraints, as AWS words them");
        code.AppendLine("#nullable enable");
        code.AppendLine();
        code.AppendLine($"using {_modelNamespace};");
        code.AppendLine();
        code.AppendLine("namespace InMemoryAws.Http;");
        code.AppendLine();
        code.AppendLine($"internal static class {_serviceName}RequestValidation");
        code.AppendLine("{");
        code.Append(body);
        foreach (var (pattern, field) in _patternFields.OrderBy(p => p.Value, StringComparer.Ordinal))
        {
            // Compiled on first use, each on its own; anchored with \z, as AWS matches the whole value.
            var backing = "_" + char.ToLowerInvariant(field[0]) + field[1..];
            code.AppendLine($"    private static System.Text.RegularExpressions.Regex? {backing};");
            code.AppendLine($"    private static System.Text.RegularExpressions.Regex {field} => {backing} ??= new({ShapeJsonCodeGenerator.Literal("^(?:" + (AsciiClasses ? Ascii(ShapeJsonCodeGenerator.DotNetPattern(pattern)) : ShapeJsonCodeGenerator.DotNetPattern(pattern)) + @")\z")}, System.Text.RegularExpressions.RegexOptions.CultureInvariant);");
        }

        code.AppendLine("}");
        return code.ToString();
    }

    private void GenerateValidator(StringBuilder code, string shapeName)
    {
        var shape = Shape(shapeName);
        var required = Required(shape);
        code.AppendLine($"    internal static void Validate_{shapeName}({ClassName(shapeName)} value, string path, List<string> violations)");
        code.AppendLine("    {");
        foreach (var (name, memberShape) in ShapeJsonCodeGenerator.InValidationOrder(Members(shape)))
        {
            var property = $"value.{PascalCase(name)}";
            var isRequired = required.Contains(name);
            var checks = new StringBuilder();
            var present = IsValueType(TypeOf(memberShape)) ? property + ".Value" : property;
            AppendValueChecks(checks, memberShape, present, "memberPath", "                ", depth: 0, optional: !isRequired);
            if (!isRequired && checks.Length == 0)
            {
                continue;
            }

            var memberName = ShapeJsonCodeGenerator.Literal(LowerCamel(name));
            code.AppendLine("        {");
            code.AppendLine($"            var memberPath = path.Length == 0 ? {memberName} : path + \".\" + {memberName};");
            if (isRequired)
            {
                code.AppendLine($"            if ({property} is null)");
                code.AppendLine("            {");
                code.AppendLine($"                violations.Add({ClausesClass}.Missing(memberPath));");
                code.AppendLine("            }");
            }

            if (checks.Length > 0)
            {
                code.AppendLine($"            if ({property} is not null)");
                code.AppendLine("            {");
                code.Append(checks);
                code.AppendLine("            }");
            }

            code.AppendLine("        }");
        }

        code.AppendLine("    }");
        code.AppendLine();
    }

    private static string ElementPath(string pathVariable, string index) =>
        $"{pathVariable} + \".\" + ({index} + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + \".member\"";

    /// <summary>The checks on one present value of <paramref name="shapeName"/> at <paramref name="pathVariable"/>.</summary>
    private void AppendValueChecks(StringBuilder code, string shapeName, string value, string pathVariable, string indent, int depth, bool optional)
    {
        var shape = Shape(shapeName);
        var min = shape.TryGetProperty("min", out var minElement) ? minElement.GetDouble() : (double?)null;
        var max = shape.TryGetProperty("max", out var maxElement) ? maxElement.GetDouble() : (double?)null;
        if (min == 0 && TypeOf(shapeName) is "string" or "list" or "map")
        {
            // A length or count is never below 0.
            min = null;
        }

        switch (TypeOf(shapeName))
        {
            case "string":
                if (min is not null)
                {
                    code.AppendLine($"{indent}if ({value}.Length < {(long)min})");
                    code.AppendLine($"{indent}    violations.Add({ClausesClass}.Clause({value}, {pathVariable}, \"Member must have length greater than or equal to {(long)min}\"));");
                }

                if (max is not null && !UncheckedMaxima.Contains(shapeName))
                {
                    code.AppendLine($"{indent}if ({value}.Length > {(long)max})");
                    code.AppendLine($"{indent}    violations.Add({ClausesClass}.Clause({value}, {pathVariable}, \"Member must have length less than or equal to {(long)max}\"));");
                }

                if (Pattern(shapeName) is { } pattern)
                {
                    code.AppendLine($"{indent}if (!{PatternField(pattern)}.IsMatch({value}))");
                    code.AppendLine($"{indent}    violations.Add({ClausesClass}.Clause({value}, {pathVariable}, {ShapeJsonCodeGenerator.Literal("Member must satisfy regular expression pattern: " + pattern)}));");
                }

                if (shape.TryGetProperty("enum", out var values))
                {
                    var names = EnumValues(shapeName, values);
                    code.AppendLine($"{indent}if ({string.Join(" && ", names.Select(n => $"!string.Equals({value}, {ShapeJsonCodeGenerator.Literal(n)}, StringComparison.Ordinal)"))})");
                    code.AppendLine($"{indent}    violations.Add({ClausesClass}.Clause({value}, {pathVariable}, {ShapeJsonCodeGenerator.Literal("Member must satisfy enum value set: [" + string.Join(", ", names) + "]")}));");
                }

                break;
            case "integer" or "long" or "double" or "float":
                if (min is not null)
                {
                    code.AppendLine($"{indent}if ({value} < {ShapeJsonCodeGenerator.Number(min.Value)})");
                    code.AppendLine($"{indent}    violations.Add({ClausesClass}.Clause({Render(shapeName, value)}, {pathVariable}, \"Member must have value greater than or equal to {ShapeJsonCodeGenerator.Number(min.Value)}\"));");
                }

                if (max is not null)
                {
                    code.AppendLine($"{indent}if ({value} > {ShapeJsonCodeGenerator.Number(max.Value)})");
                    code.AppendLine($"{indent}    violations.Add({ClausesClass}.Clause({Render(shapeName, value)}, {pathVariable}, \"Member must have value less than or equal to {ShapeJsonCodeGenerator.Number(max.Value)}\"));");
                }

                break;
            case "list":
            {
                if (min is not null)
                {
                    // An absent optional list reads as an empty one.
                    var guard = optional ? $"{value}.Count > 0 && " : "";
                    code.AppendLine($"{indent}if ({guard}{value}.Count < {(long)min})");
                    code.AppendLine($"{indent}    violations.Add({ClausesClass}.Clause({Render(shapeName, value)}, {pathVariable}, \"Member must have length greater than or equal to {(long)min}\"));");
                }

                if (max is not null)
                {
                    code.AppendLine($"{indent}if ({value}.Count > {(long)max})");
                    code.AppendLine($"{indent}    violations.Add({ClausesClass}.Clause({Render(shapeName, value)}, {pathVariable}, \"Member must have length less than or equal to {(long)max}\"));");
                }

                var memberShape = ListMember(shapeName);
                if (TypeOf(memberShape) is "string" or "integer" or "long")
                {
                    // As for a map's keys and values, AWS reports a scalar element that breaks its
                    // shape's constraints once for the whole list, listing every requirement of that
                    // shape (RemoveTargets' Ids, PutEvents' Resources).
                    var requirements = Requirements(memberShape);
                    if (requirements.Count > 0)
                    {
                        var scalar = $"element{depth}";
                        code.AppendLine($"{indent}foreach (var {scalar} in {value})");
                        code.AppendLine($"{indent}{{");
                        code.AppendLine($"{indent}    if ({Violates(memberShape, scalar)})");
                        code.AppendLine($"{indent}    {{");
                        code.AppendLine($"{indent}        violations.Add({ClausesClass}.Clause({Render(shapeName, value)}, {pathVariable}, {ShapeJsonCodeGenerator.Literal("Member must satisfy constraint: [" + string.Join(", ", requirements) + "]")}));");
                        code.AppendLine($"{indent}        break;");
                        code.AppendLine($"{indent}    }}");
                        code.AppendLine($"{indent}}}");
                    }

                    break;
                }

                var i = $"i{depth}";
                var elementChecks = new StringBuilder();
                var element = $"item{depth}";
                AppendValueChecks(elementChecks, memberShape, element, $"elementPath{depth}", indent + "    ", depth + 1, optional: false);
                if (elementChecks.Length > 0)
                {
                    code.AppendLine($"{indent}for (var {i} = 0; {i} < {value}.Count; {i}++)");
                    code.AppendLine($"{indent}{{");
                    code.AppendLine($"{indent}    var {element} = {value}[{i}];");
                    code.AppendLine($"{indent}    var elementPath{depth} = {ElementPath(pathVariable, i)};");
                    code.Append(elementChecks);
                    code.AppendLine($"{indent}}}");
                }

                break;
            }
            case "map":
            {
                if (min is not null)
                {
                    var guard = optional ? $"{value}.Count > 0 && " : "";
                    code.AppendLine($"{indent}if ({guard}{value}.Count < {(long)min})");
                    code.AppendLine($"{indent}    violations.Add({ClausesClass}.Clause({Render(shapeName, value)}, {pathVariable}, \"Member must have length greater than or equal to {(long)min}\"));");
                }

                if (max is not null)
                {
                    code.AppendLine($"{indent}if ({value}.Count > {(long)max})");
                    code.AppendLine($"{indent}    violations.Add({ClausesClass}.Clause({Render(shapeName, value)}, {pathVariable}, \"Member must have length less than or equal to {(long)max}\"));");
                }

                // AWS reports a key or a scalar value that breaks its shape's constraints once for
                // the whole map, listing every requirement of that shape.
                foreach (var (part, partShape, items, label) in new[]
                         {
                             ("key", MapKey(shapeName), $"{value}.Keys", "Map keys"),
                             ("value", MapValue(shapeName), $"{value}.Values", "Map value"),
                         })
                {
                    var requirements = Requirements(partShape);
                    if (requirements.Count == 0 || TypeOf(partShape) is not ("string" or "integer" or "long"))
                    {
                        continue;
                    }

                    var item = $"{part}{depth}";
                    code.AppendLine($"{indent}foreach (var {item} in {items})");
                    code.AppendLine($"{indent}{{");
                    code.AppendLine($"{indent}    if ({Violates(partShape, item)})");
                    code.AppendLine($"{indent}    {{");
                    code.AppendLine($"{indent}        violations.Add({ClausesClass}.Clause({Render(shapeName, value)}, {pathVariable}, {ShapeJsonCodeGenerator.Literal(label + " must satisfy constraint: [" + string.Join(", ", requirements) + "]")}));");
                    code.AppendLine($"{indent}        break;");
                    code.AppendLine($"{indent}    }}");
                    code.AppendLine($"{indent}}}");
                }

                if (TypeOf(MapValue(shapeName)) == "structure")
                {
                    var entry = $"entry{depth}";
                    code.AppendLine($"{indent}foreach (var {entry} in {value})");
                    code.AppendLine($"{indent}{{");
                    code.AppendLine($"{indent}    Validate_{MapValue(shapeName)}({entry}.Value, {pathVariable} + \".\" + {entry}.Key + \".member\", violations);");
                    code.AppendLine($"{indent}}}");
                }

                break;
            }
            case "structure":
                code.AppendLine($"{indent}Validate_{shapeName}({value}, {pathVariable}, violations);");
                break;
        }
    }

    /// <summary>Every requirement a value of a scalar shape must meet, as AWS words them (max first).</summary>
    private List<string> Requirements(string shapeName)
    {
        var shape = Shape(shapeName);
        var result = new List<string>();
        var noun = TypeOf(shapeName) is "integer" or "long" ? "value" : "length";
        if (shape.TryGetProperty("max", out var max))
        {
            result.Add($"Member must have {noun} less than or equal to {ShapeJsonCodeGenerator.Number(max.GetDouble())}");
        }

        if (shape.TryGetProperty("min", out var min))
        {
            result.Add($"Member must have {noun} greater than or equal to {ShapeJsonCodeGenerator.Number(min.GetDouble())}");
        }
        else if (TypeOf(shapeName) == "string" && shape.TryGetProperty("max", out _))
        {
            // The service's own model gives these a minimum of 0, which the published one leaves
            // out (measured on EventBridge's HeaderKey and QueryStringValue).
            result.Add($"Member must have {noun} greater than or equal to 0");
        }

        if (Pattern(shapeName) is { } pattern)
        {
            result.Add($"Member must satisfy regular expression pattern: {pattern}");
        }

        if (shape.TryGetProperty("enum", out var values))
        {
            result.Add($"Member must satisfy enum value set: [{string.Join(", ", EnumValues(shapeName, values))}]");
        }

        return result;
    }

    /// <summary>An expression that is true when <paramref name="value"/> breaks a constraint of its scalar shape.</summary>
    private string Violates(string shapeName, string value)
    {
        var shape = Shape(shapeName);
        var length = TypeOf(shapeName) == "string" ? $"{value}.Length" : value;
        var conditions = new List<string>();
        if (shape.TryGetProperty("min", out var min))
        {
            conditions.Add($"{length} < {ShapeJsonCodeGenerator.Number(min.GetDouble())}");
        }

        if (shape.TryGetProperty("max", out var max))
        {
            conditions.Add($"{length} > {ShapeJsonCodeGenerator.Number(max.GetDouble())}");
        }

        if (Pattern(shapeName) is { } pattern)
        {
            conditions.Add($"!{PatternField(pattern)}.IsMatch({value})");
        }

        if (shape.TryGetProperty("enum", out var values))
        {
            conditions.Add("(" + string.Join(" && ", values.EnumerateArray().Select(v => $"!string.Equals({value}, {ShapeJsonCodeGenerator.Literal(v.GetString()!)}, StringComparison.Ordinal)")) + ")");
        }

        return conditions.Count == 0 ? "false" : string.Join(" || ", conditions);
    }

    /// <summary>An expression rendering a present value of the shape as Java's <c>toString</c> would.</summary>
    private string Render(string shapeName, string value)
    {
        switch (TypeOf(shapeName))
        {
            case "string":
                return value;
            case "boolean":
                return $"JavaRendering.Boolean({value})";
            case "integer" or "long" or "double" or "float":
                return $"JavaRendering.Number({value})";
            case "timestamp":
                return $"JavaRendering.Timestamp({value})";
            case "blob":
                return $"JavaRendering.Blob({value}.ToArray())";
            case "list":
            {
                var item = $"x{_lambda++}";
                return $"JavaRendering.List({value}, {item} => {Render(ListMember(shapeName), item)})";
            }
            case "map":
            {
                var item = $"x{_lambda++}";
                return $"JavaRendering.Map({value}, {item} => {Render(MapValue(shapeName), item)})";
            }
            case "structure":
                if (!_structures.Contains(shapeName))
                {
                    return $"\"{shapeName}\"";
                }

                return $"Render_{shapeName}({value})";
            default:
                return $"{value}.ToString()";
        }
    }

    /// <summary><c>Render_{Shape}</c>: <c>Shape(member=value, ...)</c>, members in model order, an absent one as <c>null</c>.</summary>
    private void GenerateRenderer(StringBuilder code, string shapeName)
    {
        code.AppendLine($"    internal static string Render_{shapeName}({ClassName(shapeName)} value) =>");
        var parts = Members(Shape(shapeName))
            .Select(m =>
            {
                var property = $"value.{PascalCase(m.Name)}";
                var present = IsValueType(TypeOf(m.Shape)) ? property + ".Value" : property;
                return $"\"{LowerCamel(m.Name)}=\" + ({property} is null ? \"null\" : {Render(m.Shape, present)})";
            })
            .ToList();
        var joined = parts.Count == 0 ? "" : " + " + string.Join(" + \", \" + ", parts);
        code.AppendLine($"        \"{shapeName}(\"{joined} + \")\";");
        code.AppendLine();
    }

    /// <summary>An enum's values in the order the service's message lists them.</summary>
    private List<string> EnumValues(string shapeName, JsonElement values) =>
        _enumOrder.TryGetValue(shapeName, out var ordered) ? [.. ordered] : [.. values.EnumerateArray().Select(v => v.GetString()!)];

    /// <summary>The pattern the service enforces on a string shape, if any.</summary>
    private string? Pattern(string shapeName) =>
        !_uncheckedPatterns.Contains(shapeName) && Shape(shapeName).TryGetProperty("pattern", out var pattern) ? pattern.GetString() : null;

    /// <summary><paramref name="pattern"/> with <c>\w</c> and <c>\d</c> spelled out, in or outside a character class.</summary>
    private static string Ascii(string pattern)
    {
        var result = new StringBuilder(pattern.Length);
        var inClass = false;
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '\\' && i + 1 < pattern.Length)
            {
                var range = pattern[i + 1] switch { 'w' => "a-zA-Z0-9_", 'd' => "0-9", _ => null };
                result.Append(range is null ? pattern.Substring(i, 2) : inClass ? range : $"[{range}]");
                i++;
                continue;
            }

            inClass = pattern[i] switch { '[' => true, ']' => false, _ => inClass };
            result.Append(pattern[i]);
        }

        return result.ToString();
    }

    private string PatternField(string pattern)
    {
        if (!_patternFields.TryGetValue(pattern, out var field))
        {
            field = $"Pattern{_patternFields.Count}";
            _patternFields[pattern] = field;
        }

        return field;
    }
}
