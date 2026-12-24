using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ConstructionSite;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresProjectExpenseTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task Project_manager_creates_updates_filters_pages_and_reader_can_view_scoped_expenses()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture);var manager=await tc.CreateAdditionalUserAsync();var reader=await tc.CreateAdditionalUserAsync();var c=await SeedCompany(tc,(tc.UserId,CompanyRoleCodes.Owner),(manager.UserId,CompanyRoleCodes.Member),(reader.UserId,CompanyRoleCodes.Member));var p=await SeedProject(c);var p2=await SeedProject(c);await AddProjectRole(c,p,manager.UserId,ProjectRoleCodes.ProjectManager);await AddProjectRole(c,p,reader.UserId,ProjectRoleCodes.ProjectMember);
        var first=await Create(tc,manager.Client,c,p,"Fuel for generator",ProjectExpenseCategory.Fuel,75.25m,new DateOnly(2026,12,1));var second=await Create(tc,manager.Client,c,p,"Aggregate delivery",ProjectExpenseCategory.Materials,320m,new DateOnly(2026,12,5));
        Assert.Equal("ETB",first.CurrencyCode);using var update=await Send(manager.Client,tc,HttpMethod.Put,Item(c,p,first.Id),new UpdateProjectExpenseRequest("Generator fuel",ProjectExpenseCategory.Fuel,80m,"USD",new DateOnly(2026,12,2),"Fuel Co",null,null));Assert.Equal(HttpStatusCode.OK,update.StatusCode);Assert.Equal("USD",(await Read<ProjectExpenseResponse>(update)).CurrencyCode);
        using var filtered=await manager.Client.GetAsync(Route(c,p)+"?category=Materials&fromDate=2026-12-01&toDate=2026-12-31&pageSize=1");var page=await Read<ProjectExpensesPageResponse>(filtered);Assert.Equal(1,page.TotalCount);Assert.Equal(second.Id,Assert.Single(page.Expenses).Id);
        using var searched=await manager.Client.GetAsync(Route(c,p)+"?search=generator");Assert.Equal(first.Id,Assert.Single((await Read<ProjectExpensesPageResponse>(searched)).Expenses).Id);
        using var readerRead=await reader.Client.GetAsync(Item(c,p,first.Id));Assert.Equal(HttpStatusCode.OK,readerRead.StatusCode);
        using var wrongProject=await reader.Client.GetAsync(Item(c,p2,first.Id));Assert.Equal(HttpStatusCode.NotFound,wrongProject.StatusCode);
        using var noManage=await Send(reader.Client,tc,HttpMethod.Post,Route(c,p),Create("Denied",ProjectExpenseCategory.Other,1m,new DateOnly(2026,12,2)));Assert.Equal(HttpStatusCode.NotFound,noManage.StatusCode);
    }

    [PostgresFact]
    public async Task Expense_writes_require_authentication_and_antiforgery_and_reject_invalid_or_cross_tenant_records()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture);var manager=await tc.CreateAdditionalUserAsync();var c=await SeedCompany(tc,(tc.UserId,CompanyRoleCodes.Owner),(manager.UserId,CompanyRoleCodes.Member));var p=await SeedProject(c);await AddProjectRole(c,p,manager.UserId,ProjectRoleCodes.ProjectManager);
        using var invalid=await Send(manager.Client,tc,HttpMethod.Post,Route(c,p),Create("Invalid",ProjectExpenseCategory.Fuel,0m,new DateOnly(2026,12,2)));Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
        using var noToken=await manager.Client.PostAsJsonAsync(Route(c,p),Create("No token",ProjectExpenseCategory.Fuel,4m,new DateOnly(2026,12,2)));Assert.Equal(HttpStatusCode.BadRequest,noToken.StatusCode);
        using var anon=tc.CreateAnonymousClient();using var unauth=await anon.GetAsync(Route(c,p));Assert.Equal(HttpStatusCode.Unauthorized,unauth.StatusCode);
        var expense=await Create(tc,manager.Client,c,p,"Concrete",ProjectExpenseCategory.Materials,10m,new DateOnly(2026,12,2));using var wrongCompany=await manager.Client.GetAsync(Item(Guid.NewGuid(),p,expense.Id));Assert.Equal(HttpStatusCode.NotFound,wrongCompany.StatusCode);
        await using var db=fixture.CreateDbContext();var bad=new ProjectExpense{Id=Guid.NewGuid(),CompanyId=c,ProjectId=Guid.NewGuid(),Description="Cross project",Category=ProjectExpenseCategory.Other,Amount=1m,CurrencyCode="ETB",ExpenseDate=new DateOnly(2026,12,2)};db.ProjectExpenses.Add(bad);await Assert.ThrowsAsync<DbUpdateException>(()=>db.SaveChangesAsync());
    }

    private async Task<ProjectExpenseResponse> Create(PostgresCompanyTestCase tc,HttpClient client,Guid c,Guid p,string description,ProjectExpenseCategory category,decimal amount,DateOnly date){using var response=await Send(client,tc,HttpMethod.Post,Route(c,p),Create(description,category,amount,date));Assert.Equal(HttpStatusCode.OK,response.StatusCode);return await Read<ProjectExpenseResponse>(response);}
    private static CreateProjectExpenseRequest Create(string description,ProjectExpenseCategory category,decimal amount,DateOnly date)=>new(description,category,amount,null,date,null,null,null);
    private async Task<Guid> SeedCompany(PostgresCompanyTestCase tc,params (Guid UserId,string Role)[] members){var id=Guid.NewGuid();await using var db=fixture.CreateDbContext();db.Companies.Add(new Company{Id=id,Name=$"expense {id:N}",Email=$"{id:N}@example.test",Slug=$"expense-{id:N}",CreatedByUserId=tc.UserId});foreach(var m in members){var mid=Guid.NewGuid();db.CompanyMemberships.Add(new CompanyMembership{Id=mid,CompanyId=id,UserId=m.UserId,Status=CompanyMembershipStatus.Active});db.CompanyMembershipRoles.Add(new CompanyMembershipRole{Id=Guid.NewGuid(),CompanyId=id,CompanyMembershipId=mid,CompanyRoleCode=m.Role,AssignedByUserId=tc.UserId});}await db.SaveChangesAsync();return id;}
    private async Task<Guid> SeedProject(Guid company){await using var db=fixture.CreateDbContext();var id=Guid.NewGuid();db.Projects.Add(new Project{Id=id,CompanyId=company,Code=$"E-{id:N}",Name="Expense project"});await db.SaveChangesAsync();return id;}
    private async Task AddProjectRole(Guid company,Guid project,Guid user,string role){await using var db=fixture.CreateDbContext();var membership=await db.CompanyMemberships.SingleAsync(x=>x.CompanyId==company&&x.UserId==user);db.ProjectMemberships.Add(new ProjectMembership{Id=Guid.NewGuid(),CompanyId=company,ProjectId=project,CompanyMembershipId=membership.Id,ProjectRoleCode=role});await db.SaveChangesAsync();}
    private static string Route(Guid company,Guid project)=>$"/api/v1/companies/{company}/projects/{project}/expenses";private static string Item(Guid company,Guid project,Guid id)=>Route(company,project)+$"/{id}";
    private static async Task<HttpResponseMessage> Send(HttpClient client,PostgresCompanyTestCase tc,HttpMethod method,string url,object? body=null){using var req=new HttpRequestMessage(method,url);if(body is not null)req.Content=JsonContent.Create(body);req.Headers.Add("X-CSRF-TOKEN",await tc.GetCsrfAsync(client));return await client.SendAsync(req);}
    private static async Task<T> Read<T>(HttpResponseMessage response){Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync());var options=new JsonSerializerOptions(JsonSerializerDefaults.Web);options.Converters.Add(new JsonStringEnumConverter());return(await response.Content.ReadFromJsonAsync<T>(options))!;}
}
