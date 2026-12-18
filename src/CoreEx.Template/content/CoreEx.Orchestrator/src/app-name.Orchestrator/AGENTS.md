# app-name.Orchestrator

This project hosts deterministic Durable Task orchestration and its activities. Keep orchestration code replay-safe: no I/O, service access, wall-clock reads, random identifiers, or non-deterministic event construction. Put all I/O and business operations in activities, make activity effects idempotent, and keep each operation registered in `ExampleTasks`.

The host registers both the Durable Task worker and client against `ConnectionStrings:DurableTaskScheduler`. The development default targets the local Durable Task Scheduler emulator; override it with User Secrets for another environment. Client registration may also be required in Api or Subscribe when their dynamically registered infrastructure services start or raise orchestration events.

The `*.Test.Orchestrator` project uses UnitTestEx's in-memory worker for focused orchestration tests. That does not prove scheduler runtime, persistence, or serialization parity; use Aspire for a runtime smoke test.
