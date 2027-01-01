using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.AssignScopeOwner;
using ApiKeyManagement.TeamAccess.ChangeAdmins;
using ApiKeyManagement.TeamAccess.Contracts;
using ApiKeyManagement.TeamAccess.DecideAccessGrant;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TeamAccess.Queries;
using ApiKeyManagement.TeamAccess.RegisterScope;
using ApiKeyManagement.TeamAccess.RegisterTeam;
using ApiKeyManagement.TeamAccess.RequestAccess;
using ApiKeyManagement.TeamAccess.ReviewScope;
using ApiKeyManagement.TeamAccess.RevokeAccessGrant;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.TeamAccess;

public static class TeamAccessModule
{
    // 只列本 BC 獨有的碼；共用碼由 SharedWeb 內建（ADR-031 §2）。
    private static readonly FailureStatusMap FailureStatuses = new(new Dictionary<string, FailureStatus>
    {
        [ConsumerValidationFailureCodes.TenantNotFound] = new(StatusCodes.Status404NotFound, "Tenant Not Found"),
        [ConsumerValidationFailureCodes.ConsumerNotFound] = new(StatusCodes.Status404NotFound, "Consumer Not Found"),
        [ConsumerValidationFailureCodes.TenantSuspended] = new(StatusCodes.Status403Forbidden, "Tenant Suspended"),
        [TeamFailureCodes.ScopeInActiveGrant] = new(StatusCodes.Status409Conflict, "Scope In Active Grant"),
        [TeamFailureCodes.ScopeInUse] = new(StatusCodes.Status409Conflict, "Scope In Use"),
        [TeamFailureCodes.ScopeNameDuplicate] = new(StatusCodes.Status409Conflict, "Scope Name Duplicate"),
        [TeamFailureCodes.ScopePendingLimitExceeded] =
            new(StatusCodes.Status409Conflict, "Scope Pending Limit Exceeded"),
        [TeamFailureCodes.NameDuplicate] = new(StatusCodes.Status409Conflict, "Team Name Duplicate"),
        [TeamFailureCodes.ConsumerAlreadyLinked] =
            new(StatusCodes.Status409Conflict, "Team Consumer Already Linked"),
        [AccessGrantFailureCodes.AlreadyExists] = new(StatusCodes.Status409Conflict, "Access Grant Already Exists"),
        [AccessGrantFailureCodes.ScopeNotOwnedByProvider] =
            new(StatusCodes.Status422UnprocessableEntity, "Scope Not Owned By Provider"),
    });

    public static IServiceCollection AddTeamAccessModule(this IServiceCollection services)
    {
        services.AddSingleton(FailureStatuses);
        services.AddSingleton(TeamAccessErrorGuide.Instance);
        services.AddScoped<IRegisterTeamHandler, RegisterTeamHandler>();
        services.AddScoped<IChangeAdminsHandler, ChangeAdminsHandler>();
        services.AddScoped<IRegisterScopeHandler, RegisterScopeHandler>();
        services.AddScoped<IAssignScopeOwnerHandler, AssignScopeOwnerHandler>();
        services.AddScoped<IApproveScopeHandler, ApproveScopeHandler>();
        services.AddScoped<IRejectScopeHandler, RejectScopeHandler>();
        services.AddScoped<ISignatureRequirementHandler, SignatureRequirementHandler>();
        services.AddScoped<IScopeRegistrationQueryHandler, ScopeRegistrationQueryHandler>();
        services.AddScoped<ITeamQueryHandler, TeamQueryHandler>();
        services.AddScoped<IRequestAccessHandler, RequestAccessHandler>();
        services.AddScoped<IAccessGrantWorkflowHandler, AccessGrantWorkflowHandler>();
        services.AddScoped<IRevokeAccessGrantHandler, RevokeAccessGrantHandler>();
        services.AddScoped<IAccessGrantQueryHandler, AccessGrantQueryHandler>();
        services.AddScoped<ITeamDirectory, TeamDirectory>();
        services.AddScoped<IAccessGrantValidator, AccessGrantValidator>();
        return services;
    }

    public static IEndpointRouteBuilder MapTeamAccessEndpoints(this IEndpointRouteBuilder app)
    {
        RegisterTeamEndpoint.Map(app);
        ChangeAdminsEndpoint.Map(app);
        RegisterScopeEndpoint.Map(app);
        AssignScopeOwnerEndpoint.Map(app);
        ReviewScopeEndpoints.Map(app);
        SignatureRequirementEndpoint.Map(app);
        TeamQueryEndpoints.Map(app);
        ScopeRegistrationQueryEndpoints.Map(app);
        RequestAccessEndpoint.Map(app);
        AccessGrantWorkflowEndpoints.Map(app);
        RevokeAccessGrantEndpoint.Map(app);
        AccessGrantQueryEndpoints.Map(app);
        return app;
    }
}
