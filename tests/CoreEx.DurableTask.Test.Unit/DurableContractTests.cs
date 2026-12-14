namespace CoreEx.DurableTask.Test.Unit;

[TestFixture]
public class DurableContractTests
{
    [Test]
    public void Context_Create_Captures_And_ApplyTo_Restores_ExecutionContext()
    {
        var source = new ExecutionContext { CorrelationId = "corr-1", TenantId = "tenant-1", User = new AuthenticationUser { Type = AuthenticationType.SystemUser, Id = "svc", UserName = "service" } };
        var reply = DurableInMemoryTests.CreateReplyContext("order-1", "req-1");

        var context = System.Text.Json.JsonSerializer.Deserialize<DurableContext>(System.Text.Json.JsonSerializer.Serialize(DurableContext.Create(source, reply)))!;
        var target = new ExecutionContext();
        context.ApplyTo(target);

        target.CorrelationId.Should().Be("corr-1");
        target.TenantId.Should().Be("tenant-1");
        target.User.Should().Be(source.User);
        context.Reply!.RequestId.Should().Be("req-1");
    }

    [Test]
    public void Context_TryCreateReply_Is_Null_Without_Reply_And_Uses_Context_Otherwise()
    {
        new DurableContext().TryCreateReply().Should().BeNull();
        new DurableContext().TryCreateFailedReply(new InvalidOperationException()).Should().BeNull();

        var reply = new DurableContext { CorrelationId = "ambient", Reply = DurableInMemoryTests.CreateReplyContext("order-1", "req-1") with { CorrelationId = "request" } }.TryCreateReply()!;
        reply.CausationId.Should().Be("req-1");
        reply.Key.Should().Be("order-1");
        reply.CorrelationId.Should().Be("request");
        reply.ReplyOutcome.Should().Be(EventReplyOutcome.Succeeded);
    }

    [Test]
    public void Reply_TryCreate_Maps_Failure_And_Rejects_Non_Replies()
    {
        DurableReply.TryCreate(EventData.CreateFailedReply(DurableInMemoryTests.CreateReplyContext("order-1", "req-1"), new ProblemDetails { Title = "Out of stock.", ErrorCode = "out-of-stock" }), out var failed).Should().BeTrue();
        failed!.IsSucceeded.Should().BeFalse();
        failed.CausationId.Should().Be("req-1");
        failed.ErrorCode.Should().Be("out-of-stock");
        failed.GetProblemDetails()!.ErrorCode.Should().Be("out-of-stock");

        DurableReply.TryCreate(new EventData { CausationId = "req-1" }, out var invalid).Should().BeFalse();
        invalid.Should().BeNull();
        DurableReply.GetWaitName("req-1").Should().Be("Reply:req-1");
    }
}
