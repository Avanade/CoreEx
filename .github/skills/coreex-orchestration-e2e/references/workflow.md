# End-to-End Durable Task Process

## Resolve the process once

Inspect existing hosts, packages and the solution's recorded feature choices. Resolve only missing decisions: owner, start trigger, stable process key, success state, participant boundaries, expected business refusals, timeout, compensation and operator recovery. Confirm that a durable coordinator is warranted; an outbox event or tracked operation alone may suffice. Present the agreed slice before implementation and carry the answers to the targeted skills rather than interviewing again.

## Compose the slice

1. Reuse an existing worker and test project. If absent, use [`coreex-scaffold`](../../coreex-scaffold/SKILL.md) to add `coreex-orchestrator` and register both projects under the existing solution/package policy. Do not add a database, Service Bus or Aspire solely to run the worker.
2. Put the start behind an application-owned interface when calling the scheduler crosses a layer boundary. Use `StartIfAbsentAsync` with a stable business instance ID scoped to the workflow/task hub. Start directly only when no committed local mutation requires reliable hand-off; otherwise persist the start command in the same transaction as the state change and schedule from a retryable consumer. Do not start the scheduler inside that transaction or invent a distributed transaction.
3. Use [`coreex-orchestration`](../../coreex-orchestration/SKILL.md) for deterministic workflow logic, registered activities and workflow tests. For a remote command, reuse the configured CoreEx publisher and subscriber patterns. When the business outcome arrives later, preserve the correlation and request ID through the reply hand-off. If the workflow itself fulfils a deferred command, carry the `EventReplyContext` into `StartIfAbsentAsync` and publish the final outcome from an activity, atomically with its completion state when both share an outbox transaction.
4. Verify the initiating boundary (including duplicate delivery and retryable start failure where applicable), then the workflow's outcomes in memory. For a cross-host slice, use [`coreex-aspire`](../../coreex-aspire/SKILL.md) with the real owned scheduler and any owned infrastructure; stub external systems at their boundary. Trigger via the real entry point and use bounded polling for the persisted/public business outcome. A green readiness endpoint or scheduled instance alone is not evidence that the workflow completed.

## Required test evidence

- The in-memory workflow suite covers the successful path and every distinct application-owned failure, compensation, timeout, retry-exhaustion, or reply outcome introduced by the process.
- The initiating boundary covers idempotent starts and retryable start failure where those behaviors are part of the implementation.
- When cross-host execution is in the agreed scope, an Aspire test starts from the real entry point and asserts the completed persisted/public business outcome through the real owned hosts. A ready host or scheduled instance is not a substitute.
- These are behavior requirements, not a request to duplicate Durable Task SDK or broker-framework test matrices.

When the slice is complete, recommend running [`coreex-review`](../../coreex-review/SKILL.md) on it, ideally in a fresh session so the review does not grade its own work.
