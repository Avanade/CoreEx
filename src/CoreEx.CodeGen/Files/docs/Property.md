# File record property

The `Property` object declares one mapped field of a `Record`: either a scalar value, a nested object `record`, or a nested `collection`. It defines the source field name, the generated C# property name and logical type, CSV positional selection and conversion, optional reference-data code validation, and pure (side-effect free) typed validation rules.

## Property categories
The `Property` object supports a number of properties that control the generated code output. These properties are separated into a series of logical categories.

Category | Description
-|-
[`Primary`](#primary) | Source field and generated property identity.
[`Csv`](#csv) | CSV selector and conversion.
[`Mapping`](#mapping) | Typed value conversion.
[`Validation`](#validation) | Pure typed validation.

The properties with a bold name are those that are more typically used (considered more important).

## Primary
Source field and generated property identity.

Property | Description
-|-
**`name`** | Source field name. [Mandatory]<br/>&dagger; Exact JSON direct member or CSV column name; logical label for positional CSV fields.
`property` | Generated C# property override.<br/>&dagger; Defaults to DbEx-style PascalCase derivation from name.
`type` | Logical type. Valid options are: `String`, `Integer`, `Int64`, `Decimal`, `Double`, `Boolean`, `Guid`, `DateOnly`, `DateTime`, `DateTimeOffset`.<br/>&dagger; Defaults to String only without record/collection. Native JSON token types are required; all wire properties are nullable.
`record` | Nested object record.<br/>&dagger; JSON and JSONL only; mutually exclusive with type/collection. Required rejects missing/null; present objects always validate.
`collection` | Nested collection occurrence. The corresponding [`Collection`](Collection.md) object.<br/>&dagger; JSON and JSONL only; mutually exclusive with type/record. Null elements are not supported.

## Csv
CSV selector and conversion.

Property | Description
-|-
`csv` | CSV property settings. The corresponding [`CsvProperty`](CsvProperty.md) object.

## Mapping
Typed value conversion.

Property | Description
-|-
`format` | Exact invariant date format.<br/>&dagger; Optional for CSV and JSON dates; when omitted, uses standard invariant parsing. DateTimeOffset always requires an explicit Z or numeric offset; JSON DateTime rejects offsets. Also applies to scalar collection elements and date bounds/options.

## Validation
Pure typed validation.

Property | Description
-|-
`required` | Reject null.<br/>&dagger; Defaults to false. Uses NotNull, not Mandatory, for value types.
`maxLength` | Maximum string length.<br/>&dagger; Nonnegative; String properties only. Zero permits only empty strings or null.
`mandatory` | Reject null and default values.<br/>&dagger; Defaults to false. Unlike required, rejects zero and false.
`minLength` | Minimum string length.<br/>&dagger; Nonnegative; String only.
`regex` | Regular expression.<br/>&dagger; String only; generated cached regex has a one-second timeout.
`email` | Email validation.<br/>&dagger; String only.
`min` | Inclusive minimum. JSON types: `string`, `number`.<br/>&dagger; String, numeric or date value; dates use the property format. String ordering is culture-sensitive.
`max` | Inclusive maximum. JSON types: `string`, `number`.<br/>&dagger; String, numeric or date value; dates use the property format.
`precision` | Decimal precision.<br/>&dagger; Decimal only; from 1 through 29. No rounding.
`scale` | Decimal scale.<br/>&dagger; Decimal only; from 0 through 28, not greater than precision.
`options` | Allowed values. Item JSON types: `string`, `number`, `boolean`.<br/>&dagger; Nonempty typed scalars; dates use the property format. Values are not canonicalized.
`referenceData` | Reference-data code validation. The corresponding [`ReferenceData`](ReferenceData.md) object.<br/>&dagger; Uses the existing CoreEx ReferenceData rule without converting the code to an object. The caller must initialize the ambient reference-data orchestrator and load this collection before processing.
