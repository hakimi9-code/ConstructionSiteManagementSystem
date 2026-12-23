using System.Security.Claims;
using ConstructionSite.Contracts.Companies;
using ConstructionSite.Data;
using ConstructionSite.Services;
using Microsoft.AspNetCore.Antiforgery;

namespace ConstructionSite.Endpoints;

public static class CompanyEndpoints
{
    public static IEndpointRouteBuilder MapCompanyEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGroup("/api/v1/companies")
            .RequireAuthorization()
            .MapGet("", ListAsync)
            .RequireAuthorization();

        routes.MapGroup("/api/v1/companies")
            .RequireAuthorization()
            .MapGet("/{companyId}", GetDetailsAsync)
            .RequireAuthorization();

        routes.MapGroup("/api/v1/companies")
            .RequireAuthorization()
            .MapGet("/{companyId}/members", ListMembersAsync)
            .RequireAuthorization();

        routes.MapGroup("/api/v1/companies")
            .RequireAuthorization()
            .MapPut("/{companyId}", UpdateAsync)
            .RequireAuthorization()
            .AddEndpointFilter<AntiforgeryEndpointFilter>();

        routes.MapGroup("/api/v1/companies")
            .RequireAuthorization()
            .MapPost("", CreateAsync)
            .AddEndpointFilter<AntiforgeryEndpointFilter>();

        routes.MapGroup("/api/v1/companies")
            .RequireAuthorization()
            .MapPost("/{companyId}/invitations", CreateInvitationAsync)
            .AddEndpointFilter<AntiforgeryEndpointFilter>();

        routes.MapGroup("/api/v1/companies")
            .RequireAuthorization()
            .MapPost("/{companyId}/ownership-transfer", TransferOwnershipAsync)
            .AddEndpointFilter<AntiforgeryEndpointFilter>();

        var memberManagement = routes.MapGroup("/api/v1/companies/{companyId}/members/{membershipId}")
            .RequireAuthorization()
            .AddEndpointFilter<AntiforgeryEndpointFilter>();
        memberManagement.MapPost("/promote-admin", PromoteToAdminAsync);
        memberManagement.MapPost("/demote-admin", DemoteToMemberAsync);
        memberManagement.MapPost("/suspend", SuspendMemberAsync);
        memberManagement.MapPost("/remove", RemoveMemberAsync);
        return routes;
    }

    private static async Task<IResult> TransferOwnershipAsync(
        string companyId,
        TransferCompanyOwnershipRequest request,
        HttpContext context,
        ICompanyOwnershipTransferService ownership,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(companyId, out var parsedCompanyId)) return Results.NotFound();
        if (request.RecipientMembershipId == Guid.Empty)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["RecipientMembershipId"] = ["A recipient membership ID is required."]
            });

        var userIdText = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdText, out var userId)) return Results.Unauthorized();

        var result = await ownership.TransferAsync(
            userId, parsedCompanyId, request.RecipientMembershipId, cancellationToken);
        return result.Outcome switch
        {
            CompanyOwnershipTransferOutcome.Transferred => Results.Ok(result.Transfer),
            CompanyOwnershipTransferOutcome.NotFound => Results.NotFound(),
            CompanyOwnershipTransferOutcome.TemporarilyUnavailable => Results.Problem(
                title: "Ownership transfer unavailable",
                detail: "The ownership transfer could not be completed. Retry the request.",
                statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => Results.Problem(
                title: "Ownership transfer failed",
                detail: "The ownership transfer could not be completed.",
                statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    private static Task<IResult> PromoteToAdminAsync(
        string companyId, string membershipId, HttpContext context,
        ICompanyMembershipManagementService memberships, CancellationToken cancellationToken) =>
        ManageMembershipAsync(companyId, membershipId, context, memberships,
            memberships.PromoteToAdminAsync, cancellationToken);

    private static Task<IResult> DemoteToMemberAsync(
        string companyId, string membershipId, HttpContext context,
        ICompanyMembershipManagementService memberships, CancellationToken cancellationToken) =>
        ManageMembershipAsync(companyId, membershipId, context, memberships,
            memberships.DemoteToMemberAsync, cancellationToken);

    private static Task<IResult> SuspendMemberAsync(
        string companyId, string membershipId, HttpContext context,
        ICompanyMembershipManagementService memberships, CancellationToken cancellationToken) =>
        ManageMembershipAsync(companyId, membershipId, context, memberships,
            memberships.SuspendOrdinaryMemberAsync, cancellationToken);

    private static Task<IResult> RemoveMemberAsync(
        string companyId, string membershipId, HttpContext context,
        ICompanyMembershipManagementService memberships, CancellationToken cancellationToken) =>
        ManageMembershipAsync(companyId, membershipId, context, memberships,
            memberships.RemoveOrdinaryMemberAsync, cancellationToken);

    private static async Task<IResult> ManageMembershipAsync(
        string companyId,
        string membershipId,
        HttpContext context,
        ICompanyMembershipManagementService memberships,
        Func<Guid, Guid, Guid, CancellationToken, Task<CompanyMembershipManagementResult>> operation,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(companyId, out var parsedCompanyId) ||
            !Guid.TryParse(membershipId, out var parsedMembershipId))
            return Results.NotFound();

        var userIdText = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdText, out var userId)) return Results.Unauthorized();

        var result = await operation(userId, parsedCompanyId, parsedMembershipId, cancellationToken);
        return result.Outcome switch
        {
            CompanyMembershipManagementOutcome.Updated => Results.Ok(result.Membership),
            CompanyMembershipManagementOutcome.NotFound => Results.NotFound(),
            CompanyMembershipManagementOutcome.TemporarilyUnavailable => Results.Problem(
                title: "Membership change unavailable",
                detail: "The membership change could not be completed. Retry the request.",
                statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => Results.Problem(
                title: "Membership change failed",
                detail: "The membership change could not be completed.",
                statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        ICompanyAccessService companies,
        CancellationToken cancellationToken)
    {
        var userIdText = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdText, out var userId)) return Results.Unauthorized();

        var result = await companies.ListForUserAsync(userId, cancellationToken);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetDetailsAsync(
        string companyId,
        HttpContext context,
        ICompanyPermissionEvaluator permissions,
        ICompanyAccessService companies,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(companyId, out var parsedCompanyId)) return Results.NotFound();

        var userIdText = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdText, out var userId)) return Results.Unauthorized();

        var allowed = await permissions.HasPermissionAsync(
            userId,
            parsedCompanyId,
            CompanyPermissionCodes.Read,
            cancellationToken);
        if (!allowed) return Results.NotFound();

        var company = await companies.GetDetailsForActiveMemberAsync(userId, parsedCompanyId, cancellationToken);
        return company is null ? Results.NotFound() : Results.Ok(company);
    }

    private static async Task<IResult> ListMembersAsync(
        string companyId,
        HttpContext context,
        ICompanyPermissionEvaluator permissions,
        ICompanyAccessService companies,
        CancellationToken cancellationToken,
        int? page = null,
        int? pageSize = null)
    {
        if (!Guid.TryParse(companyId, out var parsedCompanyId)) return Results.NotFound();

        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 20;
        if (requestedPage < 1 || requestedPageSize < 1 || requestedPageSize > 100 ||
            (long)(requestedPage - 1) * requestedPageSize > int.MaxValue)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["pagination"] = ["Page must be positive and pageSize must be between 1 and 100."]
            });

        var userIdText = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdText, out var userId)) return Results.Unauthorized();

        var allowed = await permissions.HasPermissionAsync(
            userId,
            parsedCompanyId,
            CompanyPermissionCodes.MembersRead,
            cancellationToken);
        if (!allowed) return Results.NotFound();

        var result = await companies.GetMembersForActiveCallerAsync(
            userId,
            parsedCompanyId,
            requestedPage,
            requestedPageSize,
            cancellationToken);
        return result is null ? Results.NotFound() : Results.Ok(result);
    }

    private static async Task<IResult> UpdateAsync(
        string companyId,
        UpdateCompanyRequest request,
        HttpContext context,
        ICompanyPermissionEvaluator permissions,
        ICompanyProfileService profiles,
        ICompanyAccessService companies,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(companyId, out var parsedCompanyId)) return Results.NotFound();
        if (request.ConcurrencyToken is null)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["ConcurrencyToken"] = ["The company version retrieved by the client is required."]
            });

        var createRequest = new CreateCompanyRequest(request.Name, request.ContactEmail, request.Address, request.PhoneNumber);
        if (!CompanyRequestCanonicalizer.TryNormalize(createRequest, out var normalized, out var errors))
            return Results.ValidationProblem(errors);

        var userIdText = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdText, out var userId)) return Results.Unauthorized();

        var allowed = await permissions.HasPermissionAsync(
            userId,
            parsedCompanyId,
            CompanyPermissionCodes.Update,
            cancellationToken);
        if (!allowed) return Results.NotFound();

        var outcome = await profiles.UpdateAsync(
            userId,
            parsedCompanyId,
            normalized!,
            request.ConcurrencyToken.Value,
            cancellationToken);
        return outcome switch
        {
            CompanyProfileUpdateOutcome.Updated => await GetUpdatedResponseAsync(
                companies, userId, parsedCompanyId, cancellationToken),
            CompanyProfileUpdateOutcome.NotFound => Results.NotFound(),
            CompanyProfileUpdateOutcome.Conflict => Results.Conflict(new { message = "The company profile changed. Retrieve the latest version and retry your update." }),
            _ => Results.Problem(
                title: "Company profile update failed",
                detail: "The company profile could not be updated.",
                statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    private static async Task<IResult> GetUpdatedResponseAsync(
        ICompanyAccessService companies,
        Guid userId,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var company = await companies.GetDetailsForActiveMemberAsync(userId, companyId, cancellationToken);
        return company is null ? Results.NotFound() : Results.Ok(company);
    }

    private static async Task<IResult> CreateAsync(
        CreateCompanyRequest request,
        HttpContext context,
        ICompanyCreationService companies,
        CancellationToken cancellationToken)
    {
        var key = context.Request.Headers["Idempotency-Key"].ToString();
        if (!CompanyRequestCanonicalizer.IsCanonicalUuidV4(key))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Idempotency-Key"] = ["A canonical lowercase UUID v4 Idempotency-Key is required."]
            });

        if (!CompanyRequestCanonicalizer.TryNormalize(request, out var normalized, out var errors))
            return Results.ValidationProblem(errors);

        var userIdText = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdText, out var userId)) return Results.Unauthorized();

        var result = await companies.CreateAsync(userId, key, normalized!, cancellationToken);
        return result.Outcome switch
        {
            CompanyCreationOutcome.Created => Results.Json(result.Company, statusCode: StatusCodes.Status201Created),
            CompanyCreationOutcome.Replay => Results.Ok(result.Company),
            CompanyCreationOutcome.Conflict => Results.Conflict(new { message = "This Idempotency-Key was already used for a different request." }),
            CompanyCreationOutcome.UserUnavailable => Results.Unauthorized(),
            _ => Results.Problem(
                title: "Company creation failed",
                detail: "The company could not be created. Retry with the same Idempotency-Key.",
                statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    private static async Task<IResult> CreateInvitationAsync(
        string companyId,
        CreateCompanyInvitationRequest request,
        HttpContext context,
        ICompanyInvitationService invitations,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(companyId, out var parsedCompanyId)) return Results.NotFound();
        var userIdText = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdText, out var userId)) return Results.Unauthorized();

        var result = await invitations.CreateAsync(userId, parsedCompanyId, request.Email, cancellationToken);
        return result.Outcome switch
        {
            CompanyInvitationCreationOutcome.Created => Results.Json(result.Invitation, statusCode: StatusCodes.Status201Created),
            CompanyInvitationCreationOutcome.InvalidEmail => Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Email"] = ["Enter a valid email address no longer than 256 characters."]
            }),
            CompanyInvitationCreationOutcome.NotFound => Results.NotFound(),
            CompanyInvitationCreationOutcome.ActiveMember => Results.Conflict(new { message = "An active member already uses this email address." }),
            CompanyInvitationCreationOutcome.PendingInvitation => Results.Conflict(new { message = "A pending invitation already exists for this email address." }),
            CompanyInvitationCreationOutcome.DeliveryFailed => Results.Problem(
                title: "Invitation delivery failed",
                detail: "The invitation could not be sent. No invitation was created.",
                statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => Results.Problem(
                title: "Invitation creation failed",
                detail: "The invitation could not be created.",
                statusCode: StatusCodes.Status500InternalServerError)
        };
    }
}
