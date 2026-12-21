using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.XPath;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;
using ZoatStudio.Core.Xml;

namespace ZoatStudio.Mapping;

/// <summary>Checks a Mapping Definition against its source and target models (ZS2xxx). Returns every problem, not just the first.</summary>
public sealed partial class MappingValidator : IMappingValidator
{
    private static readonly Dictionary<string, (int Min, int Max)> FunctionArity = new(StringComparer.Ordinal)
    {
        ["upper"] = (1, 1), ["lower"] = (1, 1), ["trim"] = (1, 1), ["substring"] = (2, 3), ["replace"] = (3, 3),
        ["padLeft"] = (3, 3), ["formatNumber"] = (2, 2), ["round"] = (1, 2), ["formatDate"] = (2, 2), ["default"] = (2, 2),
    };

    /// <summary>The built-in function names, for prompts and checks that must agree with the validator.</summary>
    public static IReadOnlyCollection<string> FunctionNames => FunctionArity.Keys;

    /// <summary>How many arguments a built-in function takes, or null for an unknown name.</summary>
    public static (int Min, int Max)? ArityOf(string function) => FunctionArity.TryGetValue(function, out var arity) ? arity : null;

    private static readonly string[] DatePatternsIn10 = ["yyyy-MM-dd", "dd/MM/yyyy", "MM/dd/yyyy"];

    private static readonly string[] Xslt20OnlyFunctions =
    [
        "upper-case", "lower-case", "string-join", "matches", "replace", "tokenize", "format-date", "format-dateTime",
        "format-time", "ends-with", "starts-with", "exists", "empty", "distinct-values", "index-of", "avg", "min", "max",
        "abs", "ceiling-decimal", "current-date", "current-dateTime", "compare", "codepoints-to-string", "string-to-codepoints",
    ];

    public IReadOnlyList<Diagnostic> Validate(MappingDefinition definition, SchemaModel source, SchemaModel target)
    {
        var run = new Run(definition, source, target);
        run.Validate();
        return run.Diagnostics;
    }

    private sealed class Run
    {
        private readonly MappingDefinition _definition;
        private readonly SchemaPathResolver _sourcePaths;
        private readonly SchemaPathResolver _targetPaths;
        private readonly XmlNamespaceManager _namespaces = new(new NameTable());
        private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
        private readonly HashSet<string> _parameters;
        private readonly Dictionary<string, LookupTable> _tables = new(StringComparer.Ordinal);
        private readonly Dictionary<string, MappingRule> _rulesById = new(StringComparer.Ordinal);
        private readonly HashSet<string> _overridden;
        private readonly bool _is10;

        public Run(MappingDefinition definition, SchemaModel source, SchemaModel target)
        {
            _definition = definition;
            _sourcePaths = new SchemaPathResolver(source, definition.Source.Namespaces);
            _targetPaths = new SchemaPathResolver(target, definition.Target.Namespaces);
            _parameters = definition.Parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            _overridden = definition.Overrides.Select(o => o.RuleId).ToHashSet(StringComparer.Ordinal);
            _is10 = definition.Output.XsltVersion == XsltVersion.V1_0;
            foreach (var (prefix, uri) in definition.Source.Namespaces.Concat(definition.Target.Namespaces))
            {
                if (prefix.Length > 0 && prefix != "xml" && prefix != "xmlns")
                {
                    _namespaces.AddNamespace(prefix, uri);
                }
            }
        }

        public List<Diagnostic> Diagnostics { get; } = [];

        public void Validate()
        {
            CheckNamespaces();
            CheckTables();
            CheckRoot();
            foreach (var rule in _definition.Rules)
            {
                IndexRules(rule);
            }
            if (_definition.Rules.Count == 1)
            {
                CheckRule(_definition.Rules[0], SchemaPathResolver.Document, SchemaPathResolver.Document, topLevel: true);
            }
            CheckOverrides();
        }

        private void CheckNamespaces()
        {
            foreach (var (side, spec) in new[] { ("source", _definition.Source), ("target", _definition.Target) })
            {
                if (spec.Namespaces.ContainsKey(""))
                {
                    Error(MappingDiagnosticCodes.DefaultNamespace,
                        $"The {side} namespaces declare a default (empty) prefix. Give every namespace a prefix; XPath cannot use a default namespace.");
                }
            }
            foreach (var (prefix, uri) in _definition.Source.Namespaces)
            {
                if (_definition.Target.Namespaces.TryGetValue(prefix, out var other) && other != uri)
                {
                    Error(MappingDiagnosticCodes.PrefixConflict, $"Prefix '{prefix}' means '{uri}' in the source and '{other}' in the target.");
                }
            }
        }

        private void CheckTables()
        {
            foreach (var table in _definition.LookupTables)
            {
                if (!_tables.TryAdd(table.Name, table))
                {
                    Error(MappingDiagnosticCodes.DuplicateName, $"Lookup table '{table.Name}' is declared more than once.");
                }
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var parameter in _definition.Parameters)
            {
                if (!seen.Add(parameter.Name) || !IsNcName(parameter.Name))
                {
                    Error(MappingDiagnosticCodes.DuplicateName, $"Parameter '{parameter.Name}' is declared twice or is not a valid XML name.");
                }
            }
        }

        private void CheckRoot()
        {
            if (_definition.Rules.Count != 1)
            {
                Error(MappingDiagnosticCodes.RootRuleCount,
                    $"There must be exactly one top-level rule (the target root element); found {_definition.Rules.Count}.");
                return;
            }
            var root = _definition.Rules[0];
            if (root.Node != RuleNode.Container)
            {
                Error(MappingDiagnosticCodes.RootRuleTarget, $"The top-level rule '{root.Id}' must be a container for the target root element.", root.Id);
            }
            if (_targetPaths.Resolve(SchemaPathResolver.Document, root.Target).Resolution != PathResolution.Found)
            {
                Error(MappingDiagnosticCodes.RootRuleTarget,
                    $"The top-level rule's target '{root.Target}' is not the target root element '{_definition.Target.Root}'.", root.Id);
            }
        }

        private void IndexRules(MappingRule rule)
        {
            if (!IsNcName(rule.Id))
            {
                Error(MappingDiagnosticCodes.InvalidRuleId, $"Rule id '{rule.Id}' must be a valid XML name (letters, digits, '-', '_', '.'; not starting with a digit).", rule.Id);
            }
            if (!_ids.Add(rule.Id))
            {
                Error(MappingDiagnosticCodes.DuplicateRuleId, $"Rule id '{rule.Id}' is used more than once.", rule.Id);
            }
            else
            {
                _rulesById[rule.Id] = rule;
            }
            foreach (var child in rule.Children ?? [])
            {
                IndexRules(child);
            }
        }

        private void CheckRule(MappingRule rule, IReadOnlyList<SchemaNode> sourceParent, IReadOnlyList<SchemaNode> targetParent, bool topLevel = false)
        {
            if (rule.Status == RuleStatus.Rejected)
            {
                return;
            }

            CheckShape(rule);
            CheckTargetForm(rule);
            var targetResult = _targetPaths.Resolve(targetParent, rule.Target);
            var targetStack = targetParent;
            if (targetResult.Resolution == PathResolution.Found)
            {
                targetStack = targetResult.Stack;
            }
            else if (targetResult.Resolution == PathResolution.NotFound && !topLevel)
            {
                Error(MappingDiagnosticCodes.TargetPathNotFound, $"Target '{rule.Target}' ({targetResult.Reason}).", rule.Id);
            }

            // The node the template (or inline element) runs on.
            // Which path sets the node (forEach or context) is decided in one place, shared with the editor.
            var sourceStack = sourceParent;
            if (RuleContexts.ContextPath(rule) is { } contextPath)
            {
                sourceStack = CheckSourcePath(rule, sourceParent, contextPath, rule.Node == RuleNode.Repeat ? "forEach" : "context") ?? sourceParent;
            }

            CheckXPath(rule, rule.EmitWhen, "emitWhen");
            foreach (var sort in rule.Sort ?? [])
            {
                CheckSourcePath(rule, sourceStack, sort.By, "sort");
                CheckXPath(rule, sort.By, "sort");
            }
            if (rule.Value is not null)
            {
                CheckValue(rule, rule.Value, sourceStack);
            }

            var children = rule.Children ?? [];
            foreach (var child in children)
            {
                CheckRule(child, sourceStack, targetStack);
            }
            if (rule.Node is RuleNode.Container or RuleNode.Repeat && !_overridden.Contains(rule.Id))
            {
                CheckRequiredTargets(rule, targetStack, children);
            }
        }

        private void CheckShape(MappingRule rule)
        {
            switch (rule.Node)
            {
                case RuleNode.Element or RuleNode.Attribute when rule.Value is null:
                    Error(MappingDiagnosticCodes.ValueMismatch, $"Rule '{rule.Id}' is an {rule.Node.ToString().ToLowerInvariant()} rule and needs a value.", rule.Id);
                    break;
                case RuleNode.Container when rule.Value is not null:
                    Warn(MappingDiagnosticCodes.ValueMismatch, $"Rule '{rule.Id}' is a container rule; its value is ignored.", rule.Id);
                    break;
                case RuleNode.Repeat when rule.Value is not null && rule.Children is { Count: > 0 }:
                    Warn(MappingDiagnosticCodes.ValueMismatch, $"Repeat rule '{rule.Id}' has both a value and children; the value is written first.", rule.Id);
                    break;
            }
            if (rule.Node == RuleNode.Repeat && string.IsNullOrWhiteSpace(rule.ForEach))
            {
                Error(MappingDiagnosticCodes.MissingForEach, $"Repeat rule '{rule.Id}' needs forEach.", rule.Id);
            }
            if (rule.Node != RuleNode.Repeat && rule.ForEach is not null)
            {
                Warn(MappingDiagnosticCodes.MissingForEach, $"Rule '{rule.Id}' has forEach but is not a repeat rule; it is ignored.", rule.Id);
            }
        }

        private void CheckTargetForm(MappingRule rule)
        {
            var isAttribute = rule.Target.StartsWith('@');
            if (isAttribute != (rule.Node == RuleNode.Attribute))
            {
                Error(MappingDiagnosticCodes.TargetFormMismatch,
                    rule.Node == RuleNode.Attribute
                        ? $"Attribute rule '{rule.Id}' must have a target starting with '@'."
                        : $"Rule '{rule.Id}' is not an attribute rule, so its target must not start with '@'.", rule.Id);
            }
            var name = rule.Target.TrimStart('@');
            var colon = name.IndexOf(':');
            if (colon >= 0 && !_definition.Target.Namespaces.ContainsKey(name[..colon]))
            {
                Error(MappingDiagnosticCodes.UndeclaredPrefix, $"Target '{rule.Target}' uses prefix '{name[..colon]}', which the target namespaces do not declare.", rule.Id);
            }
        }

        private IReadOnlyList<SchemaNode>? CheckSourcePath(MappingRule rule, IReadOnlyList<SchemaNode> context, string? path, string role)
        {
            if (path is null)
            {
                return null;
            }
            if (!CheckXPath(rule, path, role))
            {
                return null;
            }
            var result = _sourcePaths.Resolve(context, path);
            if (result.Resolution == PathResolution.NotFound)
            {
                Error(MappingDiagnosticCodes.SourcePathNotFound, $"Source {role} '{path}' ({result.Reason}).", rule.Id, path);
                return null;
            }
            return result.Resolution == PathResolution.Found ? result.Stack : null;
        }

        private bool CheckXPath(MappingRule rule, string? expression, string role)
        {
            if (string.IsNullOrWhiteSpace(expression))
            {
                return true;
            }
            try
            {
                XPathExpression.Compile(expression, _namespaces);
            }
            catch (XPathException ex)
            {
                Error(MappingDiagnosticCodes.XPathSyntax, $"The {role} XPath '{expression}' is not valid: {ex.Message}", rule.Id);
                return false;
            }

            foreach (Match match in VariableReference().Matches(expression))
            {
                if (!_parameters.Contains(match.Groups[1].Value))
                {
                    Error(MappingDiagnosticCodes.UnknownParameter, $"The {role} XPath '{expression}' uses undeclared parameter '${match.Groups[1].Value}'.", rule.Id);
                }
            }
            if (_is10 && Uses20Function(expression, out var function))
            {
                Error(MappingDiagnosticCodes.VersionFeature, $"The {role} XPath uses '{function}()', which needs XSLT 2.0.", rule.Id);
            }
            return true;
        }

        private static bool Uses20Function(string expression, out string function)
        {
            foreach (var name in Xslt20OnlyFunctions)
            {
                if (Regex.IsMatch(expression, @"(?<![\w:.-])" + Regex.Escape(name) + @"\s*\("))
                {
                    function = name;
                    return true;
                }
            }
            function = "";
            return false;
        }

        private void CheckValue(MappingRule rule, ValueExpr expression, IReadOnlyList<SchemaNode> sourceStack)
        {
            switch (expression)
            {
                case PathExpr path:
                    CheckSourcePath(rule, sourceStack, path.Path, "path");
                    break;
                case ParamExpr parameter when !_parameters.Contains(parameter.Name):
                    Error(MappingDiagnosticCodes.UnknownParameter, $"Parameter '{parameter.Name}' is not declared.", rule.Id);
                    break;
                case XPathExpr raw:
                    CheckXPath(rule, raw.Expression, "xpath");
                    break;
                case ConcatExpr concat:
                    foreach (var part in concat.Parts)
                    {
                        CheckValue(rule, part, sourceStack);
                    }
                    break;
                case LookupExpr lookup:
                    if (!_tables.ContainsKey(lookup.Table))
                    {
                        Error(MappingDiagnosticCodes.UnknownLookup, $"Lookup table '{lookup.Table}' is not declared.", rule.Id);
                    }
                    CheckValue(rule, lookup.Key, sourceStack);
                    break;
                case ChooseExpr choose:
                    foreach (var branch in choose.When)
                    {
                        CheckXPath(rule, branch.Test, "choose test");
                        CheckValue(rule, branch.Value, sourceStack);
                    }
                    if (choose.Otherwise is not null)
                    {
                        CheckValue(rule, choose.Otherwise, sourceStack);
                    }
                    break;
                case FuncExpr function:
                    CheckFunction(rule, function, sourceStack);
                    break;
            }
        }

        private void CheckFunction(MappingRule rule, FuncExpr function, IReadOnlyList<SchemaNode> sourceStack)
        {
            if (!FunctionArity.TryGetValue(function.Name, out var arity) || function.Args.Count < arity.Min || function.Args.Count > arity.Max)
            {
                Error(MappingDiagnosticCodes.FunctionArguments,
                    FunctionArity.ContainsKey(function.Name)
                        ? $"Function '{function.Name}' takes {(arity.Min == arity.Max ? arity.Min.ToString() : $"{arity.Min} to {arity.Max}")} argument(s); {function.Args.Count} given."
                        : $"Unknown function '{function.Name}'.", rule.Id);
                return;
            }
            foreach (var arg in function.Args)
            {
                CheckValue(rule, arg, sourceStack);
            }
            if (_is10)
            {
                CheckFunction10(rule, function);
            }
        }

        private void CheckFunction10(MappingRule rule, FuncExpr function)
        {
            var args = function.Args;
            switch (function.Name)
            {
                case "replace" when args[1] is not ConstExpr { Value.Length: > 0 } || args[2] is not ConstExpr:
                    Error(MappingDiagnosticCodes.VersionFeature, "In XSLT 1.0, replace works on literal text only: the search and replacement must be constants (search not empty).", rule.Id);
                    break;
                case "padLeft" when args[1] is not ConstExpr width || !int.TryParse(width.Value, out var w) || w is < 1 or > 1000
                    || args[2] is not ConstExpr { Value.Length: 1 }:
                    Error(MappingDiagnosticCodes.VersionFeature, "In XSLT 1.0, padLeft needs a constant width (1 to 1000) and a one-character constant pad.", rule.Id);
                    break;
                case "formatNumber" when args[1] is not ConstExpr:
                    Error(MappingDiagnosticCodes.VersionFeature, "In XSLT 1.0, formatNumber needs a constant picture string.", rule.Id);
                    break;
                case "round" when args.Count > 1 && (args[1] is not ConstExpr places || !int.TryParse(places.Value, out var p) || p is < 0 or > 9):
                    Error(MappingDiagnosticCodes.VersionFeature, "In XSLT 1.0, round needs a constant number of places from 0 to 9.", rule.Id);
                    break;
                case "formatDate" when args[1] is not ConstExpr pattern || !DatePatternsIn10.Contains(pattern.Value):
                    Error(MappingDiagnosticCodes.VersionFeature, $"In XSLT 1.0, formatDate supports only the patterns {string.Join(", ", DatePatternsIn10)}.", rule.Id);
                    break;
            }
        }

        private void CheckRequiredTargets(MappingRule rule, IReadOnlyList<SchemaNode> targetStack, IReadOnlyList<MappingRule> children)
        {
            if (targetStack.Count == 0)
            {
                return;
            }
            var node = targetStack[^1];
            var covered = new HashSet<string>(StringComparer.Ordinal);
            foreach (var child in children.Where(c => c.Status == RuleStatus.Approved))
            {
                if (_targetPaths.Resolve(targetStack, child.Target).Node is { } resolved)
                {
                    covered.Add(resolved.Path);
                }
            }
            foreach (var required in node.Children.Where(c => c.MinOccurs > 0 && !c.IsRecursive))
            {
                if (!covered.Contains(required.Path) && !_definition.Unmapped.Target.Contains(required.Path, StringComparer.Ordinal))
                {
                    Warn(MappingDiagnosticCodes.RequiredTargetUnmapped,
                        $"Required target node {required.Path} has no approved rule under '{rule.Id}' and is not listed as unmapped.", rule.Id, required.Path);
                }
            }
        }

        private void CheckOverrides()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in _definition.Overrides)
            {
                if (!_rulesById.TryGetValue(item.RuleId, out var rule))
                {
                    Error(MappingDiagnosticCodes.OverrideRule, $"Override refers to rule '{item.RuleId}', which does not exist.", item.RuleId);
                    continue;
                }
                if (!seen.Add(item.RuleId))
                {
                    Error(MappingDiagnosticCodes.OverrideRule, $"Rule '{item.RuleId}' has more than one override.", item.RuleId);
                }
                if (rule.Node is not (RuleNode.Container or RuleNode.Repeat))
                {
                    Error(MappingDiagnosticCodes.OverrideRule, $"Only container and repeat rules have a template to override; '{item.RuleId}' is an {rule.Node.ToString().ToLowerInvariant()} rule.", item.RuleId);
                    continue;
                }
                var (_, problem) = XsltFragment.ParseTemplate(item.Xslt, item.RuleId,
                    _definition.Source.Namespaces.Concat(_definition.Target.Namespaces));
                if (problem is not null)
                {
                    Error(MappingDiagnosticCodes.OverrideShape, $"Override for '{item.RuleId}': {problem}.", item.RuleId);
                }
            }
        }

        private static bool IsNcName(string name)
        {
            try
            {
                XmlConvert.VerifyNCName(name);
                return true;
            }
            catch (XmlException)
            {
                return false;
            }
        }

        private void Error(string code, string message, string? ruleId = null, string? path = null) =>
            Diagnostics.Add(new Diagnostic(Severity.Error, code, message, Location(ruleId, path)));

        private void Warn(string code, string message, string? ruleId = null, string? path = null) =>
            Diagnostics.Add(new Diagnostic(Severity.Warning, code, message, Location(ruleId, path)));

        private static DiagnosticLocation? Location(string? ruleId, string? path) =>
            ruleId is null && path is null ? null : new DiagnosticLocation(RuleId: ruleId, Path: path);
    }

    [GeneratedRegex(@"\$([A-Za-z_][\w.\-]*)")]
    private static partial Regex VariableReference();
}
