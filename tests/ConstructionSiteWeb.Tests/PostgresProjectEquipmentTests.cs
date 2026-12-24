using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ConstructionSite;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresProjectEquipmentTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task Equipment_crud_filters_pagination_duplicate_identifiers_and_archive_reuse()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture); var mgr=await tc.CreateAdditionalUserAsync(); var c=await Company(tc,(tc.UserId,CompanyRoleCodes.Owner),(mgr.UserId,CompanyRoleCodes.Member)); var p=await Project(c); await Manager(c,p,mgr.UserId);
        var one=await Create(tc,mgr.Client,c,p,"Excavator","EQ-1"); var two=await Create(tc,mgr.Client,c,p,"Loader","EQ-2");
        using var duplicate=await Send(mgr.Client,tc,HttpMethod.Post,Route(c,p),Request("Duplicate","EQ-1")); Assert.Equal(HttpStatusCode.Conflict,duplicate.StatusCode);
        using var update=await Send(mgr.Client,tc,HttpMethod.Put,Item(c,p,one.Id),Request("Excavator XL","EQ-3")); Assert.Equal(HttpStatusCode.OK,update.StatusCode);
        using var list=await mgr.Client.GetAsync(Route(c,p)+"?search=loader&page=1&pageSize=1"); var page=await Read<ProjectEquipmentPageResponse>(list); Assert.Single(page.Equipment); Assert.Equal(two.Id,page.Equipment[0].Id); Assert.Equal(1,page.TotalCount);
        using var get=await mgr.Client.GetAsync(Item(c,p,one.Id)); Assert.Equal("Excavator XL",(await Read<ProjectEquipmentResponse>(get)).Name);
        await using(var db=fixture.CreateDbContext()){var row=await db.ProjectEquipment.SingleAsync(x=>x.Id==one.Id);row.ArchivedAtUtc=DateTime.UtcNow;await db.SaveChangesAsync();}
        var reuse=await Create(tc,mgr.Client,c,p,"Replacement","EQ-3"); Assert.NotEqual(one.Id,reuse.Id);
    }

    [PostgresFact]
    public async Task Project_company_permission_authentication_and_antiforgery_are_scoped()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture); var mgr=await tc.CreateAdditionalUserAsync();var member=await tc.CreateAdditionalUserAsync();var c=await Company(tc,(tc.UserId,CompanyRoleCodes.Owner),(mgr.UserId,CompanyRoleCodes.Member),(member.UserId,CompanyRoleCodes.Member));var p=await Project(c);var p2=await Project(c);await Manager(c,p,mgr.UserId);var equipment=await Create(tc,mgr.Client,c,p,"Crane","C-1");
        using var otherProject=await member.Client.GetAsync(Item(c,p2,equipment.Id));Assert.Equal(HttpStatusCode.NotFound,otherProject.StatusCode);
        using var noPermission=await Send(member.Client,tc,HttpMethod.Post,Route(c,p),Request("No","N-1"));Assert.Equal(HttpStatusCode.NotFound,noPermission.StatusCode);
        using var otherCompany=await mgr.Client.GetAsync(Item(Guid.NewGuid(),p,equipment.Id));Assert.Equal(HttpStatusCode.NotFound,otherCompany.StatusCode);
        using var anon=tc.CreateAnonymousClient();using var unauth=await anon.GetAsync(Route(c,p));Assert.Equal(HttpStatusCode.Unauthorized,unauth.StatusCode);
        using var noCsrf=await mgr.Client.PostAsJsonAsync(Route(c,p),Request("No token","N-2"));Assert.Equal(HttpStatusCode.BadRequest,noCsrf.StatusCode);
    }

    [PostgresFact]
    public async Task Assign_release_reassign_and_history_are_consistent_and_cross_project_workers_rejected()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture);var mgr=await tc.CreateAdditionalUserAsync();var c=await Company(tc,(tc.UserId,CompanyRoleCodes.Owner),(mgr.UserId,CompanyRoleCodes.Member));var p=await Project(c);var p2=await Project(c);await Manager(c,p,mgr.UserId);await Manager(c,p2,mgr.UserId);var equipment=await Create(tc,mgr.Client,c,p,"Forklift","F-1");var worker=await Worker(tc,mgr.Client,c,p,"A");var wrong=await Worker(tc,mgr.Client,c,p2,"B");
        using var invalid=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,equipment.Id)+"/assignments",new AssignProjectEquipmentRequest(wrong.Id));Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
        using var assigned=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,equipment.Id)+"/assignments",new AssignProjectEquipmentRequest(worker.Id));Assert.Equal(HttpStatusCode.OK,assigned.StatusCode);
        using var duplicate=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,equipment.Id)+"/assignments",new AssignProjectEquipmentRequest(worker.Id));Assert.Equal(HttpStatusCode.BadRequest,duplicate.StatusCode);
        using var release=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,equipment.Id)+"/release");Assert.Equal(HttpStatusCode.OK,release.StatusCode);
        using var reassign=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,equipment.Id)+"/assignments",new AssignProjectEquipmentRequest(worker.Id));Assert.Equal(HttpStatusCode.OK,reassign.StatusCode);
        using var history=await mgr.Client.GetAsync(Item(c,p,equipment.Id)+"/assignments");var records=await Read<List<ProjectEquipmentAssignmentResponse>>(history);Assert.Equal(2,records.Count);Assert.Single(records,x=>x.ReleasedAtUtc is null);
    }

    [PostgresFact]
    public async Task Maintenance_completion_blocks_assignment_and_retirement_blocks_assignment()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture);var mgr=await tc.CreateAdditionalUserAsync();var c=await Company(tc,(tc.UserId,CompanyRoleCodes.Owner),(mgr.UserId,CompanyRoleCodes.Member));var p=await Project(c);await Manager(c,p,mgr.UserId);var eq=await Create(tc,mgr.Client,c,p,"Pump","P-1");var worker=await Worker(tc,mgr.Client,c,p,"A");
        using var maintenance=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,eq.Id)+"/maintenance",new ProjectEquipmentMaintenanceRequest("Repair","Seal replacement",DateOnly.FromDateTime(DateTime.UtcNow),50,"Service Co",null));Assert.Equal(HttpStatusCode.OK,maintenance.StatusCode);var maint=await Read<ProjectEquipmentResponse>(maintenance);
        using var blocked=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,eq.Id)+"/assignments",new AssignProjectEquipmentRequest(worker.Id));Assert.Equal(HttpStatusCode.BadRequest,blocked.StatusCode);
        await using var db=fixture.CreateDbContext();var mid=await db.ProjectEquipmentMaintenance.Where(x=>x.EquipmentId==eq.Id).Select(x=>x.Id).SingleAsync();
        using var completed=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,eq.Id)+$"/maintenance/{mid}/complete");Assert.Equal(HttpStatusCode.OK,completed.StatusCode);
        using var assign=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,eq.Id)+"/assignments",new AssignProjectEquipmentRequest(worker.Id));Assert.Equal(HttpStatusCode.OK,assign.StatusCode);
        using var release=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,eq.Id)+"/release");Assert.Equal(HttpStatusCode.OK,release.StatusCode);
        using var retire=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,eq.Id)+"/status",new ChangeProjectEquipmentStatusRequest(ProjectEquipmentStatus.Retired));Assert.Equal(HttpStatusCode.OK,retire.StatusCode);
        using var retiredAssign=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,eq.Id)+"/assignments",new AssignProjectEquipmentRequest(worker.Id));Assert.Equal(HttpStatusCode.BadRequest,retiredAssign.StatusCode);
        using var history=await mgr.Client.GetAsync(Item(c,p,eq.Id)+"/maintenance");Assert.Single(await Read<List<ProjectEquipmentMaintenanceResponse>>(history));
    }

    [PostgresFact]
    public async Task Concurrent_assignments_only_allow_one_and_database_protects_history_and_constraints()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture);var mgr=await tc.CreateAdditionalUserAsync();var c=await Company(tc,(tc.UserId,CompanyRoleCodes.Owner),(mgr.UserId,CompanyRoleCodes.Member));var p=await Project(c);await Manager(c,p,mgr.UserId);var eq=await Create(tc,mgr.Client,c,p,"Compactor","CP-1");var w1=await Worker(tc,mgr.Client,c,p,"A");var w2=await Worker(tc,mgr.Client,c,p,"B");
        var a=Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,eq.Id)+"/assignments",new AssignProjectEquipmentRequest(w1.Id));var b=Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,eq.Id)+"/assignments",new AssignProjectEquipmentRequest(w2.Id));using var ra=await a;using var rb=await b;Assert.Single(new[]{ra.StatusCode,rb.StatusCode},x=>x==HttpStatusCode.OK);Assert.Single(new[]{ra.StatusCode,rb.StatusCode},x=>x==HttpStatusCode.BadRequest||x==HttpStatusCode.Conflict);
        await using var db=fixture.CreateDbContext();var aid=await db.ProjectEquipmentAssignments.Where(x=>x.EquipmentId==eq.Id).Select(x=>x.Id).SingleAsync();var row=await db.ProjectEquipmentAssignments.SingleAsync(x=>x.Id==aid);row.WorkerId=Guid.NewGuid();var updateError=await Record.ExceptionAsync(()=>db.SaveChangesAsync());Assert.NotNull(updateError);db.ChangeTracker.Clear();
        var pg=await Assert.ThrowsAsync<PostgresException>(async()=>await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"ProjectEquipmentAssignments\" WHERE \"Id\"={aid}"));Assert.Equal("55000",pg.SqlState);
        await using var verify=fixture.CreateDbContext();Assert.Single(await verify.ProjectEquipmentAssignments.Where(x=>x.EquipmentId==eq.Id).ToListAsync());
        var invalidState=new ProjectEquipment{Id=Guid.NewGuid(),CompanyId=c,ProjectId=p,Name="bad",Category="bad",Status=(ProjectEquipmentStatus)99,Condition=ProjectEquipmentCondition.Good};verify.ProjectEquipment.Add(invalidState);var constraint=await Record.ExceptionAsync(()=>verify.SaveChangesAsync());Assert.NotNull(constraint);
    }

    [PostgresFact]
    public async Task Maintenance_history_rejects_direct_update_and_delete_but_allows_completion()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture);var mgr=await tc.CreateAdditionalUserAsync();var c=await Company(tc,(tc.UserId,CompanyRoleCodes.Owner),(mgr.UserId,CompanyRoleCodes.Member));var p=await Project(c);await Manager(c,p,mgr.UserId);var eq=await Create(tc,mgr.Client,c,p,"Truck","T-1");using var response=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,eq.Id)+"/maintenance",new ProjectEquipmentMaintenanceRequest("Service","Oil",DateOnly.FromDateTime(DateTime.UtcNow),null,null,null));Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        await using var db=fixture.CreateDbContext();var id=await db.ProjectEquipmentMaintenance.Where(x=>x.EquipmentId==eq.Id).Select(x=>x.Id).SingleAsync();var row=await db.ProjectEquipmentMaintenance.SingleAsync(x=>x.Id==id);row.Description="tampered";var error=await Record.ExceptionAsync(()=>db.SaveChangesAsync());Assert.NotNull(error);db.ChangeTracker.Clear();var pg=await Assert.ThrowsAsync<PostgresException>(async()=>await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"ProjectEquipmentMaintenance\" WHERE \"Id\"={id}"));Assert.Equal("55000",pg.SqlState);await using var verify=fixture.CreateDbContext();Assert.Equal("Oil",await verify.ProjectEquipmentMaintenance.Where(x=>x.Id==id).Select(x=>x.Description).SingleAsync());
    }

    [PostgresFact]
    public async Task Transaction_scoped_cleanup_authorization_is_pair_scoped_and_direct_delete_remains_blocked()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture);var mgr=await tc.CreateAdditionalUserAsync();var c=await Company(tc,(tc.UserId,CompanyRoleCodes.Owner),(mgr.UserId,CompanyRoleCodes.Member));var p=await Project(c);await Manager(c,p,mgr.UserId);var eq=await Create(tc,mgr.Client,c,p,"Service truck","ST-1");
        using var response=await Send(mgr.Client,tc,HttpMethod.Post,Item(c,p,eq.Id)+"/maintenance",new ProjectEquipmentMaintenanceRequest("Service","Oil",DateOnly.FromDateTime(DateTime.UtcNow),null,null,null));Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        await using var db=fixture.CreateDbContext();var maintenanceId=await db.ProjectEquipmentMaintenance.Where(x=>x.EquipmentId==eq.Id).Select(x=>x.Id).SingleAsync();
        await using(var tx=await db.Database.BeginTransactionAsync())
        {
            var scope=$"{c:D}:{p:D}";
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('construction_site.equipment_cleanup_scope', {scope}, true)");
            var deleted=await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"ProjectEquipmentMaintenance\" WHERE \"Id\"={maintenanceId}");
            Assert.Equal(1,deleted);
            await tx.RollbackAsync();
        }
        await using(var verify=fixture.CreateDbContext())Assert.True(await verify.ProjectEquipmentMaintenance.AnyAsync(x=>x.Id==maintenanceId));
        var blocked=await Assert.ThrowsAsync<PostgresException>(async()=>await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"ProjectEquipmentMaintenance\" WHERE \"Id\"={maintenanceId}"));
        Assert.Equal("55000",blocked.SqlState);
    }

    private async Task<ProjectEquipmentResponse> Create(PostgresCompanyTestCase tc,HttpClient client,Guid c,Guid p,string name,string asset){using var r=await Send(client,tc,HttpMethod.Post,Route(c,p),Request(name,asset));Assert.Equal(HttpStatusCode.OK,r.StatusCode);return await Read<ProjectEquipmentResponse>(r);}
    private async Task<ProjectWorkerResponse> Worker(PostgresCompanyTestCase tc,HttpClient client,Guid c,Guid p,string name){using var r=await Send(client,tc,HttpMethod.Post,$"/api/v1/companies/{c}/projects/{p}/workers",new CreateProjectWorkerRequest(name,null,null,"Operator",null));Assert.Equal(HttpStatusCode.OK,r.StatusCode);return await Read<ProjectWorkerResponse>(r);}
    private static CreateProjectEquipmentRequest Request(string name,string asset)=>new(name,"Plant",null,asset,"Maker","Model",null,100m,ProjectEquipmentCondition.Good,null);
    private async Task<Guid> Company(PostgresCompanyTestCase tc,params (Guid UserId,string Role)[] users){var id=Guid.NewGuid();await using var db=fixture.CreateDbContext();db.Companies.Add(new Company{Id=id,Name=$"equipment {id:N}",Email=$"{id:N}@example.test",Slug=$"equip-{id:N}",CreatedByUserId=tc.UserId});foreach(var u in users){var mid=Guid.NewGuid();db.CompanyMemberships.Add(new CompanyMembership{Id=mid,CompanyId=id,UserId=u.UserId,Status=CompanyMembershipStatus.Active});db.CompanyMembershipRoles.Add(new CompanyMembershipRole{Id=Guid.NewGuid(),CompanyId=id,CompanyMembershipId=mid,CompanyRoleCode=u.Role,AssignedByUserId=tc.UserId});}await db.SaveChangesAsync();return id;}
    private async Task<Guid> Project(Guid c){await using var db=fixture.CreateDbContext();var p=Guid.NewGuid();db.Projects.Add(new ConstructionSite.Project{Id=p,CompanyId=c,Code=$"E-{p:N}",Name="Equipment project"});await db.SaveChangesAsync();return p;}
    private async Task Manager(Guid c,Guid p,Guid user){await using var db=fixture.CreateDbContext();var m=await db.CompanyMemberships.SingleAsync(x=>x.CompanyId==c&&x.UserId==user);db.ProjectMemberships.Add(new ProjectMembership{Id=Guid.NewGuid(),CompanyId=c,ProjectId=p,CompanyMembershipId=m.Id,ProjectRoleCode=ProjectRoleCodes.ProjectManager});await db.SaveChangesAsync();}
    private static string Route(Guid c,Guid p)=>$"/api/v1/companies/{c}/projects/{p}/equipment";private static string Item(Guid c,Guid p,Guid e)=>Route(c,p)+$"/{e}";
    private static async Task<HttpResponseMessage> Send(HttpClient client,PostgresCompanyTestCase tc,HttpMethod method,string url,object? body=null){using var req=new HttpRequestMessage(method,url);if(body is not null)req.Content=JsonContent.Create(body);req.Headers.Add("X-CSRF-TOKEN",await tc.GetCsrfAsync(client));return await client.SendAsync(req);}
    private static async Task<T> Read<T>(HttpResponseMessage r){Assert.True(r.IsSuccessStatusCode,await r.Content.ReadAsStringAsync());var o=new JsonSerializerOptions(JsonSerializerDefaults.Web);o.Converters.Add(new JsonStringEnumConverter());return (await r.Content.ReadFromJsonAsync<T>(o))!;}
}
