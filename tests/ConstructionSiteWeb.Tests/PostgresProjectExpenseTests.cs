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
        using var recorded=await Send(manager.Client,tc,HttpMethod.Post,Payments(c,p,first.Id),new RecordProjectExpensePaymentRequest(10m,new DateOnly(2026,12,3),ProjectExpensePaymentMethod.Cash,null,null));Assert.Equal(HttpStatusCode.OK,recorded.StatusCode);
        using var readerPayments=await reader.Client.GetAsync(Payments(c,p,first.Id));Assert.Equal(HttpStatusCode.OK,readerPayments.StatusCode);Assert.Equal(10m,(await Read<ProjectExpensePaymentsPageResponse>(readerPayments)).Summary.NetAmountPaid);
        using var readerWrite=await Send(reader.Client,tc,HttpMethod.Post,Payments(c,p,first.Id),new RecordProjectExpensePaymentRequest(1m,new DateOnly(2026,12,3),ProjectExpensePaymentMethod.Cash,null,null));Assert.Equal(HttpStatusCode.NotFound,readerWrite.StatusCode);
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
        var expense=await Create(tc,manager.Client,c,p,"Concrete",ProjectExpenseCategory.Materials,10m,new DateOnly(2026,12,2));using var wrongCompany=await manager.Client.GetAsync(Item(Guid.NewGuid(),p,expense.Id));Assert.Equal(HttpStatusCode.NotFound,wrongCompany.StatusCode);using var hiddenPayments=await manager.Client.GetAsync(Payments(Guid.NewGuid(),p,expense.Id));Assert.Equal(HttpStatusCode.NotFound,hiddenPayments.StatusCode);
        await using var db=fixture.CreateDbContext();var bad=new ProjectExpense{Id=Guid.NewGuid(),CompanyId=c,ProjectId=Guid.NewGuid(),Description="Cross project",Category=ProjectExpenseCategory.Other,Amount=1m,CurrencyCode="ETB",ExpenseDate=new DateOnly(2026,12,2)};db.ProjectExpenses.Add(bad);await Assert.ThrowsAsync<DbUpdateException>(()=>db.SaveChangesAsync());
    }

    [PostgresFact]
    public async Task Partial_full_overpayment_reversal_and_immutable_payment_history_are_enforced()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture);var manager=await tc.CreateAdditionalUserAsync();var c=await SeedCompany(tc,(tc.UserId,CompanyRoleCodes.Owner),(manager.UserId,CompanyRoleCodes.Member));var p=await SeedProject(c);await AddProjectRole(c,p,manager.UserId,ProjectRoleCodes.ProjectManager);var expense=await Create(tc,manager.Client,c,p,"Concrete",ProjectExpenseCategory.Materials,100m,new DateOnly(2026,12,1));
        using var p1=await Send(manager.Client,tc,HttpMethod.Post,Payments(c,p,expense.Id),new RecordProjectExpensePaymentRequest(40m,new DateOnly(2026,12,2),ProjectExpensePaymentMethod.BankTransfer,"A",null));Assert.Equal(HttpStatusCode.OK,p1.StatusCode);var first=await Read<ProjectExpensePaymentResultResponse>(p1);Assert.Equal(ProjectExpensePaymentStatus.PartiallyPaid,first.Summary.Status);Assert.Equal(60m,first.Summary.OutstandingBalance);
        using var over=await Send(manager.Client,tc,HttpMethod.Post,Payments(c,p,expense.Id),new RecordProjectExpensePaymentRequest(61m,new DateOnly(2026,12,3),ProjectExpensePaymentMethod.Cash,null,null));Assert.Equal(HttpStatusCode.BadRequest,over.StatusCode);
        using var p2=await Send(manager.Client,tc,HttpMethod.Post,Payments(c,p,expense.Id),new RecordProjectExpensePaymentRequest(60m,new DateOnly(2026,12,4),ProjectExpensePaymentMethod.MobileMoney,null,null));var paid=await Read<ProjectExpensePaymentResultResponse>(p2);Assert.Equal(ProjectExpensePaymentStatus.Paid,paid.Summary.Status);Assert.Equal(0m,paid.Summary.OutstandingBalance);
        using var reversed=await Send(manager.Client,tc,HttpMethod.Post,Payments(c,p,expense.Id)+$"/{first.Payment.Id}/reversals",new ReverseProjectExpensePaymentRequest("Bank transfer returned"));Assert.Equal(HttpStatusCode.OK,reversed.StatusCode);var summary=await Read<ProjectExpensePaymentResultResponse>(reversed);Assert.Equal(60m,summary.Summary.NetAmountPaid);Assert.Equal(ProjectExpensePaymentStatus.PartiallyPaid,summary.Summary.Status);
        using var duplicate=await Send(manager.Client,tc,HttpMethod.Post,Payments(c,p,expense.Id)+$"/{first.Payment.Id}/reversals",new ReverseProjectExpensePaymentRequest("duplicate"));Assert.Equal(HttpStatusCode.Conflict,duplicate.StatusCode);
        using var historyResponse=await manager.Client.GetAsync(Payments(c,p,expense.Id)+"?pageSize=10");var history=await Read<ProjectExpensePaymentsPageResponse>(historyResponse);Assert.Equal(3,history.TotalCount);Assert.Equal(60m,history.Summary.NetAmountPaid);Assert.Contains(history.Payments,item=>item.ReversesPaymentId==first.Payment.Id);
        await using var db=fixture.CreateDbContext();var id=first.Payment.Id;var ex=await Assert.ThrowsAsync<Npgsql.PostgresException>(async()=>await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"ProjectExpensePayments\" SET \"Notes\"='changed' WHERE \"Id\"={id}"));Assert.Equal("55000",ex.SqlState);var del=await Assert.ThrowsAsync<Npgsql.PostgresException>(async()=>await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"ProjectExpensePayments\" WHERE \"Id\"={id}"));Assert.Equal("55000",del.SqlState);
    }

    [PostgresFact]
    public async Task Concurrent_payments_cannot_exceed_expense_and_payment_mutations_require_antiforgery()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture);var manager=await tc.CreateAdditionalUserAsync();var c=await SeedCompany(tc,(tc.UserId,CompanyRoleCodes.Owner),(manager.UserId,CompanyRoleCodes.Member));var p=await SeedProject(c);await AddProjectRole(c,p,manager.UserId,ProjectRoleCodes.ProjectManager);var expense=await Create(tc,manager.Client,c,p,"Transport",ProjectExpenseCategory.Transportation,100m,new DateOnly(2026,12,1));
        var one=Send(manager.Client,tc,HttpMethod.Post,Payments(c,p,expense.Id),new RecordProjectExpensePaymentRequest(60m,new DateOnly(2026,12,2),ProjectExpensePaymentMethod.Cash,null,null));var two=Send(manager.Client,tc,HttpMethod.Post,Payments(c,p,expense.Id),new RecordProjectExpensePaymentRequest(60m,new DateOnly(2026,12,2),ProjectExpensePaymentMethod.Cash,null,null));using var a=await one;using var b=await two;Assert.Single(new[]{a.StatusCode,b.StatusCode},status=>status==HttpStatusCode.OK);Assert.Single(new[]{a.StatusCode,b.StatusCode},status=>status==HttpStatusCode.BadRequest);
        using var invalidMethod=await Send(manager.Client,tc,HttpMethod.Post,Payments(c,p,expense.Id),new RecordProjectExpensePaymentRequest(1m,new DateOnly(2026,12,2),(ProjectExpensePaymentMethod)99,null,null));Assert.Equal(HttpStatusCode.BadRequest,invalidMethod.StatusCode);
        using var noCsrf=await manager.Client.PostAsJsonAsync(Payments(c,p,expense.Id),new RecordProjectExpensePaymentRequest(1m,new DateOnly(2026,12,2),ProjectExpensePaymentMethod.Cash,null,null));Assert.Equal(HttpStatusCode.BadRequest,noCsrf.StatusCode);
        using var read=await manager.Client.GetAsync(Payments(c,p,expense.Id));var page=await Read<ProjectExpensePaymentsPageResponse>(read);Assert.Equal(60m,page.Summary.NetAmountPaid);Assert.Equal(40m,page.Summary.OutstandingBalance);
    }

    [PostgresFact]
    public async Task Financial_reports_aggregate_reversals_per_currency_and_use_inclusive_date_boundaries()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture);var manager=await tc.CreateAdditionalUserAsync();var c=await SeedCompany(tc,(tc.UserId,CompanyRoleCodes.Owner),(manager.UserId,CompanyRoleCodes.Member));var p=await SeedProject(c);await AddProjectRole(c,p,manager.UserId,ProjectRoleCodes.ProjectManager);
        var partial=await Create(tc,manager.Client,c,p,"Materials partial",ProjectExpenseCategory.Materials,100m,new DateOnly(2026,12,1));using(var setCurrency=await Send(manager.Client,tc,HttpMethod.Put,Item(c,p,partial.Id),new UpdateProjectExpenseRequest(partial.Description,partial.Category,100m,"USD",partial.ExpenseDate,null,null,null)))Assert.Equal(HttpStatusCode.OK,setCurrency.StatusCode);
        var reversed=await Create(tc,manager.Client,c,p,"Materials reversed",ProjectExpenseCategory.Materials,50m,new DateOnly(2026,12,5));using(var setCurrency=await Send(manager.Client,tc,HttpMethod.Put,Item(c,p,reversed.Id),new UpdateProjectExpenseRequest(reversed.Description,reversed.Category,50m,"USD",reversed.ExpenseDate,null,null,null)))Assert.Equal(HttpStatusCode.OK,setCurrency.StatusCode);
        var unpaid=await Create(tc,manager.Client,c,p,"Other unpaid",ProjectExpenseCategory.Other,25m,new DateOnly(2026,12,5));
        var p1=await RecordPayment(tc,manager.Client,c,p,partial.Id,40m,new DateOnly(2026,12,2));var p2=await RecordPayment(tc,manager.Client,c,p,partial.Id,60m,new DateOnly(2026,12,5));var p3=await RecordPayment(tc,manager.Client,c,p,reversed.Id,50m,new DateOnly(2026,12,5));
        ProjectExpensePaymentResponse reversal1;using(var reverse=await Send(manager.Client,tc,HttpMethod.Post,Payments(c,p,partial.Id)+$"/{p1.Id}/reversals",new ReverseProjectExpensePaymentRequest("Returned"))){Assert.Equal(HttpStatusCode.OK,reverse.StatusCode);reversal1=(await Read<ProjectExpensePaymentResultResponse>(reverse)).Payment;}
        ProjectExpensePaymentResponse reversal2;using(var reverse=await Send(manager.Client,tc,HttpMethod.Post,Payments(c,p,reversed.Id)+$"/{p3.Id}/reversals",new ReverseProjectExpensePaymentRequest("Cancelled"))){Assert.Equal(HttpStatusCode.OK,reverse.StatusCode);reversal2=(await Read<ProjectExpensePaymentResultResponse>(reverse)).Payment;}
        using var overviewResponse=await manager.Client.GetAsync($"/api/v1/companies/{c}/projects/{p}/financial-reports/overview?fromDate=2026-12-01&toDate=2026-12-05");var overview=await Read<ProjectFinancialOverviewResponse>(overviewResponse);var usd=Assert.Single(overview.Currencies,x=>x.CurrencyCode=="USD");Assert.Equal(150m,usd.TotalRecordedExpenses);Assert.Equal(150m,usd.GrossPayments);Assert.Equal(90m,usd.TotalReversedPayments);Assert.Equal(60m,usd.NetAmountPaid);Assert.Equal(90m,usd.OutstandingBalance);Assert.Equal(1,usd.PartiallyPaidExpenseCount);Assert.Equal(1,usd.ReversedExpenseCount);var etb=Assert.Single(overview.Currencies,x=>x.CurrencyCode=="ETB");Assert.Equal(unpaid.Amount,etb.OutstandingBalance);Assert.Equal(1,etb.UnpaidExpenseCount);
        using var breakdownResponse=await manager.Client.GetAsync($"/api/v1/companies/{c}/projects/{p}/financial-reports/expense-breakdown?fromDate=2026-12-01&toDate=2026-12-05");var breakdown=await Read<ProjectExpenseBreakdownReportResponse>(breakdownResponse);var materials=Assert.Single(breakdown.Categories,x=>x.Category==ProjectExpenseCategory.Materials);Assert.Equal(150m,materials.TotalExpenseAmount);Assert.Equal(60m,materials.NetAmountPaid);Assert.Equal(90m,materials.OutstandingAmount);
        using var activityResponse=await manager.Client.GetAsync($"/api/v1/companies/{c}/projects/{p}/financial-reports/payments?fromDate=2026-12-05&toDate=2026-12-06&page=1&pageSize=10");var activity=await Read<ProjectPaymentActivityReportResponse>(activityResponse);Assert.Equal(2,activity.TotalCount);Assert.All(activity.Payments,x=>Assert.InRange(x.PaymentDate,new DateOnly(2026,12,5),new DateOnly(2026,12,6)));Assert.Contains(activity.Payments,x=>x.PaymentId==p2.Id&&x.NetEffectOnPaidBalance==60m);Assert.Contains(activity.Payments,x=>x.PaymentId==p3.Id&&x.NetEffectOnPaidBalance==50m);
        using var reversalActivityResponse=await manager.Client.GetAsync($"/api/v1/companies/{c}/projects/{p}/financial-reports/payments?fromDate={reversal1.PaymentDate:yyyy-MM-dd}&toDate={reversal1.PaymentDate:yyyy-MM-dd}&page=1&pageSize=10");var reversalActivity=await Read<ProjectPaymentActivityReportResponse>(reversalActivityResponse);Assert.Equal(2,reversalActivity.TotalCount);Assert.Equal(reversal1.PaymentDate,reversal2.PaymentDate);Assert.Contains(reversalActivity.Payments,x=>x.ReversesPaymentId==p1.Id&&x.NetEffectOnPaidBalance==-40m);Assert.Contains(reversalActivity.Payments,x=>x.ReversesPaymentId==p3.Id&&x.NetEffectOnPaidBalance==-50m);
        using var invalidRange=await manager.Client.GetAsync($"/api/v1/companies/{c}/projects/{p}/financial-reports/overview?fromDate=2026-12-06&toDate=2026-12-01");Assert.Equal(HttpStatusCode.BadRequest,invalidRange.StatusCode);
    }

    [PostgresFact]
    public async Task Empty_project_reports_are_empty_and_reader_access_is_scoped()
    {
        await using var tc=await PostgresCompanyTestCase.CreateAsync(fixture);var reader=await tc.CreateAdditionalUserAsync();var c=await SeedCompany(tc,(tc.UserId,CompanyRoleCodes.Owner),(reader.UserId,CompanyRoleCodes.Member));var p=await SeedProject(c);await AddProjectRole(c,p,reader.UserId,ProjectRoleCodes.ProjectMember);var root=$"/api/v1/companies/{c}/projects/{p}/financial-reports";
        using var overviewResponse=await reader.Client.GetAsync(root+"/overview");Assert.Empty((await Read<ProjectFinancialOverviewResponse>(overviewResponse)).Currencies);
        using var breakdownResponse=await reader.Client.GetAsync(root+"/expense-breakdown");Assert.Empty((await Read<ProjectExpenseBreakdownReportResponse>(breakdownResponse)).Categories);
        using var activityResponse=await reader.Client.GetAsync(root+"/payments");var activity=await Read<ProjectPaymentActivityReportResponse>(activityResponse);Assert.Equal(0,activity.TotalCount);Assert.Empty(activity.Payments);
        using var denied=await reader.Client.GetAsync($"/api/v1/companies/{Guid.NewGuid()}/projects/{p}/financial-reports/overview");Assert.Equal(HttpStatusCode.NotFound,denied.StatusCode);
    }

    private async Task<ProjectExpenseResponse> Create(PostgresCompanyTestCase tc,HttpClient client,Guid c,Guid p,string description,ProjectExpenseCategory category,decimal amount,DateOnly date){using var response=await Send(client,tc,HttpMethod.Post,Route(c,p),Create(description,category,amount,date));Assert.Equal(HttpStatusCode.OK,response.StatusCode);return await Read<ProjectExpenseResponse>(response);}
    private async Task<ProjectExpensePaymentResponse> RecordPayment(PostgresCompanyTestCase tc,HttpClient client,Guid c,Guid p,Guid expense,decimal amount,DateOnly date){using var response=await Send(client,tc,HttpMethod.Post,Payments(c,p,expense),new RecordProjectExpensePaymentRequest(amount,date,ProjectExpensePaymentMethod.Cash,null,null));Assert.Equal(HttpStatusCode.OK,response.StatusCode);return(await Read<ProjectExpensePaymentResultResponse>(response)).Payment;}
    private static CreateProjectExpenseRequest Create(string description,ProjectExpenseCategory category,decimal amount,DateOnly date)=>new(description,category,amount,null,date,null,null,null);
    private async Task<Guid> SeedCompany(PostgresCompanyTestCase tc,params (Guid UserId,string Role)[] members){var id=Guid.NewGuid();await using var db=fixture.CreateDbContext();db.Companies.Add(new Company{Id=id,Name=$"expense {id:N}",Email=$"{id:N}@example.test",Slug=$"expense-{id:N}",CreatedByUserId=tc.UserId});foreach(var m in members){var mid=Guid.NewGuid();db.CompanyMemberships.Add(new CompanyMembership{Id=mid,CompanyId=id,UserId=m.UserId,Status=CompanyMembershipStatus.Active});db.CompanyMembershipRoles.Add(new CompanyMembershipRole{Id=Guid.NewGuid(),CompanyId=id,CompanyMembershipId=mid,CompanyRoleCode=m.Role,AssignedByUserId=tc.UserId});}await db.SaveChangesAsync();return id;}
    private async Task<Guid> SeedProject(Guid company){await using var db=fixture.CreateDbContext();var id=Guid.NewGuid();db.Projects.Add(new Project{Id=id,CompanyId=company,Code=$"E-{id:N}",Name="Expense project"});await db.SaveChangesAsync();return id;}
    private async Task AddProjectRole(Guid company,Guid project,Guid user,string role){await using var db=fixture.CreateDbContext();var membership=await db.CompanyMemberships.SingleAsync(x=>x.CompanyId==company&&x.UserId==user);db.ProjectMemberships.Add(new ProjectMembership{Id=Guid.NewGuid(),CompanyId=company,ProjectId=project,CompanyMembershipId=membership.Id,ProjectRoleCode=role});await db.SaveChangesAsync();}
    private static string Route(Guid company,Guid project)=>$"/api/v1/companies/{company}/projects/{project}/expenses";private static string Item(Guid company,Guid project,Guid id)=>Route(company,project)+$"/{id}";
    private static string Payments(Guid company,Guid project,Guid expense)=>Item(company,project,expense)+"/payments";
    private static async Task<HttpResponseMessage> Send(HttpClient client,PostgresCompanyTestCase tc,HttpMethod method,string url,object? body=null){using var req=new HttpRequestMessage(method,url);if(body is not null)req.Content=JsonContent.Create(body);req.Headers.Add("X-CSRF-TOKEN",await tc.GetCsrfAsync(client));return await client.SendAsync(req);}
    private static async Task<T> Read<T>(HttpResponseMessage response){Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync());var options=new JsonSerializerOptions(JsonSerializerDefaults.Web);options.Converters.Add(new JsonStringEnumConverter());return(await response.Content.ReadFromJsonAsync<T>(options))!;}
}
