# CoreEx.Events.Subscribing.Replies

> Provides command replies: a best-effort automatic reply after a subscriber settles a CloudEvent command that requested one, or a handler-owned deferred reply published durably through the outbox once long-running work completes.

## Overview

A requester sets `EventData.ReplyTo` (its logical domain) and optionally `ReplyPartitionKey` on a command. Where the receiving subscriber has `ReplyToSubscriberBehavior` registered, the behavior publishes a `MessageType.ReplyTo` message through the `IEventReplyPublisher` once settlement has been applied; the handler need not be aware of the reply. Replies are best effort, not guaranteed request/response: requesters must time out and deduplicate by `CausationId`. Reply failures are logged by `EventSubscriberBase` and never change the settlement.

`EventReplyPublisher` publishes through the keyed broker `IEventPublisher` within `ExecutionContext.RunScopedInheritedAsync`, so it is independent of any outbox-backed handler publisher; only correlation is overridden from the reply. See the [package README](../../README.md) for routing, validation and tracing detail.

A handler starting long-running work can instead call `args.DeferReply()` to take ownership of the reply: it persists the returned `EventReplyContext` and later publishes `EventData.CreateReply(context)` (or `CreateFailedReply`) through the transactional outbox with the completion state. The deferral stands only when the attempt succeeds; a terminal failure still sends the automatic `Failed` reply. See [deferred command replies](../../README.md#deferred-command-replies).

## Key types

| Type | Description |
|------|-------------|
| **[`ReplyToSubscriberBehavior`](./ReplyToSubscriberBehavior.cs)** | Subscriber behavior that sends the reply after settlement for eligible commands. |
| [`IEventReplyPublisher`](./IEventReplyPublisher.cs) | Publishes a reply independently of the handler's unit of work. |
| [`EventReplyPublisher`](./EventReplyPublisher.cs) | Default `IEventReplyPublisher`; publishes via a keyed broker `IEventPublisher` within an inherited execution scope. |
| [`EventReplyExtensions`](./EventReplyExtensions.cs) | `replyoutcome` / `replyerrorcode` attribute names and `EventData` get/set extension methods; the `EventData.CreateReply` / `CreateFailedReply` factories shared by automatic and deferred replies; `EventSubscriberArgs` handler extensions (`SetReplyResultData`, `SetReplyResultLocation`, `SuppressReply`, `DeferReply`) backed by `EventSubscriberArgs.Properties`. The reply data is only the handler's result. |
| [`EventReplyContext`](./EventReplyContext.cs) | Serializable (persisted) request metadata used to send a deferred reply; optional `Attributes` are copied onto the reply. |
| [`EventReplyOptions`](./EventReplyOptions.cs) | `TitleFormatter` and `FailureDetailsFormatter`; register one instance so automatic and deferred replies match. |
| [`EventReplyOutcome`](./EventReplyOutcome.cs) | Reply outcome (success or failure). |
| [`EventReplyInvoker`](./EventReplyInvoker.cs) | Tracing boundary (`CoreEx.Events.Subscribing.Replies.EventReply`) for each reply publication. |

## Related namespaces

- **[`CoreEx.Events.Subscribing`](../README.md)** - Parent namespace; `EventSubscriberBase` invokes the behavior and contains reply failures.
- **[`CoreEx.Events.Publishing`](../../Publishing/README.md)** - `IEventPublisher` and `NamedDestinationProvider` reply routing.
