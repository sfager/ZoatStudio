using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Generator.Emitters;

/// <summary>
/// Writes value expressions as XSLT 1.0. An expression becomes either an XPath string or, when XPath 1.0 cannot say it
/// (skipEmpty, replace, default, lookup, choose), a few instructions. Instruction results used inside bigger expressions
/// are first stored in a variable, so nesting always works.
/// </summary>
internal sealed partial class Xslt10Emitter(XmlWriter writer, IReadOnlyDictionary<string, LookupTable> tables)
{
    public const string XslNamespace = "http://www.w3.org/1999/XSL/Transform";
    public const string ReplaceTemplate = "zs-replace";

    private int _variables;

    /// <summary>Set when an expression needs the recursive replace helper; the stylesheet then carries it once.</summary>
    public bool UsesReplaceHelper { get; private set; }

    /// <summary>Writes instructions that output the expression's text at the current position.</summary>
    public void EmitText(ValueExpr expression)
    {
        switch (expression)
        {
            case ConstExpr constant:
                writer.WriteStartElement("xsl", "text", XslNamespace);
                writer.WriteString(constant.Value);
                writer.WriteEndElement();
                break;
            case ConcatExpr { SkipEmpty: true } concat:
                EmitSkipEmptyConcat(concat);
                break;
            case FuncExpr { Name: "replace" } replace:
                EmitReplace(replace);
                break;
            case FuncExpr { Name: "default" } fallback:
                EmitDefault(fallback);
                break;
            case LookupExpr lookup:
                EmitLookup(lookup);
                break;
            case ChooseExpr choose:
                EmitChoose(choose);
                break;
            default:
                ValueOf(AsXPath(expression));
                break;
        }
    }

    /// <summary>
    /// Returns an XPath 1.0 expression for the value. Where one is not enough, variables are declared at the current position
    /// first, so call this where an instruction may be written.
    /// </summary>
    public string AsXPath(ValueExpr expression)
    {
        switch (expression)
        {
            case PathExpr path:
                return path.Path;
            case ConstExpr constant:
                return Literal(constant.Value);
            case ParamExpr parameter:
                return "$" + parameter.Name;
            case XPathExpr raw:
                return raw.Expression;
            case ConcatExpr { SkipEmpty: false } concat:
                return ConcatXPath(concat);
            case FuncExpr function when IsXPathFunction(function.Name):
                return FunctionXPath(function);
            default:
                var name = NextVariable();
                writer.WriteStartElement("xsl", "variable", XslNamespace);
                writer.WriteAttributeString("name", name);
                EmitText(expression);
                writer.WriteEndElement();
                return "$" + name;
        }
    }

    public static string Literal(string text)
    {
        if (!text.Contains('\''))
        {
            return "'" + text + "'";
        }
        if (!text.Contains('"'))
        {
            return "\"" + text + "\"";
        }
        var pieces = text.Split('\'').Select(p => "'" + p + "'");
        return "concat(" + string.Join(", \"'\", ", pieces) + ")";
    }

    private static bool IsXPathFunction(string name) => name is not ("replace" or "default");

    private string ConcatXPath(ConcatExpr concat)
    {
        var items = new List<string>();
        for (var i = 0; i < concat.Parts.Count; i++)
        {
            if (i > 0 && concat.Separator.Length > 0)
            {
                items.Add(Literal(concat.Separator));
            }
            items.Add(AsXPath(concat.Parts[i]));
        }
        return items.Count == 1 ? $"string({items[0]})" : $"concat({string.Join(", ", items)})";
    }

    private string FunctionXPath(FuncExpr function)
    {
        var args = function.Args;
        switch (function.Name)
        {
            case "upper":
                return $"translate({AsXPath(args[0])}, '{Lower}', '{Upper}')";
            case "lower":
                return $"translate({AsXPath(args[0])}, '{Upper}', '{Lower}')";
            case "trim":
                return $"normalize-space({AsXPath(args[0])})";
            case "substring":
                var value = AsXPath(args[0]);
                var start = Number(args[1]);
                return args.Count > 2 ? $"substring({value}, {start}, {Number(args[2])})" : $"substring({value}, {start})";
            case "formatNumber":
                return $"format-number(number({AsXPath(args[0])}), {Literal(ConstText(args[1]))})";
            case "round":
                if (args.Count > 1 && ConstText(args[1]) is var places && places != "0")
                {
                    var factor = (decimal)Math.Pow(10, int.Parse(places, CultureInfo.InvariantCulture));
                    var factorText = factor.ToString(CultureInfo.InvariantCulture);
                    return $"round(number({AsXPath(args[0])}) * {factorText}) div {factorText}";
                }
                return $"round(number({AsXPath(args[0])}))";
            case "padLeft":
                return PadLeft(args);
            case "formatDate":
                return FormatDate(args);
            default:
                throw new InvalidOperationException($"No XSLT 1.0 emitter for function '{function.Name}'.");
        }
    }

    private string PadLeft(IReadOnlyList<ValueExpr> args)
    {
        var value = Repeatable(args[0]);
        var width = int.Parse(ConstText(args[1]), CultureInfo.InvariantCulture);
        var pad = ConstText(args[2]);
        var padding = Literal(string.Concat(Enumerable.Repeat(pad, width)));
        // substring(pad + value, 1 + min(length, width)) keeps the value when it is already long enough.
        return $"substring(concat({padding}, {value}), 1 + string-length({value}) - (string-length({value}) > {width}) * (string-length({value}) - {width}))";
    }

    private string FormatDate(IReadOnlyList<ValueExpr> args)
    {
        var value = Repeatable(args[0]);
        var year = $"substring({value}, 1, 4)";
        var month = $"substring({value}, 6, 2)";
        var day = $"substring({value}, 9, 2)";
        return ConstText(args[1]) switch
        {
            "yyyy-MM-dd" => $"substring({value}, 1, 10)",
            "dd/MM/yyyy" => $"concat({day}, '/', {month}, '/', {year})",
            "MM/dd/yyyy" => $"concat({month}, '/', {day}, '/', {year})",
            var other => throw new InvalidOperationException($"No XSLT 1.0 date pattern '{other}'."),
        };
    }

    private void EmitSkipEmptyConcat(ConcatExpr concat)
    {
        // A constant the author wrote is never "missing data": a non-empty one is always written, even if it is only a space,
        // and always counts as present when deciding whether a separator is needed.
        var variables = new List<string>();
        foreach (var part in concat.Parts)
        {
            var name = NextVariable();
            variables.Add("$" + name);
            writer.WriteStartElement("xsl", "variable", XslNamespace);
            writer.WriteAttributeString("name", name);
            writer.WriteAttributeString("select", AsXPath(part));
            writer.WriteEndElement();
        }

        var alwaysPresent = concat.Parts.Select(p => p is ConstExpr { Value.Length: > 0 }).ToList();
        for (var i = 0; i < variables.Count; i++)
        {
            var needsTest = !alwaysPresent[i];
            if (needsTest)
            {
                writer.WriteStartElement("xsl", "if", XslNamespace);
                writer.WriteAttributeString("test", $"normalize-space({variables[i]}) != ''");
            }
            if (i > 0 && concat.Separator.Length > 0)
            {
                if (alwaysPresent.Take(i).Any(present => present))
                {
                    EmitText(new ConstExpr(concat.Separator));   // an earlier part is certainly there
                }
                else
                {
                    writer.WriteStartElement("xsl", "if", XslNamespace);
                    writer.WriteAttributeString("test", string.Join(" or ", variables.Take(i).Select(v => $"normalize-space({v}) != ''")));
                    EmitText(new ConstExpr(concat.Separator));
                    writer.WriteEndElement();
                }
            }
            ValueOf(variables[i]);
            if (needsTest)
            {
                writer.WriteEndElement();
            }
        }
    }

    private void EmitReplace(FuncExpr replace)
    {
        UsesReplaceHelper = true;
        writer.WriteStartElement("xsl", "call-template", XslNamespace);
        writer.WriteAttributeString("name", ReplaceTemplate);
        WithParam("text", AsXPath(replace.Args[0]));
        WithParam("search", Literal(ConstText(replace.Args[1])));
        WithParam("by", Literal(ConstText(replace.Args[2])));
        writer.WriteEndElement();
    }

    private void EmitDefault(FuncExpr fallback)
    {
        var value = Repeatable(fallback.Args[0]);
        writer.WriteStartElement("xsl", "choose", XslNamespace);
        writer.WriteStartElement("xsl", "when", XslNamespace);
        writer.WriteAttributeString("test", $"normalize-space({value}) != ''");
        ValueOf(value);
        writer.WriteEndElement();
        writer.WriteStartElement("xsl", "otherwise", XslNamespace);
        EmitText(fallback.Args[1]);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private void EmitLookup(LookupExpr lookup)
    {
        var key = Repeatable(lookup.Key);
        var table = tables[lookup.Table];
        writer.WriteStartElement("xsl", "choose", XslNamespace);
        foreach (var (entryKey, entryValue) in table.Entries.OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            writer.WriteStartElement("xsl", "when", XslNamespace);
            writer.WriteAttributeString("test", $"{key} = {Literal(entryKey)}");
            EmitText(new ConstExpr(entryValue));
            writer.WriteEndElement();
        }
        writer.WriteStartElement("xsl", "otherwise", XslNamespace);
        EmitText(new ConstExpr(lookup.Default ?? table.Default ?? ""));
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private void EmitChoose(ChooseExpr choose)
    {
        writer.WriteStartElement("xsl", "choose", XslNamespace);
        foreach (var branch in choose.When)
        {
            writer.WriteStartElement("xsl", "when", XslNamespace);
            writer.WriteAttributeString("test", branch.Test);
            EmitText(branch.Value);
            writer.WriteEndElement();
        }
        if (choose.Otherwise is not null)
        {
            writer.WriteStartElement("xsl", "otherwise", XslNamespace);
            EmitText(choose.Otherwise);
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    /// <summary>An XPath that may be written several times: a plain path or variable as is, anything else through a variable.</summary>
    private string Repeatable(ValueExpr expression)
    {
        var xpath = AsXPath(expression);
        if (PlainPath().IsMatch(xpath))
        {
            return xpath;
        }
        var name = NextVariable();
        writer.WriteStartElement("xsl", "variable", XslNamespace);
        writer.WriteAttributeString("name", name);
        writer.WriteAttributeString("select", xpath);
        writer.WriteEndElement();
        return "$" + name;
    }

    private void ValueOf(string select)
    {
        writer.WriteStartElement("xsl", "value-of", XslNamespace);
        writer.WriteAttributeString("select", select);
        writer.WriteEndElement();
    }

    private void WithParam(string name, string select)
    {
        writer.WriteStartElement("xsl", "with-param", XslNamespace);
        writer.WriteAttributeString("name", name);
        writer.WriteAttributeString("select", select);
        writer.WriteEndElement();
    }

    private string NextVariable() => "v" + (++_variables).ToString(CultureInfo.InvariantCulture);

    private string Number(ValueExpr expression) =>
        expression is ConstExpr constant && decimal.TryParse(constant.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number.ToString(CultureInfo.InvariantCulture)
            : $"number({AsXPath(expression)})";

    private static string ConstText(ValueExpr expression) =>
        expression is ConstExpr constant ? constant.Value : throw new InvalidOperationException("This argument must be a constant in XSLT 1.0.");

    /// <summary>Writes the recursive replace helper (literal search text only).</summary>
    public static void WriteReplaceHelper(XmlWriter writer)
    {
        writer.WriteStartElement("xsl", "template", XslNamespace);
        writer.WriteAttributeString("name", ReplaceTemplate);
        foreach (var name in new[] { "text", "search", "by" })
        {
            writer.WriteStartElement("xsl", "param", XslNamespace);
            writer.WriteAttributeString("name", name);
            writer.WriteEndElement();
        }
        writer.WriteStartElement("xsl", "choose", XslNamespace);
        writer.WriteStartElement("xsl", "when", XslNamespace);
        writer.WriteAttributeString("test", "$search != '' and contains($text, $search)");
        Instruction(writer, "value-of", ("select", "substring-before($text, $search)"));
        Instruction(writer, "value-of", ("select", "$by"));
        writer.WriteStartElement("xsl", "call-template", XslNamespace);
        writer.WriteAttributeString("name", ReplaceTemplate);
        Instruction(writer, "with-param", ("name", "text"), ("select", "substring-after($text, $search)"));
        Instruction(writer, "with-param", ("name", "search"), ("select", "$search"));
        Instruction(writer, "with-param", ("name", "by"), ("select", "$by"));
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteStartElement("xsl", "otherwise", XslNamespace);
        Instruction(writer, "value-of", ("select", "$text"));
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void Instruction(XmlWriter writer, string name, params (string Name, string Value)[] attributes)
    {
        writer.WriteStartElement("xsl", name, XslNamespace);
        foreach (var (attribute, value) in attributes)
        {
            writer.WriteAttributeString(attribute, value);
        }
        writer.WriteEndElement();
    }

    private const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Lower = "abcdefghijklmnopqrstuvwxyz";

    [GeneratedRegex(@"^(\$[A-Za-z_][\w.\-]*|[@\w:.\-/]+)$")]
    private static partial Regex PlainPath();
}
