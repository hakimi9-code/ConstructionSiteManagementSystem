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
public sealed class PostgresProjectWorkerTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task Project_manager_can_create_update_filter_paginate_change_status_and_archive_workers()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var companyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var projectId = await SeedProjectAsync(companyId);
        var otherProjectId = await SeedProjectAsync(companyId);
        await SeedProjectMembershipAsync(companyId, projectId, await MembershipIdAsync(companyId, manager.UserId),
            ProjectRoleCodes.ProjectManager);
        await SeedProjectMembershipAsync(companyId, otherProjectId, await MembershipIdAsync(companyId, manager.UserId),
            ProjectRoleCodes.ProjectManager);
        await using var beforeCreate = fixture.CreateDbContext();
        var userCount = await beforeCreate.Users.CountAsync();

        using var createFirst = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            Workers(companyId, projectId), new CreateProjectWorkerRequest(
                "  Hana Bekele  ", "+251 911 222333", "HANA@example.test", "Electrician", "Crew lead"));
        Assert.Equal(HttpStatusCode.OK, createFirst.StatusCode);
        var first = await ReadAsync<ProjectWorkerResponse>(createFirst);
        Assert.Equal("Hana Bekele", first.FullName);
        Assert.Equal("hana@example.test", first.EmailAddress);
        Assert.Equal(ProjectWorkerStatus.Active, first.Status);
        Assert.Null(first.ArchivedAtUtc);
        Assert.Equal(DateTimeKind.Utc, first.CreatedAtUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, first.UpdatedAtUtc.Kind);

        using var createSecond = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            Workers(companyId, projectId), new CreateProjectWorkerRequest(
                "Mulugeta Tesfaye", null, null, "Mason", null));
        Assert.Equal(HttpStatusCode.OK, createSecond.StatusCode);
        var second = await ReadAsync<ProjectWorkerResponse>(createSecond);

        using var list = await manager.Client.GetAsync(Workers(companyId, projectId) + "?page=1&pageSize=1");
        var page = await ReadAsync<ProjectWorkersPageResponse>(list);
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(2, page.TotalPages);
        Assert.Single(page.Workers);
        using var searched = await manager.Client.GetAsync(Workers(companyId, projectId) + "?search=hana&status=Active");
        Assert.Equal(first.Id, Assert.Single((await ReadAsync<ProjectWorkersPageResponse>(searched)).Workers).Id);
        using var titleFilter = await manager.Client.GetAsync(Workers(companyId, projectId) + "?jobTitle=mason");
        Assert.Equal(second.Id, Assert.Single((await ReadAsync<ProjectWorkersPageResponse>(titleFilter)).Workers).Id);
        using var otherProjectList = await manager.Client.GetAsync(Workers(companyId, otherProjectId));
        Assert.Equal(0, (await ReadAsync<ProjectWorkersPageResponse>(otherProjectList)).TotalCount);

        using var get = await manager.Client.GetAsync(Worker(companyId, projectId, first.Id));
        Assert.Equal(first.Id, (await ReadAsync<ProjectWorkerResponse>(get)).Id);
        using var update = await SendAsync(manager.Client, testCase, HttpMethod.Put,
            Worker(companyId, projectId, first.Id), new UpdateProjectWorkerRequest(
                "Hana Bekele", "+251 911 999000", "hana@example.test", "Senior Electrician", "Updated notes"));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = await ReadAsync<ProjectWorkerResponse>(update);
        Assert.Equal(first.Id, updated.Id);
        Assert.Equal("Senior Electrician", updated.JobTitle);
        Assert.Equal("+251 911 999000", updated.PhoneNumber);
        Assert.True(updated.UpdatedAtUtc >= first.UpdatedAtUtc);

        using var changeStatus = await SendAsync(manager.Client, testCase, HttpMethod.Patch,
            Worker(companyId, projectId, first.Id) + "/status",
            new ChangeProjectWorkerStatusRequest(ProjectWorkerStatus.OnLeave));
        Assert.Equal(HttpStatusCode.OK, changeStatus.StatusCode);
        Assert.Equal(ProjectWorkerStatus.OnLeave, (await ReadAsync<ProjectWorkerResponse>(changeStatus)).Status);
        using var leaveFilter = await manager.Client.GetAsync(Workers(companyId, projectId) + "?status=OnLeave");
        Assert.Equal(first.Id, Assert.Single((await ReadAsync<ProjectWorkersPageResponse>(leaveFilter)).Workers).Id);

        using var archive = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            Worker(companyId, projectId, first.Id) + "/archive");
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        var archived = await ReadAsync<ProjectWorkerResponse>(archive);
        Assert.NotNull(archived.ArchivedAtUtc);
        using var activeList = await manager.Client.GetAsync(Workers(companyId, projectId));
        Assert.DoesNotContain((await ReadAsync<ProjectWorkersPageResponse>(activeList)).Workers, item => item.Id == first.Id);
        using var historicalList = await manager.Client.GetAsync(Workers(companyId, projectId) + "?includeArchived=true");
        Assert.Contains((await ReadAsync<ProjectWorkersPageResponse>(historicalList)).Workers, item => item.Id == first.Id);
        using var archivedGet = await manager.Client.GetAsync(Worker(companyId, projectId, first.Id));
        Assert.NotNull((await ReadAsync<ProjectWorkerResponse>(archivedGet)).ArchivedAtUtc);
        using var repeatedArchive = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            Worker(companyId, projectId, first.Id) + "/archive");
        var repeatedArchiveTimestamp = (await ReadAsync<ProjectWorkerResponse>(repeatedArchive)).ArchivedAtUtc;
        Assert.Equal(ToPostgreSqlPrecision(archived.ArchivedAtUtc!.Value),
            ToPostgreSqlPrecision(repeatedArchiveTimestamp!.Value));

        await using var verify = fixture.CreateDbContext();
        Assert.Equal(userCount, await verify.Users.CountAsync());
        Assert.Equal(2, await verify.ProjectWorkers.CountAsync(worker => worker.CompanyId == companyId));
    }

    [PostgresFact]
    public async Task Project_read_and_worker_management_permissions_respect_role_scope_and_inactive_memberships()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var member = await testCase.CreateAdditionalUserAsync();
        var suspended = await testCase.CreateAdditionalUserAsync();
        var companyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member),
            (member.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member),
            (suspended.UserId, CompanyMembershipStatus.Suspended, CompanyRoleCodes.Member));
        var projectId = await SeedProjectAsync(companyId);
        var managerMembershipId = await MembershipIdAsync(companyId, manager.UserId);
        var memberMembershipId = await MembershipIdAsync(companyId, member.UserId);
        var suspendedMembershipId = await MembershipIdAsync(companyId, suspended.UserId);
        await SeedProjectMembershipAsync(companyId, projectId, managerMembershipId, ProjectRoleCodes.ProjectManager);
        await SeedProjectMembershipAsync(companyId, projectId, memberMembershipId, ProjectRoleCodes.ProjectMember);
        await SeedProjectMembershipAsync(companyId, projectId, suspendedMembershipId, ProjectRoleCodes.ProjectManager);
        var worker = await CreateWorkerAsync(testCase, manager.Client, companyId, projectId, "Authorized worker");

        using var memberRead = await member.Client.GetAsync(Worker(companyId, projectId, worker.Id));
        Assert.Equal(HttpStatusCode.OK, memberRead.StatusCode);
        using var memberCreate = await SendAsync(member.Client, testCase, HttpMethod.Post,
            Workers(companyId, projectId), new CreateProjectWorkerRequest("No permission", null, null, "Worker", null));
        Assert.Equal(HttpStatusCode.NotFound, memberCreate.StatusCode);
        using var ownerRead = await testCase.Client.GetAsync(Worker(companyId, projectId, worker.Id));
        Assert.Equal(HttpStatusCode.OK, ownerRead.StatusCode);
        using var suspendedRead = await suspended.Client.GetAsync(Worker(companyId, projectId, worker.Id));
        Assert.Equal(HttpStatusCode.NotFound, suspendedRead.StatusCode);
        using var suspendedCreate = await SendAsync(suspended.Client, testCase, HttpMethod.Post,
            Workers(companyId, projectId), new CreateProjectWorkerRequest("Inactive", null, null, "Worker", null));
        Assert.Equal(HttpStatusCode.NotFound, suspendedCreate.StatusCode);
        using var crossProject = await member.Client.GetAsync(Worker(companyId, Guid.NewGuid(), worker.Id));
        Assert.Equal(HttpStatusCode.NotFound, crossProject.StatusCode);
        using var crossCompany = await member.Client.GetAsync(Worker(Guid.NewGuid(), projectId, worker.Id));
        Assert.Equal(HttpStatusCode.NotFound, crossCompany.StatusCode);
    }

    [PostgresFact]
    public async Task Duplicate_emails_invalid_values_and_database_tenant_constraints_are_rejected()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var companyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var projectId = await SeedProjectAsync(companyId);
        await SeedProjectMembershipAsync(companyId, projectId, await MembershipIdAsync(companyId, manager.UserId),
            ProjectRoleCodes.ProjectManager);
        var first = await CreateWorkerAsync(testCase, manager.Client, companyId, projectId, "First worker", "same@example.test");
        var second = await CreateWorkerAsync(testCase, manager.Client, companyId, projectId, "Second worker");

        using var duplicate = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            Workers(companyId, projectId), new CreateProjectWorkerRequest(
                "Second worker", null, "SAME@example.test", "Carpenter", null));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var invalid = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            Workers(companyId, projectId), new CreateProjectWorkerRequest(" ", "bad#phone", "bad-email", "", new string('x', 1001)));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var duplicateUpdate = await SendAsync(manager.Client, testCase, HttpMethod.Put,
            Worker(companyId, projectId, second.Id), new UpdateProjectWorkerRequest(
                "Changed", null, "same@example.test", "Carpenter", null));
        Assert.Equal(HttpStatusCode.Conflict, duplicateUpdate.StatusCode);

        var otherCompanyId = await SeedCompanyAsync(testCase, (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner));
        var foreignProjectId = await SeedProjectAsync(otherCompanyId);
        await using var db = fixture.CreateDbContext();
        db.ProjectWorkers.Add(new ProjectWorker
        {
            Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = foreignProjectId,
            FullName = "Invalid tenant", JobTitle = "Worker"
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        Assert.Equal("First worker", await db.ProjectWorkers.Where(item => item.Id == first.Id)
            .Select(item => item.FullName).SingleAsync());
    }

    [PostgresFact]
    public async Task Archiving_workers_does_not_change_existing_task_membership_assignment_or_destroy_task_history()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var memberId = await testCase.CreateAdditionalUserIdAsync();
        var companyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member),
            (memberId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var projectId = await SeedProjectAsync(companyId);
        var managerMembershipId = await MembershipIdAsync(companyId, manager.UserId);
        var memberMembershipId = await MembershipIdAsync(companyId, memberId);
        await SeedProjectMembershipAsync(companyId, projectId, managerMembershipId, ProjectRoleCodes.ProjectManager);
        await SeedProjectMembershipAsync(companyId, projectId, memberMembershipId, ProjectRoleCodes.Worker);
        var worker = await CreateWorkerAsync(testCase, manager.Client, companyId, projectId, "Operational worker");
        using var taskResponse = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            $"/api/v1/companies/{companyId:D}/projects/{projectId:D}/tasks",
            new CreateProjectTaskRequest("Existing task", null, Priority.Medium, null, memberMembershipId));
        Assert.Equal(HttpStatusCode.OK, taskResponse.StatusCode);
        var task = await ReadAsync<ProjectTaskResponse>(taskResponse);

        using var archive = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            Worker(companyId, projectId, worker.Id) + "/archive");
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        await using var verify = fixture.CreateDbContext();
        var storedTask = await verify.ProjectTasks.SingleAsync(item => item.Id == task.Id);
        Assert.Equal(memberMembershipId, storedTask.AssigneeCompanyMembershipId);
        Assert.Equal("Operational worker", await verify.ProjectWorkers.Where(item => item.Id == worker.Id)
            .Select(item => item.FullName).SingleAsync());
        Assert.NotNull(await verify.ProjectWorkers.Where(item => item.Id == worker.Id)
            .Select(item => item.ArchivedAtUtc).SingleAsync());
    }

    [PostgresFact]
    public async Task Worker_mutations_require_authentication_and_antiforgery()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await SeedCompanyAsync(testCase, (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner));
        var projectId = await SeedProjectAsync(companyId);
        using var anonymous = testCase.CreateAnonymousClient();
        using var anonymousResponse = await anonymous.GetAsync(Workers(companyId, projectId));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);
        using var noCsrf = await testCase.Client.PostAsJsonAsync(Workers(companyId, projectId),
            new CreateProjectWorkerRequest("No token", null, null, "Worker", null));
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
    }

    private async Task<ProjectWorkerResponse> CreateWorkerAsync(PostgresCompanyTestCase testCase, HttpClient client,
        Guid companyId, Guid projectId, string name, string? email = null)
    {
        using var response = await SendAsync(client, testCase, HttpMethod.Post, Workers(companyId, projectId),
            new CreateProjectWorkerRequest(name, null, email, "Worker", null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<ProjectWorkerResponse>(response);
    }

    private async Task<Guid> SeedCompanyAsync(PostgresCompanyTestCase testCase,
        params (Guid UserId, CompanyMembershipStatus Status, string RoleCode)[] members)
    {
        var companyId = Guid.NewGuid();
        await using var db = fixture.CreateDbContext();
        db.Companies.Add(new Company
        {
            Id = companyId, Name = $"Worker test {companyId:N}", Email = $"{companyId:N}@example.test",
            Slug = $"worker-test-{companyId:N}", CreatedByUserId = testCase.UserId
        });
        foreach (var item in members)
        {
            var membershipId = Guid.NewGuid();
            db.CompanyMemberships.Add(new CompanyMembership
            {
                Id = membershipId, CompanyId = companyId, UserId = item.UserId, Status = item.Status
            });
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                Id = Guid.NewGuid(), CompanyId = companyId, CompanyMembershipId = membershipId,
                CompanyRoleCode = item.RoleCode, AssignedByUserId = testCase.UserId
            });
        }
        await db.SaveChangesAsync();
        return companyId;
    }

    private async Task<Guid> SeedProjectAsync(Guid companyId)
    {
        await using var db = fixture.CreateDbContext();
        var id = Guid.NewGuid();
        db.Projects.Add(new Project
        {
            Id = id, CompanyId = companyId, Code = $"W-{id:N}", Name = "Worker management project"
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

    private static string Workers(Guid companyId, Guid projectId) =>
        $"/api/v1/companies/{companyId:D}/projects/{projectId:D}/workers";

    private static string Worker(Guid companyId, Guid projectId, Guid workerId) =>
        Workers(companyId, projectId) + $"/{workerId:D}";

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

    private static DateTime ToPostgreSqlPrecision(DateTime value) =>
        new(value.Ticks - value.Ticks % 10, value.Kind);
}
