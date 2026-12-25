using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Audit.ProcessAuditExports;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;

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

        (first.Value.Completed, first.Value.Failed).Should().Be((1, 0));
        first.Value.Errors.Should().ContainSingle().Which.Should().BeOfType<TimeoutException>();
        healthy.Status.Should().Be(AuditExportStatus.Completed);
        broken.Status.Should().Be(AuditExportStatus.Processing);

        await handler.HandleAsync();
        var third = await handler.HandleAsync();

        (third.Value.Completed, third.Value.Failed).Should().Be((0, 1));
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

        (result.Value.Completed, result.Value.Failed).Should().Be((0, 1));
        result.Value.Errors.Should().BeEmpty("being over the limit is the requester's to solve");
        job.Status.Should().Be(AuditExportStatus.Failed);
        job.FailureReason.Should().Contain("100000");
        _chunks.Should().BeEmpty();
    }

    [Fact]
    public async Task ASaveWhoseReplyWasLost_KeepsTheFinishedFile()
    {
        var job = Job("lost-reply");
        var handler = Handler([job], _ => [], onSave: () => throw new TimeoutException("no reply"));

        var result = await handler.HandleAsync();

        result.Value.Completed.Should().Be(1);
        job.Status.Should().Be(AuditExportStatus.Completed);
        _chunks.Should().NotBeEmpty().And.HaveCount(job.ChunkCount).And.OnlyContain(c => c.FileId == job.FileId);
        _notifications.Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task AFailedAttempt_LeavesNoPiecesBehind()
    {
        var job = Job("broken");
        var handler = Handler([job], _ => [], onSave: () =>
        {
            // 存檔確實沒有成功。
            typeof(AuditExportJob).GetProperty(nameof(AuditExportJob.Status))!.SetValue(job, AuditExportStatus.Processing);
            throw new TimeoutException("not saved");
        });

        var attempt = () => handler.HandleAsync();

        await attempt.Should().ThrowAsync<TimeoutException>("recording the attempt fails as well");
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
        List<AuditExportJob> jobs, Func<string, IReadOnlyList<AuditEntry>> list, int count = 0, Action? onSave = null)
        => new(new FakeJobs(jobs, _chunks, onSave), new FakeEntries(list, count), _notifications, TimeProvider.System);

    private static AuditExportJob Job(string tenantId) => new() { Id = Guid.NewGuid(), TenantId = tenantId };

    private sealed class FakeJobs(List<AuditExportJob> jobs, List<AuditExportChunk> chunks, Action? onSave)
        : IAuditExportJobRepository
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

        public Task AppendChunkAsync(AuditExportChunk chunk, CancellationToken cancel = default)
        {
            chunks.Add(chunk);
            return Task.CompletedTask;
        }

        public Task DeleteFileAsync(Guid fileId, CancellationToken cancel = default)
        {
            chunks.RemoveAll(c => c.FileId == fileId);
            return Task.CompletedTask;
        }

        public IAsyncEnumerable<string> ReadFileAsync(Guid fileId, int chunkCount, CancellationToken cancel = default)
            => throw new NotSupportedException();

        public Task SaveChangesAsync(CancellationToken cancel = default)
        {
            onSave?.Invoke();
            return Task.CompletedTask;
        }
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
