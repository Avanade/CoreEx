# File metadata

The `Metadata` object declares one file-level metadata record (for example a header or trailer) by its logical name and declared wire-record type. Format-specific settings control where the metadata occurs: CSV and JSONL by position, and JSON documents by JSON Pointer.

## Properties
The `Metadata` object supports a number of properties that control the generated code output. The following properties with a bold name are those that are more typically used (considered more important).

Property | Description
-|-
**`name`** | Logical metadata name. [Mandatory]
**`record`** | Wire record. [Mandatory]
`required` | Required metadata.<br/>&dagger; Defaults to false; duplicate occurrences are always errors.
`csv` | CSV metadata routing. The corresponding [`CsvMetadata`](CsvMetadata.md) object.
`jsonl` | JSONL metadata placement. The corresponding [`JsonlMetadata`](JsonlMetadata.md) object.
`json` | JSON document metadata selection. The corresponding [`JsonDocumentMetadata`](JsonDocumentMetadata.md) object.
