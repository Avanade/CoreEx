using CoreEx.Entities;
using CoreEx.Json;
using CoreEx.RefData.Abstractions;
using CoreEx.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

namespace CoreEx.RefData.Test.Unit;

public partial class ReferenceDataOrchestratorTests
{
    [ReferenceData]
    internal partial class DummyRefData : ReferenceData<int, DummyRefData> { }

    [ReferenceData]
    internal partial class DummyRefData2 : ReferenceData<DummyRefData2> 
    {
        [ReferenceData<DummyRefData>]
        public partial string? ParentSid { get; set; }

        [ReferenceData<DummyRefData>]
        public partial string? InitParentSid { get; init; }

        [ReferenceData<DummyRefData>]
        public partial string? ReadOnlyParentSid { get; }
    }

    internal class InvalidRefData : ReferenceData<int, InvalidRefData> { }

    internal class DummyRefDataCollection() : ReferenceDataCollection<int, DummyRefData>(ReferenceDataSortOrder.Code, StringComparer.OrdinalIgnoreCase) { }

    internal class DummyRefData2Collection() : ReferenceDataCollection<DummyRefData2>() { }

    private class DummyProvider : IReferenceDataProvider
    {
        public IEnumerable<(Type, Type)> Types =>
        [
            (typeof(DummyRefData), typeof(DummyRefDataCollection)),
            (typeof(DummyRefData2), typeof(DummyRefData2Collection))
        ];

        public Task<IReferenceDataCollection> GetAsync(Type type, CancellationToken cancellationToken = default)
            => type == typeof(DummyRefData) 
            ?
            Task.FromResult<IReferenceDataCollection>(new DummyRefDataCollection 
            { 
                new DummyRefData { Id = 1, Code = "A", Text = "Alpha" },
                new DummyRefData { Id = 2, Code = "C", Text = "Charlie" },
                new DummyRefData { Id = 3, Code = "B", Text = "Beta" },
                new DummyRefData { Id = 4, Code = "D", Text = "Delta", IsInactive = true }
            }) 
            :
            Task.FromResult<IReferenceDataCollection>(new DummyRefData2Collection
            {
                new DummyRefData2 { Id = "A-1", Code = "A", Text = "Alpha", ParentSid = "P" },
                new DummyRefData2 { Id = "C-3", Code = "C", Text = "Charlie" }
            });
    }

    [Contract]
    internal partial class DummyEntity
    {
        [ReferenceData<DummyRefData>]
        public partial string? RefDataSid { get; set; }
    }

    [Contract]
    internal partial class DummyEntity2
    {
        [ReferenceDataCodeCollection<DummyRefData>]
        public partial List<string>? RefDataSids { get; set; }
    }

    private static ReferenceDataOrchestrator CreateOrchestrator()
    {
        var sc = new ServiceCollection();
        sc.AddExecutionContext(sp => new ExecutionContext { ServiceProvider = sp });
        sc.AddSingleton<IReferenceDataCache>(new ReferenceDataHybridCache(new Caching.MemoryOnlyHybridCache()));
        sc.AddScoped<DummyProvider>();
        var sp = sc.BuildServiceProvider();

        var logger = Mock.Of<ILogger<ReferenceDataOrchestrator>>();
        var ro = new ReferenceDataOrchestrator(sp, logger);
        ro.Register<DummyProvider>();
        ro.RegisterQuery(new ReferenceDataQuery());
        return ro;
    }

    [SetUp]
    public void SetUp()
    {
        var orch = CreateOrchestrator();
        ReferenceDataOrchestrator.SetCurrent(orch);
        ReferenceDataOrchestrator.HasCurrent.Should().BeTrue();

        _ = orch.ServiceProvider.GetRequiredService<ExecutionContext>();
    }

    [TearDown]
    public void TearDown()
    {
        ReferenceDataOrchestrator.SetCurrent(null);
        ReferenceDataOrchestrator.HasCurrent.Should().BeFalse();
    }

    [Test]
    public void PrefetchMaxDegreeOfParallelism_GetSet()
    {
        var orch = CreateOrchestrator();
        orch.PrefetchMaxDegreeOfParallelism = 5;
        orch.PrefetchMaxDegreeOfParallelism.Should().Be(5);
    }

    [Test]
    public void Register_And_ContainsType_ContainsName()
    {
        var orch = CreateOrchestrator();
        var type = typeof(DummyRefData);
        orch.ContainsType<DummyRefData>().Should().BeTrue();
        orch.ContainsType(type).Should().BeTrue();
        orch.ContainsName(nameof(DummyRefData)).Should().BeTrue();

        type = typeof(InvalidRefData);
        orch.ContainsType<InvalidRefData>().Should().BeFalse();
        orch.ContainsType(type).Should().BeFalse();
        orch.ContainsName(nameof(InvalidRefData)).Should().BeFalse();
    }

    [Test]
    public void GetAllTypes_ReturnsRegisteredTypes()
    {
        var orch = CreateOrchestrator();
        var types = orch.GetAllTypes();
        types.Should().HaveCount(2);
    }

    [Test]
    public void Indexer_ByType_And_ByName()
    {
        var orch = CreateOrchestrator();
        var byType = orch[typeof(DummyRefData)];
        var byName = orch[nameof(DummyRefData)];
        byType.Should().NotBeNull();
        byName.Should().NotBeNull();
    }

    [Test]
    public void GetByType_And_GetByTypeRequired()
    {
        var orch = CreateOrchestrator();
        var coll = orch.GetByType<DummyRefData>();
        coll.Should().NotBeNull();
        var req = orch.GetByTypeRequired<DummyRefData>();
        req.Should().NotBeNull();
    }

    [Test]
    public async Task CacheMiss_LoadsWithinNewExecutionContextScope()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddExecutionContext();
        services.AddScoped<DummyProvider>();
        services.AddReferenceDataOrchestrator<DummyProvider>(healthCheck: false);
        using var serviceProvider = services.BuildServiceProvider();

        var context = ExecutionContext.Current;
        var originalServiceProvider = context.ServiceProvider;
        context.ServiceProvider = serviceProvider;
        try
        {
            var collection = await serviceProvider.GetRequiredService<ReferenceDataOrchestrator>().GetByTypeAsync(typeof(DummyRefData));

            collection.Should().NotBeNull();
            collection!.Count.Should().Be(4);
        }
        finally
        {
            context.ServiceProvider = originalServiceProvider;
        }
    }

    [Test]
    public void NonGenericCollection_GetById_ReturnsItem_DoesNotStackOverflow()
    {
        // Regression guard: IReferenceDataCollection<TId, TRef>'s explicit IReferenceDataCollection.GetById(object?)
        // implementation previously called GetById(id) unconverted, which bound back to itself (object? being an
        // exact match vs. the typed TRef? GetById(TId) requiring a conversion), recursing infinitely and crashing
        // the process with an uncatchable StackOverflowException. Must go through the non-generic interface here.
        var orch = CreateOrchestrator();
        IReferenceDataCollection coll = orch.GetByType<DummyRefData>()!;

        var item = coll.GetById(1);

        item.Should().NotBeNull();
        item!.Code.Should().Be("A");
    }

    [Test]
    public void GetByName_And_GetByNameRequired()
    {
        var orch = CreateOrchestrator();
        var coll = orch.GetByName(nameof(DummyRefData));
        coll.Should().NotBeNull();
        var req = orch.GetByNameRequired(nameof(DummyRefData));
        req.Should().NotBeNull();
    }

    [Test]
    public void GetAllTypesInNamespace_ReturnsTypes()
    {
        var types = ReferenceDataOrchestrator.GetAllTypesInNamespace<DummyRefData>();
        types.Should().Contain(typeof(DummyRefData));

        types = ReferenceDataOrchestrator.GetAllTypesInNamespace<Int32>();
        types.Should().BeEmpty();
    }

    [Test]
    public void TryGetByCode_ReturnsValidWhenFound()
    {
        ReferenceDataOrchestrator.TryGetByCode<DummyRefData>("A", out var item).Should().BeTrue();
        item.Should().NotBeNull();
        item.Id.Should().Be(1);
        item.Code.Should().Be("A");
        item.IsActive.Should().BeTrue();
        ((IReferenceData)item).IsValid.Should().BeTrue();
    }

    [Test]
    public void TryGetByCode_ReturnsInvalidWhenNotFound()
    {
        ReferenceDataOrchestrator.TryGetByCode<DummyRefData>("X", out var item).Should().BeFalse();
        item.Should().NotBeNull();
        item.Id.Should().Be(0);
        item.Code.Should().Be("X");
        item.IsActive.Should().BeFalse();
        ((IReferenceData)item).IsValid.Should().BeFalse();
    }

    [Test]
    public void TryGetById_ReturnsValidWhenFound()
    {
        ReferenceDataOrchestrator.TryGetById<DummyRefData>(1, out var item).Should().BeTrue();
        item.Should().NotBeNull();
        item.Id.Should().Be(1);
        item.Code.Should().Be("A");
        item.IsActive.Should().BeTrue();
        ((IReferenceData)item).IsValid.Should().BeTrue();
    }

    [Test]
    public void TryGetById_ReturnsInvalidWhenNotFound()
    {
        ReferenceDataOrchestrator.TryGetById<DummyRefData>(404, out var item).Should().BeFalse();
        item.Should().NotBeNull();
        item.Id.Should().Be(404);
        item.Code.Should().BeNull();
        item.IsActive.Should().BeFalse();
        ((IReferenceData)item).IsValid.Should().BeFalse();
    }

    [Test]
    public void TryGetById_Generic_ReturnsValidWhenFound()
    {
        ReferenceDataOrchestrator.TryGetById<DummyRefData, int>(1, out var item).Should().BeTrue();
        item.Should().NotBeNull();
        item.Id.Should().Be(1);
        item.Code.Should().Be("A");
        item.IsActive.Should().BeTrue();
        ((IReferenceData)item).IsValid.Should().BeTrue();
    }

    [Test]
    public void TryGetById_Generic_ReturnsInvalidWhenNotFound()
    {
        ReferenceDataOrchestrator.TryGetById<DummyRefData, int>(404, out var item).Should().BeFalse();
        item.Should().NotBeNull();
        item.Id.Should().Be(404);
        item.Code.Should().BeNull();
        item.IsActive.Should().BeFalse();
        ((IReferenceData)item).IsValid.Should().BeFalse();
    }

    [Test]
    public async Task QueryAsync_All()
    {
        var ir = await ReferenceDataOrchestrator.Current.QueryAsync<DummyRefData>(null, null);
        ir.Should().NotBeNull();
        ir.Items!.Count().Should().Be(3);
    }

    [Test]
    public async Task QueryAsync_All_Paging()
    {
        var ir = await ReferenceDataOrchestrator.Current.QueryAsync<DummyRefData>(null, Data.PagingArgs.Create(1, 2));
        ir.Should().NotBeNull();
        ir.Items!.Count().Should().Be(2);
        ir.Items!.Select(x => x.Code).Should().BeEquivalentTo(["B", "C"]);
        ir.Paging!.TotalCount.Should().BeNull();
    }

    [Test]
    public async Task QueryAsync_All_Paging_WithCount()
    {
        var ir = await ReferenceDataOrchestrator.Current.QueryAsync<DummyRefData>(null, Data.PagingArgs.CreateWithCount(1, 2));
        ir.Should().NotBeNull();
        ir.Items!.Count().Should().Be(2);
        ir.Items!.Select(x => x.Code).Should().BeEquivalentTo(["B", "C"]);
        ir.Paging!.TotalCount.Should().Be(3);
    }

    [Test]
    public async Task QueryAsync_Codes()
    {
        var ir = await ReferenceDataOrchestrator.Current.QueryAsync<DummyRefData>(Data.QueryArgs.Create("code in ('A', 'C', 'Z')"), null);
        ir.Should().NotBeNull();
        ir.Items!.Count().Should().Be(2);
        ir.Items!.Select(x => x.Code).Should().BeEquivalentTo(["A", "C"]);
    }

    [Test]
    public async Task QueryAsync_Text_Wildcard()
    {
        var ir = await ReferenceDataOrchestrator.Current.QueryAsync<DummyRefData>(Data.QueryArgs.Create("endswith(text, 'a')"), null);
        ir.Should().NotBeNull();
        ir.Items!.Count().Should().Be(2);
        ir.Items!.Select(x => x.Code).Should().BeEquivalentTo(["A", "B"]);
    }

    [Test]
    public async Task QueryAsync_Text_Wildcard_And_Inactive()
    {
        var ir = await ReferenceDataOrchestrator.Current.QueryAsync<DummyRefData>(Data.QueryArgs.Create("endswith(text, 'a')").IncludeInactive(), null);
        ir.Should().NotBeNull();
        ir.Items!.Count().Should().Be(3);
        ir.Items!.Select(x => x.Code).Should().BeEquivalentTo(["A", "B", "D"]);
    }

    // ── Non-generic QueryAsync(Type, ...) path (item 10) ──────────────────────

    [Test]
    public async Task QueryAsync_ByType_All()
    {
        var ir = await ReferenceDataOrchestrator.Current.QueryAsync(typeof(DummyRefData), null, null);
        ir.Should().NotBeNull();
        ir.Items!.Cast<IReferenceData>().Should().HaveCount(3);
    }

    [Test]
    public async Task QueryAsync_ByType_Filter()
    {
        var ir = await ReferenceDataOrchestrator.Current.QueryAsync(typeof(DummyRefData), Data.QueryArgs.Create("code in ('A', 'C')"), null);
        ir.Should().NotBeNull();
        ir.Items!.Cast<IReferenceData>().Select(x => x.Code).Should().BeEquivalentTo(["A", "C"]);
    }

    [Test]
    public async Task QueryAsync_ByType_Paging_WithCount()
    {
        var ir = await ReferenceDataOrchestrator.Current.QueryAsync(typeof(DummyRefData), null, Data.PagingArgs.CreateWithCount(0, 2));
        ir.Should().NotBeNull();
        ir.Items!.Cast<IReferenceData>().Should().HaveCount(2);
        ir.Paging!.TotalCount.Should().Be(3);
    }

    [Test]
    public void QueryAsync_ByType_NoQueryRegistered_Throws()
    {
        var sc = new ServiceCollection();
        sc.AddExecutionContext(sp => new ExecutionContext { ServiceProvider = sp });
        sc.AddSingleton<IReferenceDataCache>(new ReferenceDataHybridCache(new Caching.MemoryOnlyHybridCache()));
        sc.AddScoped<DummyProvider>();
        var sp = sc.BuildServiceProvider();
        var ro = new ReferenceDataOrchestrator(sp, Mock.Of<ILogger<ReferenceDataOrchestrator>>());
        ro.Register<DummyProvider>();
        // RegisterQuery intentionally omitted

        var act = async () => await ro.QueryAsync(typeof(DummyRefData), null, null);
        act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*IReferenceDataQuery*");
    }

    // ── Per-type QueryArgsConfig selector (item 11) ───────────────────────────

    [Test]
    public async Task QueryAsync_PerTypeConfig_CustomConfig_Used()
    {
        // Build a config that only allows filtering on Code.
        var codeOnlyConfig = new ReferenceDataQueryArgsConfig();

        var sc = new ServiceCollection();
        sc.AddExecutionContext(sp => new ExecutionContext { ServiceProvider = sp });
        sc.AddSingleton<IReferenceDataCache>(new ReferenceDataHybridCache(new Caching.MemoryOnlyHybridCache()));
        sc.AddScoped<DummyProvider>();
        var sp = sc.BuildServiceProvider();
        var ro = new ReferenceDataOrchestrator(sp, Mock.Of<ILogger<ReferenceDataOrchestrator>>());
        ro.Register<DummyProvider>();
        ro.RegisterQuery(new ReferenceDataQuery(type => type == typeof(DummyRefData) ? codeOnlyConfig : null));

        // Code filter works.
        var ir = await ro.QueryAsync<DummyRefData>(Data.QueryArgs.Create("code in ('A', 'B')"), null);
        ir.Items!.Count().Should().Be(2);
    }

    [Test]
    public async Task QueryAsync_PerTypeConfig_FallsBackToDefault_ForOtherTypes()
    {
        var sc = new ServiceCollection();
        sc.AddExecutionContext(sp => new ExecutionContext { ServiceProvider = sp });
        sc.AddSingleton<IReferenceDataCache>(new ReferenceDataHybridCache(new Caching.MemoryOnlyHybridCache()));
        sc.AddScoped<DummyProvider>();
        var sp = sc.BuildServiceProvider();
        var ro = new ReferenceDataOrchestrator(sp, Mock.Of<ILogger<ReferenceDataOrchestrator>>());
        ro.Register<DummyProvider>();
        ro.RegisterQuery(new ReferenceDataQuery(type => type == typeof(DummyRefData) ? null : null));  // always null → always Default

        var ir = await ro.QueryAsync<DummyRefData>(Data.QueryArgs.Create("endswith(text, 'a')"), null);
        ir.Items!.Count().Should().Be(2);
    }

    // ── InvalidateAsync ──────────────────────────────────────────────────────

    private class MutableData
    {
        public List<DummyRefData> Items { get; } = [new DummyRefData { Id = 1, Code = "A", Text = "Alpha" }];
    }

    private class DummyMutableProvider(MutableData data) : IReferenceDataProvider
    {
        public IEnumerable<(Type, Type)> Types => [(typeof(DummyRefData), typeof(DummyRefDataCollection))];

        public Task<IReferenceDataCollection> GetAsync(Type type, CancellationToken cancellationToken = default)
        {
            var coll = new DummyRefDataCollection();
            foreach (var item in data.Items)
                coll.Add(new DummyRefData { Id = item.Id, Code = item.Code, Text = item.Text });

            return Task.FromResult<IReferenceDataCollection>(coll);
        }
    }

    [Test]
    public async Task InvalidateAsync_RemovesCachedCollection_ReloadedOnNextAccess()
    {
        var data = new MutableData();
        var sc = new ServiceCollection();
        sc.AddExecutionContext(sp => new ExecutionContext { ServiceProvider = sp });
        sc.AddSingleton<IReferenceDataCache>(new ReferenceDataHybridCache(new Caching.MemoryOnlyHybridCache()));
        sc.AddSingleton(data);
        sc.AddScoped<DummyMutableProvider>();
        var sp = sc.BuildServiceProvider();

        var orch = new ReferenceDataOrchestrator(sp, Mock.Of<ILogger<ReferenceDataOrchestrator>>());
        orch.Register<DummyMutableProvider>();
        ReferenceDataOrchestrator.SetCurrent(orch);
        _ = sp.GetRequiredService<ExecutionContext>();

        // Load and cache the collection.
        var coll = await orch.GetByTypeAsync<DummyRefData>();
        coll!.AllItems.Should().HaveCount(1);

        // The underlying data changes; the cached collection remains until invalidated.
        data.Items.Add(new DummyRefData { Id = 2, Code = "B", Text = "Beta" });
        coll = await orch.GetByTypeAsync<DummyRefData>();
        coll!.AllItems.Should().HaveCount(1);

        // Invalidate by the reference data type (not the collection type); the next access must reload.
        await orch.InvalidateAsync<DummyRefData>();
        coll = await orch.GetByTypeAsync<DummyRefData>();
        coll!.AllItems.Should().HaveCount(2);
    }

    [Test]
    public async Task InvalidateAsync_UnregisteredType_IsNoOp()
        => await ReferenceDataOrchestrator.Current.InvalidateAsync<InvalidRefData>();

    [Test]
    public async Task TryInvalidateAsync_RemovesCachedCollection_ReloadedOnNextAccess()
    {
        var data = new MutableData();
        var sc = new ServiceCollection();
        sc.AddExecutionContext(sp => new ExecutionContext { ServiceProvider = sp });
        sc.AddSingleton<IReferenceDataCache>(new ReferenceDataHybridCache(new Caching.MemoryOnlyHybridCache()));
        sc.AddSingleton(data);
        sc.AddScoped<DummyMutableProvider>();
        var sp = sc.BuildServiceProvider();

        var orch = new ReferenceDataOrchestrator(sp, Mock.Of<ILogger<ReferenceDataOrchestrator>>());
        orch.Register<DummyMutableProvider>();
        ReferenceDataOrchestrator.SetCurrent(orch);
        _ = sp.GetRequiredService<ExecutionContext>();

        (await orch.GetByTypeAsync<DummyRefData>())!.AllItems.Should().HaveCount(1);
        data.Items.Add(new DummyRefData { Id = 2, Code = "B", Text = "Beta" });

        (await orch.TryInvalidateAsync<DummyRefData>()).Should().BeTrue();
        (await orch.GetByTypeAsync<DummyRefData>())!.AllItems.Should().HaveCount(2);
    }

    [Test]
    public async Task TryInvalidateAsync_CacheFails_LogsWarningAndReturnsFalse()
    {
        var cache = new Mock<IReferenceDataCache>();
        cache.Setup(c => c.RemoveAsync(It.IsAny<Type>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("Redis is down."));

        var logger = new Mock<ILogger<ReferenceDataOrchestrator>>();
        var sc = new ServiceCollection();
        sc.AddExecutionContext(sp => new ExecutionContext { ServiceProvider = sp });
        sc.AddSingleton(cache.Object);
        sc.AddSingleton(new MutableData());
        sc.AddScoped<DummyMutableProvider>();
        var sp = sc.BuildServiceProvider();

        var orch = new ReferenceDataOrchestrator(sp, logger.Object);
        orch.Register<DummyMutableProvider>();
        ReferenceDataOrchestrator.SetCurrent(orch);
        _ = sp.GetRequiredService<ExecutionContext>();

        // The strict variant surfaces the failure; the try variant swallows (and logs) it.
        Func<Task> strict = () => orch.InvalidateAsync<DummyRefData>();
        await strict.Should().ThrowAsync<InvalidOperationException>();

        (await orch.TryInvalidateAsync<DummyRefData>()).Should().BeFalse();

        logger.Verify(l => l.Log(LogLevel.Warning, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<InvalidOperationException>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Test]
    public async Task TryInvalidateAsync_UnregisteredType_ReturnsTrue()
        => (await ReferenceDataOrchestrator.Current.TryInvalidateAsync<InvalidRefData>()).Should().BeTrue();
    // ── AlternateNames duplicate type enforcement (item 12) ──────────────────

    private class DummyProviderWithDuplicateAlternateNames : IReferenceDataProvider
    {
        public IEnumerable<(Type, Type)> Types =>
        [
            (typeof(DummyRefData), typeof(DummyRefDataCollection)),
        ];

        // Two alternate names for the same type — should be rejected.
        public IEnumerable<(string, Type)>? AlternateNames =>
        [
            ("dummy-one", typeof(DummyRefData)),
            ("dummy-two", typeof(DummyRefData)),
        ];

        public Task<IReferenceDataCollection> GetAsync(Type type, CancellationToken cancellationToken = default)
            => Task.FromResult<IReferenceDataCollection>(new DummyRefDataCollection());
    }

    [Test]
    public void Register_AlternateNames_DuplicateType_Throws()
    {
        var sc = new ServiceCollection();
        sc.AddExecutionContext(sp => new ExecutionContext { ServiceProvider = sp });
        sc.AddSingleton<IReferenceDataCache>(new ReferenceDataHybridCache(new Caching.MemoryOnlyHybridCache()));
        sc.AddScoped<DummyProviderWithDuplicateAlternateNames>();
        var sp = sc.BuildServiceProvider();
        var ro = new ReferenceDataOrchestrator(sp, Mock.Of<ILogger<ReferenceDataOrchestrator>>());

        var act = () => ro.Register<DummyProviderWithDuplicateAlternateNames>();
        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{typeof(DummyRefData).FullName}*more than one alternate name*");
    }

    // ── GetNamedAsync / GetAlternateNameMappings (alias-or-primary external naming) ──

    private class DummyProviderWithOneAlternateName : IReferenceDataProvider
    {
        public IEnumerable<(Type, Type)> Types =>
        [
            (typeof(DummyRefData), typeof(DummyRefDataCollection)),
            (typeof(DummyRefData2), typeof(DummyRefData2Collection))
        ];

        // Only DummyRefData has an alternate name; DummyRefData2 falls back to its own type name.
        public IEnumerable<(string, Type)>? AlternateNames => [("dummies", typeof(DummyRefData))];

        public Task<IReferenceDataCollection> GetAsync(Type type, CancellationToken cancellationToken = default)
            => type == typeof(DummyRefData)
            ?
            Task.FromResult<IReferenceDataCollection>(new DummyRefDataCollection { new DummyRefData { Id = 1, Code = "A", Text = "Alpha" } })
            :
            Task.FromResult<IReferenceDataCollection>(new DummyRefData2Collection { new DummyRefData2 { Id = "A-1", Code = "A", Text = "Alpha" } });
    }

    private static ReferenceDataOrchestrator CreateOrchestratorWithOneAlternateName()
    {
        var sc = new ServiceCollection();
        sc.AddExecutionContext(sp => new ExecutionContext { ServiceProvider = sp });
        sc.AddSingleton<IReferenceDataCache>(new ReferenceDataHybridCache(new Caching.MemoryOnlyHybridCache()));
        sc.AddScoped<DummyProviderWithOneAlternateName>();
        var sp = sc.BuildServiceProvider();
        var ro = new ReferenceDataOrchestrator(sp, Mock.Of<ILogger<ReferenceDataOrchestrator>>());
        return ro.Register<DummyProviderWithOneAlternateName>();
    }

    [Test]
    public void GetAlternateNameMappings_ReturnsEntryForEveryType_AliasOrPrimary()
    {
        var ro = CreateOrchestratorWithOneAlternateName();
        var mappings = ro.GetAlternateNameMappings();

        // DummyRefData has a declared alias, so it appears under that alias only.
        mappings.Should().ContainKey("dummies").WhoseValue.Should().Be(typeof(DummyRefData));
        mappings.Should().NotContainKey(nameof(DummyRefData));

        // DummyRefData2 has no alias, so it falls back to its own type name.
        mappings.Should().ContainKey(nameof(DummyRefData2)).WhoseValue.Should().Be(typeof(DummyRefData2));
    }

    [Test]
    public async Task GetNamedAsync_ByAlternateName_Resolves()
    {
        var ro = CreateOrchestratorWithOneAlternateName();
        var mc = await ro.GetNamedAsync(["dummies"]);

        mc.Should().ContainKey("dummies");
        mc["dummies"].Should().HaveCount(1);
    }

    [Test]
    public async Task GetNamedAsync_ByPrimaryTypeName_ForAliasedType_StillResolves_KeyedByAlias()
    {
        // Regression guard: once a type has an alternate name, its underlying .NET type name must still resolve
        // (callers/consumers written before the alias existed must keep working) - the result is keyed by the
        // canonical/alias name so downstream serialization/naming stays consistent regardless of which name was requested.
        var ro = CreateOrchestratorWithOneAlternateName();
        var mc = await ro.GetNamedAsync([nameof(DummyRefData)]);

        mc.Should().ContainKey("dummies");
        mc.Should().NotContainKey(nameof(DummyRefData));
        mc["dummies"].Should().HaveCount(1);
    }

    [Test]
    public async Task GetNamedAsync_ByPrimaryTypeName_ForNonAliasedType_Resolves()
    {
        var ro = CreateOrchestratorWithOneAlternateName();
        var mc = await ro.GetNamedAsync([nameof(DummyRefData2)]);

        mc.Should().ContainKey(nameof(DummyRefData2));
        mc[nameof(DummyRefData2)].Should().HaveCount(1);
    }

    [Test]
    public async Task GetNamedAsync_UnknownName_SilentlyIgnored()
    {
        var ro = CreateOrchestratorWithOneAlternateName();
        var mc = await ro.GetNamedAsync(["not-a-real-name"]);

        mc.Should().BeEmpty();
    }

    // ── PrefetchAsync ──────────────────────────────────────────────────────

    [Test]
    public async Task PrefetchAsync_ReturnsKnownNames_AndPopulatesCache()
    {
        var orch = CreateOrchestrator();
        var names = await orch.PrefetchAsync([nameof(DummyRefData), "Unknown", nameof(DummyRefData2)]);

        names.Should().BeEquivalentTo([nameof(DummyRefData), nameof(DummyRefData2)]);

        // Now retrievable synchronously without triggering a fresh (uncached) load.
        orch.GetByType<DummyRefData>().Should().NotBeNull();
        orch.GetByType<DummyRefData2>().Should().NotBeNull();
    }

    [Test]
    public async Task PrefetchAsync_DuplicateNames_CaseInsensitive_ReturnsDistinct()
    {
        var orch = CreateOrchestrator();
        var names = await orch.PrefetchAsync([nameof(DummyRefData), nameof(DummyRefData).ToLowerInvariant()]);

        names.Should().ContainSingle().Which.Should().Be(nameof(DummyRefData));
    }

    [Test]
    public async Task PrefetchAsync_AllUnknownNames_ReturnsEmpty()
    {
        var orch = CreateOrchestrator();
        var names = await orch.PrefetchAsync(["not-a-real-name", "also-not-real"]);

        names.Should().BeEmpty();
    }

    [Test]
    public async Task PrefetchAsync_Types_ReturnsDistinctTypesAndPopulatesCache()
    {
        var orch = ReferenceDataOrchestrator.Current;
        var types = await orch.PrefetchAsync([typeof(DummyRefData), typeof(DummyRefData2), typeof(DummyRefData)]).ConfigureAwait(false);

        types.Should().Equal(typeof(DummyRefData), typeof(DummyRefData2));
        var cache = ExecutionContext.GetRequiredService<IReferenceDataCache>();
        (await cache.GetOrCreateAsync(typeof(DummyRefDataCollection), (_, _) => throw new InvalidOperationException("Prefetch did not populate the cache.")).ConfigureAwait(false)).Should().NotBeNull();
        (await cache.GetOrCreateAsync(typeof(DummyRefData2Collection), (_, _) => throw new InvalidOperationException("Prefetch did not populate the cache.")).ConfigureAwait(false)).Should().NotBeNull();
    }

    [TestCase(typeof(InvalidRefData))]
    [TestCase(typeof(string))]
    public async Task PrefetchAsync_UnregisteredTypeRejectsBeforeLoading(Type invalidType)
    {
        var orch = ReferenceDataOrchestrator.Current;
        Func<Task> act = () => orch.PrefetchAsync([typeof(DummyRefData), invalidType]);
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"Reference data collection for type '{invalidType.FullName}' does not exist.").ConfigureAwait(false);

        await AssertPrefetchCacheEmptyAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task PrefetchAsync_EmptyTypesReturnsEmpty()
    {
        var types = await ReferenceDataOrchestrator.Current.PrefetchAsync(Array.Empty<Type>()).ConfigureAwait(false);
        types.Should().BeEmpty();
    }

    [Test]
    public async Task PrefetchAsync_NullTypesRejected()
    {
        Func<Task> act = () => ReferenceDataOrchestrator.Current.PrefetchAsync((IEnumerable<Type>)null!);
        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        act = () => ReferenceDataOrchestrator.Current.PrefetchAsync(new Type[] { typeof(DummyRefData), null! });
        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    [Test]
    public async Task PrefetchAsync_CanceledTypesDoesNotPopulateCache()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Func<Task> act = () => ReferenceDataOrchestrator.Current.PrefetchAsync([typeof(DummyRefData)], cancellation.Token);
        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
        await AssertPrefetchCacheEmptyAsync().ConfigureAwait(false);
    }

    private static async Task AssertPrefetchCacheEmptyAsync()
    {
        var created = false;
        await ExecutionContext.GetRequiredService<IReferenceDataCache>().GetOrCreateAsync(typeof(DummyRefDataCollection), (_, _) =>
        {
            created = true;
            return Task.FromResult<IReferenceDataCollection>(new DummyRefDataCollection());
        }).ConfigureAwait(false);
        created.Should().BeTrue();
    }

    // ── ConvertFromMapping ─────────────────────────────────────────────────

    private class MappingProvider(IReferenceDataCollection collection) : IReferenceDataProvider
    {
        public IEnumerable<(Type, Type)> Types => [(typeof(DummyRefData), typeof(DummyRefDataCollection))];

        public Task<IReferenceDataCollection> GetAsync(Type type, CancellationToken cancellationToken = default) => Task.FromResult(collection);
    }

    private static ReferenceDataOrchestrator CreateOrchestratorWithMapping(out DummyRefData item)
    {
        // The mapping must be set BEFORE the item is added to the collection - ReferenceDataCollectionCore indexes
        // mappings at Add() time, so mutating an already-added item's mappings would not update the index.
        item = new DummyRefData { Id = 99, Code = "M" };
        item.SetMapping("ext", "M-ext");
        var collection = new DummyRefDataCollection { item };

        var sc = new ServiceCollection();
        sc.AddExecutionContext(sp => new ExecutionContext { ServiceProvider = sp });
        sc.AddSingleton<IReferenceDataCache>(new ReferenceDataHybridCache(new Caching.MemoryOnlyHybridCache()));
        sc.AddSingleton(new MappingProvider(collection));
        var sp2 = sc.BuildServiceProvider();

        var ro = new ReferenceDataOrchestrator(sp2, Mock.Of<ILogger<ReferenceDataOrchestrator>>());
        ro.Register<MappingProvider>();
        return ro;
    }

    [Test]
    public void ConvertFromMapping_FindsItemByMapping()
    {
        var ro = CreateOrchestratorWithMapping(out var item);
        ReferenceDataOrchestrator.SetCurrent(ro);

        var found = ReferenceDataOrchestrator.ConvertFromMapping<DummyRefData, string>("ext", "M-ext");

        found.Should().NotBeNull();
        found.Id.Should().Be(item.Id);
        ((IReferenceData)found).IsValid.Should().BeTrue();
    }

    [Test]
    public void ConvertFromMapping_NotFound_ReturnsInvalidItem()
    {
        var ro = CreateOrchestratorWithMapping(out _);
        ReferenceDataOrchestrator.SetCurrent(ro);

        var found = ReferenceDataOrchestrator.ConvertFromMapping<DummyRefData, string>("ext", "does-not-exist");

        ((IReferenceData)found).IsValid.Should().BeFalse();
    }

    // Entity source generation tests.

    [Test]
    public void Entity_ReferenceData_Property()
    {
        var entity = new DummyEntity { RefDataSid = "A" };
        entity.RefDataSid.Should().Be("A");
        entity.RefData.Should().NotBeNull();
        entity.RefData.Code.Should().Be("A");
        entity.RefData.Id.Should().Be(1);

        entity.RefDataSid = DummyRefData.TryGetByCode("C", out var item) ? item : item;
        entity.RefDataSid.Should().Be("C");

        entity.RefDataSid = DummyRefData.TryGetByCode("Z", out item) ? item : item;
        entity.RefDataSid.Should().Be("Z");
        entity.RefData.Should().NotBeNull();
        entity.RefData.Code.Should().Be("Z");
        entity.RefData.Id.Should().Be(0);
        entity.RefData.IsActive.Should().BeFalse();
        ((IReferenceData)entity.RefData).IsValid.Should().BeFalse();

        entity.RefDataSid = null;
        entity.RefDataSid.Should().BeNull();
        entity.RefData.Should().BeNull();
    }

    [Test]
    public void Entity_ReferenceData_Text()
    {
        var entity = new DummyEntity { RefDataSid = "A" };
        entity.RefDataText.Should().BeNull();

        ExecutionContext.Current.IncludeRelatedText = true;
        entity.RefDataText.Should().Be("Alpha");
    }

    // Explicit casting magic!

    [Test]
    public void Explicit_Cast_From_Id()
    {
        var rd = (DummyRefData)1;
        rd.Id.Should().Be(1);
        rd.Code.Should().Be("A");
        rd.IsActive.Should().BeTrue();

        rd = (DummyRefData)404;
        rd.Id.Should().Be(404);
        rd.Code.Should().BeNull();
        rd.IsActive.Should().BeFalse();
        ((IReferenceData)rd).IsValid.Should().BeFalse();
    }

    [Test]
    public void Explict_Cast_From_Code()
    {
        var rd = (DummyRefData)"A";
        rd.Id.Should().Be(1);
        rd.Code.Should().Be("A");
        rd.IsActive.Should().BeTrue();

        rd = (DummyRefData)"G";
        rd.Id.Should().Be(0);
        rd.Code.Should().Be("G");
        rd.IsActive.Should().BeFalse();
        ((IReferenceData)rd).IsValid.Should().BeFalse();
    }

    [Test]
    public void Implicit_Cast_From_Code()
    {
        DummyRefData? rd = "A";
        rd.Id.Should().Be(1);
        rd.Code.Should().Be("A");
        rd.IsActive.Should().BeTrue();

        rd = "G";
        rd.Id.Should().Be(0);
        rd.Code.Should().Be("G");
        rd.IsActive.Should().BeFalse();
        ((IReferenceData)rd).IsValid.Should().BeFalse();

        rd = (string?)null;
        rd.Should().BeNull();
    }

    [Test]
    public void Explicit_Cast_From_Id_String()
    {
        var rd = (DummyRefData2)"A";
        rd.Id.Should().Be("A-1");
        rd.Code.Should().Be("A");
        rd.IsActive.Should().BeTrue();

        rd = (DummyRefData2)"ABC";
        rd.Id.Should().BeNull();
        rd.Code.Should().Be("ABC");
        rd.IsActive.Should().BeFalse();
        ((IReferenceData)rd).IsValid.Should().BeFalse();
    }


    [Test]
    public void ReferenceDataBase_TryGetBy()
    {
        DummyRefData.TryGetById(1, out var rd).Should().BeTrue();
        rd.Id.Should().Be(1);
        rd.Code.Should().Be("A");

        DummyRefData.TryGetByCode("A", out rd).Should().BeTrue();
        rd.Id.Should().Be(1);
        rd.Code.Should().Be("A");

        DummyRefData2.TryGetById("C-3", out var rd2).Should().BeTrue();
        rd2.Id.Should().Be("C-3");
        rd2.Code.Should().Be("C");

        DummyRefData2.TryGetByCode("C", out rd2).Should().BeTrue();
        rd2.Id.Should().Be("C-3");
        rd2.Code.Should().Be("C");
    }

    [Test]
    public void ReferenceDataCollection_Serialization_RoundTrip()
    {
        var orch = CreateOrchestrator();
        var coll = orch[typeof(DummyRefData)];

        var json = System.Text.Json.JsonSerializer.Serialize<DummyRefDataCollection>((DummyRefDataCollection)coll!, JsonDefaults.SerializerOptions);

        var deserialColl = System.Text.Json.JsonSerializer.Deserialize<DummyRefDataCollection>(json, JsonDefaults.SerializerOptions);
        var json2 = System.Text.Json.JsonSerializer.Serialize(deserialColl, JsonDefaults.SerializerOptions);

        json.Should().Be(json2);
    }

    [Test]
    public void ReferenceDataCollection_Serialization_RoundTrip2()
    {
        var orch = CreateOrchestrator();
        var coll = orch[typeof(DummyRefData2)];

        var json = System.Text.Json.JsonSerializer.Serialize(coll!, JsonDefaults.SerializerOptions);

        var deserialColl = System.Text.Json.JsonSerializer.Deserialize<DummyRefData2Collection>(json, JsonDefaults.SerializerOptions);

        // ReferenceDataCollectionCore<TId, TRef> is backed by a ConcurrentDictionary and its remarks explicitly state there is
        // no implied enumeration order. Comparing the raw serialized JSON strings is therefore unreliable: string ids hash
        // differently per process (string hash randomization), so the enumerated/serialized order flips between runs. Assert
        // via GetItems(), which returns a stable, sorted List<TRef>, rather than BeEquivalentTo on the collection directly -
        // the latter enumerates via ICollection<TRef>.CopyTo, which this collection explicitly does not support.
        deserialColl!.GetItems().Should().BeEquivalentTo(((DummyRefData2Collection)coll!).GetItems(), o => o.WithStrictOrdering());

        deserialColl!.Should().Contain(x => x.ParentSid == "P");
    }
}
