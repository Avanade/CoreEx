using CoreEx.Events.Subscribing.Exceptions;

namespace CoreEx.Events.Test.Unit.Subscribing;

[TestFixture]
[NonParallelizable]
public class SubscriberBehaviorTests
{
    [SetUp]
    public void SetUp() => CoreEx.ExecutionContext.Reset();

    [Test]
    public async Task Pipeline_RunsOutermostFirstAndDispositionsInReverse()
    {
        var log = new List<string>();
        var subscriber = new TestSubscriber((_, _, _) => { log.Add("subscriber"); return Result.SuccessTask; });
        subscriber.Behaviors.Add(new LoggingBehavior("a", log)).Add(new LoggingBehavior("b", log));
        var args = new EventSubscriberArgs();
        var @event = new EventData { Id = "event-id" };

        var result = await subscriber.InvokeReceiveAsync(@event, args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        result.IsSuccess.Should().BeTrue();
        log.Should().Equal("a:before", "b:before", "subscriber", "b:after", "a:after", "b:Completed", "a:Completed");
        args.Event.Should().BeSameAs(@event);
        args.IsNative.Should().BeFalse();
    }

    [Test]
    public async Task ShortCircuit_SkipsSubscriberAndNotifiesOnlyParticipants()
    {
        var log = new List<string>();
        var subscriber = new TestSubscriber((_, _, _) => { log.Add("subscriber"); return Result.SuccessTask; });
        subscriber.Behaviors.Add(new LoggingBehavior("a", log, (_, _) => SubscriberBehaviorResult.Skip("Duplicate.").AsTask())).Add(new LoggingBehavior("b", log));
        var args = new EventSubscriberArgs();

        var result = await subscriber.InvokeReceiveAsync(new EventData(), args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        result.Error.Should().BeOfType<EventSubscriberHandledException>().Which.ErrorHandling.Should().Be(ErrorHandling.CompleteAsSilent);
        log.Should().Equal("a:before", "a:after", "a:Completed");
    }

    [Test]
    public async Task ShortCircuit_RetryAndDeadLetterAreClassified()
    {
        var retry = new TestSubscriber((_, _, _) => Result.SuccessTask);
        retry.Behaviors.Add(new LoggingBehavior("a", [], (_, _) => SubscriberBehaviorResult.Retry("Busy.").AsTask()));
        var deadLetter = new TestSubscriber((_, _, _) => Result.SuccessTask);
        deadLetter.Behaviors.Add(new LoggingBehavior("a", [], (_, _) => SubscriberBehaviorResult.DeadLetter("Rejected.").AsTask()));

        (await retry.InvokeReceiveAsync(new EventData(), new EventSubscriberArgs())).Error.Should().BeOfType<EventSubscriberRetryException>();
        (await deadLetter.InvokeReceiveAsync(new EventData(), new EventSubscriberArgs())).Error.Should().BeOfType<EventSubscriberDeadLetterException>().Which.Message.Should().Contain("Rejected.");
    }

    [Test]
    public void Redeliver_UsesRetryDispositionWithoutInProcessRetryType()
    {
        var inner = new InvalidOperationException("Temporary failure.");

        var result = SubscriberBehaviorResult.Redeliver("Retry through the broker.", inner);

        var exception = result.Error.Should().BeOfType<EventSubscriberRedeliveryException>().Which;
        exception.ErrorHandling.Should().Be(ErrorHandling.Retry);
        exception.InnerException.Should().BeSameAs(inner);
        result.Error.Should().NotBeOfType<EventSubscriberRetryException>();
    }

    [Test]
    public async Task SubscriberFailure_IsClassifiedBeforeBehaviorsObserveIt()
    {
        Result? observed = null;
        var subscriber = new TestSubscriber((_, _, _) => throw new InvalidOperationException("Boom.")) { UnhandledErrorHandling = ErrorHandling.DeadLetter };
        subscriber.Behaviors.Add(new LoggingBehavior("a", [], async (next, ct) => { var r = await next(ct); observed = r; return r; }));

        var result = await subscriber.InvokeReceiveAsync(new EventData(), new EventSubscriberArgs());

        observed!.Value.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
        result.Error.Should().BeSameAs(observed.Value.Error);
    }

    [Test]
    public async Task BehaviorThrow_IsClassifiedAsNoneRegardlessOfSubscriberPolicy()
    {
        var failure = new InvalidOperationException("Behavior failed.");
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask) { UnhandledErrorHandling = ErrorHandling.DeadLetter };
        subscriber.Behaviors.Add(new LoggingBehavior("a", [], (_, _) => throw failure));

        var result = await subscriber.InvokeReceiveAsync(new EventData(), new EventSubscriberArgs());

        result.Error.Should().BeOfType<EventSubscriberUnhandledException>().Which.InnerException.Should().BeSameAs(failure);
    }

    [Test]
    public async Task NextInvokedTwice_IsClassifiedAsNone()
    {
        var calls = 0;
        var subscriber = new TestSubscriber((_, _, _) => { calls++; return Result.SuccessTask; });
        subscriber.Behaviors.Add(new LoggingBehavior("a", [], async (next, ct) => { await next(ct); return await next(ct); }));

        var result = await subscriber.InvokeReceiveAsync(new EventData(), new EventSubscriberArgs());

        calls.Should().Be(1);
        result.Error.Should().BeOfType<EventSubscriberUnhandledException>().Which.InnerException.Should().BeOfType<InvalidOperationException>();
    }

    [Test]
    public async Task ReentryWithSameArgs_IncrementsAttemptCountAndNotifiesOnce()
    {
        var log = new List<string>();
        var attempts = new List<int>();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors.Add(new LoggingBehavior("a", log, (next, ct) => next(ct), attempts));
        var args = new EventSubscriberArgs();

        await subscriber.InvokeReceiveAsync(new EventData(), args);
        await subscriber.InvokeReceiveAsync(new EventData(), args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Abandoned });

        attempts.Should().Equal(0, 1);
        args.AttemptCount.Should().Be(1);
        log.Count(x => x.StartsWith("a:Completed") || x.StartsWith("a:Abandoned")).Should().Be(1);
    }

    [Test]
    public async Task NoBehaviors_CountsOuterAttemptsButNotNestedReceives()
    {
        var attempts = new List<int>();
        TestSubscriber? subscriber = null;
        var depth = 0;
        subscriber = new TestSubscriber((e, a, ct) =>
        {
            attempts.Add(a.AttemptCount);
            return depth++ % 2 == 0 ? subscriber!.InvokeReceiveAsync(e, a, ct) : Result.SuccessTask;
        });
        var args = new EventSubscriberArgs();

        await subscriber.InvokeReceiveAsync(new EventData(), args);
        await subscriber.InvokeReceiveAsync(new EventData(), args);

        attempts.Should().Equal(0, 0, 1, 1);
        args.AttemptCount.Should().Be(1);
    }

    [Test]
    public async Task NativeEntryWithoutBehaviors_CountsAttempts()
    {
        var attempts = new List<int>();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        var args = new EventSubscriberArgs();

        await subscriber.InvokeNativeAsync(args, _ => { attempts.Add(args.AttemptCount); return Result.SuccessTask; });
        await subscriber.InvokeNativeAsync(args, _ => { attempts.Add(args.AttemptCount); return Result.SuccessTask; });

        attempts.Should().Equal(0, 1);
    }

    [Test]
    public async Task NestedReceiveWithinActiveAttempt_DoesNotReenterBehaviors()
    {
        var log = new List<string>();
        TestSubscriber? subscriber = null;
        var depth = 0;
        subscriber = new TestSubscriber((e, a, ct) => depth++ == 0 ? subscriber!.InvokeReceiveAsync(e, a, ct) : Result.SuccessTask);
        subscriber.Behaviors.Add(new LoggingBehavior("a", log));
        var args = new EventSubscriberArgs();

        var result = await subscriber.InvokeReceiveAsync(new EventData(), args);

        result.IsSuccess.Should().BeTrue();
        log.Should().Equal("a:before", "a:after");
        args.AttemptCount.Should().Be(0);
    }

    [Test]
    public async Task DispositionCallbackFailure_IsSuppressedAndOthersStillRun()
    {
        var log = new List<string>();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors.Add(new LoggingBehavior("a", log)).Add(new LoggingBehavior("b", log) { ThrowOnDisposition = true });
        var args = new EventSubscriberArgs();

        await subscriber.InvokeReceiveAsync(new EventData(), args);
        var act = () => subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.DeadLettered });

        await act.Should().NotThrowAsync();
        log.Should().EndWith(["b:DeadLettered", "a:DeadLettered"]);
    }

    [Test]
    public async Task ReplyBehavior_PublishesSuccessAfterCompletionWithCorrelatedMetadataAndOptionalData()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, args, _) =>
        {
            args.SetReplyResultData(new { value = 42 });
            return Result.SuccessTask;
        });
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher));
        var request = EventData.CreateCommand("products", "product", "reserve").WithKey("sku");
        request.Title = "contoso.products.product.reserve.v1";
        request.ReplyTo = "orders";
        request.ReplyPartitionKey = "order-1";
        request.CorrelationId = "workflow-1";
        var args = new EventSubscriberArgs();

        (await subscriber.InvokeReceiveAsync(request, args)).IsSuccess.Should().BeTrue();
        JsonDocument.Parse(args.ReplyResult!.Data!.ToString()).RootElement.GetProperty("value").GetInt32().Should().Be(42);
        publisher.Replies.Should().BeEmpty();
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        publisher.Replies.Should().ContainSingle();
        var reply = publisher.Replies[0];
        reply.MessageType.Should().Be(MessageType.ReplyTo);
        reply.DomainName.Should().Be("orders");
        reply.Entity.Should().Be("Reply");
        reply.Action.Should().Be("Succeeded");
        reply.Title.Should().Be("contoso.products.product.reserve.v1.reply.succeeded");
        reply.Key.Should().Be("sku");
        reply.CausationId.Should().Be(request.Id);
        reply.CorrelationId.Should().Be("workflow-1");
        reply.TenantId.Should().Be(request.TenantId);
        reply.PartitionKey.Should().Be("order-1");
        reply.ReplyTo.Should().BeNull();
        reply.ReplyOutcome.Should().Be(EventReplyOutcome.Succeeded);
        reply.ReplyErrorCode.Should().BeNull();
        reply.DataRef.Should().BeNull();
        JsonDocument.Parse(reply.Data!.ToString()).RootElement.GetProperty("value").GetInt32().Should().Be(42);
    }

    [Test]
    public async Task ReplyBehavior_PreservesResultSetByPrecedingBehavior()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        var args = new EventSubscriberArgs();
        subscriber.Behaviors
            .Add(new LoggingBehavior("result", [], async (next, ct) =>
            {
                args.SetReplyResultData(new { value = 42 });
                return await next(ct);
            }))
            .Add(new ReplyToSubscriberBehavior(publisher));

        var request = EventData.CreateCommand("products", "product", "reserve");
        request.ReplyTo = "orders";

        await subscriber.InvokeReceiveAsync(request, args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        JsonDocument.Parse(publisher.Replies.Should().ContainSingle().Which.Data!.ToString()).RootElement.GetProperty("value").GetInt32().Should().Be(42);
    }

    [Test]
    public async Task ReplyBehavior_DoesNotReuseReplyStateFromPreviousAttempt()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        var args = new EventSubscriberArgs();
        subscriber.Behaviors
            .Add(new LoggingBehavior("state", [], async (next, ct) =>
            {
                if (args.AttemptCount == 0)
                {
                    args.SetReplyResultData(new { value = 42 });
                    args.SuppressReply();
                    return await SubscriberBehaviorResult.Retry("Retry once.").AsTask();
                }

                return await next(ct);
            }))
            .Add(new ReplyToSubscriberBehavior(publisher));

        var request = EventData.CreateCommand("products", "product", "reserve");
        request.ReplyTo = "orders";

        (await subscriber.InvokeReceiveAsync(request, args)).Error.Should().BeOfType<EventSubscriberRetryException>();
        (await subscriber.InvokeReceiveAsync(request, args)).IsSuccess.Should().BeTrue();
        args.ReplyResult.Should().BeNull();
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        var reply = publisher.Replies.Should().ContainSingle().Which;
        reply.ReplyOutcome.Should().Be(EventReplyOutcome.Succeeded);
        reply.Data.Should().BeNull();
    }

    [Test]
    public async Task ReplyBehavior_DoesNotReplyToSuccessfulSkip()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors
            .Add(new ReplyToSubscriberBehavior(publisher))
            .Add(new LoggingBehavior("skip", [], (_, _) => SubscriberBehaviorResult.Skip("Already processed.").AsTask()));

        var request = EventData.CreateCommand("products", "product", "reserve");
        request.ReplyTo = "orders";
        var args = new EventSubscriberArgs();

        (await subscriber.InvokeReceiveAsync(request, args)).Error.Should().BeOfType<EventSubscriberHandledException>();
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition
        {
            Settlement = SubscriberSettlement.Completed,
            Classification = args.ResultingErrorHandling,
            Error = args.ResultingException
        });

        publisher.Replies.Should().BeEmpty();
    }

    [Test]
    public async Task ReplyBehavior_DoesNotReplyToInboxDuplicate_UsingSubscribedOverride()
    {
        var publisher = new RecordingReplyPublisher();
        var received = false;
        var subscribed = new InboxSubscribed(() => received = true) { RequiresInboxCheck = true, InboxFailureHandling = ErrorHandling.CompleteAsInformation };
        var manager = new SubscribedManager().RequiresInbox(new DuplicateInbox());
        var executionContext = new ExecutionContext { ServiceProvider = new ServiceCollection().BuildServiceProvider() };
        var subscriber = new TestSubscriber((e, a, ct) => manager.ReceiveAsync(executionContext, subscribed, e, a, ct));
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher));
        var request = EventData.CreateCommand("products", "product", "reserve");
        request.ReplyTo = "orders";
        var args = new EventSubscriberArgs();

        (await subscriber.InvokeReceiveAsync(request, args)).Error.Should().BeOfType<EventSubscriberHandledException>();
        received.Should().BeFalse();
        args.ResultingErrorHandling.Should().Be(ErrorHandling.CompleteAsInformation);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition
        {
            Settlement = SubscriberSettlement.Completed,
            Classification = args.ResultingErrorHandling,
            Error = args.ResultingException
        });

        publisher.Replies.Should().BeEmpty();
    }

    [Test]
    public async Task ReplyBehavior_RecordsSendMetricsWithReplyOutcomeAndFailureType()
    {
        var measurements = new List<(string Name, long Value, Dictionary<string, object?> Tags)>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == EventSubscriberMetrics.Meter.Name)
                l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            var recordedTags = new Dictionary<string, object?>();
            foreach (var tag in tags)
                recordedTags[tag.Key] = tag.Value;

            measurements.Add((instrument.Name, measurement, recordedTags));
        });
        listener.Start();

        async Task NotifyAsync(IEventReplyPublisher publisher, SubscriberDisposition disposition)
        {
            var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
            subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher));
            var request = EventData.CreateCommand("products", "product", "reserve");
            request.ReplyTo = "orders";
            var args = new EventSubscriberArgs();
            await subscriber.InvokeReceiveAsync(request, args);
            await subscriber.NotifyDispositionAsync(args, disposition);
        }

        await NotifyAsync(new RecordingReplyPublisher(), new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });
        await NotifyAsync(new RecordingReplyPublisher(), new SubscriberDisposition { Settlement = SubscriberSettlement.Completed, Classification = ErrorHandling.CompleteAsError, Error = new InvalidOperationException("Command failed.") });
        await NotifyAsync(new FailingReplyPublisher(new InvalidOperationException("Reply send failed.")), new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });
        await NotifyAsync(new FailingReplyPublisher(new TimeoutException()), new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        measurements.Select(x => x.Name).Should().Equal("messages.reply.sent", "messages.reply.sent", "messages.reply.failed", "messages.reply.failed");
        measurements.Where(x => x.Name == "messages.reply.sent").Select(x => x.Tags["outcome"]).Should().Equal("succeeded", "failed");
        measurements[2].Tags["outcome"].Should().Be("succeeded");
        measurements[2].Tags["error.type"].Should().Be(typeof(InvalidOperationException).FullName);
        measurements[3].Tags["error.type"].Should().Be("timeout");
    }

    [Test]
    public async Task ReplyBehavior_PublishesOpaqueBinaryResultWithoutChangingBytesOrMediaType()
    {
        var data = BinaryData.FromBytes([0, 1, 0xFE, 0xFF], "application/octet-stream");
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, args, _) => args.SetReplyResultData(data).AsTask());
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher));
        var request = EventData.CreateCommand("products", "product", "reserve");
        request.ReplyTo = "orders";
        var args = new EventSubscriberArgs();

        await subscriber.InvokeReceiveAsync(request, args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        var captured = args.ReplyResult!;
        captured.Data!.ToArray().Should().Equal(data.ToArray());
        captured.Data.MediaType.Should().Be("application/octet-stream");
        captured.IsDataOpaque.Should().BeTrue();

        var reply = publisher.Replies.Should().ContainSingle().Subject;
        reply.Data!.ToArray().Should().Equal(data.ToArray());
        reply.Data.MediaType.Should().Be("application/octet-stream");
        reply.IsDataOpaque.Should().BeTrue();
    }

    [Test]
    public async Task ReplyBehavior_PublishesResultLocationAsDataRefAndSupportsTitleFormatter()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, args, _) => args.SetReplyResultLocation(new Uri("https://products/reservations/1"), "application/json").AsTask());
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher, new EventReplyOptions { TitleFormatter = (c, o) => $"custom.{c.RequestTitle}.{o}" }));
        var request = EventData.CreateCommand("products", "product", "reserve");
        request.Title = "reserve";
        request.ReplyTo = "orders";
        var args = new EventSubscriberArgs();

        await subscriber.InvokeReceiveAsync(request, args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        var reply = publisher.Replies.Should().ContainSingle().Subject;
        reply.Title.Should().Be("custom.reserve.Succeeded");
        reply.Data.Should().BeNull();
        reply.DataRef.Should().Be(new Uri("https://products/reservations/1"));
        reply.DataRefContentType.Should().Be("application/json");
    }

    [Test]
    public async Task ReplyBehavior_WithoutOptions_UsesRegisteredOptions()
    {
        var options = new EventReplyOptions { TitleFormatter = (c, o) => $"registered.{c.RequestTitle}.{o}" };
        using var services = new ServiceCollection().AddSingleton(options).BuildServiceProvider();
        using var ec = new CoreEx.ExecutionContext { ServiceProvider = services };
        CoreEx.ExecutionContext.SetCurrent(ec);

        var publisher = new RecordingReplyPublisher();
        var behavior = new ReplyToSubscriberBehavior(publisher);
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors.Add(behavior);
        var request = EventData.CreateCommand("products", "product", "reserve");
        request.Title = "reserve";
        request.ReplyTo = "orders";
        var args = new EventSubscriberArgs();

        await subscriber.InvokeReceiveAsync(request, args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        behavior.Options.Should().BeSameAs(options);
        publisher.Replies.Should().ContainSingle().Which.Title.Should().Be("registered.reserve.Succeeded");
    }

    [Test]
    public void ReplyBehavior_DefaultTitleFormatterDefersWhereRequestHasNoTitle()
        => EventReplyOptions.DefaultTitleFormatter(new EventReplyContext { ReplyTo = "orders" }, EventReplyOutcome.Failed).Should().BeNull();

    [TestCase(0)]
    [TestCase(-1)]
    public void ReplyBehavior_ReplyTimeoutMustBePositive(int seconds)
    {
        var behavior = new ReplyToSubscriberBehavior(new RecordingReplyPublisher());
        Action act = () => behavior.ReplyTimeout = TimeSpan.FromSeconds(seconds);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task ReplyBehavior_UsesRequestPartitionWhenReplyPartitionIsNotSet()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher));
        var request = EventData.CreateCommand("products", "product", "reserve").WithKey("sku");
        request.ReplyTo = "orders";
        request.PartitionKey = "product-1";
        var args = new EventSubscriberArgs();

        await subscriber.InvokeReceiveAsync(request, args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        publisher.Replies.Should().ContainSingle().Which.PartitionKey.Should().Be("product-1");
    }

    [Test]
    public async Task ReplyBehavior_SuppressReplyUsesArgsPropertiesAndSendsNothing()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, args, _) =>
        {
            args.SuppressReply();
            return Result.SuccessTask;
        });

        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher));
        var request = EventData.CreateCommand("products", "product", "reserve").WithKey("sku");
        request.ReplyTo = "orders";
        var args = new EventSubscriberArgs();

        await subscriber.InvokeReceiveAsync(request, args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        args.Properties.Should().ContainKey("CoreEx.Events.Subscribing.Replies.ReplyState");
        publisher.Replies.Should().BeEmpty();
    }

    [Test]
    public async Task ReplyResult_IsNotCapturedWhereReplyIsNotRequested()
    {
        var serialized = false;
        var subscriber = new TestSubscriber((_, args, _) => args.SetReplyResultData(new SerializationProbe(() => serialized = true)).AsTask());
        var args = new EventSubscriberArgs();

        await subscriber.InvokeReceiveAsync(EventData.CreateCommand("products", "product", "reserve"), args);

        serialized.Should().BeFalse();
        args.ReplyResult.Should().BeNull();
        args.Properties.Should().NotContainKey("CoreEx.Events.Subscribing.Replies.ReplyState");
        EventData.CreateCommand("products", "product", "reserve").IsReplyRequested.Should().BeFalse();
        new EventData { MessageType = MessageType.Event, ReplyTo = "orders" }.IsReplyRequested.Should().BeFalse();
        new EventData { MessageType = MessageType.Command, ReplyTo = "orders", DataRepresentation = MessageRepresentation.Native }.IsReplyRequested.Should().BeFalse();
        new EventData { MessageType = MessageType.Command, ReplyTo = "orders" }.IsReplyRequested.Should().BeTrue();
    }

    /// <summary>
    /// Records whether it was serialized.
    /// </summary>
    private sealed class SerializationProbe(Action onSerialize)
    {
        /// <summary>
        /// Gets the value; invoking the callback when read by the serializer.
        /// </summary>
        public int Value
        {
            get
            {
                onSerialize();
                return 1;
            }
        }
    }

    [Test]
    public void ReplyBehavior_ReplyAttributesRoundTripThroughDefaultFormatter()
    {
        var formatter = new EventFormatter();
        var reply = new EventData { Id = "r1", DomainName = "orders", Title = "contoso.products.product.reserve.v1.reply.failed", MessageType = MessageType.ReplyTo, Source = new Uri("urn:test") };
        reply.SetReplyOutcome(EventReplyOutcome.Failed).SetReplyErrorCode("NotFound");

        var restored = formatter.ConvertFromCloudEvent(formatter.ConvertToCloudEvent(reply));

        restored.ReplyOutcome.Should().Be(EventReplyOutcome.Failed);
        restored.ReplyErrorCode.Should().Be("NotFound");
    }

    [Test]
    public async Task ReplyBehavior_SendsFailuresOnlyWhenTerminallySettled()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher));
        var request = EventData.CreateCommand("products", "product", "reserve");
        request.ReplyTo = "orders";

        foreach (var disposition in new[]
        {
            new SubscriberDisposition { Settlement = SubscriberSettlement.Abandoned, Classification = ErrorHandling.Retry },
            new SubscriberDisposition { Settlement = SubscriberSettlement.NotSettled },
            new SubscriberDisposition { Settlement = SubscriberSettlement.SettlementFailed, AttemptedSettlement = SubscriberSettlement.Completed },
            new SubscriberDisposition { Settlement = SubscriberSettlement.Completed, IsCancelled = true },
            new SubscriberDisposition { Settlement = SubscriberSettlement.Completed, Classification = ErrorHandling.CompleteAsWarning },
            new SubscriberDisposition
            {
                Settlement = SubscriberSettlement.Completed,
                Classification = ErrorHandling.CompleteAsInformation,
                Error = new EventSubscriberHandledException(ErrorHandling.CompleteAsInformation, innerException: new NotFoundException { ErrorCode = "pending-reservation-not-found" })
            },
            new SubscriberDisposition { Settlement = SubscriberSettlement.DeadLettered, Classification = ErrorHandling.DeadLetter }
        })
        {
            var args = new EventSubscriberArgs();
            await subscriber.InvokeReceiveAsync(request, args);
            await subscriber.NotifyDispositionAsync(args, disposition);
        }

        publisher.Replies.Should().HaveCount(3);
        publisher.Replies.Select(x => x.ReplyOutcome).Should().Equal(EventReplyOutcome.Failed, EventReplyOutcome.Failed, EventReplyOutcome.Failed);
        publisher.Replies.Select(x => x.ReplyErrorCode).Should().Equal("CommandFailed", "pending-reservation-not-found", "CommandFailed");
        publisher.Replies.Should().AllSatisfy(x => x.Data!.MediaType.Should().Be(MediaTypeNames.Application.ProblemJson));

        var details = publisher.Replies.Select(x => x.ToObjectFromJson<CoreEx.Http.Abstractions.ProblemDetails>()!).ToArray();
        details.Select(x => x.Status).Should().Equal(500, 404, 500);
        details[0].Title.Should().Be(new UnexpectedInternalException().Message);
        details[0].Detail.Should().BeNull();
        details[1].ErrorCode.Should().Be("pending-reservation-not-found");
    }

    [Test]
    public async Task ReplyBehavior_NonErrorExtendedExceptionDoesNotExposeErrorCode()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher));
        var request = EventData.CreateCommand("products", "product", "reserve");
        request.ReplyTo = "orders";

        var uiex = new UnexpectedInternalException("Sensitive diagnostic.", new ValidationException("Inner known error."));
        var args = new EventSubscriberArgs();
        await subscriber.InvokeReceiveAsync(request, args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.DeadLettered, Classification = ErrorHandling.DeadLetter, Error = new EventSubscriberDeadLetterException("Failed.", uiex) });

        publisher.Replies.Should().ContainSingle().Which.ReplyErrorCode.Should().Be("CommandFailed");
    }

    [Test]
    public void ReplyBehavior_DefaultFailureDetailsFormatter_SuppressesNonErrorExtendedException()
    {
        var uiex = new UnexpectedInternalException("Sensitive diagnostic.") { Detail = "Sensitive detail." };
        var details = EventReplyOptions.DefaultFailureDetailsFormatter(new EventSubscriberHandledException(ErrorHandling.DeadLetter, innerException: uiex));

        details.Title.Should().Be(new UnexpectedInternalException().Message);
        details.Detail.Should().BeNull();
        details.Status.Should().Be(500);
        details.ErrorCode.Should().BeNull();
    }

    [Test]
    public async Task ReplyBehavior_FailureIncludesValidationErrorsAndRoundTrips()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher));
        var request = EventData.CreateCommand("products", "product", "reserve");
        request.ReplyTo = "orders";

        var vex = new ValidationException([CoreEx.Entities.MessageItem.CreateErrorMessage("name", "Name is required."), CoreEx.Entities.MessageItem.CreateErrorMessage("quantity", "Quantity must be positive."), CoreEx.Entities.MessageItem.CreateErrorMessage("name", "Name is too short.")]);
        var args = new EventSubscriberArgs();
        await subscriber.InvokeReceiveAsync(request, args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed, Classification = ErrorHandling.CompleteAsError, Error = new EventSubscriberHandledException(ErrorHandling.CompleteAsError, innerException: vex) });

        var formatter = new EventFormatter();
        var reply = publisher.Replies.Should().ContainSingle().Subject;
        reply.Source = new Uri("urn:test");
        var restored = formatter.ConvertFromCloudEvent(formatter.ConvertToCloudEvent(reply));

        restored.Data!.MediaType.Should().Be(MediaTypeNames.Application.ProblemJson);
        var details = restored.ToObjectFromJson<CoreEx.Http.Abstractions.ProblemDetails>()!;
        details.Status.Should().Be(400);
        details.ErrorType.Should().Be(vex.ErrorType);
        details.ErrorCode.Should().Be(vex.ErrorCode);
        details.Title.Should().Be(vex.Message);

        var errors = (JsonElement)details.Extensions![CoreEx.Http.Abstractions.ProblemDetails.ErrorsKey]!;
        errors.Deserialize<Dictionary<string, string[]>>().Should().BeEquivalentTo(new Dictionary<string, string[]>
        {
            ["name"] = ["Name is required.", "Name is too short."],
            ["quantity"] = ["Quantity must be positive."]
        });
    }

    [Test]
    public async Task ReplyBehavior_FailureDetailsFormatterCanOmitData()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher, new EventReplyOptions { FailureDetailsFormatter = _ => null }));
        var request = EventData.CreateCommand("products", "product", "reserve");
        request.ReplyTo = "orders";

        var args = new EventSubscriberArgs();
        await subscriber.InvokeReceiveAsync(request, args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.DeadLettered, Classification = ErrorHandling.DeadLetter });

        var reply = publisher.Replies.Should().ContainSingle().Subject;
        reply.ReplyOutcome.Should().Be(EventReplyOutcome.Failed);
        reply.Data.Should().BeNull();
    }

    [Test]
    public async Task ReplyBehavior_IgnoresEventsRepliesNativeMessagesAndCommandsWithoutReplyTo()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher));

        foreach (var message in new[] { new EventData { MessageType = MessageType.Event, ReplyTo = "orders" }, new EventData { MessageType = MessageType.ReplyTo, ReplyTo = "orders" }, EventData.CreateCommand("products", "product", "reserve") })
        {
            var args = new EventSubscriberArgs();
            await subscriber.InvokeReceiveAsync(message, args);
            await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });
        }

        var nativeArgs = new EventSubscriberArgs();
        await subscriber.InvokeNativeAsync(nativeArgs, _ => Result.SuccessTask);
        await subscriber.NotifyDispositionAsync(nativeArgs, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        publisher.Replies.Should().BeEmpty();
    }

    [Test]
    public async Task NoParticipation_DoesNotNotify()
    {
        var log = new List<string>();
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors.Add(new LoggingBehavior("a", log));

        await subscriber.NotifyDispositionAsync(new EventSubscriberArgs(), new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });

        log.Should().BeEmpty();
    }

    [Test]
    public async Task Native_IsRepresentedWithoutEvent()
    {
        EventSubscriberArgs? observed = null;
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors.Add(new LoggingBehavior("a", [], (next, ct) => next(ct), observe: a => observed = a));
        var args = new EventSubscriberArgs();

        var result = await subscriber.InvokeNativeAsync(args, _ => Result.SuccessTask);

        result.IsSuccess.Should().BeTrue();
        observed.Should().BeSameAs(args);
        args.IsNative.Should().BeTrue();
        args.Event.Should().BeNull();
        args.Owner.Should().BeSameAs(subscriber);
    }

    [Test]
    public async Task TrackedMetadata_DoesNotChangeGenericBehaviorPipeline()
    {
        var calls = 0;
        var subscriber = new TestSubscriber((_, _, _) => { calls++; return Result.SuccessTask; });
        var @event = new EventData { OperationId = Guid.NewGuid().ToString("D"), OperationName = "submit" };

        (await subscriber.InvokeReceiveAsync(@event, new EventSubscriberArgs())).IsSuccess.Should().BeTrue();
        subscriber.Behaviors.Add(new LoggingBehavior("ordinary", []));
        (await subscriber.InvokeReceiveAsync(@event, new EventSubscriberArgs())).IsSuccess.Should().BeTrue();
        calls.Should().Be(2);
    }

    [Test]
    public async Task TypeRegistration_IsResolvedFromExecutionContextServiceProvider()
    {
        var log = new List<string>();
        using var services = new ServiceCollection().AddSingleton(log).AddScoped<ResolvedBehavior>().BuildServiceProvider();
        using var ec = new CoreEx.ExecutionContext { ServiceProvider = services };
        CoreEx.ExecutionContext.SetCurrent(ec);
        var subscriber = new TestSubscriber((_, _, _) => Result.SuccessTask);
        subscriber.Behaviors.Add<ResolvedBehavior>();

        var result = await subscriber.InvokeReceiveAsync(new EventData(), new EventSubscriberArgs());

        result.IsSuccess.Should().BeTrue();
        log.Should().Equal("resolved");
    }

    [Test]
    public async Task TypeRegistration_WithoutServiceProvider_IsClassifiedAsNone()
    {
        var calls = 0;
        var subscriber = new TestSubscriber((_, _, _) => { calls++; return Result.SuccessTask; });
        subscriber.Behaviors.Add<ResolvedBehavior>();

        var result = await subscriber.InvokeReceiveAsync(new EventData(), new EventSubscriberArgs());

        calls.Should().Be(0);
        result.Error.Should().BeOfType<EventSubscriberUnhandledException>().Which.InnerException.Should().BeOfType<InvalidOperationException>();
    }

    [Test]
    public async Task Unmatched_InvokesOnlyOptedInBehaviorsWithDecodedEvent()
    {
        var log = new List<string>();
        var calls = 0;
        var subscriber = new FilteredTestSubscriber(() => calls++);
        subscriber.Behaviors.Add(new LoggingBehavior("in", log) { IncludeUnmatched = true }).Add(new LoggingBehavior("out", log));
        var args = new EventSubscriberArgs();

        var result = await subscriber.InvokeReceiveAsync(CreateCloudEvent(new EventData { Id = "id", Title = "test.other.v1" }), args);

        result.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
        calls.Should().Be(0);
        args.IsUnmatched.Should().BeTrue();
        args.Event.Should().NotBeNull();
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.DeadLettered, Classification = ErrorHandling.DeadLetter });
        log.Should().Equal("in:before", "in:after", "in:DeadLettered");
    }

    [Test]
    public async Task Unmatched_WithoutOptedInBehaviors_IsNotDecodedOrInvoked()
    {
        var log = new List<string>();
        var subscriber = new FilteredTestSubscriber(() => { });
        subscriber.Behaviors.Add(new LoggingBehavior("out", log));
        var args = new EventSubscriberArgs();

        var result = await subscriber.InvokeReceiveAsync(CreateCloudEvent(new EventData { Id = "id", Title = "test.other.v1" }), args);

        result.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
        args.IsUnmatched.Should().BeFalse();
        args.Event.Should().BeNull();
        log.Should().BeEmpty();
    }

    [Test]
    public async Task InvalidFormatterMetadata_IsClassifiedAsInvalidData()
    {
        var calls = 0;
        var subscriber = new FilteredTestSubscriber(() => calls++) { InvalidDataHandling = ErrorHandling.DeadLetter };
        var cloudEvent = CreateCloudEvent(new EventData { Id = "id", Title = "test.matched.v1" });
        cloudEvent.SetAttributeFromString("messagetype", "unknown");
        var args = new EventSubscriberArgs();

        var result = await subscriber.InvokeReceiveAsync(cloudEvent, args);

        result.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
        args.ResultingErrorHandling.Should().Be(ErrorHandling.DeadLetter);
        calls.Should().Be(0);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ReplyBehavior_UnmatchedCommand_RepliesNotSubscribedWhereIncluded(bool includeUnmatched)
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new FilteredTestSubscriber(() => { }) { UnmatchedCloudEventHandling = ErrorHandling.CompleteAsSilent };
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher) { IncludeUnmatched = includeUnmatched });
        var request = EventData.CreateCommand("products", "product", "reserve");
        request.ReplyTo = "orders";
        var args = new EventSubscriberArgs();

        await subscriber.InvokeReceiveAsync(CreateCloudEvent(request), args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed, Classification = ErrorHandling.CompleteAsSilent });

        if (!includeUnmatched)
        {
            publisher.Replies.Should().BeEmpty();
            return;
        }

        var reply = publisher.Replies.Should().ContainSingle().Subject;
        reply.ReplyOutcome.Should().Be(EventReplyOutcome.Failed);
        reply.ReplyErrorCode.Should().Be(ReplyToSubscriberBehavior.NotSubscribedErrorCode);
        reply.ToObjectFromJson<CoreEx.Http.Abstractions.ProblemDetails>()!.ErrorCode.Should().Be(ReplyToSubscriberBehavior.NotSubscribedErrorCode);
    }

    [Test]
    public async Task DeferReply_SuppressesSuccessReplyAndPersistedContextCreatesMatchingReply()
    {
        var publisher = new RecordingReplyPublisher();
        var options = new EventReplyOptions { TitleFormatter = (c, o) => $"{c.RequestTitle}.reply.{o.ToString().ToLowerInvariant()}" };
        EventReplyContext? deferred = null;
        var subscriber = new TestSubscriber((_, args, _) =>
        {
            deferred = args.DeferReply()?.WithAttribute("allocationid", "a-1");
            return Result.SuccessTask;
        });
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher, options));
        var request = EventData.CreateCommand("products", "allocation", "allocate").WithKey("order-1");
        request.Title = "contoso.products.allocation.allocate.v1";
        request.ReplyTo = "orders";
        request.ReplyPartitionKey = "order-partition";
        request.CorrelationId = "workflow-1";
        request.TenantId = "tenant-a";
        request.SetAttribute("orderversion", "3");
        var args = new EventSubscriberArgs();

        (await subscriber.InvokeReceiveAsync(request, args)).IsSuccess.Should().BeTrue();
        args.IsReplyDeferred.Should().BeTrue();
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed });
        publisher.Replies.Should().BeEmpty();

        var json = JsonSerializer.Serialize(deferred);
        using (var document = JsonDocument.Parse(json))
        {
            document.RootElement.GetProperty("replyTo").GetString().Should().Be("orders");
            document.RootElement.GetProperty("requestId").GetString().Should().Be(request.Id);
            document.RootElement.GetProperty("attributes").EnumerateObject().Select(x => x.Name).Should().Equal("allocationid");
        }

        using var ec = new CoreEx.ExecutionContext { TenantId = "other-tenant", CorrelationId = "other-workflow" };
        CoreEx.ExecutionContext.SetCurrent(ec);
        var reply = EventData.CreateReply(JsonSerializer.Deserialize<EventReplyContext>(json)!, options).WithValue(new { allocated = true });

        reply.MessageType.Should().Be(MessageType.ReplyTo);
        reply.DomainName.Should().Be("orders");
        reply.Entity.Should().Be("Reply");
        reply.Action.Should().Be("Succeeded");
        reply.Title.Should().Be("contoso.products.allocation.allocate.v1.reply.succeeded");
        reply.Key.Should().Be("order-1");
        reply.CausationId.Should().Be(request.Id);
        reply.CorrelationId.Should().Be("workflow-1");
        reply.TenantId.Should().Be("tenant-a");
        reply.PartitionKey.Should().Be("order-partition");
        reply.ReplyOutcome.Should().Be(EventReplyOutcome.Succeeded);
        reply.Attributes.Keys.Should().BeEquivalentTo("allocationid", EventReplyExtensions.OutcomeAttributeName);
        reply.Attributes["allocationid"].Should().Be("a-1");
    }

    [Test]
    public async Task DeferReply_TerminalFailureStillSendsAutomaticFailureReply()
    {
        var publisher = new RecordingReplyPublisher();
        var subscriber = new TestSubscriber((_, args, _) =>
        {
            args.DeferReply();
            return Task.FromResult<Result>(new BusinessException("Allocation rejected.") { ErrorCode = "AllocationRejected" });
        });
        subscriber.Behaviors.Add(new ReplyToSubscriberBehavior(publisher));
        var request = EventData.CreateCommand("products", "allocation", "allocate");
        request.ReplyTo = "orders";
        var args = new EventSubscriberArgs();

        var result = await subscriber.InvokeReceiveAsync(request, args);
        await subscriber.NotifyDispositionAsync(args, new SubscriberDisposition { Settlement = SubscriberSettlement.Completed, Classification = ErrorHandling.CompleteAsError, Error = result.Error });

        var reply = publisher.Replies.Should().ContainSingle().Subject;
        reply.ReplyOutcome.Should().Be(EventReplyOutcome.Failed);
        reply.ReplyErrorCode.Should().Be("AllocationRejected");
    }

    [Test]
    public async Task DeferReply_ReturnsNullWhereNoReplyRequested()
    {
        EventReplyContext? deferred = new() { ReplyTo = "unset" };
        var subscriber = new TestSubscriber((_, args, _) => { deferred = args.DeferReply(); return Result.SuccessTask; });
        var args = new EventSubscriberArgs();

        await subscriber.InvokeReceiveAsync(EventData.CreateCommand("products", "allocation", "allocate"), args);

        deferred.Should().BeNull();
        args.IsReplyDeferred.Should().BeFalse();
    }

    [Test]
    public async Task DeferReply_RejectsInvalidReplyDestinationUpFront()
    {
        using var services = new ServiceCollection().AddNamedDestinationProvider("contoso", p => p.AllowedReplyToDomains = new HashSet<string> { "orders" }).BuildServiceProvider();
        using var ec = new CoreEx.ExecutionContext { ServiceProvider = services };
        CoreEx.ExecutionContext.SetCurrent(ec);
        Exception? error = null;
        var subscriber = new TestSubscriber((_, args, _) =>
        {
            try { args.DeferReply(); } catch (Exception ex) { error = ex; }
            return Result.SuccessTask;
        });
        var request = EventData.CreateCommand("products", "allocation", "allocate");
        request.ReplyTo = "shopping";
        var args = new EventSubscriberArgs();

        await subscriber.InvokeReceiveAsync(request, args);

        error.Should().BeOfType<EventSubscriberDeadLetterException>();
        args.IsReplyDeferred.Should().BeFalse();
    }

    [TestCase("Upper")]
    [TestCase("with-dash")]
    [TestCase("replyoutcome")]
    [TestCase("tenantid")]
    [TestCase("id")]
    [TestCase("dataref")]
    [TestCase("coreexanything")]
    [TestCase("operationid")]
    [TestCase("operationname")]
    [TestCase("operationstartby")]
    public void ReplyContext_RejectsInvalidOrReservedAttributeNames(string name)
    {
        var context = new EventReplyContext { ReplyTo = "orders" };

        ((Action)(() => context.WithAttribute(name, "value"))).Should().Throw<ArgumentException>();
        ((Action)(() => JsonSerializer.Deserialize<EventReplyContext>("{\"replyTo\":\"orders\",\"attributes\":{\"" + name + "\":\"value\"}}"))).Should().Throw<ArgumentException>();
    }

    [Test]
    public void CreateFailedReply_UsesExplicitProblemDetailsOrDefaultErrorCode()
    {
        var context = new EventReplyContext { ReplyTo = "orders", RequestTitle = "contoso.products.allocation.allocate.v1" };

        var rejected = EventData.CreateFailedReply(context, new CoreEx.Http.Abstractions.ProblemDetails { Title = "Out of stock.", ErrorCode = "OutOfStock" });
        rejected.Title.Should().Be("contoso.products.allocation.allocate.v1.reply.failed");
        rejected.ReplyErrorCode.Should().Be("OutOfStock");
        rejected.Data!.MediaType.Should().Be(MediaTypeNames.Application.ProblemJson);
        rejected.ToObjectFromJson<CoreEx.Http.Abstractions.ProblemDetails>()!.Title.Should().Be("Out of stock.");

        var unknown = EventData.CreateFailedReply(context, new InvalidOperationException("Sensitive."));
        unknown.ReplyErrorCode.Should().Be(EventReplyExtensions.FailedErrorCode);
        unknown.ToObjectFromJson<CoreEx.Http.Abstractions.ProblemDetails>()!.Title.Should().Be(new UnexpectedInternalException().Message);
        new EventReplyContext { ReplyTo = "orders" }.Attributes.Should().BeNull();
    }

    private static CloudEvent CreateCloudEvent(EventData @event)
    {
        @event.Source ??= new Uri("urn:test");
        return new EventFormatter().ConvertToCloudEvent(@event);
    }

    [Test]
    public void MessageUniqueKey_IsSetOnce()
    {
        var args = new EventSubscriberArgs { MessageUniqueKey = "first" };

        var act = () => args.MessageUniqueKey = "second";

        act.Should().Throw<InvalidOperationException>();
        args.MessageUniqueKey.Should().Be("first");
    }

    private sealed class TestSubscriber(Func<EventData, EventSubscriberArgs, CancellationToken, Task<Result>> onReceive) : EventSubscriberBase(new EventFormatter(), NullLogger<EventSubscriberBase>.Instance)
    {
        public Task<Result> InvokeReceiveAsync(EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken = default) => ReceiveAsync(@event, args, cancellationToken);

        public Task<Result> InvokeNativeAsync(EventSubscriberArgs args, Func<CancellationToken, Task<Result>> receive) => InvokeBehaviorsAsync(args, null, true, receive, default);

        protected override Task<Result> OnReceiveAsync(EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken) => onReceive(@event, args, cancellationToken);
    }

    [Subscribe("test.matched.v1")]
    private sealed class FilteredTestSubscriber(Action onReceive) : EventSubscriberBase(new EventFormatter(), NullLogger<EventSubscriberBase>.Instance)
    {
        public Task<Result> InvokeReceiveAsync(CloudEvent cloudEvent, EventSubscriberArgs args) => ReceiveAsync(cloudEvent, args);

        protected override Task<Result> OnReceiveAsync(EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken)
        {
            onReceive();
            return Result.SuccessTask;
        }
    }

    private sealed class LoggingBehavior(string name, List<string> log, Func<SubscriberBehaviorDelegate, CancellationToken, Task<Result>>? invoke = null, List<int>? attempts = null, Action<EventSubscriberArgs>? observe = null) : ISubscriberBehavior
    {
        public bool ThrowOnDisposition { get; init; }

        public bool IncludeUnmatched { get; init; }

        public async Task<Result> InvokeAsync(EventSubscriberArgs args, SubscriberBehaviorDelegate next, CancellationToken cancellationToken)
        {
            attempts?.Add(args.AttemptCount);
            observe?.Invoke(args);
            log.Add($"{name}:before");
            try
            {
                return await (invoke ?? ((n, ct) => n(ct)))(next, cancellationToken);
            }
            finally
            {
                log.Add($"{name}:after");
            }
        }

        public Task OnDispositionAsync(EventSubscriberArgs args, SubscriberDisposition disposition, CancellationToken cancellationToken)
        {
            log.Add($"{name}:{disposition.Settlement}");
            return ThrowOnDisposition ? throw new InvalidOperationException("Callback failed.") : Task.CompletedTask;
        }
    }

    private sealed class ResolvedBehavior(List<string> log) : ISubscriberBehavior
    {
        public Task<Result> InvokeAsync(EventSubscriberArgs args, SubscriberBehaviorDelegate next, CancellationToken cancellationToken)
        {
            log.Add("resolved");
            return next(cancellationToken);
        }
    }

    private sealed class RecordingReplyPublisher : IEventReplyPublisher
    {
        public List<EventData> Replies { get; } = [];

        public Task PublishAsync(EventData reply, CancellationToken cancellationToken = default)
        {
            Replies.Add(reply);
            return Task.CompletedTask;
        }
    }

    private sealed class DuplicateInbox : IEventSubscriberInbox
    {
        public Task<bool> InboxCheckAsync(EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class InboxSubscribed(Action onReceive) : SubscribedBase
    {
        protected override Task<Result> OnReceiveAsync(EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken = default)
        {
            onReceive();
            return Task.FromResult(Result.Success);
        }
    }

    private sealed class FailingReplyPublisher(Exception error) : IEventReplyPublisher
    {
        public Task PublishAsync(EventData reply, CancellationToken cancellationToken = default) => Task.FromException(error);
    }
}
