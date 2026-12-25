using System.Security.Claims;
using ConstructionSite.Services;

namespace ConstructionSite.Endpoints;

public static class ProjectFinancialReportEndpoints
{
    public static IEndpointRouteBuilder MapProjectFinancialReportEndpoints(this IEndpointRouteBuilder routes)
    {
        var reports = routes.MapGroup("/api/v1/companies/{companyId}/projects/{projectId}/financial-reports").RequireAuthorization();
        reports.MapGet("/overview", (string companyId, string projectId, HttpContext context, IProjectFinancialReportService service, CancellationToken token, DateOnly? fromDate = null, DateOnly? toDate = null) =>
            Run(companyId, projectId, context, (user, company, project) => service.GetOverviewAsync(user, company, project, fromDate, toDate, token)));
        reports.MapGet("/expense-breakdown", (string companyId, string projectId, HttpContext context, IProjectFinancialReportService service, CancellationToken token, DateOnly? fromDate = null, DateOnly? toDate = null) =>
            Run(companyId, projectId, context, (user, company, project) => service.GetExpenseBreakdownAsync(user, company, project, fromDate, toDate, token)));
        reports.MapGet("/payments", (string companyId, string projectId, HttpContext context, IProjectFinancialReportService service, CancellationToken token, int page = 1, int pageSize = 25, DateOnly? fromDate = null, DateOnly? toDate = null) =>
            Run(companyId, projectId, context, (user, company, project) => service.GetPaymentActivityAsync(user, company, project, fromDate, toDate, page, pageSize, token)));
        return routes;
    }

    private static async Task<IResult> Run<T>(string companyId, string projectId, HttpContext context,
        Func<Guid, Guid, Guid, Task<ProjectOperationResult<T>>> operation)
    {
        if (!Guid.TryParse(companyId, out var company) || !Guid.TryParse(projectId, out var project)) return Results.NotFound();
        if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var user)) return Results.Unauthorized();
        var result = await operation(user, company, project);
        return result.Outcome switch
        {
            ProjectOperationOutcome.Succeeded => Results.Ok(result.Value),
            ProjectOperationOutcome.NotFound => Results.NotFound(),
            ProjectOperationOutcome.Invalid => Results.ValidationProblem(result.Errors?.ToDictionary(pair => pair.Key, pair => pair.Value) ?? new Dictionary<string, string[]>()),
            _ => Results.Problem(title: "Financial report failed", detail: "The financial report could not be generated.", statusCode: 500)
        };
    }
}
