using System.Security.Claims;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Services;

namespace ConstructionSite.Endpoints;

public static class ProjectEquipmentEndpoints
{
    public static IEndpointRouteBuilder MapProjectEquipmentEndpoints(this IEndpointRouteBuilder routes)
    {
        var group=routes.MapGroup("/api/v1/companies/{companyId}/projects/{projectId}/equipment").RequireAuthorization();
        group.MapPost("",(string companyId,string projectId,CreateProjectEquipmentRequest request,HttpContext context,IProjectEquipmentService svc,CancellationToken token)=>Run(companyId,projectId,null,context,(u,c,p,id)=>svc.CreateAsync(u,c,p,request,token))).AddEndpointFilter<AntiforgeryEndpointFilter>();
        group.MapGet("",(string companyId,string projectId,HttpContext context,IProjectEquipmentService svc,CancellationToken token,int page=1,int pageSize=25,string? search=null,string? category=null,ProjectEquipmentStatus? status=null,bool includeArchived=false)=>Run(companyId,projectId,null,context,(u,c,p,id)=>svc.ListAsync(u,c,p,page,pageSize,search,category,status,includeArchived,token)));
        group.MapGet("/{equipmentId}",(string companyId,string projectId,string equipmentId,HttpContext context,IProjectEquipmentService svc,CancellationToken token)=>Run(companyId,projectId,equipmentId,context,(u,c,p,id)=>svc.GetAsync(u,c,p,id,token)));
        group.MapPut("/{equipmentId}",(string companyId,string projectId,string equipmentId,UpdateProjectEquipmentRequest request,HttpContext context,IProjectEquipmentService svc,CancellationToken token)=>Run(companyId,projectId,equipmentId,context,(u,c,p,id)=>svc.UpdateAsync(u,c,p,id,request,token))).AddEndpointFilter<AntiforgeryEndpointFilter>();
        group.MapPost("/{equipmentId}/status",(string companyId,string projectId,string equipmentId,ChangeProjectEquipmentStatusRequest request,HttpContext context,IProjectEquipmentService svc,CancellationToken token)=>Run(companyId,projectId,equipmentId,context,(u,c,p,id)=>svc.ChangeStatusAsync(u,c,p,id,request.Status,token))).AddEndpointFilter<AntiforgeryEndpointFilter>();
        group.MapPost("/{equipmentId}/assignments",(string companyId,string projectId,string equipmentId,AssignProjectEquipmentRequest request,HttpContext context,IProjectEquipmentService svc,CancellationToken token)=>Run(companyId,projectId,equipmentId,context,(u,c,p,id)=>svc.AssignAsync(u,c,p,id,request.WorkerId,token))).AddEndpointFilter<AntiforgeryEndpointFilter>();
        group.MapPost("/{equipmentId}/release",(string companyId,string projectId,string equipmentId,HttpContext context,IProjectEquipmentService svc,CancellationToken token)=>Run(companyId,projectId,equipmentId,context,(u,c,p,id)=>svc.ReleaseAsync(u,c,p,id,token))).AddEndpointFilter<AntiforgeryEndpointFilter>();
        group.MapGet("/{equipmentId}/assignments",(string companyId,string projectId,string equipmentId,HttpContext context,IProjectEquipmentService svc,CancellationToken token)=>Run(companyId,projectId,equipmentId,context,(u,c,p,id)=>svc.AssignmentsAsync(u,c,p,id,token)));
        group.MapPost("/{equipmentId}/maintenance",(string companyId,string projectId,string equipmentId,ProjectEquipmentMaintenanceRequest request,HttpContext context,IProjectEquipmentService svc,CancellationToken token)=>Run(companyId,projectId,equipmentId,context,(u,c,p,id)=>svc.AddMaintenanceAsync(u,c,p,id,request,token))).AddEndpointFilter<AntiforgeryEndpointFilter>();
        group.MapPost("/{equipmentId}/maintenance/{maintenanceId}/complete",(string companyId,string projectId,string equipmentId,string maintenanceId,HttpContext context,IProjectEquipmentService svc,CancellationToken token)=>Run(companyId,projectId,equipmentId,context,(u,c,p,id)=>Guid.TryParse(maintenanceId,out var mid)?svc.CompleteMaintenanceAsync(u,c,p,id,mid,token):Task.FromResult(new ProjectOperationResult<ProjectEquipmentResponse>(ProjectOperationOutcome.NotFound)))).AddEndpointFilter<AntiforgeryEndpointFilter>();
        group.MapGet("/{equipmentId}/maintenance",(string companyId,string projectId,string equipmentId,HttpContext context,IProjectEquipmentService svc,CancellationToken token)=>Run(companyId,projectId,equipmentId,context,(u,c,p,id)=>svc.MaintenanceAsync(u,c,p,id,token)));
        return routes;
    }
    private static async Task<IResult> Run<T>(string companyId,string projectId,string? itemId,HttpContext ctx,Func<Guid,Guid,Guid,Guid,Task<ProjectOperationResult<T>>> call)
    {
        if(!Guid.TryParse(companyId,out var c)||!Guid.TryParse(projectId,out var p)||(itemId is not null&&!Guid.TryParse(itemId,out _)))return Results.NotFound();
        if(!Guid.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier),out var u))return Results.Unauthorized();
        var r=await call(u,c,p,itemId is null?Guid.Empty:Guid.Parse(itemId));return r.Outcome switch{ProjectOperationOutcome.Succeeded=>Results.Ok(r.Value),ProjectOperationOutcome.NotFound=>Results.NotFound(),ProjectOperationOutcome.Invalid=>Results.ValidationProblem(r.Errors?.ToDictionary(x=>x.Key,x=>x.Value)??new()),ProjectOperationOutcome.Conflict=>Results.Conflict(new{message="An active equipment asset with that identifier already exists."}),_=>Results.Problem(title:"Equipment operation failed",statusCode:500)};
    }
}
