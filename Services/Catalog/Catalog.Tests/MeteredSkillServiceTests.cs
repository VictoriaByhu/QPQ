using Catalog.Bll.Dtos;
using Catalog.Api.Metrics;
using Catalog.Bll.Services;
using Catalog.Domain.Exceptions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using NSubstitute;

namespace Catalog.Tests;

public class MeteredSkillServiceTests : IDisposable
{
    private readonly ServiceProvider _provider = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly ISkillService _inner = Substitute.For<ISkillService>();
    private readonly CatalogMetrics _metrics;
    private readonly MeteredSkillService _service;

    public MeteredSkillServiceTests()
    {
        _metrics = new CatalogMetrics(_provider.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>());
        _service = new MeteredSkillService(_inner, _metrics);
    }

    public void Dispose() => _provider.Dispose();

    private MetricCollector<T> Collect<T>(string name) where T : struct =>
        new(_provider.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>(), "Catalog.Api", name);

    [Fact]
    public async Task Create_IncrementsCounter_AndRecordsDuration()
    {
        using var created = Collect<long>("catalog.skills.created");
        using var duration = Collect<double>("catalog.operation.duration");
        _inner.CreateAsync(Arg.Any<CreateSkillDto>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<SkillDto>(null!));

        await _service.CreateAsync(new CreateSkillDto());

        Assert.Equal(1, created.LastMeasurement!.Value);
        var d = Assert.Single(duration.GetMeasurementSnapshot());
        Assert.Equal("create", d.Tags["operation"]);
        Assert.Equal("success", d.Tags["status"]);
    }

    [Fact]
    public async Task Conflict_IsCountedAsRejected_WithResultTag_AndDurationOfFailureIsRecorded()
    {
        using var created = Collect<long>("catalog.skills.created");
        using var rejected = Collect<long>("catalog.skills.rejected");
        using var duration = Collect<double>("catalog.operation.duration");
        _inner.CreateAsync(Arg.Any<CreateSkillDto>(), Arg.Any<CancellationToken>())
            .Returns<Task<SkillDto>>(_ => throw new ConflictException("slug already exists"));

        await Assert.ThrowsAsync<ConflictException>(() => _service.CreateAsync(new CreateSkillDto()));

        Assert.Empty(created.GetMeasurementSnapshot());                       // лічильник «створено» лише після успіху
        var r = Assert.Single(rejected.GetMeasurementSnapshot());
        Assert.Equal("conflict", r.Tags["result"]);
        Assert.Equal("create", r.Tags["operation"]);
        Assert.Equal("failure", Assert.Single(duration.GetMeasurementSnapshot()).Tags["status"]);
    }

    [Fact]
    public async Task InfrastructureError_IsNotCountedAsBusinessRejection()
    {
        using var rejected = Collect<long>("catalog.skills.rejected");
        _inner.GetByIdAsync(1, Arg.Any<CancellationToken>()).Returns<Task<SkillDto>>(_ => throw new TimeoutException());

        await Assert.ThrowsAsync<TimeoutException>(() => _service.GetByIdAsync(1));

        Assert.Empty(rejected.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task Delete_IncrementsDeletedCounter()
    {
        using var deleted = Collect<long>("catalog.skills.deleted");
        _inner.DeleteAsync(7, Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        await _service.DeleteAsync(7);

        Assert.Equal(1, deleted.LastMeasurement!.Value);
    }
}
