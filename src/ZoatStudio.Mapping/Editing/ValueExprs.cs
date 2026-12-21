using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Mapping;

/// <summary>Kinds of value expression, the schema-valid starting point for each, and one-line summaries. Used by the inspector forms.</summary>
public static class ValueExprs
{
    public static readonly IReadOnlyList<string> Kinds = ["path", "const", "param", "concat", "func", "lookup", "choose", "xpath"];

    public static string KindOf(ValueExpr expression) => expression switch
    {
        PathExpr => "path",
        ConstExpr => "const",
        ParamExpr => "param",
        ConcatExpr => "concat",
        FuncExpr => "func",
        LookupExpr => "lookup",
        ChooseExpr => "choose",
        XPathExpr => "xpath",
        _ => throw new ArgumentOutOfRangeException(nameof(expression)),
    };

    /// <summary>Whether the definition has what the kind needs: parameters for "param", lookup tables for "lookup".</summary>
    public static bool IsAvailable(string kind, MappingDefinition definition) => kind switch
    {
        "param" => definition.Parameters.Count > 0,
        "lookup" => definition.LookupTables.Count > 0,
        _ => true,
    };

    /// <summary>
    /// A new expression of the kind that passes the mapping JSON Schema. When <paramref name="previous"/> exists it is kept as the
    /// first inner value (the first part, argument or key), so changing kind wraps the old value instead of losing it.
    /// </summary>
    public static ValueExpr Create(string kind, MappingDefinition definition, ValueExpr? previous = null)
    {
        var inner = previous ?? new PathExpr(".");
        return kind switch
        {
            "path" => previous as PathExpr ?? new PathExpr(previous is XPathExpr x && x.Expression.Length > 0 ? x.Expression : "."),
            "const" => previous as ConstExpr ?? new ConstExpr(""),
            "param" => new ParamExpr(definition.Parameters.FirstOrDefault()?.Name ?? throw new InvalidOperationException("The definition declares no parameters.")),
            "concat" => new ConcatExpr([inner]),
            "func" => Function("upper", [inner]),
            "lookup" => new LookupExpr(definition.LookupTables.FirstOrDefault()?.Name ?? throw new InvalidOperationException("The definition declares no lookup tables."), inner),
            "choose" => new ChooseExpr([new WhenBranch("true()", previous ?? new ConstExpr(""))]),
            "xpath" => new XPathExpr(previous is PathExpr p ? p.Path : previous as XPathExpr is { } same ? same.Expression : "."),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown value kind."),
        };
    }

    /// <summary>A function call with the right number of arguments for its name: given arguments first, then constants.</summary>
    public static FuncExpr Function(string name, IReadOnlyList<ValueExpr> arguments)
    {
        var arity = MappingValidator.ArityOf(name) ?? throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown function.");
        var args = arguments.Take(arity.Max).ToList();
        while (args.Count < arity.Min)
        {
            args.Add(new ConstExpr(""));
        }
        return new FuncExpr(name, args);
    }

    /// <summary>A short text for the rule tree, such as <c>FirstName + LastName</c>.</summary>
    public static string Summary(ValueExpr? expression) => expression switch
    {
        null => "",
        PathExpr p => p.Path,
        ConstExpr c => $"\"{c.Value}\"",
        ParamExpr p => "$" + p.Name,
        ConcatExpr c => string.Join(c.Separator.Length > 0 ? $" +\"{c.Separator}\"+ " : " + ", c.Parts.Select(Summary)),
        FuncExpr f => $"{f.Name}({string.Join(", ", f.Args.Select(Summary))})",
        LookupExpr l => $"lookup {l.Table}[{Summary(l.Key)}]",
        ChooseExpr c => $"choose ({c.When.Count} case{(c.When.Count == 1 ? "" : "s")})",
        XPathExpr x => x.Expression,
        _ => "",
    };
}
