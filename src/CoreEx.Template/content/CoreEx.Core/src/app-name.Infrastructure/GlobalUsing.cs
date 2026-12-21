global using CoreEx;
// #if implement-cosmos
global using CoreEx.Cosmos;
// #endif
global using CoreEx.Data;
global using CoreEx.Data.Models;
// #if (implement-sqlserver || implement-postgres)
global using CoreEx.Database;
// #if implement-sqlserver
global using CoreEx.Database.SqlServer;
// #if outbox-enabled
global using CoreEx.Database.SqlServer.Outbox;
// #endif
// #elif implement-postgres
global using CoreEx.Database.Postgres;
// #if outbox-enabled
global using CoreEx.Database.Postgres.Outbox;
// #endif
// #endif
// #endif
global using CoreEx.DependencyInjection;
global using CoreEx.Entities;
// #if (implement-sqlserver || implement-postgres)
global using CoreEx.EntityFrameworkCore;
global using CoreEx.EntityFrameworkCore.Converters;
// #endif
global using CoreEx.Json;
global using CoreEx.Mapping;
// #if refdata-enabled
global using CoreEx.RefData;
// #endif
global using CoreEx.Results;
// #if implement-cosmos
global using Microsoft.Azure.Cosmos;
// #endif
// #if (implement-sqlserver || implement-postgres)
global using Microsoft.EntityFrameworkCore;
// #endif
global using Microsoft.Extensions.DependencyInjection;
global using System.Text.Json.Serialization;
// #if refdata-enabled
global using app-name.Application.Repositories;
// #endif
global using ExecutionContext = CoreEx.ExecutionContext;
// #if implement-cosmos
global using PartitionKey = Microsoft.Azure.Cosmos.PartitionKey;
// #endif
