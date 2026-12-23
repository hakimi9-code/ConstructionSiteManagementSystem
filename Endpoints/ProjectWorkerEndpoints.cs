using System.Security.Claims;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Services;
using Microsoft.AspNetCore.Antiforgery;

namespace ConstructionSite.Endpoints;

public static class ProjectWorkerEndpoints
{
    public static IEndpointRouteBuilder MapProjectWorkerEndpoints(this IEndpointRouteBuilder routes)
    {
        var workers = routes.MapGroup("/api/v1/companies/{companyId}/projects/{projectId}/workers")
            .RequireAuthorization();
        workers.MapPost("", CreateAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        workers.MapGet("", ListAsync);
        workers.MapGet("/{workerId}", GetAsync);
        workers.MapPut("/{workerId}", UpdateAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        workers.MapPatch("/{workerId}/status", ChangeStatusAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        workers.MapPost("/{workerId}/archive", ArchiveAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        return routes;
    }

    private static Task<IResult> CreateAsync(string companyId, string projectId,
        CreateProjectWorkerRequest request, HttpContext context, IProjectWorkerService workers,
        CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, null, context,
            (userId, company, project, _) => workers.CreateAsync(userId, company, project, request, cancellationToken));

    private static Task<IResult> ListAsync(string companyId, string projectId, HttpContext context,
        IProjectWorkerService workers, CancellationToken cancellationToken,
        int page = 1, int pageSize = 20, string? search = null, ProjectWorkerStatus? status = null,
        string? jobTitle = null, bool includeArchived = false) =>
        RunAsync(companyId, projectId, null, context,
            (userId, company, project, _) => workers.ListAsync(userId, company, project,
                page, pageSize, search, status, jobTitle, includeArchived, cancellationToken));

    private static Task<IResult> GetAsync(string companyId, string projectId, string workerId,
        HttpContext context, IProjectWorkerService workers, CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, workerId, context,
            (userId, company, project, worker) => workers.GetAsync(userId, company, project, worker, cancellationToken));

    private static Task<IResult> UpdateAsync(string companyId, string projectId, string workerId,
        UpdateProjectWorkerRequest request, HttpContext context, IProjectWorkerService workers,
        CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, workerId, context,
            (userId, company, project, worker) => workers.UpdateAsync(userId, company, project, worker, request, cancellationToken));

    private static Task<IResult> ChangeStatusAsync(string companyId, string projectId, string workerId,
        ChangeProjectWorkerStatusRequest request, HttpContext context, IProjectWorkerService workers,
        CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, workerId, context,
            (userId, company, project, worker) => workers.ChangeStatusAsync(userId, company, project,
                worker, request.Status, cancellationToken));

    private static Task<IResult> ArchiveAsync(string companyId, string projectId, string workerId,
        HttpContext context, IProjectWorkerService workers, CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, workerId, context,
            (userId, company, project, worker) => workers.ArchiveAsync(userId, company, project, worker, cancellationToken));

    private static async Task<IResult> RunAsync<T>(string companyId, string projectId, string? workerId,
        HttpContext context, Func<Guid, Guid, Guid, Guid, Task<ProjectOperationResult<T>>> operation)
    {
        if (!Guid.TryParse(companyId, out var parsedCompanyId) || !Guid.TryParse(projectId, out var parsedProjectId) ||
            (workerId is not null && !Guid.TryParse(workerId, out _))) return Results.NotFound();
        var parsedWorkerId = workerId is null ? Guid.Empty : Guid.Parse(workerId);
        var userText = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userText, out var userId)) return Results.Unauthorized();
        var result = await operation(userId, parsedCompanyId, parsedProjectId, parsedWorkerId);
        return result.Outcome switch
        {
            ProjectOperationOutcome.Succeeded => Results.Ok(result.Value),
            ProjectOperationOutcome.NotFound => Results.NotFound(),
            ProjectOperationOutcome.Invalid => Results.ValidationProblem(result.Errors?.ToDictionary(pair => pair.Key, pair => pair.Value)
                ?? new Dictionary<string, string[]>()),
            ProjectOperationOutcome.Conflict => Results.Conflict(new { message = "A worker with that email already exists in this project." }),
            _ => Results.Problem(title: "Worker operation failed", detail: "The worker operation could not be completed.",
                statusCode: StatusCodes.Status500InternalServerError)
        };
    }
}
