# Diagnostic codes

Every diagnostic code with its meaning. Add a row when a code is introduced.

| Range | Area |
| --- | --- |
| ZS1xxx | Schema analysis |
| ZS2xxx | Mapping validation |
| ZS3xxx | Generator |
| ZS4xxx | Engines |
| ZS5xxx | AI |

| Code | Severity | Meaning |
| --- | --- | --- |
| ZS1001 | Error | A file cannot be read: missing, unreadable upload, malformed XML, or over the size limit. Location has file, line and column where known. |
| ZS1002 | Error | The file contains a DOCTYPE declaration. DTDs are refused for security reasons. |
| ZS1003 | Error | The XSD does not compile (invalid schema, missing type, and so on). No model is produced. |
| ZS1004 | Warning | The XSD compiled with a warning, for example an import or include that could not be resolved from the allowed folder. |
| ZS1005 | Error | No root element: the XSD has no global element, the named root does not exist, or a sample has no root. |
| ZS1006 | Info | The XSD has several candidate root elements; the first in declaration order was used. |
| ZS1007 | Warning | The values of one node do not share a type (for example `12` and `abc`); `xs:string` was used. Int and decimal together widen to `xs:decimal` without a diagnostic. |
| ZS1008 | Warning | A sample has a different root element from the first sample or from the XSD, and was skipped. |
| ZS1009 | Warning | A sample contains an element or attribute that the XSD does not declare; it was ignored. |
| ZS1010 | Error | The analyzer was given no XSD and no sample. |
| ZS2001 | Error | A Mapping Definition does not match `mapping-definition.schema.json`. Location path is a JSON Pointer to the offending value. |
| ZS2002 | Error | The Mapping Definition `formatVersion` is not one this version reads. |
| ZS2003 | Error | A Mapping Definition file is not valid JSON. |
| ZS2004 | Error | A Mapping Definition file could not be read. |
| ZS2009 | Error | A rule id is not a valid XML name (letters, digits, `-`, `_`, `.`; not starting with a digit). |
| ZS2010 | Error | Two rules share an id. |
| ZS2011 | Warning | A container rule has a value, or a repeat rule has both a value and children. The value is ignored or written first, as noted in the message. |
| ZS2012 | Error / Warning | A repeat rule has no `forEach` (error), or a non-repeat rule has one (warning, ignored). |
| ZS2014 | Error | The rule's node kind and its target disagree: an attribute rule's target must start with `@`, and no other rule's may. |
| ZS2015 | Error | A path, target or expression uses a namespace prefix that the definition does not declare. |
| ZS2016 | Error | The definition does not have exactly one top-level rule. |
| ZS2017 | Error | The top-level rule must be a container for the target root element. |
| ZS2018 | Error | A namespaces map declares a default namespace (empty prefix). Definitions use explicit prefixes only. |
| ZS2019 | Error | The source and target maps give one prefix two different namespace URIs. |
| ZS2020 | Error | An expression cannot be written in XSLT 1.0: it uses an XPath 2.0 function, or a function argument that must be a constant in 1.0 (replace search and replacement, padLeft width and pad, formatNumber picture, round places, formatDate pattern from the supported list). |
| ZS2021 | Error | A function call has the wrong number of arguments, or names an unknown function. |
| ZS2022 | Error | A lookup expression names a lookup table that is not declared. |
| ZS2023 | Error | A param expression names a stylesheet parameter that is not declared. |
| ZS2024 | Error | A source path does not exist in the source schema model. |
| ZS2025 | Error | A rule target does not exist in the target schema model. |
| ZS2026 | Warning | A required target node has no rule. |
| ZS2027 | Error | An override names a rule that does not exist, names a rule twice, or names a rule that is not a container or repeat rule. |
| ZS2028 | Error | An override fragment is not exactly one `xsl:template` whose `mode` equals the rule id, or is not well-formed XML. |
| ZS2030 | Error | An `emitWhen`, `forEach`, `context`, sort key or raw XPath expression has a syntax error. |
| ZS2031 | Error | Two parameters or two lookup tables share a name, or a parameter name is not a valid XML name. |
| ZS2040 | Error | No project manifest: the path is not a folder or file, or the folder has no `*.zoatstudio.json`. |
| ZS2041 | Error | The project folder holds more than one `*.zoatstudio.json` manifest. |
| ZS2042 | Error | The project manifest is not valid JSON or has unknown members. |
| ZS2043 | Error | The project manifest `formatVersion` is not one this version reads. |
| ZS2044 | Error | A path in the manifest leaves the project folder. |
| ZS2045 | Error | A mapping file listed in the manifest does not exist. |
| ZS2046 | Error | New project: the folder already holds a `*.zoatstudio.json` manifest. Nothing is changed. |
| ZS2047 | Error | New project: the name has no letters or digits, the folder is empty or the path is a file. |
| ZS2048 | Error | An uploaded file cannot be added: the name is not a plain file name, is hidden, or the extension does not match (`.xsd` for schemas, `.xml` for samples). |
| ZS2049 | Error | An uploaded file would replace one that already exists in the project. |
| ZS2050 | Error | A new mapping's id is not a valid name, or the project already has a mapping with that id. |
| ZS2051 | Warning | A long operation (generate, run tests) was cancelled. |
| ZS2052 | Error | The project could not be saved (the folder is read-only, full or in use). |
| ZS2053 | Error | Save refused: a mapping is not valid against the mapping JSON Schema (for example an empty path or a function with no name), so the file could not be opened again. Nothing was written; the violations follow. |
| ZS2054 | Error | A drop was refused because the node kinds do not fit (a node with children onto a single value, or the other way round), or because a rule on the way down cannot hold other rules. |
| ZS2055 | Error | A drop was refused because the source node can occur more than once but the target occurs at most once. |
| ZS2056 | Error | An edit was refused because the source context it depends on cannot be resolved (it has a predicate or does not exist). Fix the context first. |
| ZS2057 | Error | An edit named a rule, source node or target node that is not in the mapping or its schemas. |
| ZS2058 | Error | A new mapping needs a source root element and a target root element. |
| ZS2059 | Error | A new mapping's source or target has neither a schema nor a sample, so there is nothing to analyse (it would show ZS1010 on the Mapping tab). |
| ZS2060 | Warning | The mapping was edited while the AI was analysing it, so the suggestions were discarded rather than overwrite your edit. Run Analyze with AI again. |
| ZS2061 | Info | The mapping is ejected: its XSLT is a hand-maintained file that Generate does not touch, and tests run that file. |
| ZS2062 | Error | The ejected XSLT file is missing or unreadable, or ejecting would overwrite a file that already exists at `ejected/<id>.xslt`. |
| ZS2063 | Error | Eject was refused: the mapping does not generate yet (fix its errors first), or it is already ejected. Nothing was written. |
| ZS3002 | Error | No emitter exists for the requested XSLT version. The XSLT 2.0 emitter arrives with the XmlZoat adapter in M6. |
| ZS3003 | Error | The top-level rule is rejected or only suggested (without `--include-suggested`), so nothing would be generated. |
| ZS3005 | Warning | A suggested rule was included because `--include-suggested` was set. One per rule. |
| ZS3010 | Warning | An optional source node feeds a required target node. The target can come out empty or invalid when the source is missing. |
| ZS4001 | Error | No engine supports the requested XSLT version. |
| ZS4002 | Error | The XSLT does not compile. Location has the line, mapped back to the rule that produced it. |
| ZS4003 | Error | The transform failed at run time, including `xsl:message terminate="yes"`, a refused `document()` call or a script block. |
| ZS4004 | Error | A transform ran past its time limit and was stopped. |
| ZS4005 | Error | The output does not validate against the target XSD. One diagnostic per problem. |
| ZS4006 | Error | The output differs from the expected output. Location path is the XPath of the first difference of each kind. |
| ZS4007 | Error | A test input is not readable XML, or has a DOCTYPE. |
| ZS4008 | Error | The target XSD could not be loaded to validate the output. |
| ZS4009 | Error | The expected output of a test case is not readable XML. |
| ZS4010 | Error | The transform produced output that is not XML. |
| ZS5001 | Error | The model's reply could not be used, even after one repair request (not JSON, or it does not match `ai-mapping-proposal.schema.json`). The message quotes the last problem. No rules are written. |
| ZS5002 | Error | The call to the AI provider failed (network, authentication, model not found). The message has the provider's error. No rules are written. |
| ZS5003 | Error | The AI profile named by the project or `--profile` is not defined in settings.json. |
| ZS5004 | Error | The model's draft target is not usable XML, even after one repair request: not well-formed, more than one root element, or it has a DOCTYPE (refused for security). |
| ZS5010 | Warning | A suggested rule was dropped because a source path, target or context it uses does not exist in the schema models, or an unmapped path the model listed does not exist. Hallucinated fields never become mappings. |
| ZS5011 | Warning | A suggested rule was dropped because it calls an unknown function or gives a function the wrong number of arguments. |
| ZS5012 | Warning | A suggested rule was dropped because an XPath in it is invalid, or cannot be written in the chosen XSLT version. |
| ZS5013 | Warning / Error | A suggested rule was dropped for another validation reason (warning). Error when nothing usable remains, for example the proposal has no single root container. |
| ZS5020 | Warning | The source schema has more than 400 nodes. It is sent whole with every request, so the model may miss parts of it (ADR 0009, 0013). |
| ZS5021 | Error | The AI client could not be created for the chosen profile (for example no API key in the environment variable, or an invalid endpoint). Nothing was sent. |
| ZS5022 | Info | The target schema has more than 400 nodes, so it was analyzed in several requests, one for each part of the target. The source schema is sent whole each time. |
