using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using NSubstitute;
using UserSkills.Bll.Dtos;
using UserSkills.Api.Metrics;
using UserSkills.Bll.Services;
using UserSkills.Domain.Exceptions;

namespace UserSkills.Tests;

public class MeteredUserSkillServiceTests : IDisposable
{
    private readonly ServiceProvider _provider = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly IUserSkillService _inner = Substitute.For<IUserSkillService>();
    private readonly MeteredUserSkillService _service;

    public MeteredUserSkillServiceTests() =>
        _service = new MeteredUserSkillService(_inner,
            new UserSkillsMetrics(_provider.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>()));

    public void Dispose() => _provider.Dispose();

    private MetricCollector<T> Collect<T>(string name) where T : struct =>
        new(_provider.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>(), "UserSkills.Api", name);

    [Theory]
    [InlineData("Offer")]
    [InlineData("Want")]
    public async Task Create_CountsByType(string type)
    {
        using var created = Collect<long>("userskills.created");
        _inner.CreateAsync(Arg.Any<Guid>(), Arg.Any<CreateUserSkillDto>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<UserSkillDto>(null!));

        await _service.CreateAsync(Guid.NewGuid(), new CreateUserSkillDto { Type = type });

        Assert.Equal(type, created.LastMeasurement!.Tags["userskill.type"]);
    }

    [Fact]
    public async Task ChangeStatus_CountsByNewStatus()
    {
        using var changed = Collect<long>("userskills.status_changed");
        _inner.ChangeStatusAsync(Arg.Any<Guid>(), 1, Arg.Any<ChangeStatusDto>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<RowVersionDto>(null!));

        await _service.ChangeStatusAsync(Guid.NewGuid(), 1, new ChangeStatusDto { NewStatus = "Paused" });

        Assert.Equal("Paused", changed.LastMeasurement!.Tags["userskill.status"]);
    }

    [Fact]
    public async Task BusinessConflict_IsRejected_AndDoesNotCountCreation()
    {
        using var created = Collect<long>("userskills.created");
        using var rejected = Collect<long>("userskills.rejected");
        _inner.CreateAsync(Arg.Any<Guid>(), Arg.Any<CreateUserSkillDto>(), Arg.Any<CancellationToken>())
            .Returns<Task<UserSkillDto>>(_ => throw new BusinessConflictException("duplicate"));

        await Assert.ThrowsAsync<BusinessConflictException>(() =>
            _service.CreateAsync(Guid.NewGuid(), new CreateUserSkillDto { Type = "Offer" }));

        Assert.Empty(created.GetMeasurementSnapshot());
        Assert.Equal("conflict", Assert.Single(rejected.GetMeasurementSnapshot()).Tags["result"]);
    }
}
