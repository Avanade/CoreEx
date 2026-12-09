# CSV record routing

The `CsvRecord` object defines CSV-specific routing for one `Record`; the exact discriminator `match` value selects the record type, and for unordered routes the `cardinality` and optional first/last `position` constrain its occurrences per file.

## Properties
The `CsvRecord` object supports a number of properties that control the generated code output. The following properties with a bold name are those that are more typically used (considered more important).

Property | Description
-|-
`match` | Exact discriminator.<br/>&dagger; Required for routed files; forbidden for flat files.
`cardinality` | File cardinality. Valid options are: `Many`, `One`, `Optional`, `OneOrMore`.<br/>&dagger; Unordered routed files only; defaults to Many. Counts include recognized invalid records. Hierarchical cardinality belongs on structure nodes.
`position` | File position. Valid options are: `Any`, `First`, `Last`.<br/>&dagger; Unordered routed files only; defaults to Any. First/Last require One or Optional cardinality.
