using ConstructionSite;
using ConstructionSite.Data;
using ConstructionSite.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class ProjectPermissionEvaluatorTests
{
    [Fact]
    public async Task Company_administrators_get_task_access_while_project_roles_remain_membership_scoped()
    {
        using var factory = new AuthFactory();
        await using (var initial = factory.Services.CreateAsyncScope())
            await initial.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreatedAsync();
        var owner = await factory.CreateConfirmedUser("project-evaluator-owner@example.test");
        var admin = await factory.CreateConfirmedUser("project-evaluator-admin@example.test");
        var member = await factory.CreateConfirmedUser("project-evaluator-member@example.test");
        var unassigned = await factory.CreateConfirmedUser("project-evaluator-unassigned@example.test");
        var suspended = await factory.CreateConfirmedUser("project-evaluator-suspended@example.test");
        var companyId = Guid.NewGuid();
        var ownerMembershipId = Guid.NewGuid();
        var adminMembershipId = Guid.NewGuid();
        var memberMembershipId = Guid.NewGuid();
        var unassignedMembershipId = Guid.NewGuid();
        var suspendedMembershipId = Guid.NewGuid();
        var assignedProjectId = Guid.NewGuid();
        var companyProjectId = Guid.NewGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Companies.Add(new Company
            {
                Id = companyId, Name = "Project evaluator", Email = "evaluator@example.test",
                Slug = $"project-evaluator-{companyId:N}", CreatedByUserId = owner.Id
            });
            db.CompanyMemberships.AddRange(
                new CompanyMembership { Id = ownerMembershipId, CompanyId = companyId, UserId = owner.Id, Status = CompanyMembershipStatus.Active },
                new CompanyMembership { Id = adminMembershipId, CompanyId = companyId, UserId = admin.Id, Status = CompanyMembershipStatus.Active },
                new CompanyMembership { Id = memberMembershipId, CompanyId = companyId, UserId = member.Id, Status = CompanyMembershipStatus.Active },
                new CompanyMembership { Id = unassignedMembershipId, CompanyId = companyId, UserId = unassigned.Id, Status = CompanyMembershipStatus.Active },
                new CompanyMembership { Id = suspendedMembershipId, CompanyId = companyId, UserId = suspended.Id, Status = CompanyMembershipStatus.Suspended });
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                Id = Guid.NewGuid(), CompanyId = companyId, CompanyMembershipId = ownerMembershipId,
                CompanyRoleCode = CompanyRoleCodes.Owner, AssignedByUserId = owner.Id
            });
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                Id = Guid.NewGuid(), CompanyId = companyId, CompanyMembershipId = adminMembershipId,
                CompanyRoleCode = CompanyRoleCodes.Admin, AssignedByUserId = owner.Id
            });
            db.Projects.AddRange(
                new Project { Id = assignedProjectId, CompanyId = companyId, Code = "ASSIGNED", Name = "Assigned" },
                new Project { Id = companyProjectId, CompanyId = companyId, Code = "COMPANY", Name = "Company members", AccessMode = ProjectAccessMode.CompanyMembers });
            db.ProjectMemberships.AddRange(
                new ProjectMembership
                {
                    Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = assignedProjectId,
                    CompanyMembershipId = memberMembershipId, ProjectRoleCode = ProjectRoleCodes.ProjectManager
                },
                new ProjectMembership
                {
                    Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = assignedProjectId,
                    CompanyMembershipId = suspendedMembershipId, ProjectRoleCode = ProjectRoleCodes.ProjectManager
                });
            await db.SaveChangesAsync();
        }

        using var verifyScope = factory.Services.CreateScope();
        var evaluator = verifyScope.ServiceProvider.GetRequiredService<IProjectPermissionEvaluator>();
        Assert.True(await evaluator.HasPermissionAsync(owner.Id, companyId, assignedProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.True(await evaluator.HasPermissionAsync(admin.Id, companyId, assignedProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.True(await evaluator.HasPermissionAsync(owner.Id, companyId, assignedProjectId,
            ProjectPermissionCodes.TasksManage, CancellationToken.None));
        Assert.True(await evaluator.HasPermissionAsync(admin.Id, companyId, assignedProjectId,
            ProjectPermissionCodes.TasksManage, CancellationToken.None));
        Assert.True(await evaluator.HasPermissionAsync(member.Id, companyId, companyProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.True(await evaluator.HasPermissionAsync(member.Id, companyId, assignedProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.False(await evaluator.HasPermissionAsync(member.Id, companyId, companyProjectId,
            ProjectPermissionCodes.TasksManage, CancellationToken.None));
        Assert.True(await evaluator.HasPermissionAsync(member.Id, companyId, assignedProjectId,
            ProjectPermissionCodes.TasksManage, CancellationToken.None));
        Assert.False(await evaluator.HasPermissionAsync(unassigned.Id, companyId, assignedProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.True(await evaluator.HasPermissionAsync(member.Id, companyId, assignedProjectId,
            ProjectPermissionCodes.Update, CancellationToken.None));
        Assert.False(await evaluator.HasPermissionAsync(member.Id, companyId, companyProjectId,
            ProjectPermissionCodes.Update, CancellationToken.None));
        Assert.False(await evaluator.HasPermissionAsync(suspended.Id, companyId, assignedProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.False(await evaluator.HasPermissionAsync(member.Id, Guid.NewGuid(), assignedProjectId,
            ProjectPermissionCodes.Read, CancellationToken.None));
        Assert.False(await evaluator.HasPermissionAsync(member.Id, companyId, assignedProjectId,
            CompanyPermissionCodes.ProjectsCreateManage, CancellationToken.None));
    }
}
