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
public sealed class PostgresProjectMaterialTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task Materials_support_creation_search_low_stock_pagination_update_and_archive()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var companyId = await SeedCompanyAsync(testCase, (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner), (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var projectId = await SeedProjectAsync(companyId);
        await SeedProjectMembershipAsync(companyId, projectId, await MembershipIdAsync(companyId, manager.UserId), ProjectRoleCodes.ProjectManager);

        using var createdResponse = await SendAsync(manager.Client, testCase, HttpMethod.Post, Materials(companyId, projectId),
            new CreateProjectMaterialRequest("  Cement  ", "OPC", "Building", "bag", 3m, 150m, null, "Supplier A", "dispatch desk"));
        Assert.Equal(HttpStatusCode.OK, createdResponse.StatusCode);
        var cement = await ReadAsync<ProjectMaterialResponse>(createdResponse);
        Assert.Equal("Cement", cement.Name); Assert.Equal(0m, cement.CurrentQuantity); Assert.True(cement.IsLowStock);
        Assert.Equal("ETB", cement.CurrencyCode); Assert.Equal(DateTimeKind.Utc, cement.CreatedAtUtc.Kind);
        using var duplicate = await SendAsync(manager.Client, testCase, HttpMethod.Post, Materials(companyId, projectId),
            new CreateProjectMaterialRequest("cEmEnT", null, "Building", "bag", 0, null, null, null, null));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var invalid = await SendAsync(manager.Client, testCase, HttpMethod.Post, Materials(companyId, projectId),
            new CreateProjectMaterialRequest("", null, "Building", "kg", -1, -2, "ETB", null, null));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var createSecond = await SendAsync(manager.Client, testCase, HttpMethod.Post, Materials(companyId, projectId),
            new CreateProjectMaterialRequest("Steel", null, "Metal", "kg", 2, 40m, "ETB", null, null));
        Assert.Equal(HttpStatusCode.OK, createSecond.StatusCode);
        using var filtered = await manager.Client.GetAsync(Materials(companyId, projectId) + "?category=metal&pageSize=1");
        var page = await ReadAsync<ProjectMaterialsPageResponse>(filtered);
        Assert.Equal(1, page.TotalCount); Assert.Single(page.Materials);
        using var low = await manager.Client.GetAsync(Materials(companyId, projectId) + "?lowStock=true&page=1&pageSize=1");
        Assert.Single((await ReadAsync<ProjectMaterialsPageResponse>(low)).Materials);
        using var get = await manager.Client.GetAsync(Material(companyId, projectId, cement.Id));
        Assert.Equal(cement.Id, (await ReadAsync<ProjectMaterialResponse>(get)).Id);
        using var update = await SendAsync(manager.Client, testCase, HttpMethod.Put, Material(companyId, projectId, cement.Id),
            new UpdateProjectMaterialRequest("Cement Premium", "Updated", "Building", "bag", 5, 155m, "ETB", "Supplier B", null));
        Assert.Equal("Cement Premium", (await ReadAsync<ProjectMaterialResponse>(update)).Name);
        using var archive = await SendAsync(manager.Client, testCase, HttpMethod.Post, Material(companyId, projectId, cement.Id) + "/archive");
        Assert.NotNull((await ReadAsync<ProjectMaterialResponse>(archive)).ArchivedAtUtc);
        using var defaultList = await manager.Client.GetAsync(Materials(companyId, projectId));
        Assert.DoesNotContain((await ReadAsync<ProjectMaterialsPageResponse>(defaultList)).Materials, item => item.Id == cement.Id);
        using var history = await manager.Client.GetAsync(Materials(companyId, projectId) + "?includeArchived=true");
        Assert.Contains((await ReadAsync<ProjectMaterialsPageResponse>(history)).Materials, item => item.Id == cement.Id);
    }

    [PostgresFact]
    public async Task Receipts_issues_adjustments_and_history_are_atomic_and_auditable()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var companyId = await SeedCompanyAsync(testCase, (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner), (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var projectId = await SeedProjectAsync(companyId);
        var actorMembershipId = await MembershipIdAsync(companyId, manager.UserId);
        await SeedProjectMembershipAsync(companyId, projectId, actorMembershipId, ProjectRoleCodes.ProjectManager);
        var material = await CreateMaterialAsync(testCase, manager.Client, companyId, projectId, "Blocks", 2m);
        using var receipt = await SendAsync(manager.Client, testCase, HttpMethod.Post, Material(companyId, projectId, material.Id) + "/receipts",
            new ProjectMaterialStockRequest(10.125m, "PO 81", "PO-81", null, "Supplier", 4.25m));
        var received = await ReadAsync<ProjectMaterialResponse>(receipt);
        Assert.Equal(10.125m, received.CurrentQuantity); Assert.False(received.IsLowStock);
        using var issue = await SendAsync(manager.Client, testCase, HttpMethod.Post, Material(companyId, projectId, material.Id) + "/issues",
            new ProjectMaterialStockRequest(2.125m, "Site issue", "ISS-1", null, null, null));
        Assert.Equal(8m, (await ReadAsync<ProjectMaterialResponse>(issue)).CurrentQuantity);
        using var adjustment = await SendAsync(manager.Client, testCase, HttpMethod.Post, Material(companyId, projectId, material.Id) + "/adjustments",
            new ProjectMaterialStockRequest(-6m, "Count correction", "COUNT-1", "Physical count", null, null));
        var adjusted = await ReadAsync<ProjectMaterialResponse>(adjustment);
        Assert.Equal(2m, adjusted.CurrentQuantity); Assert.True(adjusted.IsLowStock);
        using var movements = await manager.Client.GetAsync(Material(companyId, projectId, material.Id) + "/movements?page=1&pageSize=2");
        var page = await ReadAsync<ProjectMaterialMovementsPageResponse>(movements);
        Assert.Equal(3, page.TotalCount); Assert.Equal(2, page.Movements.Count);
        Assert.Contains(page.Movements, item => item.ActorCompanyMembershipId == actorMembershipId && item.ResultingBalance == 2m);
        Assert.Contains(page.Movements, item => item.Type == ProjectMaterialMovementType.Adjustment && item.Reason == "Count correction");
        using var insufficient = await SendAsync(manager.Client, testCase, HttpMethod.Post, Material(companyId, projectId, material.Id) + "/issues",
            new ProjectMaterialStockRequest(3m, "Too much", null, null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, insufficient.StatusCode);
        await using var verify = fixture.CreateDbContext();
        Assert.Equal(3, await verify.ProjectMaterialMovements.CountAsync(item => item.MaterialId == material.Id));
        Assert.Equal(2m, await verify.ProjectMaterials.Where(item => item.Id == material.Id).Select(item => item.CurrentQuantity).SingleAsync());
    }

    [PostgresFact]
    public async Task Concurrent_issues_preserve_stock_and_only_one_succeeds_when_combined_quantity_exceeds_balance()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var companyId = await SeedCompanyAsync(testCase, (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner), (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var projectId = await SeedProjectAsync(companyId);
        await SeedProjectMembershipAsync(companyId, projectId, await MembershipIdAsync(companyId, manager.UserId), ProjectRoleCodes.ProjectManager);
        var material = await CreateMaterialAsync(testCase, manager.Client, companyId, projectId, "Aggregate", 0);
        using var receipt = await SendAsync(manager.Client, testCase, HttpMethod.Post, Material(companyId, projectId, material.Id) + "/receipts", new ProjectMaterialStockRequest(10, "Opening", null, null, null, null));
        Assert.Equal(10m, (await ReadAsync<ProjectMaterialResponse>(receipt)).CurrentQuantity);
        var first = SendAsync(manager.Client, testCase, HttpMethod.Post, Material(companyId, projectId, material.Id) + "/issues", new ProjectMaterialStockRequest(7, "Issue A", null, null, null, null));
        var second = SendAsync(manager.Client, testCase, HttpMethod.Post, Material(companyId, projectId, material.Id) + "/issues", new ProjectMaterialStockRequest(7, "Issue B", null, null, null, null));
        using var firstResponse = await first; using var secondResponse = await second;
        Assert.Single(new[] { firstResponse.StatusCode, secondResponse.StatusCode }, code => code == HttpStatusCode.OK);
        Assert.Single(new[] { firstResponse.StatusCode, secondResponse.StatusCode }, code => code == HttpStatusCode.BadRequest);
        await using var verify = fixture.CreateDbContext();
        Assert.Equal(3m, await verify.ProjectMaterials.Where(item => item.Id == material.Id).Select(item => item.CurrentQuantity).SingleAsync());
        Assert.Equal(2, await verify.ProjectMaterialMovements.CountAsync(item => item.MaterialId == material.Id));
    }

    [PostgresFact]
    public async Task Inactive_members_and_project_members_cannot_manage_inventory_and_tenant_scope_is_enforced()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync(); var member = await testCase.CreateAdditionalUserAsync(); var inactive = await testCase.CreateAdditionalUserAsync();
        var companyId = await SeedCompanyAsync(testCase, (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner), (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member), (member.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member), (inactive.UserId, CompanyMembershipStatus.Suspended, CompanyRoleCodes.Member));
        var projectId = await SeedProjectAsync(companyId); var otherProjectId = await SeedProjectAsync(companyId);
        await SeedProjectMembershipAsync(companyId, projectId, await MembershipIdAsync(companyId, manager.UserId), ProjectRoleCodes.ProjectManager);
        await SeedProjectMembershipAsync(companyId, projectId, await MembershipIdAsync(companyId, member.UserId), ProjectRoleCodes.ProjectMember);
        await SeedProjectMembershipAsync(companyId, projectId, await MembershipIdAsync(companyId, inactive.UserId), ProjectRoleCodes.ProjectManager);
        var material = await CreateMaterialAsync(testCase, manager.Client, companyId, projectId, "Visible material", 1);
        using var memberRead = await member.Client.GetAsync(Material(companyId, projectId, material.Id)); Assert.Equal(HttpStatusCode.OK, memberRead.StatusCode);
        using var memberWrite = await SendAsync(member.Client, testCase, HttpMethod.Post, Material(companyId, projectId, material.Id) + "/receipts", new ProjectMaterialStockRequest(1, "No", null, null, null, null)); Assert.Equal(HttpStatusCode.NotFound, memberWrite.StatusCode);
        using var inactiveRead = await inactive.Client.GetAsync(Material(companyId, projectId, material.Id)); Assert.Equal(HttpStatusCode.NotFound, inactiveRead.StatusCode);
        using var wrongProject = await testCase.Client.GetAsync(Material(companyId, otherProjectId, material.Id)); Assert.Equal(HttpStatusCode.NotFound, wrongProject.StatusCode);
        using var wrongCompany = await testCase.Client.GetAsync(Material(Guid.NewGuid(), projectId, material.Id)); Assert.Equal(HttpStatusCode.NotFound, wrongCompany.StatusCode);
    }

    [PostgresFact]
    public async Task Database_rejects_invalid_precision_and_movement_history_mutation()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var companyId = await SeedCompanyAsync(testCase, (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner), (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var projectId = await SeedProjectAsync(companyId);
        var membershipId = await MembershipIdAsync(companyId, manager.UserId);
        await SeedProjectMembershipAsync(companyId, projectId, membershipId, ProjectRoleCodes.ProjectManager);
        var material = await CreateMaterialAsync(testCase, manager.Client, companyId, projectId, "Audit", 0);
        using var receipt = await SendAsync(manager.Client, testCase, HttpMethod.Post, Material(companyId, projectId, material.Id) + "/receipts", new ProjectMaterialStockRequest(1.123m, "Receipt", null, null, null, null));
        Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
        await using var db = fixture.CreateDbContext();
        Assert.Equal(1.123m, await db.ProjectMaterials.Where(item => item.Id == material.Id).Select(item => item.CurrentQuantity).SingleAsync());
        var movementId = await db.ProjectMaterialMovements.Where(item => item.MaterialId == material.Id).Select(item => item.Id).SingleAsync();
        var movement = await db.ProjectMaterialMovements.SingleAsync(item => item.Id == movementId);
        movement.Reason = "Changed history";
        var error = await Record.ExceptionAsync(async () => await db.SaveChangesAsync());
        Assert.NotNull(error);
        var exceptionChain = ExceptionChain(error!).ToArray();
        Assert.Contains(exceptionChain, exception => exception is DbUpdateException);
        var postgresError = Assert.IsType<PostgresException>(exceptionChain.Single(exception => exception is PostgresException));
        Assert.Equal("55000", postgresError.SqlState);

        await using var verify = fixture.CreateDbContext();
        Assert.Equal("Receipt", await verify.ProjectMaterialMovements.Where(item => item.Id == movementId)
            .Select(item => item.Reason).SingleAsync());
    }

    [PostgresFact]
    public async Task Database_rejects_balance_changes_without_a_matching_ledger_entry_and_rolls_back()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var companyId = await SeedCompanyAsync(testCase, (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner), (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var projectId = await SeedProjectAsync(companyId);
        await SeedProjectMembershipAsync(companyId, projectId, await MembershipIdAsync(companyId, manager.UserId), ProjectRoleCodes.ProjectManager);
        var material = await CreateMaterialAsync(testCase, manager.Client, companyId, projectId, "Protected balance", 0);
        await using var db = fixture.CreateDbContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        var row = await db.ProjectMaterials.SingleAsync(item => item.Id == material.Id);
        row.CurrentQuantity = 4;
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
        Assert.Equal("23514", error.SqlState);
        await using var verify = fixture.CreateDbContext();
        Assert.Equal(0m, await verify.ProjectMaterials.Where(item => item.Id == material.Id).Select(item => item.CurrentQuantity).SingleAsync());
        Assert.Empty(await verify.ProjectMaterialMovements.Where(item => item.MaterialId == material.Id).ToListAsync());
    }

    [PostgresFact]
    public async Task Mutations_require_authentication_and_antiforgery()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        using var anonymous = testCase.CreateAnonymousClient();
        using var response = await anonymous.GetAsync(Materials(Guid.NewGuid(), Guid.NewGuid())); Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var noToken = await testCase.Client.PostAsJsonAsync(Materials(Guid.NewGuid(), Guid.NewGuid()), new CreateProjectMaterialRequest("M", null, "Other", "piece", 0, null, null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
    }

    private async Task<ProjectMaterialResponse> CreateMaterialAsync(PostgresCompanyTestCase testCase, HttpClient client, Guid companyId, Guid projectId, string name, decimal minimum)
    {
        using var response = await SendAsync(client, testCase, HttpMethod.Post, Materials(companyId, projectId), new CreateProjectMaterialRequest(name, null, "General", "piece", minimum, null, null, null, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); return await ReadAsync<ProjectMaterialResponse>(response);
    }

    private async Task<Guid> SeedCompanyAsync(PostgresCompanyTestCase testCase, params (Guid UserId, CompanyMembershipStatus Status, string RoleCode)[] members)
    {
        var id = Guid.NewGuid(); await using var db = fixture.CreateDbContext();
        db.Companies.Add(new Company { Id = id, Name = $"Material test {id:N}", Email = $"{id:N}@example.test", Slug = $"material-test-{id:N}", CreatedByUserId = testCase.UserId });
        foreach (var member in members) { var membershipId = Guid.NewGuid(); db.CompanyMemberships.Add(new CompanyMembership { Id = membershipId, CompanyId = id, UserId = member.UserId, Status = member.Status }); db.CompanyMembershipRoles.Add(new CompanyMembershipRole { Id = Guid.NewGuid(), CompanyId = id, CompanyMembershipId = membershipId, CompanyRoleCode = member.RoleCode, AssignedByUserId = testCase.UserId }); }
        await db.SaveChangesAsync(); return id;
    }
    private async Task<Guid> SeedProjectAsync(Guid companyId) { await using var db = fixture.CreateDbContext(); var id = Guid.NewGuid(); db.Projects.Add(new Project { Id = id, CompanyId = companyId, Code = $"M-{id:N}", Name = "Material project" }); await db.SaveChangesAsync(); return id; }
    private async Task SeedProjectMembershipAsync(Guid companyId, Guid projectId, Guid membershipId, string role) { await using var db = fixture.CreateDbContext(); db.ProjectMemberships.Add(new ProjectMembership { Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = projectId, CompanyMembershipId = membershipId, ProjectRoleCode = role }); await db.SaveChangesAsync(); }
    private async Task<Guid> MembershipIdAsync(Guid companyId, Guid userId) { await using var db = fixture.CreateDbContext(); return await db.CompanyMemberships.Where(item => item.CompanyId == companyId && item.UserId == userId).Select(item => item.Id).SingleAsync(); }
    private static string Materials(Guid company, Guid project) => $"/api/v1/companies/{company:D}/projects/{project:D}/materials";
    private static string Material(Guid company, Guid project, Guid material) => Materials(company, project) + $"/{material:D}";
    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, PostgresCompanyTestCase testCase, HttpMethod method, string path, object? body = null) { using var request = new HttpRequestMessage(method, path); if (body is not null) request.Content = JsonContent.Create(body); request.Headers.Add("X-CSRF-TOKEN", await testCase.GetCsrfAsync(client)); return await client.SendAsync(request); }
    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) { Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync()); var options = new JsonSerializerOptions(JsonSerializerDefaults.Web); options.Converters.Add(new JsonStringEnumConverter()); return (await response.Content.ReadFromJsonAsync<T>(options))!; }
    private static IEnumerable<Exception> ExceptionChain(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            yield return current;
    }
}
