namespace ZoatStudio.Core.Schema;

public enum PathResolution { Found, NotFound, Unsupported }

/// <summary>The outcome of resolving a simple path. <see cref="Stack"/> is the chain of nodes from the root to the found node.</summary>
public sealed record PathResult(PathResolution Resolution, IReadOnlyList<SchemaNode> Stack, string? Reason = null)
{
    public SchemaNode? Node => Resolution == PathResolution.Found && Stack.Count > 0 ? Stack[^1] : null;
}

/// <summary>
/// Resolves simple location paths (child steps, @attributes, ".", "..", an optional trailing text()) against a
/// <see cref="SchemaModel"/>. Prefixes in the path are looked up in the definition's own namespace table, so they need not
/// match the model's prefixes. Anything more complex (predicates, functions, "//", wildcards) is reported as unsupported.
/// </summary>
public sealed class SchemaPathResolver(SchemaModel model, IReadOnlyDictionary<string, string> prefixes)
{
    /// <summary>The empty stack stands for the document node, whose only child is the model root.</summary>
    public static readonly IReadOnlyList<SchemaNode> Document = [];

    public PathResult Resolve(IReadOnlyList<SchemaNode> context, string path)
    {
        var text = path.Trim();
        if (text.Length == 0)
        {
            return new PathResult(PathResolution.Unsupported, context, "empty path");
        }

        var stack = context.ToList();
        var steps = text.Split('/');
        var start = 0;
        if (text.StartsWith('/'))
        {
            stack.Clear();
            start = 1;
            if (text == "/")
            {
                return new PathResult(PathResolution.Found, stack);
            }
        }

        for (var i = start; i < steps.Length; i++)
        {
            var step = steps[i].Trim();
            if (step.Length == 0)
            {
                return new PathResult(PathResolution.Unsupported, context, "'//' is not resolved");
            }
            if (step == ".")
            {
                continue;
            }
            if (step == "..")
            {
                if (stack.Count == 0)
                {
                    return new PathResult(PathResolution.NotFound, context, "'..' goes above the document");
                }
                stack.RemoveAt(stack.Count - 1);
                continue;
            }
            if (step == "text()" && i == steps.Length - 1)
            {
                continue;
            }
            if (step.Any(c => !(char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or ':' or '@')) || step.Count(c => c == '@') > 1 || (step.Contains('@') && !step.StartsWith('@')))
            {
                return new PathResult(PathResolution.Unsupported, context, $"step '{step}' is not a plain name");
            }

            var isAttribute = step.StartsWith('@');
            var name = isAttribute ? step[1..] : step;
            string? uri = null;
            var local = name;
            var colon = name.IndexOf(':');
            if (colon >= 0)
            {
                var prefix = name[..colon];
                local = name[(colon + 1)..];
                if (!prefixes.TryGetValue(prefix, out uri))
                {
                    return new PathResult(PathResolution.NotFound, context, $"prefix '{prefix}' is not declared");
                }
            }
            if (local.Length == 0 || local.Contains(':'))
            {
                return new PathResult(PathResolution.Unsupported, context, $"step '{step}' is not a plain name");
            }

            if (isAttribute && i != steps.Length - 1)
            {
                return new PathResult(PathResolution.NotFound, context, "an attribute cannot have children");
            }

            var candidates = stack.Count == 0 ? [model.Root] : (IReadOnlyList<SchemaNode>)stack[^1].Children;
            var wantedKind = isAttribute ? SchemaNodeKind.Attribute : SchemaNodeKind.Element;
            var match = candidates.FirstOrDefault(n => n.Kind == wantedKind && n.Name == local && (n.NamespaceUri ?? "") == (uri ?? ""));
            if (match is null)
            {
                var parent = stack.Count == 0 ? "the document" : stack[^1].Path;
                return new PathResult(PathResolution.NotFound, context, $"'{step}' is not a child of {parent}");
            }
            stack.Add(match);
        }

        return new PathResult(PathResolution.Found, stack);
    }
}
