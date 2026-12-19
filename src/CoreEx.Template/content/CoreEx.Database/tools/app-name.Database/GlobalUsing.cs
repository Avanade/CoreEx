// #if implement-cosmos
global using CoreEx.Cosmos.Provisioning;
// #else
global using CoreEx.CodeGen.Database;
global using DbEx.Migration;
// #if implement-postgres
global using DbEx.Postgres.Console;
// #else
global using DbEx.SqlServer.Console;
// #endif
// #endif
