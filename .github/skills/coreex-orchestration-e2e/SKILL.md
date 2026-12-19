---
name: coreex-orchestration-e2e
description: "Create a new end-to-end CoreEx Durable Task process, including its start path, worker workflow, optional command/reply hand-offs, and boundary tests. Use coreex-orchestration for changes confined to an existing workflow."
argument-hint: "Process trigger and owner, business outcome, participants, and timeout or recovery rules."
tags: ["coreex", "durable-task", "orchestration", "saga", "end-to-end"]
---

# CoreEx: Durable Task Process End to End

Compose a new durable business process from initiation through its observable outcome.

## When to Use

- A new process needs durable coordination and a start path from an API, subscriber, or another existing boundary.
- A new saga spans independently committed steps and needs explicit recovery or compensation.

## When Not to Use

- An existing workflow needs a focused change: use [`coreex-orchestration`](../coreex-orchestration/SKILL.md).
- A single subscriber, immediate request/reply, or event choreography meets the requirement without a durable coordinator.
- Only the empty worker is needed: use [`coreex-scaffold`](../coreex-scaffold/SKILL.md).

## Quick Reference

1. Resolve the process owner, trigger, stable instance ID, state transitions and failure policy once.
2. Reuse the worker or add it through `coreex-scaffold`; implement tasks through `coreex-orchestration`.
3. Wire an idempotent start; use an outbox-backed hand-off when a committed local change must guarantee eventual scheduling.
4. Verify the successful workflow and each introduced failure/recovery branch in memory; when the agreed slice crosses hosts, prove its actual business outcome across the real owned boundaries. Test presence alone is not evidence.

See [the workflow](references/workflow.md) for composition and validation.

## Key References

- [Orchestration guide (installed)](/.github/docs/coreex/orchestration.md) ([source](https://github.com/Avanade/CoreEx/blob/main/docs/orchestration.md)).
- [Messaging guide (installed)](/.github/docs/coreex/messaging.md) ([source](https://github.com/Avanade/CoreEx/blob/main/docs/messaging.md)).
- [Orders fulfilment (illustrative sample)](https://github.com/Avanade/CoreEx/tree/main/samples/src/Contoso.Orders.Orchestrator).
