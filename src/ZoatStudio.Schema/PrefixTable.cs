namespace ZoatStudio.Schema;

/// <summary>Hands out stable prefixes: the document's own where free, otherwise ns0, ns1... in order of first use.</summary>
internal sealed class PrefixTable(IReadOnlyDictionary<string, string> hints)
{
    private readonly Dictionary<string, string> _byUri = new(StringComparer.Ordinal);
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private readonly List<KeyValuePair<string, string>> _ordered = [];
    private int _next;

    public string GetPrefix(string uri)
    {
        if (_byUri.TryGetValue(uri, out var existing))
        {
            return existing;
        }
        string prefix;
        if (hints.TryGetValue(uri, out var hint) && hint.Length > 0 && hint != "xml" && !_used.Contains(hint))
        {
            prefix = hint;
        }
        else
        {
            do
            {
                prefix = "ns" + _next++;
            }
            while (_used.Contains(prefix));
        }
        _byUri[uri] = prefix;
        _used.Add(prefix);
        _ordered.Add(new(prefix, uri));
        return prefix;
    }

    public string Qualify(string? uri, string local) => string.IsNullOrEmpty(uri) ? local : GetPrefix(uri) + ":" + local;

    /// <summary>Prefix to URI, in order of first use.</summary>
    public IReadOnlyDictionary<string, string> ToDictionary()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (prefix, uri) in _ordered)
        {
            result[prefix] = uri;
        }
        return result;
    }
}
