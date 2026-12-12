namespace CoreEx.Events.Test.Unit.Subscribing.Replies;

[TestFixture]
[NonParallelizable]
public class EventReplyPublisherTests
{
    [SetUp]
    public void SetUp() => CoreEx.ExecutionContext.Reset();

    [TearDown]
    public void TearDown() => CoreEx.ExecutionContext.Reset();

    [Test]
    public async Task PublishesThroughKeyedPublisherInInheritedContextWithReplyMetadataOverrides()
    {
        var published = new List<DestinationEvent>();
        CoreEx.ExecutionContext? replyContext = null;
        var services = new ServiceCollection().AddExecutionContext((IServiceProvider _) => new ReplyExecutionContext());
        services.AddKeyedScoped<IEventPublisher>("reply", (sp, _) =>
        {
            replyContext = sp.GetRequiredService<CoreEx.ExecutionContext>();
            return new CapturingPublisher(published);
        });
        services.AddEventReplyPublisher("reply");
        await using var provider = services.BuildServiceProvider();

        using var parent = new ReplyExecutionContext { ServiceProvider = provider, TenantId = "tenant-1", User = CoreEx.Security.AuthenticationUser.Anonymous, OperationType = OperationType.Update, AuditContext = "audit-1" };
        CoreEx.ExecutionContext.SetCurrent(parent);

        var reply = new EventData { DomainName = "orders", Title = "contoso.products.product.reserve.v1.reply.succeeded", MessageType = MessageType.ReplyTo, PartitionKey = "order-1", TenantId = "tenant-1", CorrelationId = "workflow-1" };
        await provider.GetRequiredService<IEventReplyPublisher>().PublishAsync(reply);

        published.Should().ContainSingle().Which.Destination.Should().Be("default-orders");
        replyContext.Should().NotBeNull().And.NotBeSameAs(parent);
        replyContext!.TenantId.Should().Be("tenant-1");
        replyContext.CorrelationId.Should().Be("workflow-1");
        replyContext.User.Should().BeSameAs(parent.User);
        replyContext.OperationType.Should().Be(OperationType.Update);
        replyContext.Should().BeOfType<ReplyExecutionContext>().Which.AuditContext.Should().Be("audit-1");
        CoreEx.ExecutionContext.Current.Should().BeSameAs(parent);
        parent.ServiceProvider.Should().BeSameAs(provider);
    }

    [Test]
    public async Task InvalidReplyCorrelationIsPreservedOnEnvelopeAndClearedFromChildContext()
    {
        var published = new List<DestinationEvent>();
        CoreEx.ExecutionContext? replyContext = null;
        var services = new ServiceCollection().AddExecutionContext();
        services.AddKeyedScoped<IEventPublisher>("reply", (sp, _) =>
        {
            replyContext = sp.GetRequiredService<CoreEx.ExecutionContext>();
            return new CapturingPublisher(published);
        });
        services.AddEventReplyPublisher("reply");
        await using var provider = services.BuildServiceProvider();

        using var parent = new CoreEx.ExecutionContext { ServiceProvider = provider, CorrelationId = "parent-workflow" };
        CoreEx.ExecutionContext.SetCurrent(parent);
        var reply = new EventData { DomainName = "orders", MessageType = MessageType.ReplyTo, PartitionKey = "order-1", CorrelationId = "invalid correlation" };

        await provider.GetRequiredService<IEventReplyPublisher>().PublishAsync(reply);

        replyContext!.CorrelationId.Should().BeNull();
        published.Should().ContainSingle().Which.Event.TryGetExtensionAttribute("correlationid", out string? correlationId).Should().BeTrue();
        correlationId.Should().Be("invalid correlation");
    }

    [Test]
    public void FirstRegistrationWins()
    {
        var services = new ServiceCollection().AddExecutionContext().AddEventReplyPublisher("first").AddEventReplyPublisher("second");
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IEventReplyPublisher>().Should().BeOfType<EventReplyPublisher>().Which.ServiceKey.Should().Be("first");
    }

    private sealed class CapturingPublisher(List<DestinationEvent> published) : EventPublisherBase(new NamedDestinationProvider
    {
        Destination = "default",
        AllowedReplyToDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "orders" }
    })
    {
        protected override Task OnPublishAsync(DestinationEvent[] events, CancellationToken cancellationToken = default)
        {
            published.AddRange(events);
            return Task.CompletedTask;
        }
    }

    private sealed class ReplyExecutionContext : CoreEx.ExecutionContext
    {
        public string? AuditContext { get; set; }

        public override void InheritFrom(CoreEx.ExecutionContext parent)
        {
            base.InheritFrom(parent);
            if (parent is ReplyExecutionContext replyContext)
                AuditContext = replyContext.AuditContext;
        }
    }
}
