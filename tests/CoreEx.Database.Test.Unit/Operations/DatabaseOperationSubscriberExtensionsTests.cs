namespace CoreEx.Database.Test.Unit.Operations;

[TestFixture]
public class DatabaseOperationSubscriberExtensionsTests
{
    [Test]
    public void OperationExtensionMethods_RequireAnActiveClaim()
    {
        var args = new CoreEx.Events.Subscribing.EventSubscriberArgs();
        CoreEx.Database.Operations.DatabaseOperationSubscriberExtensions.get_IsTrackedOperation(args).Should().BeFalse();

        Action setLink = () => CoreEx.Database.Operations.DatabaseOperationSubscriberExtensions.SetOperationResultLocation(args, new Uri("/result", UriKind.Relative));
        Action setData = () => CoreEx.Database.Operations.DatabaseOperationSubscriberExtensions.SetOperationResultData(args, new { value = 42 });
        Action setProgress = () => _ = CoreEx.Database.Operations.DatabaseOperationSubscriberExtensions.SetOperationProgressAsync(args, "working");

        setLink.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("EnsureTrackedOperation");
        setData.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("EnsureTrackedOperation");
        setProgress.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("EnsureTrackedOperation");
    }

    [Test]
    public async Task EnsureTrackedOperation_RequiresMetadataAndAnActiveOperation()
    {
        var subscriber = new TestSubscriber();
        var untrackedArgs = new CoreEx.Events.Subscribing.EventSubscriberArgs();

        var untracked = await subscriber.Receive(new CoreEx.Events.EventData(), untrackedArgs).ConfigureAwait(false);
        untracked.Error.Should().BeOfType<CoreEx.Events.Subscribing.Exceptions.EventSubscriberDeadLetterException>();

        var trackedArgs = new CoreEx.Events.Subscribing.EventSubscriberArgs();
        var tracked = await subscriber.Receive(new CoreEx.Events.EventData { OperationId = Guid.NewGuid().ToString("D"), OperationName = "submit" }, trackedArgs).ConfigureAwait(false);
        tracked.Error.Should().BeOfType<CoreEx.Events.Subscribing.Exceptions.EventSubscriberRedeliveryException>()
            .Which.Message.Should().Contain("DatabaseOperationSubscriberBehavior");
    }

    /// <summary>
    /// Provides a subscriber test double that exposes the protected receive operation.
    /// </summary>
    private sealed class TestSubscriber : CoreEx.Events.Subscribing.EventSubscriberBase
    {
        /// <summary>
        /// Initializes a test subscriber.
        /// </summary>
        public TestSubscriber() : base(new CoreEx.Events.EventFormatter(), Microsoft.Extensions.Logging.Abstractions.NullLogger<CoreEx.Events.Subscribing.EventSubscriberBase>.Instance) { }

        /// <summary>
        /// Receives an event using the public subscriber pipeline.
        /// </summary>
        public Task<CoreEx.Results.Result> Receive(CoreEx.Events.EventData @event, CoreEx.Events.Subscribing.EventSubscriberArgs args)
            => ReceiveAsync(@event, args);

        /// <inheritdoc/>
        protected override Task<CoreEx.Results.Result> OnReceiveAsync(CoreEx.Events.EventData @event, CoreEx.Events.Subscribing.EventSubscriberArgs args, CancellationToken cancellationToken)
        {
            CoreEx.Database.Operations.DatabaseOperationSubscriberExtensions.EnsureTrackedOperation(args);
            return CoreEx.Results.Result.SuccessTask;
        }
    }
}
