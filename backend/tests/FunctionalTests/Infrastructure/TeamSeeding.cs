using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Seeds a team with its consumer; callers own SaveChangesAsync.</summary>
public static class TeamSeeding
{
    public static Team AddSeedTeam(
        this FunctionalTestContext ctx, string name, string consumerId, string adminSubject)
    {
        var db = ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        ctx.AddSeedConsumer(consumerId, ctx.CurrentTenantId);
        var team = Team.Register(ctx.CurrentTenantId, name, consumerId, [adminSubject], DateTimeOffset.UtcNow);
        // seed 的事件是雜訊，場景只斷言操作本身發出的事件。
        team.ClearDomainEvents();
        db.Teams.Add(team);

        return team;
    }

    /// <summary>Seeds a grant already in <paramref name="status"/>; callers own SaveChangesAsync.</summary>
    public static AccessGrant AddSeedGrant(
        this FunctionalTestContext ctx, Team provider, Team consumer, string scope, AccessGrantStatus status)
    {
        var db = ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        var grant = AccessGrant.Request(provider, consumer, [scope], "seed", DateTimeOffset.UtcNow);
        grant.ClearDomainEvents();
        db.AccessGrants.Add(grant);
        db.Entry(grant).Property(g => g.Status).CurrentValue = status;
        ctx.CurrentGrantId = grant.Id;

        return grant;
    }
}
