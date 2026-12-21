---
name: coreex-orchestration
description: "Add or modify a Durable Task workflow in a CoreEx Orchestrator host. Use for replay-safe orchestrators, retry-safe activities, task registration, and in-memory workflow tests. Use coreex-scaffold for the host and coreex-orchestration-e2e for a new cross-boundary workflow."
argument-hint: "Workflow name, steps, expected outcomes, and any replies or timeouts."
tags: ["coreex", "durable-task", "orchestration", "activities", "testing"]
---

# CoreEx: Durable Task Workflow

Implement a workflow in an existing CoreEx Durable Task worker without moving business logic into the orchestrator.

## When to Use

- Implement or change an orchestrator, activity, reply wait, retry policy, or compensation path.
- Register tasks and test workflow behavior using the in-memory Durable Task harness.

## When Not to Use

- Creating the worker and test projects: use [`coreex-scaffold`](../coreex-scaffold/SKILL.md).
- Creating a new process that also needs a start path, message hand-offs, or cross-host verification: use [`coreex-orchestration-e2e`](../coreex-orchestration-e2e/SKILL.md).
- Local process orchestration in Aspire: use [`coreex-aspire`](../coreex-aspire/SKILL.md).

## Quick Reference

| Concern | CoreEx pattern |
|---|---|
| Replay-safe decisions | `CoreExTaskOrchestrator<TInput, TOutput>`; use orchestration context time, IDs and durable timers |
| Side effects | `CoreExTaskActivity<TInput, TOutput>` delegates to application services or adapters |
| Deferred reply | `NewRequestId(context)` and `WaitForReplyAsync`; reuse the same request ID across repeat waits |
| Registration | Register every task in the host's existing registry configured by `AddTasks(...)` |
| Testing | `Test.UseDurableTask()` and `ConfigureRegistryFromHost()`; assert the successful workflow and each changed application-owned failure, compensation, timeout, or reply branch using the real registry |

See [the workflow](references/workflow.md) for design gates and verification.

## Key References

- [Orchestration guide (installed)](/.github/docs/coreex/orchestration.md) ([source](https://github.com/Avanade/CoreEx/blob/main/docs/orchestration.md)).
- [Orders Orchestrator (illustrative sample)](https://github.com/Avanade/CoreEx/tree/main/samples/src/Contoso.Orders.Orchestrator).
- [Orders orchestration tests (illustrative sample)](https://github.com/Avanade/CoreEx/tree/main/samples/tests/Contoso.Orders.Test.Orchestrator).
