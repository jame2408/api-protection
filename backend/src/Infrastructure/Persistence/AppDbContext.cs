using System.Text.Json;
using System.Text.Json.Serialization;
using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Infrastructure.Events;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Domain.Events;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace ApiKeyManagement.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options), ITenantQueryContext
{
    // JsonStringEnumConverter: keeps outbox payload enum fields ("type": "User") aligned with
    // the HTTP wire format (Program.cs), so a value like Actor.Type isn't silently serialized
    // as a numeric index (Actor schema, api-spec.md §3). No existing event record has an enum
    // field, so this is additive — existing outbox payload assertions are unaffected.
    internal static readonly JsonSerializerOptions OutboxPayloadOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    internal const string RotationCorrelationId = "RotationCorrelationId";

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<ApiKeyUsage> ApiKeyUsage => Set<ApiKeyUsage>();
    public DbSet<KeyNotice> KeyNotices => Set<KeyNotice>();
    public DbSet<KeyNoticeScanState> KeyNoticeScanStates => Set<KeyNoticeScanState>();
    public DbSet<AccessPolicy.Domain.AccessPolicy> AccessPolicies => Set<AccessPolicy.Domain.AccessPolicy>();
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Consumer> Consumers => Set<Consumer>();
    public DbSet<ScopeRegistryEntry> ScopeRegistryEntries => Set<ScopeRegistryEntry>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<SignatureNonce> SignatureNonces => Set<SignatureNonce>();
    public DbSet<RevokedToken> RevokedTokens => Set<RevokedToken>();
    public DbSet<PlatformSettings> PlatformSettings => Set<PlatformSettings>();
    public DbSet<UserSignOut> UserSignOuts => Set<UserSignOut>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<AuditPurgeReport> AuditPurgeReports => Set<AuditPurgeReport>();
    public DbSet<AuditExportJob> AuditExportJobs => Set<AuditExportJob>();
    public DbSet<AuditExportChunk> AuditExportChunks => Set<AuditExportChunk>();
    public DbSet<SecurityEventRecord> SecurityEvents => Set<SecurityEventRecord>();

    public DbSet<DetectionRule> DetectionRules => Set<DetectionRule>();
    public DbSet<SecurityAlert> SecurityAlerts => Set<SecurityAlert>();
    public DbSet<SecurityAlertSettings> SecurityAlertSettings => Set<SecurityAlertSettings>();
    public DbSet<SecurityEventAlert> SecurityEventAlerts => Set<SecurityEventAlert>();
    public DbSet<UsageBaseline> UsageBaselines => Set<UsageBaseline>();
    public DbSet<UsageMinuteBucket> UsageMinuteBuckets => Set<UsageMinuteBucket>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();
    public DbSet<LockRequestDeadLetter> LockRequestDeadLetters => Set<LockRequestDeadLetter>();

    public DbSet<Team> Teams => Set<Team>();
    public DbSet<AccessGrant> AccessGrants => Set<AccessGrant>();

    // ITenantQueryContext implementation
    IQueryable<Tenant> ITenantQueryContext.Tenants => Tenants;
    IQueryable<Consumer> ITenantQueryContext.Consumers => Consumers;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        JsonbFunctions.Register(modelBuilder);
    }

    /// <summary>
    /// ADR-020 §2: harvest domain events from tracked aggregates into the outbox
    /// in the same transaction as their own state change, then clear them so they
    /// are never re-harvested on a later SaveChanges call within the same scope.
    /// </summary>
    // CA1725 wants this override's parameter renamed to match DbContext's own
    // `cancellationToken` declaration; repo convention (naming.guide.md) requires
    // `cancel` on every CancellationToken parameter, so the analyzer is suppressed
    // for this single override instead of breaking that convention.
#pragma warning disable CA1725
    public override async Task<int> SaveChangesAsync(CancellationToken cancel = default)
    {
        HarvestDomainEventsIntoOutbox();
        return await base.SaveChangesAsync(cancel);
    }
#pragma warning restore CA1725

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureAuditTrailIsAppendOnly();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

#pragma warning disable CA1725
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancel = default)
    {
        EnsureAuditTrailIsAppendOnly();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancel);
    }
#pragma warning restore CA1725

    // WORM 的第一層；繞過 ChangeTracker 的操作由資料庫 trigger 擋下。
    // 走到這裡代表程式錯誤而非業務情境，所以用例外。
    private void EnsureAuditTrailIsAppendOnly()
    {
        foreach (var entry in ChangeTracker.Entries<AuditEntry>())
        {
            if (entry.State == EntityState.Modified)
                throw new InvalidOperationException("審計記錄不可修改");
            if (entry.State == EntityState.Deleted)
                throw new InvalidOperationException("審計記錄不可刪除");
        }
    }

    private void HarvestDomainEventsIntoOutbox()
    {
        var entries = ChangeTracker.Entries<IHasDomainEvents>()
            .Where(entry => entry.Entity.DomainEvents.Count > 0)
            .ToList();

        if (entries.Count == 0)
            return;

        // Pooled context: the constructor may only take options, so resolve from the provider.
        var metadata = this.GetService<IEventMetadataAccessor>().Current;
        var actor = JsonSerializer.Serialize(metadata.Actor, OutboxPayloadOptions);
        var context = JsonSerializer.Serialize(metadata.Context, OutboxPayloadOptions);

        foreach (var entry in entries)
        {
            // scope 以名稱為主鍵，沒有 Id 屬性。
            var key = entry.Metadata.FindPrimaryKey()!.Properties[0].Name;
            var aggregateId = entry.Property(key).CurrentValue?.ToString() ?? string.Empty;
            var tenantId = entry.Metadata.FindProperty("TenantId") is null
                ? null
                : entry.Property("TenantId").CurrentValue?.ToString();

            foreach (var domainEvent in entry.Entity.DomainEvents)
            {
                var correlationId = CorrelationIdOf(domainEvent, entry.Entity, metadata.CorrelationId);
                OutboxMessages.Add(new OutboxMessage
                {
                    EventId = domainEvent.EventId,
                    EventType = domainEvent.GetType().Name,
                    AggregateId = aggregateId,
                    AggregateType = entry.Metadata.ClrType.Name,
                    TenantId = (domainEvent as ITenantScopedEvent)?.TenantId ?? tenantId,
                    Actor = actor,
                    CorrelationId = correlationId,
                    CausationId = metadata.CausationId,
                    Context = context,
                    OccurredAt = domainEvent.OccurredAt,
                    Payload = JsonSerializer.Serialize(domainEvent, domainEvent.GetType(), OutboxPayloadOptions),
                    CreatedAt = DateTimeOffset.UtcNow,
                });
            }

            entry.Entity.ClearDomainEvents();
        }
    }

    // integration spec §3：寬限期到期與發起它的輪替是同一條業務流程，即使相隔數天、由背景工作觸發。
    private Guid CorrelationIdOf(IDomainEvent domainEvent, IHasDomainEvents aggregate, Guid current)
    {
        switch (domainEvent)
        {
            case KeyRotationInitiated:
                Entry(aggregate).Property(RotationCorrelationId).CurrentValue = current;
                return current;
            case KeyGracePeriodExpired:
                return Entry(aggregate).Property(RotationCorrelationId).CurrentValue as Guid? ?? current;
            default:
                return current;
        }
    }
}
