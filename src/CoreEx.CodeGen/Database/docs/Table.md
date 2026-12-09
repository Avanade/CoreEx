# Database table configuration

The `Table` configuration defines a database table that is to be code-generated; it is specified within the `CodeGeneration` `tables` collection. The table schema (columns) is inferred from the database at code-generation time.

## Property categories
The `Table` object supports a number of properties that control the generated code output. These properties are separated into a series of logical categories.

Category | Description
-|-
[`Primary`](#primary) | Provides the _primary_ configuration.
[`Columns`](#columns) | Provides the configuration for the database columns.
[`Entity Framework`](#entity-framework) | Provides the configuration for the Entity Framework (EF) capabilities.
[`By-Convention`](#by-convention) | Provides the by-convention column-naming configuration.
[`Collections`](#collections) | Provides the collections configuration.

The properties with a bold name are those that are more typically used (considered more important).

## Primary
Provides the _primary_ configuration.

Property | Description
-|-
**`name`** | The database table name. [Mandatory]
`schema` | The database schema name (where applicable).<br/>&dagger; Defaults to the root `{Schema}`.

## Columns
Provides the configuration for the database columns.

Property | Description
-|-
`includeColumns` | The list of database columns to include specifically.<br/>&dagger; All columns are included by default; this provides a means to simply select those for inclusion.
`excludeColumns` | The list of database columns to exclude specifically.<br/>&dagger; All columns are included by default; this provides a means to simply select those for exclusion. A single item of '*' indicates all columns are to be excluded.

## Entity Framework
Provides the configuration for the Entity Framework (EF) capabilities.

Property | Description
-|-
`efModel` | The entity-framework code-generation choice. Valid options are: `Yes`, `No`, `ModelOnly`, `ModelBuilderOnly`.<br/>&dagger; Defaults to root `{EfModel}`. A `Yes` indicates combination of `ModelOnly` and `ModelBuilderOnly`.
`efModelName` | The name of the entity-framework model associated with this instance.<br/>&dagger; Defaults to the database table's .NET formatted name.

## By-Convention
Provides the by-convention column-naming configuration.

Property | Description
-|-
`columnNameIsDeleted` | The default `IsDeleted` column name.<br/>&dagger; Defaults to `IsDeleted`.
`columnNameTenantId` | The default `TenantId` column name.<br/>&dagger; Defaults to `TenantId`.
`columnNameRowVersion` | The default `RowVersion` column name.<br/>&dagger; Defaults to `RowVersion`.
`columnNameCreatedBy` | The default `CreatedBy` column name.<br/>&dagger; Defaults to `CreatedBy`.
`columnNameCreatedOn` | The default `CreatedOn` column name.<br/>&dagger; Defaults to `CreatedOn`.
`columnNameUpdatedBy` | The default `UpdatedBy` column name.<br/>&dagger; Defaults to `UpdatedBy`.
`columnNameUpdatedOn` | The default `UpdatedOn` column name.<br/>&dagger; Defaults to `UpdatedOn`.

## Collections
Provides the collections configuration.

Property | Description
-|-
**`columns`** | The corresponding [`Column`](Column.md) collection.<br/>&dagger; This collection is optional. It is used to specifically declare and/or override the column configurations. This bypasses the {IncludeColumns} and {ExcludesColumns} lists.
