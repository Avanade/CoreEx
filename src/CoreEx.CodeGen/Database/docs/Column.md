# Database column configuration

The `Column` configuration enables the inferred database column to be overridden; it is specified within the `Table` `columns` collection.

## Property categories
The `Column` object supports a number of properties that control the generated code output. These properties are separated into a series of logical categories.

Category | Description
-|-
[`Primary`](#primary) | Provides the _primary_ configuration.
[`Entity Framework`](#entity-framework) | Provides the configuration for the Entity Framework (EF) capabilities.

The properties with a bold name are those that are more typically used (considered more important).

## Primary
Provides the _primary_ configuration.

Property | Description
-|-
**`name`** | The database column name. [Mandatory]

## Entity Framework
Provides the configuration for the Entity Framework (EF) capabilities.

Property | Description
-|-
**`property`** | The .NET property name equivalent for the column.<br/>&dagger; Defaults to the database column's .NET formatted name.
**`type`** | The corresponding .NET type equivalent for the column (including nullability).<br/>&dagger; Defaults to the database column's .NET type.
`valueConverter` | The .NET value converter source code for the column.<br/>&dagger; Defaults to `null`. This must be valid C# source code as it is applied as-is.
`default` | The .NET default value for the column's property.<br/>&dagger; Defaults to `null`. This must be valid C# source code as it is applied as-is.
