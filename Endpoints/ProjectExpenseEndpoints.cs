using System.Security.Claims;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Services;

namespace ConstructionSite.Endpoints;

public static class ProjectExpenseEndpoints
{
    public static IEndpointRouteBuilder MapProjectExpenseEndpoints(this IEndpointRouteBuilder routes)
    {
        var expenses = routes.MapGroup("/api/v1/companies/{companyId}/projects/{projectId}/expenses").RequireAuthorization();
        expenses.MapPost("", (string companyId, string projectId, CreateProjectExpenseRequest request, HttpContext context, IProjectExpenseService service, CancellationToken token) =>
            RunAsync(companyId, projectId, null, context, (user, company, project, _) => service.CreateAsync(user, company, project, request, token)))
            .AddEndpointFilter<AntiforgeryEndpointFilter>();
        expenses.MapGet("", (string companyId, string projectId, HttpContext context, IProjectExpenseService service, CancellationToken token,
            int page = 1, int pageSize = 25, string? search = null, ProjectExpenseCategory? category = null,
            DateOnly? fromDate = null, DateOnly? toDate = null) =>
            RunAsync(companyId, projectId, null, context, (user, company, project, _) => service.ListAsync(user, company, project, page, pageSize, search, category, fromDate, toDate, token)));
        expenses.MapGet("/{expenseId}", (string companyId, string projectId, string expenseId, HttpContext context, IProjectExpenseService service, CancellationToken token) =>
            RunAsync(companyId, projectId, expenseId, context, (user, company, project, id) => service.GetAsync(user, company, project, id, token)));
        expenses.MapPut("/{expenseId}", (string companyId, string projectId, string expenseId, UpdateProjectExpenseRequest request, HttpContext context, IProjectExpenseService service, CancellationToken token) =>
            RunAsync(companyId, projectId, expenseId, context, (user, company, project, id) => service.UpdateAsync(user, company, project, id, request, token)))
            .AddEndpointFilter<AntiforgeryEndpointFilter>();
        return routes;
    }

    private static async Task<IResult> RunAsync<T>(string companyId, string projectId, string? expenseId, HttpContext context,
        Func<Guid, Guid, Guid, Guid, Task<ProjectOperationResult<T>>> operation)
    {
        if (!Guid.TryParse(companyId, out var company) || !Guid.TryParse(projectId, out var project) || (expenseId is not null && !Guid.TryParse(expenseId, out _))) return Results.NotFound();
        if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var user)) return Results.Unauthorized();
        var result = await operation(user, company, project, expenseId is null ? Guid.Empty : Guid.Parse(expenseId));
        return result.Outcome switch
        {
            ProjectOperationOutcome.Succeeded => Results.Ok(result.Value),
            ProjectOperationOutcome.NotFound => Results.NotFound(),
            ProjectOperationOutcome.Invalid => Results.ValidationProblem(result.Errors?.ToDictionary(pair => pair.Key, pair => pair.Value) ?? new Dictionary<string, string[]>()),
            _ => Results.Problem(title: "Expense operation failed", detail: "The expense operation could not be completed.", statusCode: 500)
        };
    }
}
