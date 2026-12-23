using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Audit.ProcessAuditExports;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>A job that cannot be produced ends as Failed and never holds back the ones behind it.</summary>
public class AuditExportFailureTests
{
    private readonly RecordingNotificationSender _notifications = new();
    private readonly List<AuditExportChunk> _chunks = [];

    [Fact]
    public async Task AFailingJob_IsFailedAfterThreeAttempts_WithoutBlockingTheNext()
    {
        var broken = Job("broken");
        var healthy = Job("healthy");
        var handler = Handler([broken, healthy], tenantId => tenantId == "broken"
            ? throw new TimeoutException("query timed out")
            : []);

        var first = await handler.HandleAsync();

        first.Value.Should().Be(new ProcessAuditExportsResponse(1, 0));
        healthy.Status.Should().Be(AuditExportStatus.Completed);
        broken.Status.Should().Be(AuditExportStatus.Processing);

        await handler.HandleAsync();
        var third = await handler.HandleAsync();

        third.Value.Should().Be(new ProcessAuditExportsResponse(0, 1));
        broken.Status.Should().Be(AuditExportStatus.Failed);
        broken.FailureReason.Should().Contain("TimeoutException").And.NotContain("query timed out");
        _notifications.Sent.Should().ContainSingle().Which.TenantId.Should().Be("healthy");
    }

    [Fact]
    public async Task AJobOverTheEntryLimit_FailsAtOnceWithTheReason()
    {
        var job = Job("large");
        var handler = Handler([job], _ => [], count: ProcessAuditExportsHandler.MaxEntries + 1);

        var result = await handler.HandleAsync();

        result.Value.Should().Be(new ProcessAuditExportsResponse(0, 1));
        job.Status.Should().Be(AuditExportStatus.Failed);
        job.FailureReason.Should().Contain("100000");
        _chunks.Should().BeEmpty();
    }

    [Fact]
    public async Task OneRound_TakesOneJobPerTenantBeforeAnyTenantsNext()
    {
        var order = new List<string>();
        var handler = Handler([Job("a"), Job("a"), Job("a"), Job("b"), Job("c"), Job("b")], tenantId =>
        {
            order.Add(tenantId);
            return [];
        });

        await handler.HandleAsync();

        order.Should().Equal("a", "b", "c", "a", "b", "a");
    }

    private ProcessAuditExportsHandler Handler(
        List<AuditExportJob> jobs, Func<string, IReadOnlyList<AuditEntry>> list, int count = 0)
        => new(new FakeJobs(jobs, _chunks), new FakeEntries(list, count), _notifications, TimeProvider.System);

    private static AuditExportJob Job(string tenantId) => new() { Id = Guid.NewGuid(), TenantId = tenantId };

    private sealed class FakeJobs(List<AuditExportJob> jobs, List<AuditExportChunk> chunks) : IAuditExportJobRepository
    {
        public Task<bool> TryAddAsync(
            AuditExportJob job, int maxProcessing, CancellationToken cancel = default)
            => throw new NotSupportedException();

        public Task<AuditExportJob?> GetAsync(Guid id, string tenantId, CancellationToken cancel = default)
            => Task.FromResult(jobs.SingleOrDefault(j => j.Id == id));

        public Task<IReadOnlyList<PendingAuditExport>> GetPendingAsync(CancellationToken cancel = default)
            => Task.FromResult<IReadOnlyList<PendingAuditExport>>([
                .. jobs.Where(j => j.Status == AuditExportStatus.Processing)
                    .Select(j => new PendingAuditExport(j.Id, j.TenantId))]);

        public Task<AuditExportJob?> ReloadAsync(Guid id, CancellationToken cancel = default)
            => Task.FromResult(jobs.SingleOrDefault(j => j.Id == id));

        public Task AppendChunkAsync(Guid id, int sequence, string content, CancellationToken cancel = default)
        {
            chunks.Add(new AuditExportChunk { JobId = id, Sequence = sequence, Content = content });
            return Task.CompletedTask;
        }

        public Task DeleteChunksAsync(Guid id, CancellationToken cancel = default)
        {
            chunks.RemoveAll(c => c.JobId == id);
            return Task.CompletedTask;
        }

        public IAsyncEnumerable<string> ReadChunksAsync(Guid id) => throw new NotSupportedException();

        public Task SaveChangesAsync(CancellationToken cancel = default) => Task.CompletedTask;
    }

    private sealed class FakeEntries(Func<string, IReadOnlyList<AuditEntry>> list, int count) : IAuditEntryRepository
    {
        public Task<bool> ExistsAsync(Guid eventId, CancellationToken cancel = default)
            => Task.FromResult(false);

        public Task<AuditSearchResult> SearchAsync(
            AuditSearchCriteria criteria, CancellationToken cancel = default)
            => Task.FromResult(new AuditSearchResult([], 0));

        public Task<int> CountUpToAsync(AuditFilter filter, int limit, CancellationToken cancel = default)
            => Task.FromResult(count);

        public Task<IReadOnlyList<AuditEntry>> ListAsync(
            AuditFilter filter, AuditCursor? after, int take, CancellationToken cancel = default)
            => Task.FromResult(list(filter.TenantId));

        public Task<bool> AppendAsync(AuditEntry entry, CancellationToken cancel = default)
            => Task.FromResult(true);
    }
}
