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
