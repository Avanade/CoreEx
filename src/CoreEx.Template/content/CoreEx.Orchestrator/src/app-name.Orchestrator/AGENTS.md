# app-name.Orchestrator

This project hosts deterministic Durable Task orchestration and its activities. Keep orchestration code replay-safe: no I/O, service access, wall-clock reads, random identifiers, or non-deterministic event construction. Put all I/O and business operations in activities, make activity effects idempotent, and keep each operation registered in `ExampleTasks`.

The host registers both the Durable Task worker and client against `ConnectionStrings:DurableTaskScheduler`. The development default targets the local Durable Task Scheduler emulator on port 8080 with task hub `default`. This template does not modify the solution's root `docker-compose.yml`, so merge the emulator service into it (create the file if absent) before running the worker locally:

The host exposes anonymous basic health probes. Detailed health endpoints are enabled anonymously only in Development; before enabling them in another environment, register an authentication scheme and enable the scaffolded authentication middleware.

```yaml
services:
  dts-emulator:
    image: mcr.microsoft.com/dts/dts-emulator:latest
    environment:
      DTS_TASK_HUB_NAMES: "default"
    ports:
      - "8080:8080"   # gRPC endpoint
      - "8082:8082"   # Dashboard
```

Keep `DTS_TASK_HUB_NAMES` aligned with the connection string's `TaskHub`. From the solution root, run:

```bash
docker compose up -d dts-emulator
dotnet run --project src/app-name.Orchestrator --environment DOTNET_ENVIRONMENT=Development
```

Use `podman compose` in place of `docker compose` if using Podman. The standalone worker has no launch profile, so select Development explicitly to load the emulator connection string. To use another scheduler, set `ConnectionStrings__DurableTaskScheduler` through your environment or deployment configuration. When using Aspire, configure `ConnectionStrings:DurableTaskScheduler` in the AppHost instead. Client registration may also be required in Api or Subscribe when their dynamically registered infrastructure services start or raise orchestration events.

The `*.Test.Orchestrator` project uses UnitTestEx's in-memory worker for focused orchestration tests. That does not prove scheduler runtime, persistence, or serialization parity; use Aspire for a runtime smoke test.
