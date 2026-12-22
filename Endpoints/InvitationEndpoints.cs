using System.Security.Claims;
using ConstructionSite.Contracts.Invitations;
using ConstructionSite.Services;

namespace ConstructionSite.Endpoints;

public static class InvitationEndpoints
{
    public static IEndpointRouteBuilder MapInvitationEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/api/v1/invitations/accept", AcceptAsync)
            .RequireAuthorization()
            .AddEndpointFilter<AntiforgeryEndpointFilter>();
        return routes;
    }

    private static async Task<IResult> AcceptAsync(
        AcceptCompanyInvitationRequest request,
        HttpContext context,
        ICompanyInvitationAcceptanceService invitations,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Results.Unauthorized();

        var result = await invitations.AcceptAsync(userId, request.Token, cancellationToken);
        if (result.Outcome == CompanyInvitationAcceptanceOutcome.Accepted)
            return Results.Ok(new AcceptCompanyInvitationResponse(
                result.CompanyId!.Value,
                CompanyMembershipStatus.Active,
                result.MembershipRoleCodes ?? []));

        if (result.Outcome == CompanyInvitationAcceptanceOutcome.AccountUnavailable)
            return Results.Problem(title: "Account unavailable", detail: "The invitation could not be accepted.", statusCode: StatusCodes.Status403Forbidden);

        if (result.Outcome == CompanyInvitationAcceptanceOutcome.Failed)
            return Results.Problem(title: "Invitation acceptance failed", detail: "The invitation could not be accepted. Please try again later.", statusCode: StatusCodes.Status500InternalServerError);

        return Results.Problem(title: "Invitation unavailable", detail: "The invitation could not be accepted.", statusCode: StatusCodes.Status400BadRequest);
    }
}
