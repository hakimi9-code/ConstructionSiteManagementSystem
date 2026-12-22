namespace ConstructionSite;

public enum CompanyMembershipStatus
{
    Active,
    Suspended,
    Removed
}

public enum PermissionScope
{
    Company,
    Project
}

public static class CompanyRoleCodes
{
    public const string Owner = "Owner";
    public const string Admin = "Admin";
    public const string Member = "Member";
}

public static class CompanyPermissionCodes
{
    public const string Read = "company.read";
    public const string Update = "company.update";
    public const string MembersRead = "company.members.read";
    public const string MembersInviteOrdinary = "company.members.invite_ordinary";
    public const string MembersManageOrdinary = "company.members.manage_ordinary";
    public const string MembersManageAdmin = "company.members.manage_admin";
    public const string ProjectsCreateManage = "company.projects.create_manage";
}

public class CompanyMembership
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CompanyId { get; set; }

    public Guid UserId { get; set; }

    public CompanyMembershipStatus Status { get; set; } = CompanyMembershipStatus.Active;

    public DateTime JoinedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Company Company { get; set; } = null!;

    public AppUser User { get; set; } = null!;

    public ICollection<CompanyMembershipRole> Roles { get; set; } = new List<CompanyMembershipRole>();

    public ICollection<ProjectMembership> ProjectMemberships { get; set; } = new List<ProjectMembership>();
}

public class CompanyRoleDefinition
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public ICollection<CompanyMembershipRole> MembershipRoles { get; set; } = new List<CompanyMembershipRole>();

    public ICollection<CompanyRolePermission> Permissions { get; set; } = new List<CompanyRolePermission>();
}

public class CompanyMembershipRole
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CompanyId { get; set; }

    public Guid CompanyMembershipId { get; set; }

    public string CompanyRoleCode { get; set; } = string.Empty;

    public DateTime AssignedAtUtc { get; set; } = DateTime.UtcNow;

    public Guid? AssignedByUserId { get; set; }

    public CompanyMembership Membership { get; set; } = null!;

    public CompanyRoleDefinition Role { get; set; } = null!;

    public AppUser? AssignedByUser { get; set; }
}

public class Permission
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Code { get; set; } = string.Empty;

    public string? Description { get; set; }

    public PermissionScope Scope { get; set; } = PermissionScope.Company;

    public ICollection<CompanyRolePermission> CompanyRoles { get; set; } = new List<CompanyRolePermission>();
}

public class CompanyRolePermission
{
    public string CompanyRoleCode { get; set; } = string.Empty;

    public Guid PermissionId { get; set; }

    public PermissionScope Scope { get; set; } = PermissionScope.Company;

    public CompanyRoleDefinition Role { get; set; } = null!;

    public Permission Permission { get; set; } = null!;
}
