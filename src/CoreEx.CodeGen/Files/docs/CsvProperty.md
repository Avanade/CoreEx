# CSV property selector

The `CsvProperty` object defines the CSV-specific positional selector for one `Property`; the zero-based `index` identifies the source field within the record.

## Properties
The `CsvProperty` object supports a number of properties that control the generated code output. The following properties with a bold name are those that are more typically used (considered more important).

Property | Description
-|-
`index` | Zero-based CSV index.<br/>&dagger; Required for routed files; flat files may use a named source field instead.
