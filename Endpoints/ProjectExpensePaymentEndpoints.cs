using System.Security.Claims;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Services;

namespace ConstructionSite.Endpoints;

public static class ProjectExpensePaymentEndpoints
{
    public static IEndpointRouteBuilder MapProjectExpensePaymentEndpoints(this IEndpointRouteBuilder routes)
    {
        var payments = routes.MapGroup("/api/v1/companies/{companyId}/projects/{projectId}/expenses/{expenseId}/payments").RequireAuthorization();
        payments.MapPost("", (string companyId, string projectId, string expenseId, RecordProjectExpensePaymentRequest request, HttpContext context, IProjectExpensePaymentService service, CancellationToken token) =>
            Run(companyId, projectId, expenseId, null, context, (u,c,p,e,_) => service.RecordAsync(u,c,p,e,request,token))).AddEndpointFilter<AntiforgeryEndpointFilter>();
        payments.MapGet("", (string companyId, string projectId, string expenseId, HttpContext context, IProjectExpensePaymentService service, CancellationToken token, int page=1, int pageSize=25) =>
            Run(companyId, projectId, expenseId, null, context, (u,c,p,e,_) => service.ListAsync(u,c,p,e,page,pageSize,token)));
        payments.MapGet("/{paymentId}", (string companyId, string projectId, string expenseId, string paymentId, HttpContext context, IProjectExpensePaymentService service, CancellationToken token) =>
            Run(companyId, projectId, expenseId, paymentId, context, (u,c,p,e,pay) => service.GetAsync(u,c,p,e,pay,token)));
        payments.MapPost("/{paymentId}/reversals", (string companyId, string projectId, string expenseId, string paymentId, ReverseProjectExpensePaymentRequest request, HttpContext context, IProjectExpensePaymentService service, CancellationToken token) =>
            Run(companyId, projectId, expenseId, paymentId, context, (u,c,p,e,pay) => service.ReverseAsync(u,c,p,e,pay,request,token))).AddEndpointFilter<AntiforgeryEndpointFilter>();
        return routes;
    }

    private static async Task<IResult> Run<T>(string companyId,string projectId,string expenseId,string? paymentId,HttpContext context,
        Func<Guid,Guid,Guid,Guid,Guid,Task<ProjectOperationResult<T>>> operation)
    {
        if(!Guid.TryParse(companyId,out var company)||!Guid.TryParse(projectId,out var project)||!Guid.TryParse(expenseId,out var expense)||(paymentId is not null&&!Guid.TryParse(paymentId,out _)))return Results.NotFound();
        if(!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier),out var user))return Results.Unauthorized();
        var result=await operation(user,company,project,expense,paymentId is null?Guid.Empty:Guid.Parse(paymentId));
        return result.Outcome switch{ProjectOperationOutcome.Succeeded=>Results.Ok(result.Value),ProjectOperationOutcome.NotFound=>Results.NotFound(),ProjectOperationOutcome.Invalid=>Results.ValidationProblem(result.Errors?.ToDictionary(p=>p.Key,p=>p.Value)??new Dictionary<string,string[]>()),ProjectOperationOutcome.Conflict=>Results.Conflict(new{message="The payment conflicts with the current expense payment state."}),_=>Results.Problem(title:"Expense payment operation failed",detail:"The payment operation could not be completed.",statusCode:500)};
    }
}
