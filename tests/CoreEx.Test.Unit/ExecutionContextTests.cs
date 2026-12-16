using CoreEx.Entities;
using CoreEx.Localization;
using CoreEx.Security;
using Microsoft.Extensions.DependencyInjection;
using System.Globalization;

namespace CoreEx.Test.Unit;

[TestFixture]
public class ExecutionContextTests
{
    [TearDown]
    public void TearDown()
    {
        ExecutionContext.Reset();
        ExecutionContext.Create = () => new ExecutionContext();
    }

    [Test]
    public void BeginCurrent_ReplacesWithoutDisposingAndRestoresPrevious()
    {
        var sp = new TestServiceProvider();
        var parent = new ExecutionContext { ServiceProvider = sp };
        ExecutionContext.SetCurrent(parent);
        var child = new ExecutionContext { ServiceProvider = sp };

        using (ExecutionContext.BeginCurrent(child))
        {
            ExecutionContext.Current.Should().BeSameAs(child);
            using (ExecutionContext.BeginCurrent(child))
                ExecutionContext.Current.Should().BeSameAs(child);

            ExecutionContext.Current.Should().BeSameAs(child);
        }

        ExecutionContext.Current.Should().BeSameAs(parent);
        parent.ServiceProvider.Should().BeSameAs(sp);
        child.ServiceProvider.Should().BeSameAs(sp);
    }

    [Test]
    public void BeginCurrent_RestoresPreviousAfterContextDisposesAndNotDisposedPrevious()
    {
        ExecutionContext.HasCurrent.Should().BeFalse();
        var child = new ExecutionContext();
        using (ExecutionContext.BeginCurrent(child))
            child.Dispose();

        ExecutionContext.HasCurrent.Should().BeFalse();

        var parent = new ExecutionContext();
        ExecutionContext.SetCurrent(parent);
        var scope = ExecutionContext.BeginCurrent(new ExecutionContext());
        parent.Dispose();
        scope.Dispose();
        ExecutionContext.HasCurrent.Should().BeFalse();
    }

    [Test]
    public void ServiceProvider_GetSet()
    {
        var ec = new ExecutionContext();
        var sp = new TestServiceProvider();
        ec.ServiceProvider = sp;
        ec.ServiceProvider.Should().BeSameAs(sp);
    }

    [Test]
    public void UserName_GetSet()
    {
        var ec = new ExecutionContext
        {
            User = new AuthenticationUser { Type = AuthenticationType.AccountUser, UserName = "user1" }
        };
        ec.User.Should().NotBeNull();
        ec.User.UserName.Should().Be("user1");
        ec.User.Type.Should().Be(AuthenticationType.AccountUser);
    }

    [Test]
    public void TenantId_GetSet()
    {
        var ec = new ExecutionContext
        {
            TenantId = "tenant1"
        };
        ec.TenantId.Should().Be("tenant1");
    }

    [Test]
    public void Timestamp_DefaultAndSet()
    {
        var ec = new ExecutionContext();
        var now = DateTimeOffset.UtcNow;
        ec.Timestamp.Should().BeOnOrAfter(now.AddSeconds(-1));
        var dt = new DateTimeOffset(2020, 1, 2, 3, 4, 5, TimeSpan.Zero);
        ec.Timestamp = dt;
        ec.Timestamp.Should().Be(dt);
    }

    [Test]
    public void UICulture_GetSet()
    {
        var ec = new ExecutionContext();
        var culture = new CultureInfo("fr-FR");
        ec.UICulture = culture;
        ec.UICulture.Should().Be(culture);
    }

    [Test]
    public void AddWarningMessage_AddsMessage()
    {
        var ec = new ExecutionContext();
        ec.AddWarningMessage(new LText("warn"));
        ec.Messages.Should().NotBeNull();
        ec.Messages!.Count.Should().Be(1);
        ec.Messages[0].Type.Should().Be(MessageType.Warning);
        ec.Messages[0].Text.Should().Be(new LText("warn"));
    }

    [Test]
    public void AddInfoMessage_AddsMessage()
    {
        var ec = new ExecutionContext();
        ec.AddInfoMessage(new LText("info"));
        ec.Messages.Should().NotBeNull();
        ec.Messages!.Count.Should().Be(1);
        ec.Messages[0].Type.Should().Be(MessageType.Info);
        ec.Messages[0].Text.Should().Be(new LText("info"));
    }

    [Test]
    public void Attributes_IsLazilyCreatedAndWorks()
    {
        var ec = new ExecutionContext();
        ec.Attributes.Should().NotBeNull();
        ec.Attributes["foo"] = 123;
        ec.Attributes["foo"].Should().Be(123);
    }

    [Test]
    public void IsACopy_FalseByDefault_TrueWhenCopied()
    {
        var ec = new ExecutionContext();
        ec.IsACopy.Should().BeFalse();
        var copy = ec.CreateCopy();
        copy.IsACopy.Should().BeTrue();
    }

    [Test]
    public void CreateCopy_CopiesPropertiesAndSharesMessagesAndAttributes()
    {
        var ec = new ExecutionContext
        {
            User = new AuthenticationUser { Type = AuthenticationType.AccountUser, UserName = "user" },
            TenantId = "tenant",
            UICulture = new CultureInfo("en-US"),
            OperationType = OperationType.Update,
            IncludeRelatedText = true
        };
        ec.AddInfoMessage(new LText("msg"));
        ec.Attributes["k"] = "v";
        var copy = ec.CreateCopy();
        copy.User.Should().NotBeNull();
        copy.User.UserName.Should().Be("user");
        copy.User.Type.Should().Be(AuthenticationType.AccountUser);
        copy.TenantId.Should().Be("tenant");
        copy.UICulture.Should().Be(new CultureInfo("en-US"));
        copy.OperationType.Should().Be(OperationType.Update);
        copy.IncludeRelatedText.Should().BeTrue();
        copy.Messages.Should().BeSameAs(ec.Messages);
        copy.Attributes.Should().NotBeNull();
        copy.Attributes["k"].Should().Be("v");
    }

    [Test]
    public void CreateCopy_ThrowsIfCreateIsNull()
    {
        ExecutionContext.Create = null;
        var ec = new ExecutionContext();
        Action act = () => ec.CreateCopy();
        act.Should().Throw<InvalidOperationException>();
    }

    [Test]
    public void OperationType_Read()
    {
        var ec = new ExecutionContext { OperationType = OperationType.Get };
        ec.OperationType.IsRead.Should().BeTrue();
    }

    [Test]
    public void GetKeyedService_NonGeneric_ResolvesInterfaceRegisteredImplementation()
    {
        // The registered implementation type (FooImpl) intentionally differs from the requested service type (IFoo);
        // this is the common case (interface-based DI) that the buggy GetType()==type comparison failed to match.
        var sc = new ServiceCollection();
        sc.AddKeyedSingleton<IFoo, FooImpl>("key1");
        using var sp = sc.BuildServiceProvider();

        ExecutionContext.SetCurrent(new ExecutionContext { ServiceProvider = sp });

        var result = ExecutionContext.GetKeyedService(typeof(IFoo), "key1");

        result.Should().NotBeNull();
        result.Should().BeOfType<FooImpl>();
    }

    [Test]
    public void GetKeyedService_NonGeneric_NoCurrent_ReturnsNull()
        => ExecutionContext.GetKeyedService(typeof(IFoo), "key1").Should().BeNull();

    private interface IFoo { }

    private class FooImpl : IFoo { }

    private class TestServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}