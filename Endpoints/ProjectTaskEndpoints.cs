using System.Security.Claims;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Services;
using Microsoft.AspNetCore.Antiforgery;

namespace ConstructionSite.Endpoints;

public static class ProjectTaskEndpoints
{
    public static IEndpointRouteBuilder MapProjectTaskEndpoints(this IEndpointRouteBuilder routes)
    {
        var tasks = routes.MapGroup("/api/v1/companies/{companyId}/projects/{projectId}/tasks").RequireAuthorization();
        tasks.MapPost("", CreateAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        tasks.MapGet("", ListAsync);
        tasks.MapGet("/{taskId}", GetAsync);
        tasks.MapPut("/{taskId}", UpdateAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        tasks.MapPost("/{taskId}/start", StartAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        tasks.MapPost("/{taskId}/complete", CompleteAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        return routes;
    }

    private static Task<IResult> CreateAsync(string companyId, string projectId, CreateProjectTaskRequest request,
        HttpContext context, IProjectTaskService service, CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, null, context,
            (userId, company, project, _) => service.CreateAsync(userId, company, project, request, cancellationToken));

    private static Task<IResult> ListAsync(string companyId, string projectId, HttpContext context,
        IProjectTaskService service, CancellationToken cancellationToken,
        TaskStatus? status = null, Priority? priority = null, Guid? assigneeCompanyMembershipId = null) =>
        RunAsync(companyId, projectId, null, context,
            (userId, company, project, _) => service.ListAsync(userId, company, project,
                status, priority, assigneeCompanyMembershipId, cancellationToken));

    private static Task<IResult> GetAsync(string companyId, string projectId, string taskId, HttpContext context,
        IProjectTaskService service, CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, taskId, context,
            (userId, company, project, task) => service.GetAsync(userId, company, project, task, cancellationToken));

    private static Task<IResult> UpdateAsync(string companyId, string projectId, string taskId,
        UpdateProjectTaskRequest request, HttpContext context, IProjectTaskService service,
        CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, taskId, context,
            (userId, company, project, task) => service.UpdateAsync(userId, company, project, task, request, cancellationToken));

    private static Task<IResult> StartAsync(string companyId, string projectId, string taskId,
        HttpContext context, IProjectTaskService service, CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, taskId, context,
            (userId, company, project, task) => service.StartAsync(userId, company, project, task, cancellationToken));

    private static Task<IResult> CompleteAsync(string companyId, string projectId, string taskId,
        HttpContext context, IProjectTaskService service, CancellationToken cancellationToken) =>
        RunAsync(companyId, projectId, taskId, context,
            (userId, company, project, task) => service.CompleteAsync(userId, company, project, task, cancellationToken));

    private static async Task<IResult> RunAsync<T>(string companyId, string projectId, string? taskId,
        HttpContext context, Func<Guid, Guid, Guid, Guid, Task<ProjectTaskResult<T>>> operation)
    {
        if (!Guid.TryParse(companyId, out var parsedCompanyId) || !Guid.TryParse(projectId, out var parsedProjectId) ||
            (taskId is not null && !Guid.TryParse(taskId, out _))) return Results.NotFound();
        var parsedTaskId = taskId is null ? Guid.Empty : Guid.Parse(taskId);
        var userText = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userText, out var userId)) return Results.Unauthorized();
        var result = await operation(userId, parsedCompanyId, parsedProjectId, parsedTaskId);
        return result.Outcome switch
        {
            ProjectTaskOutcome.Succeeded => Results.Ok(result.Value),
            ProjectTaskOutcome.NotFound => Results.NotFound(),
            ProjectTaskOutcome.Invalid => Results.ValidationProblem(result.Errors?.ToDictionary(pair => pair.Key, pair => pair.Value)
                ?? new Dictionary<string, string[]>()),
            ProjectTaskOutcome.Conflict => Results.Conflict(new { message = "The task transition conflicts with its current state." }),
            _ => Results.Problem(title: "Task operation failed", detail: "The task operation could not be completed.",
                statusCode: StatusCodes.Status500InternalServerError)
        };
    }
}
