using System.Security.Claims;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Services;
using Microsoft.AspNetCore.Antiforgery;

namespace ConstructionSite.Endpoints;

public static class ProjectEndpoints
{
    public static IEndpointRouteBuilder MapProjectEndpoints(this IEndpointRouteBuilder routes)
    {
        var companyProjects = routes.MapGroup("/api/v1/companies/{companyId}/projects").RequireAuthorization();
        companyProjects.MapPost("", CreateAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        companyProjects.MapGet("", ListAsync);
        companyProjects.MapGet("/{projectId}", GetAsync);
        companyProjects.MapPut("/{projectId}", UpdateAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        companyProjects.MapPost("/{projectId}/members", AddMemberAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        companyProjects.MapDelete("/{projectId}/members/{companyMembershipId:guid}", RemoveMemberAsync)
            .AddEndpointFilter<AntiforgeryEndpointFilter>();
        return routes;
    }

    private static Task<IResult> CreateAsync(string companyId, CreateProjectRequest request, HttpContext context,
        IProjectService projects, CancellationToken cancellationToken) =>
        RunAsync(companyId, null, context,
            (userId, parsedCompanyId, _) => projects.CreateAsync(userId, parsedCompanyId, request, cancellationToken));

    private static Task<IResult> ListAsync(string companyId, HttpContext context, IProjectService projects,
        CancellationToken cancellationToken) =>
        RunAsync(companyId, null, context,
            (userId, parsedCompanyId, _) => projects.ListAsync(userId, parsedCompanyId, cancellationToken));

    private static Task<IResult> GetAsync(string companyId, string projectId, HttpContext context,
        IProjectService projects, CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, context,
            (userId, parsedCompanyId, parsedProjectId) => projects.GetAsync(userId, parsedCompanyId, parsedProjectId, cancellationToken));

    private static Task<IResult> UpdateAsync(string companyId, string projectId, UpdateProjectRequest request,
        HttpContext context, IProjectService projects, CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, context,
            (userId, parsedCompanyId, parsedProjectId) => projects.UpdateAsync(userId, parsedCompanyId, parsedProjectId, request, cancellationToken));

    private static Task<IResult> AddMemberAsync(string companyId, string projectId, ProjectMembershipRequest request,
        HttpContext context, IProjectService projects, CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, context,
            (userId, parsedCompanyId, parsedProjectId) => projects.AddMemberAsync(userId, parsedCompanyId, parsedProjectId, request, cancellationToken));

    private static Task<IResult> RemoveMemberAsync(string companyId, string projectId, Guid companyMembershipId,
        HttpContext context, IProjectService projects, CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, context,
            (userId, parsedCompanyId, parsedProjectId) => projects.RemoveMemberAsync(userId, parsedCompanyId, parsedProjectId, companyMembershipId, cancellationToken));

    private static async Task<IResult> RunAsync<T>(string companyId, string? projectId, HttpContext context,
        Func<Guid, Guid, Guid, Task<ProjectOperationResult<T>>> operation)
    {
        if (!Guid.TryParse(companyId, out var parsedCompanyId) ||
            (projectId is not null && !Guid.TryParse(projectId, out _))) return Results.NotFound();
        var parsedProjectId = projectId is null ? Guid.Empty : Guid.Parse(projectId);
        var userText = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userText, out var userId)) return Results.Unauthorized();
        var result = await operation(userId, parsedCompanyId, parsedProjectId);
        return result.Outcome switch
        {
            ProjectOperationOutcome.Succeeded => Results.Ok(result.Value),
            ProjectOperationOutcome.NotFound => Results.NotFound(),
            ProjectOperationOutcome.Invalid => Results.ValidationProblem(result.Errors?.ToDictionary(pair => pair.Key, pair => pair.Value)
                ?? new Dictionary<string, string[]>()),
            ProjectOperationOutcome.Conflict => Results.Conflict(new { message = "The project operation conflicts with current data." }),
            _ => Results.Problem(title: "Project operation failed", detail: "The project operation could not be completed.",
                statusCode: StatusCodes.Status500InternalServerError)
        };
    }
}
