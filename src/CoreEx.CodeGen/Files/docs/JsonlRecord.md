# JSONL record route

The `JsonlRecord` object defines one explicit JSONL route for a `Record`; the case-sensitive `match` value is compared to the configured discriminator member, independent of any nested type occurrences.

## Properties
The `JsonlRecord` object supports a number of properties that control the generated code output. The following properties with a bold name are those that are more typically used (considered more important).

Property | Description
-|-
**`match`** | Exact discriminator match. [Mandatory]
