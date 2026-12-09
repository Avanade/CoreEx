# CoreEx database-driven code-generation

The `CodeGeneration` object defines the root of the `dbex.yaml` configuration; it extends the DbEx configuration with the CoreEx relational outbox and asynchronous operations provisioning switches. Register the CoreEx generators with `AddCoreExAssemblies<Program>()`.

## Property categories
The `CodeGeneration` object supports a number of properties that control the generated code output. These properties are separated into a series of logical categories.

Category | Description
-|-
[`Outbox`](#outbox) | Transactional outbox provisioning.
[`Operations`](#operations) | Asynchronous operation-store provisioning.
[`Primary`](#primary) | Provides the _primary_ configuration.
[`Entity Framework`](#entity-framework) | Provides the configuration for the Entity Framework (EF) capabilities.
[`Paths`](#paths) | Provides the configuration for the paths used in code generation.
[`By-Convention`](#by-convention) | Provides the by-convention column-naming configuration.
[`Collections`](#collections) | Provides the collections configuration.

The properties with a bold name are those that are more typically used (considered more important).

## Outbox
Transactional outbox provisioning.

Property | Description
-|-
`outbox` | Provision the transactional outbox tables and routines.
`outboxSchema` | Outbox schema.<br/>&dagger; Defaults to the root `schema` value.
`outboxName` | Outbox base name.<br/>&dagger; Defaults to `Outbox` for SQL Server and `outbox` for PostgreSQL.

## Operations
Asynchronous operation-store provisioning.

Property | Description
-|-
`operations` | Provision the asynchronous operations table.
`operationsSchema` | Operations schema.<br/>&dagger; Defaults to the root `schema` value.
`operationsName` | Operations table name.<br/>&dagger; Defaults to `Operation` for SQL Server and `operation` for PostgreSQL.

## Primary
Provides the _primary_ configuration.

Property | Description
-|-
**`schema`** | The default database schema name.
**`domain`** | The domain name.<br/>&dagger; Attempts to default from the underlying data project file path; uses the second to last segment of the child-most sub-directory by convention. For example, `/xxx/yyy/My.App.Sales.Database`, the domain would be `Sales`.

## Entity Framework
Provides the configuration for the Entity Framework (EF) capabilities.

Property | Description
-|-
`efModel` | The default entity-framework code-generation choice. Valid options are: `Yes`, `No`, `ModelOnly`, `ModelBuilderOnly`.<br/>&dagger; Defaults to `Yes` (indicates combination of `ModelOnly` and `ModelBuilderOnly`).

## Paths
Provides the configuration for the paths used in code generation.

Property | Description
-|-
`dotNetDataProjectPath` | The relative path for the .NET data-related project.<br/>&dagger; Attempts to default by convention to a sibling `.Infrastructure` project based on the database directory name prefix; for example, `../My.App.Infrastructure`.
`dotNetDataEfRepositoriesPath` | The path to append to the '{DotNetDataProjectPath}' for the .NET generated entity-framework repository code.<br/>&dagger; Defaults to `Repositories`.
`dotNetDataEfModelsPath` | The path to append to the '{DotNetDataProjectPath}' for the .NET generated entity-framework models code.<br/>&dagger; Defaults to `Persistence`.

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
**`tables`** | The corresponding [`Table`](Table.md) collection.
