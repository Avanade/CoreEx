# File record

The `Record` object declares one typed wire record within the `records` collection; its `name` is the logical record key and is suffixed to the definition `name` to form the generated type name. CSV and JSONL routing settings select which source records or lines map to it, and `properties` define its mapped fields.

## Property categories
The `Record` object supports a number of properties that control the generated code output. These properties are separated into a series of logical categories.

Category | Description
-|-
[`Primary`](#primary) | Record identity.
[`Csv`](#csv) | CSV routing.
[`Jsonl`](#jsonl) | JSONL routing.
[`Collections`](#collections) | Mapped properties.

The properties with a bold name are those that are more typically used (considered more important).

## Primary
Record identity.

Property | Description
-|-
**`name`** | Logical record name. [Mandatory]

## Csv
CSV routing.

Property | Description
-|-
`csv` | CSV routing settings. The corresponding [`CsvRecord`](CsvRecord.md) object.

## Jsonl
JSONL routing.

Property | Description
-|-
`jsonl` | JSONL root discriminator match. The corresponding [`JsonlRecord`](JsonlRecord.md) object.

## Collections
Mapped properties.

Property | Description
-|-
**`properties`** | The corresponding [`Property`](Property.md) collection. [Mandatory]
