# CSV metadata settings

The `CsvMetadata` object defines CSV-specific placement for one file-level `Metadata` record; the optional `position` restricts it to the first or last record of the file.

## Properties
The `CsvMetadata` object supports a number of properties that control the generated code output. The following properties with a bold name are those that are more typically used (considered more important).

Property | Description
-|-
`position` | Metadata position. Valid options are: `Any`, `First`, `Last`.<br/>&dagger; Defaults to Any; blank/comment records and the column-name header do not count.
