using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ConstructionSite;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Data;
using ConstructionSite.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresProjectTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task Owner_can_create_list_read_and_update_projects_with_company_scoping_and_defaults()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var firstCompanyId = await SeedCompanyAsync(testCase, (testCase.UserId, CompanyRoleCodes.Owner));
        var secondCompanyId = await SeedCompanyAsync(testCase, (testCase.UserId, CompanyRoleCodes.Owner));

        using var created = await SendAsync(testCase.Client, testCase, HttpMethod.Post,
            $"/api/v1/companies/{firstCompanyId:D}/projects", new CreateProjectRequest(
                "  tower-01 ", "  Tower One  ", "  Addis  ", "  North site  ", null, null, null));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var project = await ReadAsync<ProjectResponse>(created);
        Assert.Equal("TOWER-01", project.Code);
        Assert.Equal("Tower One", project.Name);
        Assert.Equal("Addis", project.Location);
        Assert.Equal("ETB", project.CurrencyCode);
        Assert.Equal("Africa/Addis_Ababa", project.TimeZone);
        Assert.Equal(ProjectAccessMode.AssignedMembers, project.AccessMode);
        Assert.Equal(ProjectStatus.Active, project.Status);

        using var secondCreated = await SendAsync(testCase.Client, testCase, HttpMethod.Post,
            $"/api/v1/companies/{secondCompanyId:D}/projects", new CreateProjectRequest(
                "OTHER-01", "Other Company Project", null, null, null, null, null));
        Assert.Equal(HttpStatusCode.OK, secondCreated.StatusCode);
        var otherProject = await ReadAsync<ProjectResponse>(secondCreated);

        using var list = await testCase.Client.GetAsync($"/api/v1/companies/{firstCompanyId:D}/projects");
        var projects = await ReadAsync<ProjectResponse[]>(list);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(project.Id, Assert.Single(projects).Id);

        using var crossCompany = await testCase.Client.GetAsync(
            $"/api/v1/companies/{firstCompanyId:D}/projects/{otherProject.Id:D}");
        Assert.Equal(HttpStatusCode.NotFound, crossCompany.StatusCode);
        using var read = await testCase.Client.GetAsync($"/api/v1/companies/{firstCompanyId:D}/projects/{project.Id:D}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        using var update = await SendAsync(testCase.Client, testCase, HttpMethod.Put,
            $"/api/v1/companies/{firstCompanyId:D}/projects/{project.Id:D}", new UpdateProjectRequest(
                project.Code, "Tower One Updated", project.Location, project.Description, ProjectStatus.Paused,
                ProjectAccessMode.CompanyMembers, null, null));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = await ReadAsync<ProjectResponse>(update);
        Assert.Equal("Tower One Updated", updated.Name);
        Assert.Equal(ProjectStatus.Paused, updated.Status);
        Assert.Equal(ProjectAccessMode.CompanyMembers, updated.AccessMode);

        using var duplicate = await SendAsync(testCase.Client, testCase, HttpMethod.Post,
            $"/api/v1/companies/{firstCompanyId:D}/projects", new CreateProjectRequest(
                project.Code.ToLowerInvariant(), "Duplicate", null, null, null, null, null));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [PostgresFact]
    public async Task Access_modes_project_manager_permissions_and_inactive_memberships_are_enforced()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var activeUserId = await testCase.CreateAdditionalUserIdAsync();
        var otherUserId = await testCase.CreateAdditionalUserIdAsync();
        var suspendedUserId = await testCase.CreateAdditionalUserIdAsync();
        var removedUserId = await testCase.CreateAdditionalUserIdAsync();
        var companyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyRoleCodes.Owner),
            (activeUserId, CompanyRoleCodes.Member),
            (otherUserId, CompanyRoleCodes.Member),
            (suspendedUserId, CompanyRoleCodes.Member),
            (removedUserId, CompanyRoleCodes.Member));
        var activeMembershipId = await MembershipIdAsync(companyId, activeUserId);
        var otherMembershipId = await MembershipIdAsync(companyId, otherUserId);
        var suspendedMembershipId = await MembershipIdAsync(companyId, suspendedUserId);
        var removedMembershipId = await MembershipIdAsync(companyId, removedUserId);
        var assignedProjectId = await SeedProjectAsync(companyId, ProjectAccessMode.AssignedMembers, "ASSIGNED");
        var companyProjectId = await SeedProjectAsync(companyId, ProjectAccessMode.CompanyMembers, "OPEN");
        await SeedProjectMembershipAsync(companyId, assignedProjectId, activeMembershipId, ProjectRoleCodes.ProjectManager);
        await SeedProjectMembershipAsync(companyId, assignedProjectId, suspendedMembershipId, ProjectRoleCodes.ProjectManager);
        await SeedProjectMembershipAsync(companyId, assignedProjectId, removedMembershipId, ProjectRoleCodes.ProjectManager);
        await SetMembershipStatusAsync(suspendedMembershipId, CompanyMembershipStatus.Suspended);
        await SetMembershipStatusAsync(removedMembershipId, CompanyMembershipStatus.Removed);

        await using var db = fixture.CreateDbContext();
        var permissions = new ProjectPermissionEvaluator(db);
        Assert.True(await permissions.HasPermissionAsync(testCase.UserId, companyId, assignedProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.True(await permissions.HasPermissionAsync(otherUserId, companyId, companyProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.False(await permissions.HasPermissionAsync(otherUserId, companyId, assignedProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.True(await permissions.HasPermissionAsync(activeUserId, companyId, assignedProjectId,
            ProjectPermissionCodes.Update, CancellationToken.None));
        Assert.False(await permissions.HasPermissionAsync(activeUserId, companyId, companyProjectId,
            ProjectPermissionCodes.Update, CancellationToken.None));
        Assert.False(await permissions.HasPermissionAsync(suspendedUserId, companyId, assignedProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.False(await permissions.HasPermissionAsync(removedUserId, companyId, assignedProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.False(await permissions.HasPermissionAsync(activeUserId, Guid.NewGuid(), assignedProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.False(await permissions.HasPermissionAsync(activeUserId, companyId, assignedProjectId,
            CompanyPermissionCodes.ProjectsCreateManage, CancellationToken.None));
        Assert.True(await permissions.HasPermissionAsync(testCase.UserId, companyId, assignedProjectId,
            ProjectPermissionCodes.MembersManageBasic, CancellationToken.None) == false,
            "Company Owner project visibility must not masquerade as a project role permission.");

        var listForOtherMember = await new ProjectService(db, new CompanyPermissionEvaluator(db), permissions,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ProjectService>.Instance)
            .ListAsync(otherUserId, companyId, CancellationToken.None);
        Assert.Equal(companyProjectId, Assert.Single(listForOtherMember.Value!).Id);
    }

    [PostgresFact]
    public async Task Only_company_administrators_can_assign_active_company_members_and_duplicate_assignments_conflict()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var admin = await testCase.CreateAdditionalUserAsync();
        var member = await testCase.CreateAdditionalUserAsync();
        var suspendedId = await testCase.CreateAdditionalUserIdAsync();
        var foreignMemberId = await testCase.CreateAdditionalUserIdAsync();
        var companyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyRoleCodes.Owner), (admin.UserId, CompanyRoleCodes.Admin),
            (member.UserId, CompanyRoleCodes.Member), (suspendedId, CompanyRoleCodes.Member));
        var otherCompanyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyRoleCodes.Owner), (foreignMemberId, CompanyRoleCodes.Member));
        var foreignMembershipId = await MembershipIdAsync(otherCompanyId, foreignMemberId);
        var suspendedMembershipId = await MembershipIdAsync(companyId, suspendedId);
        await SetMembershipStatusAsync(suspendedMembershipId, CompanyMembershipStatus.Suspended);
        var projectId = await SeedProjectAsync(companyId, ProjectAccessMode.AssignedMembers, "MANAGE");
        var targetMembershipId = await MembershipIdAsync(companyId, member.UserId);

        using var added = await SendAsync(admin.Client, testCase, HttpMethod.Post,
            $"/api/v1/companies/{companyId:D}/projects/{projectId:D}/members",
            new ProjectMembershipRequest(targetMembershipId, ProjectRoleCodes.ProjectManager));
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var assignment = await ReadAsync<ProjectMembershipResponse>(added);
        Assert.Equal(ProjectRoleCodes.ProjectManager, assignment.ProjectRoleCode);

        using var managerUpdate = await SendAsync(member.Client, testCase, HttpMethod.Put,
            $"/api/v1/companies/{companyId:D}/projects/{projectId:D}",
            new UpdateProjectRequest("MANAGE", "Updated by Project Manager", null, null, null, null, null, null));
        Assert.Equal(HttpStatusCode.OK, managerUpdate.StatusCode);
        using var accessModeChange = await SendAsync(member.Client, testCase, HttpMethod.Put,
            $"/api/v1/companies/{companyId:D}/projects/{projectId:D}",
            new UpdateProjectRequest("MANAGE", "Updated by Project Manager", null, null, null,
                ProjectAccessMode.CompanyMembers, null, null));
        Assert.Equal(HttpStatusCode.NotFound, accessModeChange.StatusCode);

        using var duplicate = await SendAsync(testCase.Client, testCase, HttpMethod.Post,
            $"/api/v1/companies/{companyId:D}/projects/{projectId:D}/members",
            new ProjectMembershipRequest(targetMembershipId, ProjectRoleCodes.ProjectMember));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        using var suspended = await SendAsync(testCase.Client, testCase, HttpMethod.Post,
            $"/api/v1/companies/{companyId:D}/projects/{projectId:D}/members",
            new ProjectMembershipRequest(suspendedMembershipId, ProjectRoleCodes.ProjectMember));
        Assert.Equal(HttpStatusCode.NotFound, suspended.StatusCode);

        using var foreign = await SendAsync(testCase.Client, testCase, HttpMethod.Post,
            $"/api/v1/companies/{companyId:D}/projects/{projectId:D}/members",
            new ProjectMembershipRequest(foreignMembershipId, ProjectRoleCodes.ProjectMember));
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

        using var invalidRole = await SendAsync(testCase.Client, testCase, HttpMethod.Post,
            $"/api/v1/companies/{companyId:D}/projects/{projectId:D}/members",
            new ProjectMembershipRequest(targetMembershipId, ProjectRoleCodes.ProjectManager + "-evil"));
        Assert.Equal(HttpStatusCode.BadRequest, invalidRole.StatusCode);

        using var removed = await SendAsync(testCase.Client, testCase, HttpMethod.Delete,
            $"/api/v1/companies/{companyId:D}/projects/{projectId:D}/members/{targetMembershipId:D}");
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        await using var verify = fixture.CreateDbContext();
        Assert.False(await verify.ProjectMemberships.AnyAsync(item => item.Id == assignment.Id));
        Assert.True(await IsActiveOwnerAsync(verify, companyId));
    }

    [PostgresFact]
    public async Task Project_endpoints_require_authentication_and_antiforgery_and_invalid_input_is_rejected()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var member = await testCase.CreateAdditionalUserAsync();
        var companyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyRoleCodes.Owner), (member.UserId, CompanyRoleCodes.Member));
        using var anonymous = testCase.CreateAnonymousClient();
        using var anonymousResponse = await anonymous.GetAsync($"/api/v1/companies/{companyId:D}/projects");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        using var missingCsrf = await testCase.Client.PostAsJsonAsync(
            $"/api/v1/companies/{companyId:D}/projects", new CreateProjectRequest("A", "Project", null, null, null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);

        using var invalid = await SendAsync(testCase.Client, testCase, HttpMethod.Post,
            $"/api/v1/companies/{companyId:D}/projects", new CreateProjectRequest("", "", null, null,
                (ProjectAccessMode)99, "US", "Not/A_Timezone"));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var unauthorizedCreate = await SendAsync(member.Client, testCase, HttpMethod.Post,
            $"/api/v1/companies/{companyId:D}/projects", new CreateProjectRequest("MEMBER", "Member", null, null, null, null, null));
        Assert.Equal(HttpStatusCode.NotFound, unauthorizedCreate.StatusCode);
        await using var verify = fixture.CreateDbContext();
        Assert.Empty(await verify.Projects.Where(item => item.CompanyId == companyId).ToListAsync());
    }

    private async Task<Guid> SeedCompanyAsync(PostgresCompanyTestCase testCase, params (Guid UserId, string RoleCode)[] members)
    {
        var companyId = Guid.NewGuid();
        await using var db = fixture.CreateDbContext();
        db.Companies.Add(new Company
        {
            Id = companyId, Name = $"Project test {companyId:N}", Email = $"{companyId:N}@example.test",
            Slug = $"project-test-{companyId:N}", CreatedByUserId = testCase.UserId
        });
        foreach (var member in members)
        {
            var membershipId = Guid.NewGuid();
            db.CompanyMemberships.Add(new CompanyMembership
            {
                Id = membershipId, CompanyId = companyId, UserId = member.UserId,
                Status = CompanyMembershipStatus.Active
            });
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                Id = Guid.NewGuid(), CompanyId = companyId, CompanyMembershipId = membershipId,
                CompanyRoleCode = member.RoleCode, AssignedByUserId = testCase.UserId
            });
        }
        await db.SaveChangesAsync();
        return companyId;
    }

    private async Task<Guid> SeedProjectAsync(Guid companyId, ProjectAccessMode accessMode, string code)
    {
        await using var db = fixture.CreateDbContext();
        var id = Guid.NewGuid();
        db.Projects.Add(new Project
        {
            Id = id, CompanyId = companyId, Code = code, Name = $"Project {code}", AccessMode = accessMode
        });
        await db.SaveChangesAsync();
        return id;
    }

    private async Task SeedProjectMembershipAsync(Guid companyId, Guid projectId, Guid membershipId, string roleCode)
    {
        await using var db = fixture.CreateDbContext();
        db.ProjectMemberships.Add(new ProjectMembership
        {
            Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = projectId,
            CompanyMembershipId = membershipId, ProjectRoleCode = roleCode
        });
        await db.SaveChangesAsync();
    }

    private async Task<Guid> MembershipIdAsync(Guid companyId, Guid userId)
    {
        await using var db = fixture.CreateDbContext();
        return await db.CompanyMemberships.Where(item => item.CompanyId == companyId && item.UserId == userId)
            .Select(item => item.Id).SingleAsync();
    }

    private async Task SetMembershipStatusAsync(Guid membershipId, CompanyMembershipStatus status)
    {
        await using var db = fixture.CreateDbContext();
        var membership = await db.CompanyMemberships.SingleAsync(item => item.Id == membershipId);
        membership.Status = status;
        await db.SaveChangesAsync();
    }

    private async Task<bool> IsActiveOwnerAsync(ApplicationDbContext db, Guid companyId) =>
        await db.CompanyMemberships.AnyAsync(membership => membership.CompanyId == companyId &&
            membership.Status == CompanyMembershipStatus.Active && membership.Roles.Any(role =>
                role.CompanyRoleCode == CompanyRoleCodes.Owner));

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, PostgresCompanyTestCase testCase,
        HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("X-CSRF-TOKEN", await testCase.GetCsrfAsync(client));
        return await client.SendAsync(request);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return (await response.Content.ReadFromJsonAsync<T>(options))!;
    }
}
