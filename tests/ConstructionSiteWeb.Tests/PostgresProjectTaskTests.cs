using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ConstructionSite;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ProjectTaskStatus = ConstructionSite.TaskStatus;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresProjectTaskTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task Project_manager_can_create_list_filter_get_and_update_project_tasks()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var assignee = await testCase.CreateAdditionalUserIdAsync();
        var companyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member),
            (assignee, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var projectId = await SeedProjectAsync(testCase, companyId, ProjectAccessMode.AssignedMembers);
        var managerMembershipId = await MembershipIdAsync(companyId, manager.UserId);
        var assigneeMembershipId = await MembershipIdAsync(companyId, assignee);
        await SeedProjectMembershipAsync(companyId, projectId, managerMembershipId, ProjectRoleCodes.ProjectManager);
        await SeedProjectMembershipAsync(companyId, projectId, assigneeMembershipId, ProjectRoleCodes.Worker);

        var due = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddDays(3).ToUnixTimeMilliseconds());
        using var create = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, projectId), new CreateProjectTaskRequest(
                "  Pour foundation  ", "  Prepare footing  ", Priority.High, due, assigneeMembershipId));
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var created = await ReadAsync<ProjectTaskResponse>(create);
        Assert.Equal(companyId, created.CompanyId);
        Assert.Equal(projectId, created.ProjectId);
        Assert.Equal("Pour foundation", created.Title);
        Assert.Equal("Prepare footing", created.Description);
        Assert.Equal(Priority.High, created.Priority);
        Assert.Equal(ProjectTaskStatus.Pending, created.Status);
        Assert.Equal(assigneeMembershipId, created.AssigneeCompanyMembershipId);
        Assert.Equal(DateTimeKind.Utc, created.CreatedAtUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, created.UpdatedAtUtc.Kind);
        Assert.Equal(due.UtcDateTime, created.DueAtUtc);

        using var second = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, projectId), new CreateProjectTaskRequest(
                "Inspect rebar", null, Priority.Low, null, null));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var secondTask = await ReadAsync<ProjectTaskResponse>(second);
        using var invalidCreate = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, projectId), new CreateProjectTaskRequest(
                " ", new string('x', 2001), (Priority)99, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, invalidCreate.StatusCode);

        using var all = await manager.Client.GetAsync(TaskCollection(companyId, projectId));
        Assert.Equal(2, (await ReadAsync<ProjectTaskResponse[]>(all)).Length);
        using var filtered = await manager.Client.GetAsync(
            TaskCollection(companyId, projectId) + "?status=Pending&priority=High&assigneeCompanyMembershipId=" + assigneeMembershipId);
        Assert.Equal(created.Id, Assert.Single(await ReadAsync<ProjectTaskResponse[]>(filtered)).Id);

        using var get = await manager.Client.GetAsync(TaskItem(companyId, projectId, created.Id));
        Assert.Equal(created.Id, (await ReadAsync<ProjectTaskResponse>(get)).Id);
        using var update = await SendAsync(manager.Client, testCase, HttpMethod.Put,
            TaskItem(companyId, projectId, created.Id), new
            {
                id = Guid.NewGuid(), companyId = Guid.NewGuid(), projectId = Guid.NewGuid(),
                title = "  Pour slab  ", description = "Updated scope", priority = "Medium",
                dueAtUtc = (DateTimeOffset?)null, assigneeCompanyMembershipId = (Guid?)null,
                status = "Completed", createdAtUtc = DateTimeOffset.UtcNow.AddYears(-1)
            });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = await ReadAsync<ProjectTaskResponse>(update);
        Assert.Equal(created.Id, updated.Id);
        Assert.Equal(companyId, updated.CompanyId);
        Assert.Equal(projectId, updated.ProjectId);
        Assert.Equal("Pour slab", updated.Title);
        Assert.Equal(ProjectTaskStatus.Pending, updated.Status);
        Assert.Null(updated.AssigneeCompanyMembershipId);
        Assert.True(updated.UpdatedAtUtc >= created.UpdatedAtUtc);

        using var statusFilter = await manager.Client.GetAsync(TaskCollection(companyId, projectId) + "?status=Pending");
        Assert.Contains((await ReadAsync<ProjectTaskResponse[]>(statusFilter)), task => task.Id == secondTask.Id);
    }

    [PostgresFact]
    public async Task Task_lifecycle_allows_pending_to_in_progress_to_completed_and_completion_is_idempotent()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var companyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var projectId = await SeedProjectAsync(testCase, companyId, ProjectAccessMode.AssignedMembers);
        var managerMembershipId = await MembershipIdAsync(companyId, manager.UserId);
        await SeedProjectMembershipAsync(companyId, projectId, managerMembershipId, ProjectRoleCodes.ProjectManager);
        var task = await CreateTaskAsync(testCase, manager.Client, companyId, projectId, "Lifecycle task");

        using var completePending = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskItem(companyId, projectId, task.Id) + "/complete");
        Assert.Equal(HttpStatusCode.Conflict, completePending.StatusCode);
        using var start = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskItem(companyId, projectId, task.Id) + "/start");
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var inProgress = await ReadAsync<ProjectTaskResponse>(start);
        Assert.Equal(ProjectTaskStatus.InProgress, inProgress.Status);
        Assert.Null(inProgress.CompletedAtUtc);

        using var repeatStart = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskItem(companyId, projectId, task.Id) + "/start");
        Assert.Equal(HttpStatusCode.Conflict, repeatStart.StatusCode);
        using var complete = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskItem(companyId, projectId, task.Id) + "/complete");
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        var completed = await ReadAsync<ProjectTaskResponse>(complete);
        Assert.Equal(ProjectTaskStatus.Completed, completed.Status);
        Assert.NotNull(completed.CompletedAtUtc);
        await using var verifyCompletion = fixture.CreateDbContext();
        var persistedCompletedAt = await verifyCompletion.ProjectTasks
            .Where(entity => entity.CompanyId == companyId && entity.ProjectId == projectId && entity.Id == task.Id)
            .Select(entity => entity.CompletedAtUtc)
            .SingleAsync();
        Assert.Equal(TruncateToPostgresMicroseconds(completed.CompletedAtUtc!.Value), persistedCompletedAt);
        using var repeatedCompletion = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskItem(companyId, projectId, task.Id) + "/complete");
        Assert.Equal(HttpStatusCode.OK, repeatedCompletion.StatusCode);
        Assert.Equal(persistedCompletedAt, (await ReadAsync<ProjectTaskResponse>(repeatedCompletion)).CompletedAtUtc);
        using var reopen = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskItem(companyId, projectId, task.Id) + "/start");
        Assert.Equal(HttpStatusCode.Conflict, reopen.StatusCode);
    }

    [PostgresFact]
    public async Task Task_assignment_obeys_project_access_mode_and_current_company_membership_status()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var memberId = await testCase.CreateAdditionalUserIdAsync();
        var suspendedId = await testCase.CreateAdditionalUserIdAsync();
        var foreignId = await testCase.CreateAdditionalUserIdAsync();
        var companyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member),
            (memberId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member),
            (suspendedId, CompanyMembershipStatus.Suspended, CompanyRoleCodes.Member));
        var otherCompanyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            (foreignId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var assignedProjectId = await SeedProjectAsync(testCase, companyId, ProjectAccessMode.AssignedMembers);
        var companyProjectId = await SeedProjectAsync(testCase, companyId, ProjectAccessMode.CompanyMembers);
        var managerMembershipId = await MembershipIdAsync(companyId, manager.UserId);
        var memberMembershipId = await MembershipIdAsync(companyId, memberId);
        var suspendedMembershipId = await MembershipIdAsync(companyId, suspendedId);
        var foreignMembershipId = await MembershipIdAsync(otherCompanyId, foreignId);
        await SeedProjectMembershipAsync(companyId, assignedProjectId, managerMembershipId, ProjectRoleCodes.ProjectManager);
        await SeedProjectMembershipAsync(companyId, companyProjectId, managerMembershipId, ProjectRoleCodes.ProjectManager);
        await SeedProjectMembershipAsync(companyId, assignedProjectId, suspendedMembershipId, ProjectRoleCodes.ProjectManager);

        using var noAssignment = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, assignedProjectId), new CreateProjectTaskRequest(
                "Reject assignment", null, Priority.Medium, null, memberMembershipId));
        Assert.Equal(HttpStatusCode.BadRequest, noAssignment.StatusCode);
        using var suspended = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, assignedProjectId), new CreateProjectTaskRequest(
                "Reject suspended", null, Priority.Medium, null, suspendedMembershipId));
        Assert.Equal(HttpStatusCode.BadRequest, suspended.StatusCode);
        using var foreign = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, assignedProjectId), new CreateProjectTaskRequest(
                "Reject foreign", null, Priority.Medium, null, foreignMembershipId));
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
        using var companyMode = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, companyProjectId), new CreateProjectTaskRequest(
                "Company member assignment", null, Priority.Medium, null, memberMembershipId));
        Assert.Equal(HttpStatusCode.OK, companyMode.StatusCode);
        Assert.Equal(memberMembershipId, (await ReadAsync<ProjectTaskResponse>(companyMode)).AssigneeCompanyMembershipId);
    }

    [PostgresFact]
    public async Task Company_admins_and_project_managers_can_manage_tasks_but_members_workers_and_foreign_users_cannot()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var manager = await testCase.CreateAdditionalUserAsync();
        var admin = await testCase.CreateAdditionalUserAsync();
        var member = await testCase.CreateAdditionalUserAsync();
        var worker = await testCase.CreateAdditionalUserAsync();
        var foreign = await testCase.CreateAdditionalUserAsync();
        var suspended = await testCase.CreateAdditionalUserAsync();
        var companyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            (admin.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Admin),
            (manager.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member),
            (member.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member),
            (worker.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member),
            (suspended.UserId, CompanyMembershipStatus.Suspended, CompanyRoleCodes.Member));
        var foreignCompanyId = await SeedCompanyAsync(testCase,
            (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            (foreign.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        Assert.NotEqual(companyId, foreignCompanyId);
        var projectId = await SeedProjectAsync(testCase, companyId, ProjectAccessMode.AssignedMembers);
        var managerMembershipId = await MembershipIdAsync(companyId, manager.UserId);
        var memberMembershipId = await MembershipIdAsync(companyId, member.UserId);
        var workerMembershipId = await MembershipIdAsync(companyId, worker.UserId);
        var suspendedMembershipId = await MembershipIdAsync(companyId, suspended.UserId);
        await SeedProjectMembershipAsync(companyId, projectId, managerMembershipId, ProjectRoleCodes.ProjectManager);
        await SeedProjectMembershipAsync(companyId, projectId, memberMembershipId, ProjectRoleCodes.ProjectMember);
        await SeedProjectMembershipAsync(companyId, projectId, workerMembershipId, ProjectRoleCodes.Worker);
        await SeedProjectMembershipAsync(companyId, projectId, suspendedMembershipId, ProjectRoleCodes.ProjectManager);
        var task = await CreateTaskAsync(testCase, manager.Client, companyId, projectId, "Scoped task");

        using var memberRead = await member.Client.GetAsync(TaskItem(companyId, projectId, task.Id));
        Assert.Equal(HttpStatusCode.OK, memberRead.StatusCode);
        using var ownerRead = await testCase.Client.GetAsync(TaskItem(companyId, projectId, task.Id));
        Assert.Equal(HttpStatusCode.OK, ownerRead.StatusCode);
        using var ownerCreate = await SendAsync(testCase.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, projectId), new CreateProjectTaskRequest("Owner without project role", null, Priority.Low, null, null));
        Assert.Equal(HttpStatusCode.OK, ownerCreate.StatusCode);
        using var adminCreate = await SendAsync(admin.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, projectId), new CreateProjectTaskRequest("Admin without project role", null, Priority.Low, null, null));
        Assert.Equal(HttpStatusCode.OK, adminCreate.StatusCode);
        using var managerCreate = await SendAsync(manager.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, projectId), new CreateProjectTaskRequest("Manager with active project role", null, Priority.Low, null, null));
        Assert.Equal(HttpStatusCode.OK, managerCreate.StatusCode);
        using var suspendedRead = await suspended.Client.GetAsync(TaskItem(companyId, projectId, task.Id));
        Assert.Equal(HttpStatusCode.NotFound, suspendedRead.StatusCode);

        using var memberCreate = await SendAsync(member.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, projectId), new CreateProjectTaskRequest("Forbidden", null, Priority.Low, null, null));
        Assert.Equal(HttpStatusCode.NotFound, memberCreate.StatusCode);
        using var workerCreate = await SendAsync(worker.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, projectId), new CreateProjectTaskRequest("Worker forbidden", null, Priority.Low, null, null));
        Assert.Equal(HttpStatusCode.NotFound, workerCreate.StatusCode);
        using var foreignCreate = await SendAsync(foreign.Client, testCase, HttpMethod.Post,
            TaskCollection(companyId, projectId), new CreateProjectTaskRequest("Foreign user forbidden", null, Priority.Low, null, null));
        Assert.Equal(HttpStatusCode.NotFound, foreignCreate.StatusCode);
        using var crossProject = await member.Client.GetAsync(TaskItem(companyId, Guid.NewGuid(), task.Id));
        Assert.Equal(HttpStatusCode.NotFound, crossProject.StatusCode);
        using var crossCompany = await member.Client.GetAsync(TaskItem(Guid.NewGuid(), projectId, task.Id));
        Assert.Equal(HttpStatusCode.NotFound, crossCompany.StatusCode);
        using var anonymous = testCase.CreateAnonymousClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync(TaskItem(companyId, projectId, task.Id))).StatusCode);
        using var noCsrf = await managerCreateWithoutCsrfAsync(testCase, companyId, projectId);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
    }

    [PostgresFact]
    public async Task PostgreSql_constraints_reject_invalid_priority_and_cross_company_project_task_relationships()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await SeedCompanyAsync(testCase, (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner));
        var otherCompanyId = await SeedCompanyAsync(testCase, (testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner));
        var projectId = await SeedProjectAsync(testCase, companyId, ProjectAccessMode.AssignedMembers);
        var otherProjectId = await SeedProjectAsync(testCase, otherCompanyId, ProjectAccessMode.AssignedMembers);
        await using var db = fixture.CreateDbContext();

        db.ProjectTasks.Add(new ProjectTask
        {
            Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = otherProjectId,
            Title = "Invalid tenant", Priority = Priority.Medium, CreatedByUserId = testCase.UserId
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        db.ProjectTasks.Add(new ProjectTask
        {
            Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = projectId,
            Title = "Invalid priority", Priority = (Priority)99, CreatedByUserId = testCase.UserId
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        Assert.True(await db.Projects.AnyAsync(project => project.CompanyId == companyId && project.Id == projectId));
    }

    private async Task<ProjectTaskResponse> CreateTaskAsync(PostgresCompanyTestCase testCase, HttpClient manager,
        Guid companyId, Guid projectId, string title)
    {
        using var response = await SendAsync(manager, testCase, HttpMethod.Post, TaskCollection(companyId, projectId),
            new CreateProjectTaskRequest(title, null, Priority.Medium, null, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<ProjectTaskResponse>(response);
    }

    private async Task<Guid> SeedCompanyAsync(PostgresCompanyTestCase testCase,
        params (Guid UserId, CompanyMembershipStatus Status, string RoleCode)[] members)
    {
        var companyId = Guid.NewGuid();
        await using var db = fixture.CreateDbContext();
        db.Companies.Add(new Company
        {
            Id = companyId, Name = $"Task test {companyId:N}", Email = $"{companyId:N}@example.test",
            Slug = $"task-test-{companyId:N}", CreatedByUserId = testCase.UserId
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

    private async Task<Guid> SeedProjectAsync(PostgresCompanyTestCase testCase, Guid companyId, ProjectAccessMode mode)
    {
        await using var db = fixture.CreateDbContext();
        var id = Guid.NewGuid();
        db.Projects.Add(new Project
        {
            Id = id, CompanyId = companyId, Code = $"P-{id:N}", Name = "Task test project", AccessMode = mode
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
        return await db.CompanyMemberships.Where(membership => membership.CompanyId == companyId && membership.UserId == userId)
            .Select(membership => membership.Id).SingleAsync();
    }

    private static string TaskCollection(Guid companyId, Guid projectId) =>
        $"/api/v1/companies/{companyId:D}/projects/{projectId:D}/tasks";

    private static string TaskItem(Guid companyId, Guid projectId, Guid taskId) =>
        TaskCollection(companyId, projectId) + $"/{taskId:D}";

    private static DateTime TruncateToPostgresMicroseconds(DateTime value) =>
        new(value.Ticks - value.Ticks % 10, DateTimeKind.Utc);

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, PostgresCompanyTestCase testCase,
        HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("X-CSRF-TOKEN", await testCase.GetCsrfAsync(client));
        return await client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> managerCreateWithoutCsrfAsync(PostgresCompanyTestCase testCase,
        Guid companyId, Guid projectId) => testCase.Client.PostAsJsonAsync(TaskCollection(companyId, projectId),
        new CreateProjectTaskRequest("No token", null, Priority.Medium, null, null));

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return (await response.Content.ReadFromJsonAsync<T>(options))!;
    }
}
