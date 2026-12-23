using System.Security.Claims;
using ConstructionSite;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Services;
using Microsoft.AspNetCore.Antiforgery;

namespace ConstructionSite.Endpoints;

public static class ProjectMaterialEndpoints
{
    public static IEndpointRouteBuilder MapProjectMaterialEndpoints(this IEndpointRouteBuilder routes)
    {
        var materials = routes.MapGroup("/api/v1/companies/{companyId}/projects/{projectId}/materials").RequireAuthorization();
        materials.MapPost("", CreateAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        materials.MapGet("", ListAsync);
        materials.MapGet("/{materialId}", GetAsync);
        materials.MapPut("/{materialId}", UpdateAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        materials.MapPost("/{materialId}/archive", ArchiveAsync).AddEndpointFilter<AntiforgeryEndpointFilter>();
        materials.MapPost("/{materialId}/receipts", (string companyId, string projectId, string materialId, ProjectMaterialStockRequest request, HttpContext context, IProjectMaterialService service, CancellationToken token) => MoveAsync(companyId, projectId, materialId, ProjectMaterialMovementType.Receipt, request, context, service, token)).AddEndpointFilter<AntiforgeryEndpointFilter>();
        materials.MapPost("/{materialId}/issues", (string companyId, string projectId, string materialId, ProjectMaterialStockRequest request, HttpContext context, IProjectMaterialService service, CancellationToken token) => MoveAsync(companyId, projectId, materialId, ProjectMaterialMovementType.Issue, request, context, service, token)).AddEndpointFilter<AntiforgeryEndpointFilter>();
        materials.MapPost("/{materialId}/adjustments", (string companyId, string projectId, string materialId, ProjectMaterialStockRequest request, HttpContext context, IProjectMaterialService service, CancellationToken token) => MoveAsync(companyId, projectId, materialId, ProjectMaterialMovementType.Adjustment, request, context, service, token)).AddEndpointFilter<AntiforgeryEndpointFilter>();
        materials.MapGet("/{materialId}/movements", MovementsAsync);
        return routes;
    }

    private static Task<IResult> CreateAsync(string companyId, string projectId, CreateProjectMaterialRequest request, HttpContext context, IProjectMaterialService service, CancellationToken token) =>
        RunAsync(companyId, projectId, null, context, (user, company, project, _) => service.CreateAsync(user, company, project, request, token));

    private static Task<IResult> ListAsync(string companyId, string projectId, HttpContext context, IProjectMaterialService service, CancellationToken token,
        int page = 1, int pageSize = 25, string? search = null, string? category = null, bool? lowStock = null, bool includeArchived = false) =>
        RunAsync(companyId, projectId, null, context, (user, company, project, _) => service.ListAsync(user, company, project, page, pageSize, search, category, lowStock, includeArchived, token));

    private static Task<IResult> GetAsync(string companyId, string projectId, string materialId, HttpContext context, IProjectMaterialService service, CancellationToken token) =>
        RunAsync(companyId, projectId, materialId, context, (user, company, project, material) => service.GetAsync(user, company, project, material, token));

    private static Task<IResult> UpdateAsync(string companyId, string projectId, string materialId, UpdateProjectMaterialRequest request, HttpContext context, IProjectMaterialService service, CancellationToken token) =>
        RunAsync(companyId, projectId, materialId, context, (user, company, project, material) => service.UpdateAsync(user, company, project, material, request, token));

    private static Task<IResult> ArchiveAsync(string companyId, string projectId, string materialId, HttpContext context, IProjectMaterialService service, CancellationToken token) =>
        RunAsync(companyId, projectId, materialId, context, (user, company, project, material) => service.ArchiveAsync(user, company, project, material, token));

    private static Task<IResult> MoveAsync(string companyId, string projectId, string materialId, ProjectMaterialMovementType type, ProjectMaterialStockRequest request, HttpContext context, IProjectMaterialService service, CancellationToken token) =>
        RunAsync(companyId, projectId, materialId, context, (user, company, project, material) => service.MoveStockAsync(user, company, project, material, type, request, token));

    private static Task<IResult> MovementsAsync(string companyId, string projectId, string materialId, HttpContext context, IProjectMaterialService service, CancellationToken token, int page = 1, int pageSize = 25) =>
        RunAsync(companyId, projectId, materialId, context, (user, company, project, material) => service.ListMovementsAsync(user, company, project, material, page, pageSize, token));

    private static async Task<IResult> RunAsync<T>(string companyId, string projectId, string? materialId, HttpContext context,
        Func<Guid, Guid, Guid, Guid, Task<ProjectOperationResult<T>>> operation)
    {
        if (!Guid.TryParse(companyId, out var company) || !Guid.TryParse(projectId, out var project) || (materialId is not null && !Guid.TryParse(materialId, out _))) return Results.NotFound();
        if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var user)) return Results.Unauthorized();
        var id = materialId is null ? Guid.Empty : Guid.Parse(materialId);
        var result = await operation(user, company, project, id);
        return result.Outcome switch
        {
            ProjectOperationOutcome.Succeeded => Results.Ok(result.Value),
            ProjectOperationOutcome.NotFound => Results.NotFound(),
            ProjectOperationOutcome.Invalid => Results.ValidationProblem(result.Errors?.ToDictionary(pair => pair.Key, pair => pair.Value) ?? new Dictionary<string, string[]>()),
            ProjectOperationOutcome.Conflict => Results.Conflict(new { message = "An active material with that name already exists in this project." }),
            _ => Results.Problem(title: "Material operation failed", detail: "The material operation could not be completed.", statusCode: 500)
        };
    }
}
