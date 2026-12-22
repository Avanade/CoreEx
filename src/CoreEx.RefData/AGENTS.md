# CoreEx.RefData — AI Usage Guide

Provides the reference data (lookup table) framework: typed base classes, thread-safe collections, a hybrid-cache-backed orchestrator, and code-serialization support.

## Preferred Approach — Code Generation

The canonical way to introduce reference data is through the **`*.CodeGen` project** (`ref-data.yaml` + `CoreEx.CodeGen`). This is the deterministic, preferred pattern used across all sample domains. Code generation produces:

| Generated output | Description |
|---|---|
| `*.g.cs` — `ReferenceData<TSelf>` partial class | The typed reference data contract |
| `*.g.cs` — `ReferenceDataCollection<TSelf>` class | Thread-safe, cache-friendly collection |
| `*.g.cs` — `IReferenceDataRepository` | Repository interface for loading from the database |
| `*.g.cs` — `ReferenceDataRepository` | EF Core implementation of the repository |
| `*.g.cs` — `IReferenceDataProvider` / `ReferenceDataProvider` | Orchestrator provider wiring all types together |
| `*.g.cs` — `ReferenceDataController` | API controller exposing all reference data types |

### `ref-data.yaml` — the single source of truth

Declare every reference data type in `ref-data.yaml` inside the `*.CodeGen` project:

```yaml
collectionSortOrder: Code
repository: EntityFramework
entities:
- name: MovementStatus
- name: UnitOfMeasure
  plural: UnitsOfMeasure
  properties:
  - name: Scale
    type: int
```

Run the `*.CodeGen` project to regenerate all `*.g.cs` outputs. Never edit generated files directly.

### Hand-authored partial — `const string` code values

After generation, add a hand-authored `partial class` alongside the generated one to declare the known code values as `const string` fields:

```csharp
// MovementStatus.cs — hand-authored alongside MovementStatus.g.cs
public partial class MovementStatus
{
    public const string Pending   = "P";
    public const string Confirmed = "C";
    public const string Canceled  = "X";
}
```

Use these constants directly in business logic and validators — no runtime lookup required:

```csharp
if (movement.Status == MovementStatus.Pending) { ... }
```

### Registration

Add the non-generic orchestrator (it binds the generated `IReferenceDataProvider` from DI at runtime, so there is no compile-time dependency on the generated type), then dynamically register all generated services and repositories:

```csharp
// Program.cs
builder.Services
    .AddReferenceDataOrchestrator()   // binds the generated IReferenceDataProvider from DI
    ...

// Dynamic registration discovers ReferenceDataProvider and ReferenceDataRepository via [ScopedService]
builder.Services.AddDynamicServicesUsing<ReferenceDataProvider, ReferenceDataRepository>();
```

The orchestrator resolves `IHybridCache` from DI to cache loaded collections. Register FusionCache separately — see [CoreEx.Caching.FusionCache](../CoreEx.Caching.FusionCache/README.md).

The host must also call `AddExecutionContext()`: cache-miss loads run in a new `ExecutionContext` scope, and resolving the orchestrator without a registered `ExecutionContext` throws an `InvalidOperationException`.

`AddReferenceDataOrchestrator` also auto-registers `ReferenceDataQuery.Default`, enabling `ReferenceDataOrchestrator.QueryAsync<TRef>(QueryArgs?, PagingArgs?, CancellationToken)` on all ref-data endpoints out of the box. To customise filtering/ordering per type, pass a `Func<Type, QueryArgsConfig?>` selector:

```csharp
// Custom config for one type; all others fall back to ReferenceDataQueryArgsConfig.Default.
builder.Services.AddReferenceDataOrchestrator(sp =>
{
    var orch = new ReferenceDataOrchestrator(sp, sp.GetRequiredService<ILogger<ReferenceDataOrchestrator>>());
    orch.RegisterQuery(new ReferenceDataQuery(type =>
        type == typeof(Country) ? CountryQueryArgsConfig.Default : null));

    return orch;
});
```

---

## Consuming Codes

Concrete `[ReferenceData]` types receive a generated implicit conversion from `string?`. Assign codes directly to typed properties, return values and method parameters:

```csharp
BasketStatus? status = source.BasketStatusCode;
DiscountCoupon? coupon = source.DiscountCouponCode;
```

The generated operator uses the current orchestrator. Null converts to null; an unresolved non-null code produces an invalid instance retaining its code, including when no current orchestrator exists. Conversion does not enforce requiredness, validity or activity. Apply those checks separately at the appropriate boundary.

Do not introduce `RefData<T>` helpers, manually construct code-only instances, or call collection `GetByCode` merely for conversion. Use an explicit concrete type or cast when target typing/generic inference cannot supply it; an `IReferenceData` constraint alone does not expose a concrete type's operator. Explicit lookups are appropriate when collection operations or found/not-found semantics are needed.

On contracts, use `[Contract]` + `partial` on the class and `[ReferenceData<T>] public partial string? XxxCode { get; set; }` on each reference-data field. Map/request-arrange through `XxxCode`; consume behavior through the generated typed `Xxx` accessor.

## ReferenceDataCodeCollection — Wire Serialization

For properties that serialise as a list of string codes on the wire but expose typed reference data objects in code:

```csharp
public class Order : IIdentifier<Guid>
{
    // Serialized as ["E","A"] on the wire; exposes ICollection<BasketStatus> in code
    public ReferenceDataCodeCollection<BasketStatus> AllowedStatuses { get; set; } = [];
}
```

## Date Validity

Reference data items with `StartsOn`/`EndsOn` control `IsValid` at runtime. The validation date defaults to `Runtime.UtcNow` but can be overridden per-request by injecting `IReferenceDataContext` (registered as a scoped service) and setting its `Date` property.

```csharp
// Override the validation date for the current request scope
public class MyService(IReferenceDataContext refDataContext)
{
    public void SetValidationDate(DateTimeOffset date)
        => refDataContext.Date = date;

    // Override for a specific type only
    public void SetValidationDateForType(DateTimeOffset date)
        => refDataContext[typeof(DiscountCoupon)] = date;
}
```

## Do Not

- Do not hand-write the `ReferenceData<TSelf>` class, collection, repository, service, or controller — use `ref-data.yaml` and the `*.CodeGen` project to generate them.
- Do not edit `*.g.cs` files — they are overwritten on every generation run.
- Do not load reference data collections on every request — the orchestrator caches via `IHybridCache`; load functions are called only on a cache miss.
- Do not access reference data in `static` constructors — the orchestrator must be resolved from DI at runtime.
- Do not use `ReferenceDataCodeCollection<T>` for single-value contract fields or replace them with plain code auto-properties; use `[ReferenceData<T>] public partial string? XxxCode { get; set; }` inside a `[Contract]` partial class.

## Further Reading

- [README](./README.md) — full `ReferenceData`, `ReferenceDataCollection`, `ReferenceDataHybridCache`, and `ReferenceDataOrchestrator` API reference.
- [CoreEx.Caching.FusionCache](../CoreEx.Caching.FusionCache/README.md) — recommended `IHybridCache` implementation for `ReferenceDataHybridCache`.
- [CoreEx](../CoreEx/README.md) — defines `IReferenceData`, `IReferenceDataCollection`, and `ReferenceDataOrchestrator`.
- [Contracts layer](../../samples/docs/contracts-layer.md) — how reference-data contracts are declared with `[ReferenceData]` and consumed via code properties in entity contracts.
- [Infrastructure layer](../../samples/docs/infrastructure-layer.md) — reference-data repository implementation and cache registration in real sample code.
- [Tooling](../../samples/docs/tooling.md) — how `ref-data.yaml` and `*.CodeGen` drive generation of the full reference-data controller/service/repository layer.
