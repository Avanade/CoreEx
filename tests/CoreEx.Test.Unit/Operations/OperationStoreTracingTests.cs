namespace CoreEx.Test.Unit.Operations;

/// <summary>
/// Verifies operation-store lifecycle tracing.
/// </summary>
public class OperationStoreTracingTests
{
    [Test]
    public async Task StoreOperation_EmitsOperationStoreActivity()
    {
        Activity? activity = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == InvokerNameAttribute.GetName<OperationStoreInvoker>(),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = started => activity = started
        };
        ActivitySource.AddActivityListener(listener);

        var store = new InMemoryOperationStore(NullLogger<InMemoryOperationStore>.Instance, new HostSettings { SolutionName = "Tests", DomainName = "Tests", EnvironmentName = "Test" });
        await store.CreateAsync("test-operation", CompositeKey.Create(Guid.NewGuid().ToString())).ConfigureAwait(false);

        activity.Should().NotBeNull();
        activity!.Source.Name.Should().Be(InvokerNameAttribute.GetName<OperationStoreInvoker>());
        activity.OperationName.Should().EndWith("->CreateAsync");
    }
}
