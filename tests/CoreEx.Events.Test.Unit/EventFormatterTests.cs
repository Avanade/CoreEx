using CloudNative.CloudEvents;
using CloudNative.CloudEvents.Extensions;
using CoreEx.Hosting;
using CoreEx.Security;
using System.Globalization;

namespace CoreEx.Events.Test.Unit;

[TestFixture]
public class EventFormatterTests
{
    [Test]
    public void Property_GetSet_All()
    {
        var ef = new EventFormatter
        {
            TraceParentAttributeName = "tp",
            TraceStateAttributeName = "ts",
            TraceBaggageAttributeName = "tb",
            TenantIdAttributeName = "tid",
            DataSchemaVersionAttributeName = "dsv",
            AuthTypeAttributeName = "at",
            AuthIdAttributeName = "aid",
            ReplyToAttributeName = "rt",
            ReplyPartitionKeyAttributeName = "rpk",
            MessageTypeAttributeName = "mt",
            TitlePrefix = "prefix",
            SourceBaseUri = new Uri("https://base/"),
            DomainName = "dn"
        };

        ef.TraceParentAttributeName.Should().Be("tp");
        ef.TraceStateAttributeName.Should().Be("ts");
        ef.TraceBaggageAttributeName.Should().Be("tb");
        ef.TenantIdAttributeName.Should().Be("tid");
        ef.DataSchemaVersionAttributeName.Should().Be("dsv");
        ef.AuthTypeAttributeName.Should().Be("at");
        ef.AuthIdAttributeName.Should().Be("aid");
        ef.ReplyToAttributeName.Should().Be("rt");
        ef.ReplyPartitionKeyAttributeName.Should().Be("rpk");
        ef.MessageTypeAttributeName.Should().Be("mt");
        ef.TitlePrefix.Should().Be("prefix");
        ef.SourceBaseUri.Should().Be(new Uri("https://base/"));
        ef.DomainName.Should().Be("dn");
    }

    [Test]
    public void Format_TitleAndSource()
    {
        var ef = new EventFormatter { TitlePrefix = "pre", SourceBaseUri = new Uri("https://base/"), DomainName = "dom", PartitionKeyIsRequired = false };
        var ed = new EventData
        {
            DomainName = "dom",
            Entity = "ent",
            Action = "act",
            DataSchemaVersion = new Version(2, 3),
            TenantId = "tenant"
        };

        var result = ef.Format(ed);
        result.Title.Should().Be("pre.dom.ent.act.v2");
        result.Source.Should().Be(new Uri("https://base/tenant"));
    }

    [Test]
    public void Format_TitleAndSource_CasingIsCultureInvariant()
    {
        // Regression: Title/Source casing must be deterministic regardless of the current thread/request culture -
        // e.g. under tr-TR, "Invoice".ToLower() (culture-sensitive) produces "ınvoıce" (dotless ı), not "invoice".
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            var ef = new EventFormatter { SourceBaseUri = new Uri("https://base/"), PartitionKeyIsRequired = false };
            var ed = new EventData { DomainName = "dom", Entity = "Invoice", Action = "Created", TenantId = "Invoice" };

            var result = ef.Format(ed);
            result.Title.Should().Be("dom.invoice.created");
            result.Source.Should().Be(new Uri("https://base/invoice"));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Test]
    public void Format_Source_NoSourceBaseUri_WithTenantId_StaysNull()
    {
        // Regression: Uri.TryCreate(null, tenantId, out uri) succeeds by parsing tenantId as a relative URI, so
        // Source must not be derived from TenantId alone when SourceBaseUri is not configured.
        var ef = new EventFormatter { PartitionKeyIsRequired = false };
        var ed = new EventData { DomainName = "dom", Entity = "ent", Action = "act", TenantId = "tenant" };

        var result = ef.Format(ed);
        result.Source.Should().BeNull();
    }

    [Test]
    public void Format_Title_From_HostSettings()
    {
        var hs = new HostSettings { SolutionName = "Coreex.Test", DomainName = "Dom", EnvironmentName = "Env" };
        var ef = new EventFormatter(hs) { PartitionKeyIsRequired = false };
        var ed = new EventData
        {
            Entity = "Ent",
            Action = "Act",
            DataSchemaVersion = new Version(1, 0)
        };

        var result = ef.Format(ed);
        result.Title.Should().Be("coreex.test.dom.ent.act.v1");
        result.Source.Should().Be(new Uri("urn:coreex:test:dom"));
    }

    [Test]
    public void Format_Event_NoDomainName_DefaultsToFormatterDomain()
    {
        var ef = new EventFormatter { TitlePrefix = "pre", DomainName = "dom", PartitionKeyIsRequired = false };
        ef.Format(new EventData { Entity = "ent", Action = "act" }).Title.Should().Be("pre.dom.ent.act");
    }

    [Test]
    public void Format_Command_ExplicitDomainName_UsesTargetDomain()
    {
        var ef = new EventFormatter { TitlePrefix = "pre", DomainName = "self", PartitionKeyIsRequired = false };
        ef.Format(EventData.CreateCommand("target", "ent", "act")).Title.Should().Be("pre.target.ent.act");
    }

    [Test]
    public void ConvertToCloudEvent_Event_OmitsMessageTypeAndRoundTrips()
    {
        var ef = new EventFormatter { PartitionKeyIsRequired = false };
        var ce = ef.ConvertToCloudEvent(new EventData { Id = "id1", Title = "dom.ent.act", Source = new Uri("urn:src") });
        ce[ef.MessageTypeAttributeName].Should().BeNull();
        ef.ConvertFromCloudEvent(ce).MessageType.Should().Be(MessageType.Event);
    }

    [Test]
    public void Format_Command_NoDomainName_SelfAddressesUsingFormatterDomain()
    {
        var ef = new EventFormatter { TitlePrefix = "pre", DomainName = "self", PartitionKeyIsRequired = false };
        ef.Format(new EventData { MessageType = MessageType.Command, Entity = "ent", Action = "act" }).Title.Should().Be("pre.self.ent.act");
    }

    [Test]
    public void Format_Command_NoDomainNameAndNoFormatterDomain_ShouldThrowInvalidOperationException()
    {
        var ef = new EventFormatter { PartitionKeyIsRequired = false };
        Action act = () => ef.Format(new EventData { MessageType = MessageType.Command, Entity = "ent", Action = "act" });
        act.Should().Throw<InvalidOperationException>();
    }

    [Test]
    public void Format_Command_NoDomainNameWithExplicitTitle_ShouldNotThrow()
    {
        var ef = new EventFormatter { PartitionKeyIsRequired = false };
        ef.Format(new EventData { MessageType = MessageType.Command, Title = "explicit.title.here" }).Title.Should().Be("explicit.title.here");
    }

    [Test]
    public void Parse_Title_ExistingValues_ShouldNotBeOverwritten()
    {
        var ef = new EventFormatter();
        var ed = new EventData { Title = "dom.ent.act", DomainName = "existing" };
        var result = ef.Parse(ed);
        result.DomainName.Should().Be("existing");
        result.Entity.Should().Be("ent");
        result.Action.Should().Be("act");
    }

    [Test]
    public void Parse_Title_Full()
    {
        var ef = new EventFormatter { TitlePrefix = "pre" };
        var ed = new EventData { Title = "pre.dom.ent.act.v2" };
        var result = ef.Parse(ed);
        result.DomainName.Should().Be("dom");
        result.Entity.Should().Be("ent");
        result.Action.Should().Be("act");
        result.DataSchemaVersion.Should().Be(new Version(2, 0));
    }

    [Test]
    public void Parse_Title_Partial()
    {
        var ef = new EventFormatter();
        var ed = new EventData { Title = "dom.ent.act" };
        var result = ef.Parse(ed);
        result.DomainName.Should().Be("dom");
        result.Entity.Should().Be("ent");
        result.Action.Should().Be("act");
        result.DataSchemaVersion.Should().BeNull();
    }

    [Test]
    public void Parse_Title_PrefixWithoutDelimiter_ReturnsUnchanged()
    {
        // Regression: a title that merely starts with TitlePrefix (no '.' delimiter immediately after) must not be
        // treated as a prefix match; e.g. TitlePrefix "pre" must not match "prefixed.dom.ent.act".
        var ef = new EventFormatter { TitlePrefix = "pre" };
        var ed = new EventData { Title = "prefixed.dom.ent.act" };
        var result = ef.Parse(ed);
        result.DomainName.Should().BeNull();
        result.Entity.Should().BeNull();
        result.Action.Should().BeNull();
    }

    [Test]
    public void Convert_EventData_To_CloudEvent_AndBack()
    {
        var ef = new EventFormatter();
        var ed = new EventData
        {
            Id = "id1",
            Timestamp = DateTimeOffset.UtcNow,
            DomainName = "dom",
            Entity = "ent",
            Action = "act",
            Key = "k1",
            PartitionKey = "pk1",
            ReplyTo = "reply",
            ReplyPartitionKey = "reply-key",
            MessageType = MessageType.Command,
            UserType = AuthenticationType.AccountUser,
            UserId = "user1",
            TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
            TraceState = "ts",
            TraceBaggage = [new KeyValuePair<string, string?>("foo", "bar")],
            DataSchemaVersion = new Version(1, 0),
            DataSchema = new Uri("https://schema"),
            Data = new BinaryData("abc"),
            Title = "dom.ent.act.v1",
            Source = new Uri("https://src")
        };
        ed.SetAttribute("foo", "bar");
        ed.SetAttribute("_internal", "shouldnotcopy");

        var ce = ef.ConvertToCloudEvent(ed);
        ce.Id.Should().Be(ed.Id);
        ce.Type.Should().Be(ed.Title);
        ce.Source.Should().Be(ed.Source);
        ce.Subject.Should().Be(ed.Key);
        ce.Time.Should().Be(ed.Timestamp);
        ce.DataContentType.Should().Be(ed.Data!.MediaType);
        ce.DataSchema.Should().Be(ed.DataSchema);
        ce.Data.Should().Be(ed.Data);
        ce[ef.TenantIdAttributeName].Should().Be(ed.TenantId);
        ce.GetPartitionKey().Should().Be(ed.PartitionKey);
        ce[ef.ReplyToAttributeName].Should().Be(ed.ReplyTo);
        ce[ef.ReplyPartitionKeyAttributeName].Should().Be(ed.ReplyPartitionKey);
        ce[ef.MessageTypeAttributeName].Should().Be("command");
        ce[ef.AuthTypeAttributeName].Should().Be("user");
        ce[ef.AuthIdAttributeName].Should().Be(ed.UserId);
        ce[ef.TraceParentAttributeName].Should().Be(ed.TraceParent);
        ce[ef.TraceStateAttributeName].Should().Be(ed.TraceState);
        ce[ef.TraceBaggageAttributeName].Should().Be("foo=bar");
        ce[ef.DataSchemaVersionAttributeName].Should().Be(ed.DataSchemaVersion.ToString());
        ce["foo"].Should().Be("bar");
        ce["_internal"].Should().BeNull();

        // Convert back
        var ed2 = ef.ConvertFromCloudEvent(ce);
        ed2.Id.Should().Be(ed.Id);
        ed2.Timestamp.Should().Be(ed.Timestamp);
        ed2.DataSchema.Should().Be(ed.DataSchema);
        ed2.Key.Should().Be(ed.Key);
        ed2.PartitionKey.Should().Be(ed.PartitionKey);
        ed2.DataSchemaVersion.Should().Be(ed.DataSchemaVersion);
        ed2.TenantId.Should().Be(ed.TenantId);
        ed2.ReplyTo.Should().Be(ed.ReplyTo);
        ed2.ReplyPartitionKey.Should().Be(ed.ReplyPartitionKey);
        ed2.MessageType.Should().Be(ed.MessageType);
        ed2.UserType.Should().Be(ed.UserType);
        ed2.UserId.Should().Be(ed.UserId);
        ed2.TraceParent.Should().Be(ed.TraceParent);
        ed2.TraceState.Should().Be(ed.TraceState);
        ed2.TraceBaggage.Should().BeEquivalentTo(ed.TraceBaggage);
        ed2.Source.Should().Be(ed.Source);
        ed2.Title.Should().Be(ed.Title);
        ed2.Attributes.Should().ContainKey("foo");
        ed2.Attributes.Should().NotContainKey("_internal");
    }

    [Test]
    public void Convert_LegacyCloudEvent_WithoutMessageType_DefaultsToEvent()
    {
        var cloudEvent = new CloudEvent { Id = "legacy", Type = "products.product.updated", Source = new Uri("urn:products") };

        new EventFormatter().ConvertFromCloudEvent(cloudEvent).MessageType.Should().Be(MessageType.Event);
    }

    [Test]
    public void Convert_EventData_WithDataRef_ToCloudEvent_AndBack()
    {
        var dataRef = new Uri("https://storage.example/events/order-123.json");
        var ed = new EventData
        {
            DataSchema = new Uri("https://schema.example/orders"),
            DataSchemaVersion = new Version(2, 0)
        }.WithDataRef(dataRef, "application/json");
        var formatter = new EventFormatter();

        var cloudEvent = formatter.ConvertToCloudEvent(ed);

        cloudEvent[CloudEventExtensionAttributes.DataRefName].Should().Be(dataRef);
        cloudEvent.Data.Should().BeNull();
        cloudEvent.DataContentType.Should().Be("application/json");
        cloudEvent.DataSchema.Should().Be(ed.DataSchema);
        cloudEvent[formatter.DataSchemaVersionAttributeName].Should().Be("2.0");

        var restored = formatter.ConvertFromCloudEvent(cloudEvent);

        restored.DataRef.Should().Be(dataRef);
        restored.DataRefContentType.Should().Be("application/json");
        restored.Data.Should().BeNull();
        restored.Attributes.Should().NotContainKey(CloudEventExtensionAttributes.DataRefName);
        formatter.ConvertToCloudEvent(restored)[CloudEventExtensionAttributes.DataRefName].Should().Be(dataRef);
    }

    [Test]
    public void Convert_EventData_WithDataAndDataRef_PreservesBoth()
    {
        var data = BinaryData.FromString("""{"id":"123"}""", "application/json");
        var dataRef = new Uri("https://storage.example/events/order-123.json");
        var formatter = new EventFormatter();

        var cloudEvent = formatter.ConvertToCloudEvent(new EventData
        {
            Data = data,
            DataRef = dataRef,
            Title = "orders.created",
            Source = new Uri("urn:orders")
        });
        var restored = formatter.ConvertFromCloudEvent(cloudEvent);

        ((BinaryData)cloudEvent.Data!).ToArray().Should().Equal(data.ToArray());
        cloudEvent[CloudEventExtensionAttributes.DataRefName].Should().Be(dataRef);
        restored.Data!.ToArray().Should().Equal(data.ToArray());
        restored.DataRef.Should().Be(dataRef);
    }

    [Test]
    public void Convert_EventData_WithDataRef_AsNative_Throws()
    {
        var eventData = new EventData { DataRef = new Uri("https://storage.example/events/order-123.json") }.AsNative();

        Action act = () => new EventFormatter().ConvertToCloudEvent(eventData);

        act.Should().Throw<NotSupportedException>().WithMessage("*dataref*Native*");
    }

    [Test]
    public void Convert_NativeCloudEvent_WithDataRef_Throws()
    {
        var cloudEvent = new CloudEvent([
            CloudEventAttribute.CreateExtension(CloudEventExtensionAttributes.NativeName, CloudEventAttributeType.Boolean),
            CloudEventAttribute.CreateExtension(CloudEventExtensionAttributes.DataRefName, CloudEventAttributeType.UriReference)]);

        cloudEvent[CloudEventExtensionAttributes.NativeName] = true;
        cloudEvent[CloudEventExtensionAttributes.DataRefName] = new Uri("https://storage.example/events/order-123.json");

        Action act = () => new EventFormatter().ConvertFromCloudEvent(cloudEvent);

        act.Should().Throw<NotSupportedException>().WithMessage("*dataref*Native*");
    }

    [Test]
    public void Convert_EventData_DataRefCannotBeSetThroughCustomAttributes()
    {
        var eventData = new EventData();
        eventData.SetAttribute(CloudEventExtensionAttributes.DataRefName, "https://storage.example/events/order-123.json");

        Action act = () => new EventFormatter().ConvertToCloudEvent(eventData);

        act.Should().Throw<InvalidOperationException>();
    }

    [Test]
    public void Format_DataExcludePaths_RecursiveDescent_StripsEtagAtAnyDepth()
    {
        var ef = new EventFormatter { DataExcludePaths = ["$..etag"], PartitionKeyIsRequired = false };
        var ed = new EventData { DomainName = "dom", Entity = "ent", Action = "act" }
            .WithValue(new { Id = "1", ETag = "abc123", Child = new { Id = "2", ETag = "def456" } });

        var result = ef.Format(ed);
        var json = result.Data!.ToString();
        json.Should().NotContain("abc123");
        json.Should().NotContain("def456");
        json.Should().Contain("\"id\":\"1\"");
        result.Data!.MediaType.Should().Be(System.Net.Mime.MediaTypeNames.Application.Json);
    }

    [Test]
    public void Format_DataExcludePaths_OutputIsAlwaysCompact()
    {
        // Regression: FilterData must always produce compact output regardless of an ambient JsonSerializerOptions.WriteIndented - an event payload sent over a message bus should never
        // silently become indented (larger, slower to transmit) just because some unrelated JsonSerializerOptions (e.g. for indented HTTP responses in development) happens to be ambient.
        var ef = new EventFormatter { DataExcludePaths = ["$..etag"], PartitionKeyIsRequired = false };
        var ed = new EventData { DomainName = "dom", Entity = "ent", Action = "act" }
            .WithValue(new { Id = "1", ETag = "abc123", Child = new { Id = "2", Name = "child" } });

        var result = ef.Format(ed);
        var json = result.Data!.ToString();
        json.Should().NotContain("\n");
    }

    [Test]
    public void Format_DataExcludePaths_NoMatch_NoChange()
    {
        var ef = new EventFormatter { DataExcludePaths = ["$..etag"], PartitionKeyIsRequired = false };
        var ed = new EventData { DomainName = "dom", Entity = "ent", Action = "act" }
            .WithValue(new { Id = "1", Name = "test" });

        var originalData = ed.Data;
        var result = ef.Format(ed);
        result.Data!.ToString().Should().Be(originalData!.ToString());
    }

    [Test]
    public void Format_DataExcludePaths_DefaultsToExcludeEtag()
    {
        // The default EventFormatter (DataExcludePaths not explicitly set) strips 'etag' from every published event by default - an optimistic-concurrency
        // token has no meaning to a downstream event consumer, and cannot be reliably captured for events raised transactionally against a NoSQL outbox.
        var ef = new EventFormatter { PartitionKeyIsRequired = false };
        var ed = new EventData { DomainName = "dom", Entity = "ent", Action = "act" }
            .WithValue(new { Id = "1", ETag = "abc123" });

        var result = ef.Format(ed);
        result.Data!.ToString().Should().NotContain("abc123");
    }

    [Test]
    public void Format_DataExcludePaths_OptOut_NoChange()
    {
        var ef = new EventFormatter { DataExcludePaths = null, PartitionKeyIsRequired = false };
        var ed = new EventData { DomainName = "dom", Entity = "ent", Action = "act" }
            .WithValue(new { Id = "1", ETag = "abc123" });

        var result = ef.Format(ed);
        result.Data!.ToString().Should().Contain("abc123");
    }

    [Test]
    public void Format_DataExcludePaths_NonJsonMediaType_NotFiltered()
    {
        var ef = new EventFormatter { DataExcludePaths = ["$..etag"], PartitionKeyIsRequired = false };
        var ed = new EventData { DomainName = "dom", Entity = "ent", Action = "act", Data = new BinaryData("etag-not-json") };

        var result = ef.Format(ed);
        result.Data!.ToString().Should().Be("etag-not-json");
    }

    [Test]
    public void Format_DataExcludePaths_DoesNotFilterOpaqueJson()
    {
        var original = BinaryData.FromString("{ \"etag\": \"token\" }\n", System.Net.Mime.MediaTypeNames.Application.Json);
        var ef = new EventFormatter { DataExcludePaths = ["$..etag"], PartitionKeyIsRequired = false };
        var ed = new EventData { DomainName = "dom", Entity = "ent", Action = "act" }.WithData(original);

        var result = ef.Format(ed);

        result.Data!.ToArray().Should().Equal(original.ToArray());
        result.IsDataOpaque.Should().BeTrue();
    }

    [Test]
    public void Convert_CloudEvent_DataNotBinary_Throws()
    {
        var ef = new EventFormatter();
        var ce = new CloudEvent
        {
            Id = "id",
            Data = "not-binary"
        };
        Action act = () => ef.ConvertFromCloudEvent(ce);
        act.Should().Throw<NotSupportedException>();
    }

    [Test]
    public void AddTracing_SetsTraceParentAndState()
    {
        var ef = new EventFormatter();
        var ce = new CloudEvent { Id = "id" };
        ef.AddTracing(ce, "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01", "vendor=prop");
        ce[ef.TraceParentAttributeName].Should().Be("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01");
        ce[ef.TraceStateAttributeName].Should().Be("vendor=prop");
        ce[ef.TraceBaggageAttributeName].Should().BeNull();

        ce = new CloudEvent { Id = "id" };
        ef.AddTracing(ce, "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01", "vendor=prop", [new KeyValuePair<string, string?>("foo", "bar")]);
        ce[ef.TraceParentAttributeName].Should().Be("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01");
        ce[ef.TraceStateAttributeName].Should().Be("vendor=prop");
        ce[ef.TraceBaggageAttributeName].Should().Be("foo=bar");
    }

    [Test]
    public void AddTracing_DoesNotOverwriteExisting()
    {
        var ef = new EventFormatter();
        var ce = new CloudEvent { Id = "id" };
        ce.SetExtensionAttribute(ef.TraceParentAttributeName, "existing");
        ef.AddTracing(ce, "tp", "ts");
        ce[ef.TraceParentAttributeName].Should().Be("existing");
    }

    [TestCase(AuthenticationType.Unknown, "unknown")]
    [TestCase(AuthenticationType.Unauthenticated, "unauthenticated")]
    [TestCase(AuthenticationType.ApplicationUser, "app_user")]
    [TestCase(AuthenticationType.AccountUser, "user")]
    [TestCase(AuthenticationType.SystemUser, "system")]
    public void ConvertFromAuthenticationType_And_ConvertToAuthenticationType(AuthenticationType type, string expected)
    {
        var ef = new EventFormatter();
        var methodFrom = ef.GetType().GetMethod("ConvertFromAuthenticationType", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var methodTo = ef.GetType().GetMethod("ConvertToAuthenticationType", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        var str = (string?)methodFrom!.Invoke(ef, [type]);
        str.Should().Be(expected);

        var at = (AuthenticationType?)methodTo!.Invoke(ef, [expected]);
        at.Should().Be(type);
    }

    [Test]
    public void ConvertFromAuthenticationType_Invalid_Throws()
    {
        var ef = new EventFormatter();
        var method = ef.GetType().GetMethod("ConvertFromAuthenticationType", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Action act = () => method!.Invoke(ef, [(AuthenticationType)999]);
        act.Should().Throw<Exception>();
    }

    [Test]
    public void ConvertToAuthenticationType_Invalid_Throws()
    {
        var ef = new EventFormatter();
        var method = ef.GetType().GetMethod("ConvertToAuthenticationType", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Action act = () => method!.Invoke(ef, ["badtype"]);
        act.Should().Throw<Exception>();
    }
}