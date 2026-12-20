using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;

namespace ZoatStudio.Schema;

/// <summary>Guesses a type for one text value: boolean, int, decimal, date, dateTime, otherwise string.</summary>
internal static partial class SampleValueTypes
{
    public const string Boolean = "xs:boolean";
    public const string Int = "xs:int";
    public const string Decimal = "xs:decimal";
    public const string Date = "xs:date";
    public const string DateTime = "xs:dateTime";
    public const string String = "xs:string";

    public static string Infer(string value)
    {
        if (value is "true" or "false")
        {
            return Boolean;
        }
        if (IntegerPattern().IsMatch(value))
        {
            return int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _) ? Int : Decimal;
        }
        if (DecimalPattern().IsMatch(value) && decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))
        {
            return Decimal;
        }
        if (DatePattern().IsMatch(value) && IsValidDate(value[..10]))
        {
            return Date;
        }
        if (DateTimePattern().IsMatch(value) && IsValidDateTime(value))
        {
            return DateTime;
        }
        return String;
    }

    /// <summary>Combines the types seen across all values of one node. <c>null</c> means they disagree.</summary>
    public static string? Combine(IReadOnlyCollection<string> types)
    {
        if (types.Count == 0)
        {
            return String;
        }
        if (types.Count == 1)
        {
            return types.First();
        }
        return types.All(t => t is Int or Decimal) ? Decimal : null;
    }

    private static bool IsValidDate(string text) =>
        System.DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static bool IsValidDateTime(string text)
    {
        try
        {
            XmlConvert.ToDateTimeOffset(text);
            return true;
        }
        catch (FormatException)
        {
            // Not a dateTime without a zone either? Try the local form.
        }
        try
        {
            XmlConvert.ToDateTime(text, XmlDateTimeSerializationMode.Unspecified);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^[+-]?\d+$")]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"^[+-]?(\d+\.\d*|\.\d+)$")]
    private static partial Regex DecimalPattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}(Z|[+-]\d{2}:\d{2})?$")]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})?$")]
    private static partial Regex DateTimePattern();
}
