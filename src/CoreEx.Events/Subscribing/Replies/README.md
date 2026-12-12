# CoreEx.Events.Subscribing.Replies

> Provides best-effort command replies: after a subscriber settles a CloudEvent command that requested a reply, a success or failure reply is published back to the requester domain.

## Overview

A requester sets `EventData.ReplyTo` (its logical domain) and optionally `ReplyPartitionKey` on a command. Where the receiving subscriber has `ReplyToSubscriberBehavior` registered, the behavior publishes a `MessageType.ReplyTo` message through the `IEventReplyPublisher` once settlement has been applied; the handler need not be aware of the reply. Replies are best effort, not guaranteed request/response: requesters must time out and deduplicate by `CausationId`. Reply failures are logged by `EventSubscriberBase` and never change the settlement.

`EventReplyPublisher` publishes through the keyed broker `IEventPublisher` within `ExecutionContext.RunScopedInheritedAsync`, so it is independent of any outbox-backed handler publisher; only correlation is overridden from the reply. See the [package README](../../README.md) for routing, validation and tracing detail.

## Key types

| Type | Description |
|------|-------------|
| **[`ReplyToSubscriberBehavior`](./ReplyToSubscriberBehavior.cs)** | Subscriber behavior that sends the reply after settlement for eligible commands. |
| [`IEventReplyPublisher`](./IEventReplyPublisher.cs) | Publishes a reply independently of the handler's unit of work. |
| [`EventReplyPublisher`](./EventReplyPublisher.cs) | Default `IEventReplyPublisher`; publishes via a keyed broker `IEventPublisher` within an inherited execution scope. |
| [`EventReplyExtensions`](./EventReplyExtensions.cs) | `replyoutcome` / `replyerrorcode` attribute names and `EventData` get/set extension methods; `EventSubscriberArgs` handler extensions (`SetReplyResultData`, `SetReplyResultLocation`, `SuppressReply`) backed by `EventSubscriberArgs.Properties`. The reply data is only the handler's result. |
| [`EventReplyOutcome`](./EventReplyOutcome.cs) | Reply outcome (success or failure). |
| [`EventReplyInvoker`](./EventReplyInvoker.cs) | Tracing boundary (`CoreEx.Events.Subscribing.Replies.EventReply`) for each reply publication. |

## Related namespaces

- **[`CoreEx.Events.Subscribing`](../README.md)** - Parent namespace; `EventSubscriberBase` invokes the behavior and contains reply failures.
- **[`CoreEx.Events.Publishing`](../../Publishing/README.md)** - `IEventPublisher` and `NamedDestinationProvider` reply routing.
