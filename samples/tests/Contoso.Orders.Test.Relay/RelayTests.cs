namespace Contoso.Orders.Test.Relay;

public class RelayTests : WithApiTester<Contoso.Orders.Relay.Program>
{
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        await Test.MigrateSqlServerDataAsync<TestData>(DbMigration.ConfigureMigrationArgs).ConfigureAwait(false);
        await Test.ResetAzureServiceBusAsync(Common.ServiceBus.GetQueues(), Common.ServiceBus.GetTopicsAndSubscriptions()).ConfigureAwait(false);
    }

    [Test]
    public void Outbox_Relay_Submitted()
    {
        // Arrange the 'submitted' event (to the shared topic) and the self-addressed 'process' command (to the per-domain command queue); as enqueued by the order submit.
        var ce1 = Test.CreateCloudEventFrom(new EventData().WithTitle("contoso.orders.order.submitted.v1").WithKey("ORD-2001").WithValue(new { id = "ORD-2001", statusCode = "S" }));
        var ce2 = Test.CreateCloudEventFrom(new EventData().WithTitle("contoso.orders.order.process").WithKey("ORD-2001"));

        Test.ScopedType<ExecutionContext>(test =>
        {
            test.Run(async _ =>
            {
                var pub = ActivatorUtilities.GetServiceOrCreateInstance<OrdersOutboxPublisher>(test.Services);
                pub.Add("contoso", ce1);
                pub.Add(Common.ServiceBus.CommandQueue, ce2);
                await pub.PublishAsync();

                // Poll (rather than sleep a fixed time) as the hosted-service relay latency varies.
                var events = new List<Azure.Messaging.ServiceBus.ServiceBusReceivedMessage>();
                var commands = new List<Azure.Messaging.ServiceBus.ServiceBusReceivedMessage>();
                for (int i = 0; i < 30 && (events.Count < 1 || commands.Count < 1); i++)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1));
                    events.AddRange(await Test.GetAndClearAzureServiceBusAsync(ServiceBusSessionReceiverOptions.CreateForTopicSubscription("contoso", "shopping")));
                    commands.AddRange(await Test.GetAndClearAzureServiceBusAsync(ServiceBusSessionReceiverOptions.CreateForQueue(Common.ServiceBus.CommandQueue)));
                }

                ObjectComparer.AssertJson(ce1.EncodeToJsonElement().ToString(), events.Should().ContainSingle(x => x.MessageId == ce1.Id).Subject.Body.ToString());
                ObjectComparer.AssertJson(ce2.EncodeToJsonElement().ToString(), commands.Should().ContainSingle(x => x.MessageId == ce2.Id).Subject.Body.ToString());
            }).AssertSuccess();
        });
    }

    [TestCase("/health/live")]
    [TestCase("/health/ready")]
    public void Health(string path) => Test.Http()
        .Run(HttpMethod.Get, path)
        .Response.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable);
}
