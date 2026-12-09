# Nested collection occurrence

The `Collection` object declares a nested collection occurrence for a `Property`; the elements are either a referenced nested `record` or a scalar `type`. The `cardinality` and optional `maxItems` constrain the number of elements, and are enforced by the generated validator after deserialization.

## Properties
The `Collection` object supports a number of properties that control the generated code output. The following properties with a bold name are those that are more typically used (considered more important).

Property | Description
-|-
`record` | Element record.<br/>&dagger; Exactly one of record/type is required.
`type` | Scalar element type. Valid options are: `String`, `Integer`, `Int64`, `Decimal`, `Double`, `Boolean`, `Guid`, `DateOnly`, `DateTime`, `DateTimeOffset`.<br/>&dagger; Exactly one of record/type is required. Null elements are rejected.
`cardinality` | Per-parent cardinality. Valid options are: `Many`, `One`, `Optional`, `OneOrMore`.<br/>&dagger; Defaults to Many; missing/null counts as zero.
`maxItems` | Optional maximum elements.<br/>&dagger; No maximum by default. An explicit positive count is checked by the generated validator after deserialization.
