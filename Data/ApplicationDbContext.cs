
using ConstructionSite;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ConstructionSite.Data;

public class ApplicationDbContext : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>
{
    public ApplicationDbContext(
        DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    // Identity and the deployed company/site tables.
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<CompanyMembership> CompanyMemberships => Set<CompanyMembership>();
    public DbSet<CompanyCreationIdempotency> CompanyCreationIdempotencyRecords => Set<CompanyCreationIdempotency>();
    public DbSet<CompanyInvitation> CompanyInvitations => Set<CompanyInvitation>();
    public DbSet<CompanyRoleDefinition> CompanyRoleDefinitions => Set<CompanyRoleDefinition>();
    public DbSet<CompanyMembershipRole> CompanyMembershipRoles => Set<CompanyMembershipRole>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<CompanyRolePermission> CompanyRolePermissions => Set<CompanyRolePermission>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectTask> ProjectTasks => Set<ProjectTask>();
    public DbSet<ProjectWorker> ProjectWorkers => Set<ProjectWorker>();
    public DbSet<ProjectMaterial> ProjectMaterials => Set<ProjectMaterial>();
    public DbSet<ProjectMaterialMovement> ProjectMaterialMovements => Set<ProjectMaterialMovement>();
    public DbSet<ProjectEquipment> ProjectEquipment => Set<ProjectEquipment>();
    public DbSet<ProjectEquipmentAssignment> ProjectEquipmentAssignments => Set<ProjectEquipmentAssignment>();
    public DbSet<ProjectEquipmentMaintenance> ProjectEquipmentMaintenance => Set<ProjectEquipmentMaintenance>();
    public DbSet<ProjectExpense> ProjectExpenses => Set<ProjectExpense>();
    public DbSet<ProjectExpensePayment> ProjectExpensePayments => Set<ProjectExpensePayment>();
    public DbSet<ProjectRoleDefinition> ProjectRoleDefinitions => Set<ProjectRoleDefinition>();
    public DbSet<ProjectMembership> ProjectMemberships => Set<ProjectMembership>();
    public DbSet<ProjectRolePermission> ProjectRolePermissions => Set<ProjectRolePermission>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Legacy Site-level operational data remains JSON-backed and is excluded.
        // ProjectTask is the distinct relational task model scoped to Projects.
        modelBuilder.Ignore<Worker>();
        modelBuilder.Ignore<Material>();
        modelBuilder.Ignore<Equipment>();
        modelBuilder.Ignore<WorkTask>();
        modelBuilder.Ignore<Notification>();

        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.Property(user => user.DisplayName)
                .IsRequired()
                .HasMaxLength(150);

            entity.Property(user => user.Status)
                .HasConversion<string>()
                .IsRequired()
                .HasMaxLength(20)
                .HasDefaultValue(AppUserStatus.Active);

            entity.ToTable(table => table.HasCheckConstraint(
                "CK_AspNetUsers_Status",
                "\"Status\" IN ('Active', 'Disabled')"));

            entity.Property(user => user.CreatedAtUtc)
                .IsRequired();

            entity.Property(user => user.UpdatedAtUtc)
                .IsRequired();

            entity.Property(user => user.Email)
                .IsRequired()
                .HasMaxLength(256);

            entity.Property(user => user.NormalizedEmail)
                .IsRequired()
                .HasMaxLength(256);

            // Identity's default email index is non-unique. Make the database
            // constraint authoritative in addition to RequireUniqueEmail.
            entity.HasIndex(user => user.NormalizedEmail)
                .IsUnique()
                .HasDatabaseName("EmailIndex");
        });

        // Company configuration
        modelBuilder.Entity<Company>(entity =>
        {
            entity.HasKey(c => c.Id);

            entity.Property(c => c.Name)
                .IsRequired()
                .HasMaxLength(150);

            entity.Property(c => c.Address)
                .HasMaxLength(250)
                .IsRequired(false);

            entity.Property(c => c.PhoneNumber)
                .HasMaxLength(30)
                .IsRequired(false);

            entity.Property(c => c.Email)
                .IsRequired()
                .HasMaxLength(150);

            entity.Property(c => c.Slug)
                .IsRequired()
                .HasMaxLength(80);

            entity.Property(c => c.DefaultTimeZone)
                .IsRequired()
                .HasMaxLength(100)
                .HasDefaultValue("Africa/Addis_Ababa");

            entity.Property(c => c.OwnerInvariantVersion)
                .IsRequired()
                .HasDefaultValue(0L);

            // Npgsql maps a generated uint row-version token to PostgreSQL's
            // built-in xmin system column; no user-managed column is created.
            entity.Property<uint>("xmin")
                .IsRowVersion();

            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Companies_Slug_Lowercase",
                "\"Slug\" = lower(\"Slug\")"));

            entity.HasOne(c => c.CreatedByUser)
                .WithMany()
                .HasForeignKey(c => c.CreatedByUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(c => c.Name);
            entity.HasIndex(c => c.Slug).IsUnique();
        });

        modelBuilder.Entity<CompanyCreationIdempotency>(entity =>
        {
            entity.HasKey(record => record.Id);

            entity.Property(record => record.IdempotencyKey)
                .IsRequired()
                .HasMaxLength(36);

            entity.Property(record => record.RequestHash)
                .IsRequired()
                .HasColumnType("bytea");

            entity.Property(record => record.CreatedAtUtc)
                .HasColumnType("timestamp with time zone")
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .IsRequired();

            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_CompanyCreationIdempotency_RequestHash_Length",
                    "octet_length(\"RequestHash\") = 32");
                table.HasCheckConstraint(
                    "CK_CompanyCreationIdempotency_IdempotencyKey_UuidV4",
                    "\"IdempotencyKey\" ~ '^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$'");
            });

            entity.HasOne(record => record.User)
                .WithMany()
                .HasForeignKey(record => record.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(record => record.Company)
                .WithMany()
                .HasForeignKey(record => record.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(record => new { record.UserId, record.IdempotencyKey })
                .IsUnique();
            entity.HasIndex(record => record.CompanyId);
        });

        modelBuilder.Entity<CompanyInvitation>(entity =>
        {
            entity.HasKey(invitation => invitation.Id);
            entity.Property(invitation => invitation.NormalizedInviteeEmail)
                .IsRequired().HasMaxLength(256);
            entity.Property(invitation => invitation.TokenHash)
                .IsRequired().HasColumnType("bytea");
            entity.Property(invitation => invitation.TokenHashVersion)
                .IsRequired().HasDefaultValue((short)1);
            entity.Property(invitation => invitation.Status)
                .HasConversion<string>().HasMaxLength(20).IsRequired()
                .HasDefaultValue(CompanyInvitationStatus.Pending);
            entity.Property(invitation => invitation.CreatedAtUtc)
                .HasColumnType("timestamp with time zone").IsRequired();
            entity.Property(invitation => invitation.ExpiresAtUtc)
                .HasColumnType("timestamp with time zone").IsRequired();
            entity.Property(invitation => invitation.AcceptedAtUtc)
                .HasColumnType("timestamp with time zone");
            entity.Property(invitation => invitation.RevokedAtUtc)
                .HasColumnType("timestamp with time zone");

            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_CompanyInvitations_Status",
                    "\"Status\" IN ('Pending', 'Accepted', 'Revoked', 'Expired')");
                table.HasCheckConstraint("CK_CompanyInvitations_TokenHash_Length",
                    "octet_length(\"TokenHash\") = 32");
                table.HasCheckConstraint("CK_CompanyInvitations_TokenHashVersion",
                    "\"TokenHashVersion\" = 1");
            });

            entity.HasOne(invitation => invitation.Company)
                .WithMany().HasForeignKey(invitation => invitation.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(invitation => invitation.InvitedByUser)
                .WithMany().HasForeignKey(invitation => invitation.InvitedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(invitation => new { invitation.CompanyId, invitation.NormalizedInviteeEmail })
                .IsUnique().HasDatabaseName("IX_CompanyInvitations_CompanyId_NormalizedInviteeEmail_Pending")
                .HasFilter("\"Status\" = 'Pending'");
            entity.HasIndex(invitation => invitation.TokenHash)
                .IsUnique().HasDatabaseName("IX_CompanyInvitations_TokenHash");
            entity.HasIndex(invitation => invitation.InvitedByUserId);
        });

        // Site configuration
        modelBuilder.Entity<Site>(entity =>
        {
            entity.HasKey(s => s.Id);

            entity.Property(s => s.Name)
                .IsRequired()
                .HasMaxLength(150);

            entity.HasOne(s => s.Company)
                .WithMany(c => c.Sites)
                .HasForeignKey(s => s.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(s => s.CompanyId);
        });

        modelBuilder.Entity<CompanyMembership>(entity =>
        {
            entity.HasKey(m => m.Id);
            entity.HasAlternateKey(m => new { m.CompanyId, m.Id });

            entity.Property(m => m.Status)
                .HasConversion<string>()
                .HasMaxLength(20)
                .HasDefaultValue(CompanyMembershipStatus.Active)
                .IsRequired();

            entity.ToTable(table => table.HasCheckConstraint(
                "CK_CompanyMemberships_Status",
                "\"Status\" IN ('Active', 'Suspended', 'Removed')"));

            entity.Property(m => m.JoinedAtUtc)
                .HasColumnType("timestamp with time zone")
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .IsRequired();

            entity.Property(m => m.CreatedAtUtc)
                .HasColumnType("timestamp with time zone")
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .IsRequired();

            entity.HasOne(m => m.Company)
                .WithMany(c => c.Memberships)
                .HasForeignKey(m => m.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(m => m.User)
                .WithMany()
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(m => new { m.CompanyId, m.UserId }).IsUnique();
            entity.HasIndex(m => new { m.UserId, m.Status });
        });

        modelBuilder.Entity<CompanyRoleDefinition>(entity =>
        {
            entity.HasKey(role => role.Code);
            entity.Property(role => role.Code).HasMaxLength(40).IsRequired();
            entity.Property(role => role.Name).HasMaxLength(80).IsRequired();
            entity.HasData(
                new CompanyRoleDefinition { Code = CompanyRoleCodes.Owner, Name = "Owner" },
                new CompanyRoleDefinition { Code = CompanyRoleCodes.Admin, Name = "Admin" },
                new CompanyRoleDefinition { Code = CompanyRoleCodes.Member, Name = "Member" });
        });

        modelBuilder.Entity<CompanyMembershipRole>(entity =>
        {
            entity.HasKey(role => role.Id);

            entity.Property(role => role.CompanyRoleCode)
                .HasMaxLength(40)
                .IsRequired();

            entity.Property(role => role.AssignedAtUtc)
                .HasColumnType("timestamp with time zone")
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .IsRequired();

            entity.HasOne<Company>()
                .WithMany()
                .HasForeignKey(role => role.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(role => role.Membership)
                .WithMany(membership => membership.Roles)
                .HasForeignKey(role => new { role.CompanyId, role.CompanyMembershipId })
                .HasPrincipalKey(membership => new { membership.CompanyId, membership.Id })
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(role => role.Role)
                .WithMany(definition => definition.MembershipRoles)
                .HasForeignKey(role => role.CompanyRoleCode)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(role => role.AssignedByUser)
                .WithMany()
                .HasForeignKey(role => role.AssignedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(role => new { role.CompanyMembershipId, role.CompanyRoleCode }).IsUnique();
            entity.HasIndex(role => new { role.CompanyId, role.CompanyMembershipId });
        });

        modelBuilder.Entity<Permission>(entity =>
        {
            entity.HasKey(permission => permission.Id);
            entity.HasAlternateKey(permission => new { permission.Id, permission.Scope });
            entity.Property(permission => permission.Code).HasMaxLength(100).IsRequired();
            entity.Property(permission => permission.Description).HasMaxLength(250);
            entity.Property(permission => permission.Scope)
                .HasConversion<string>()
                .HasMaxLength(20)
                .IsRequired();

            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Permissions_Scope",
                "\"Scope\" IN ('Company', 'Project')"));

            entity.HasIndex(permission => permission.Code).IsUnique();

            entity.HasData(
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA01"), Code = CompanyPermissionCodes.Read, Description = "Read company information.", Scope = PermissionScope.Company },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA02"), Code = CompanyPermissionCodes.Update, Description = "Update company information.", Scope = PermissionScope.Company },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA03"), Code = CompanyPermissionCodes.MembersRead, Description = "Read company memberships.", Scope = PermissionScope.Company },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA04"), Code = CompanyPermissionCodes.MembersInviteOrdinary, Description = "Invite ordinary company members.", Scope = PermissionScope.Company },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA05"), Code = CompanyPermissionCodes.MembersManageOrdinary, Description = "Manage ordinary company memberships.", Scope = PermissionScope.Company },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA06"), Code = CompanyPermissionCodes.MembersManageAdmin, Description = "Grant or remove the Admin role; Owner only.", Scope = PermissionScope.Company },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA07"), Code = CompanyPermissionCodes.ProjectsCreateManage, Description = "Create and manage company projects.", Scope = PermissionScope.Company },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA08"), Code = ProjectPermissionCodes.Read, Description = "Read project information.", Scope = PermissionScope.Project },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA09"), Code = ProjectPermissionCodes.Update, Description = "Update project information.", Scope = PermissionScope.Project },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0A"), Code = ProjectPermissionCodes.MembersRead, Description = "Read project memberships.", Scope = PermissionScope.Project },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0B"), Code = ProjectPermissionCodes.MembersManageBasic, Description = "Manage basic project memberships.", Scope = PermissionScope.Project },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0C"), Code = ProjectPermissionCodes.TasksManage, Description = "Manage project tasks.", Scope = PermissionScope.Project },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0D"), Code = ProjectPermissionCodes.InventoryManage, Description = "Manage project inventory.", Scope = PermissionScope.Project },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0E"), Code = ProjectPermissionCodes.EquipmentManage, Description = "Manage project equipment.", Scope = PermissionScope.Project },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA11"), Code = ProjectPermissionCodes.ExpensesManage, Description = "Manage project expenses.", Scope = PermissionScope.Project },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0F"), Code = ProjectPermissionCodes.NotificationsRead, Description = "Read project notifications.", Scope = PermissionScope.Project },
                new Permission { Id = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA10"), Code = ProjectPermissionCodes.WorkersManage, Description = "Manage operational workers assigned to projects.", Scope = PermissionScope.Project });
        });

        modelBuilder.Entity<CompanyRolePermission>(entity =>
        {
            entity.HasKey(rolePermission => new { rolePermission.CompanyRoleCode, rolePermission.PermissionId });

            entity.Property(rolePermission => rolePermission.CompanyRoleCode)
                .HasMaxLength(40)
                .IsRequired();

            entity.Property(rolePermission => rolePermission.Scope)
                .HasConversion<string>()
                .HasMaxLength(20)
                .HasDefaultValue(PermissionScope.Company)
                .IsRequired();

            entity.ToTable(table => table.HasCheckConstraint(
                "CK_CompanyRolePermissions_Scope",
                "\"Scope\" = 'Company'"));

            entity.HasOne(rolePermission => rolePermission.Role)
                .WithMany(role => role.Permissions)
                .HasForeignKey(rolePermission => rolePermission.CompanyRoleCode)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(rolePermission => rolePermission.Permission)
                .WithMany(permission => permission.CompanyRoles)
                .HasForeignKey(rolePermission => new { rolePermission.PermissionId, rolePermission.Scope })
                .HasPrincipalKey(permission => new { permission.Id, permission.Scope })
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(rolePermission => new { rolePermission.PermissionId, rolePermission.Scope });

            entity.HasData(
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Owner, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA01"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Owner, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA02"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Owner, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA03"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Owner, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA04"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Owner, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA05"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Owner, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA06"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Owner, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA07"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Admin, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA01"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Admin, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA02"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Admin, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA03"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Admin, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA04"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Admin, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA05"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Admin, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA07"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Member, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA01"), Scope = PermissionScope.Company },
                new CompanyRolePermission { CompanyRoleCode = CompanyRoleCodes.Member, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA03"), Scope = PermissionScope.Company });
        });

        modelBuilder.Entity<Project>(entity =>
        {
            entity.HasKey(project => project.Id);
            entity.HasAlternateKey(project => new { project.CompanyId, project.Id });

            entity.Property(project => project.Code)
                .IsRequired()
                .HasMaxLength(40);
            entity.Property(project => project.Name)
                .IsRequired()
                .HasMaxLength(150);
            entity.Property(project => project.Location).HasMaxLength(250);
            entity.Property(project => project.Description).HasMaxLength(500);
            entity.Property(project => project.Status)
                .HasConversion<string>()
                .HasMaxLength(20)
                .HasDefaultValue(ProjectStatus.Active)
                .IsRequired();
            entity.Property(project => project.AccessMode)
                .HasConversion<string>()
                .HasMaxLength(30)
                .HasDefaultValue(ProjectAccessMode.AssignedMembers)
                .IsRequired();
            entity.Property(project => project.CurrencyCode)
                .IsRequired()
                .HasMaxLength(3)
                .HasDefaultValue("ETB");
            entity.Property(project => project.TimeZone)
                .IsRequired()
                .HasMaxLength(100)
                .HasDefaultValue("Africa/Addis_Ababa");
            entity.Property(project => project.CreatedAtUtc)
                .HasColumnType("timestamp with time zone")
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .IsRequired();

            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_Projects_Status",
                    "\"Status\" IN ('Active', 'Paused', 'Completed', 'Archived')");
                table.HasCheckConstraint(
                    "CK_Projects_AccessMode",
                    "\"AccessMode\" IN ('AssignedMembers', 'CompanyMembers')");
                table.HasCheckConstraint(
                    "CK_Projects_CurrencyCode",
                    "\"CurrencyCode\" ~ '^[A-Z]{3}$'");
            });

            entity.HasOne(project => project.Company)
                .WithMany(company => company.Projects)
                .HasForeignKey(project => project.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(project => project.CreatedByUser)
                .WithMany()
                .HasForeignKey(project => project.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(project => new { project.CompanyId, project.Code }).IsUnique();
        });

        modelBuilder.Entity<ProjectRoleDefinition>(entity =>
        {
            entity.HasKey(role => role.Code);
            entity.Property(role => role.Code).HasMaxLength(40).IsRequired();
            entity.Property(role => role.Name).HasMaxLength(80).IsRequired();
            entity.HasData(
                new ProjectRoleDefinition { Code = ProjectRoleCodes.ProjectMember, Name = "Project Member" },
                new ProjectRoleDefinition { Code = ProjectRoleCodes.ProjectManager, Name = "Project Manager" },
                new ProjectRoleDefinition { Code = ProjectRoleCodes.Worker, Name = "Worker" });
        });

        modelBuilder.Entity<ProjectMembership>(entity =>
        {
            entity.HasKey(membership => membership.Id);
            entity.Property(membership => membership.ProjectRoleCode)
                .HasMaxLength(40)
                .IsRequired();
            entity.Property(membership => membership.AssignedAtUtc)
                .HasColumnType("timestamp with time zone")
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .IsRequired();

            entity.HasOne(membership => membership.Project)
                .WithMany(project => project.Memberships)
                .HasForeignKey(membership => new { membership.CompanyId, membership.ProjectId })
                .HasPrincipalKey(project => new { project.CompanyId, project.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(membership => membership.CompanyMembership)
                .WithMany(companyMembership => companyMembership.ProjectMemberships)
                .HasForeignKey(membership => new { membership.CompanyId, membership.CompanyMembershipId })
                .HasPrincipalKey(companyMembership => new { companyMembership.CompanyId, companyMembership.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(membership => membership.Role)
                .WithMany(role => role.Memberships)
                .HasForeignKey(membership => membership.ProjectRoleCode)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(membership => membership.AssignedByUser)
                .WithMany()
                .HasForeignKey(membership => membership.AssignedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(membership => new { membership.ProjectId, membership.CompanyMembershipId }).IsUnique();
            entity.HasIndex(membership => new { membership.CompanyId, membership.ProjectId });
            entity.HasIndex(membership => new { membership.CompanyId, membership.CompanyMembershipId });
            entity.HasIndex(membership => membership.ProjectRoleCode);
            entity.HasIndex(membership => membership.AssignedByUserId);
        });

        modelBuilder.Entity<ProjectRolePermission>(entity =>
        {
            entity.HasKey(rolePermission => new { rolePermission.ProjectRoleCode, rolePermission.PermissionId });
            entity.Property(rolePermission => rolePermission.ProjectRoleCode)
                .HasMaxLength(40)
                .IsRequired();
            entity.Property(rolePermission => rolePermission.Scope)
                .HasConversion<string>()
                .HasMaxLength(20)
                .IsRequired();

            entity.ToTable(table => table.HasCheckConstraint(
                "CK_ProjectRolePermissions_Scope",
                "\"Scope\" = 'Project'"));

            entity.HasOne(rolePermission => rolePermission.Role)
                .WithMany(role => role.Permissions)
                .HasForeignKey(rolePermission => rolePermission.ProjectRoleCode)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(rolePermission => rolePermission.Permission)
                .WithMany()
                .HasForeignKey(rolePermission => new { rolePermission.PermissionId, rolePermission.Scope })
                .HasPrincipalKey(permission => new { permission.Id, permission.Scope })
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(rolePermission => new { rolePermission.PermissionId, rolePermission.Scope });

            entity.HasData(
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectMember, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA08"), Scope = PermissionScope.Project },
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectMember, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0A"), Scope = PermissionScope.Project },
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectMember, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0F"), Scope = PermissionScope.Project },
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectManager, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA08"), Scope = PermissionScope.Project },
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectManager, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA09"), Scope = PermissionScope.Project },
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectManager, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0A"), Scope = PermissionScope.Project },
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectManager, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0B"), Scope = PermissionScope.Project },
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectManager, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0C"), Scope = PermissionScope.Project },
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectManager, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0D"), Scope = PermissionScope.Project },
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectManager, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0E"), Scope = PermissionScope.Project },
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectManager, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA11"), Scope = PermissionScope.Project },
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectManager, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA0F"), Scope = PermissionScope.Project },
                new ProjectRolePermission { ProjectRoleCode = ProjectRoleCodes.ProjectManager, PermissionId = new Guid("96B46B90-5AE9-4FB5-8D12-1D6B8EF7AA10"), Scope = PermissionScope.Project });
        });

        modelBuilder.Entity<ProjectTask>(entity =>
        {
            entity.HasKey(task => task.Id);
            entity.Property(task => task.Title).HasMaxLength(150).IsRequired();
            entity.Property(task => task.Description).HasMaxLength(2000);
            entity.Property(task => task.Priority).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(task => task.Status).HasConversion<string>().HasMaxLength(20)
                .HasDefaultValue(TaskStatus.Pending).IsRequired();
            entity.Property(task => task.DueAtUtc).HasColumnType("timestamp with time zone");
            entity.Property(task => task.CreatedAtUtc).HasColumnType("timestamp with time zone")
                .HasDefaultValueSql("CURRENT_TIMESTAMP").IsRequired();
            entity.Property(task => task.UpdatedAtUtc).HasColumnType("timestamp with time zone")
                .HasDefaultValueSql("CURRENT_TIMESTAMP").IsRequired();
            entity.Property(task => task.CompletedAtUtc).HasColumnType("timestamp with time zone");
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_ProjectTasks_Priority", "\"Priority\" IN ('Low', 'Medium', 'High')");
                table.HasCheckConstraint("CK_ProjectTasks_Status", "\"Status\" IN ('Pending', 'InProgress', 'Completed')");
                table.HasCheckConstraint("CK_ProjectTasks_CompletedAtUtc",
                    "(\"Status\" = 'Completed' AND \"CompletedAtUtc\" IS NOT NULL) OR (\"Status\" <> 'Completed' AND \"CompletedAtUtc\" IS NULL)");
            });
            entity.HasOne(task => task.Project)
                .WithMany(project => project.Tasks)
                .HasForeignKey(task => new { task.CompanyId, task.ProjectId })
                .HasPrincipalKey(project => new { project.CompanyId, project.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(task => task.AssigneeCompanyMembership)
                .WithMany()
                .HasForeignKey(task => new { task.CompanyId, task.AssigneeCompanyMembershipId })
                .HasPrincipalKey(membership => new { membership.CompanyId, membership.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(task => task.CreatedByUser)
                .WithMany()
                .HasForeignKey(task => task.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(task => new { task.CompanyId, task.ProjectId, task.Status });
            entity.HasIndex(task => new { task.CompanyId, task.ProjectId, task.Priority });
            entity.HasIndex(task => new { task.CompanyId, task.ProjectId, task.AssigneeCompanyMembershipId });
            entity.HasIndex(task => task.DueAtUtc);
        });

        modelBuilder.Entity<ProjectWorker>(entity =>
        {
            entity.HasKey(worker => worker.Id);
            entity.Property(worker => worker.FullName).HasMaxLength(150).IsRequired();
            entity.Property(worker => worker.PhoneNumber).HasMaxLength(32);
            entity.Property(worker => worker.EmailAddress).HasMaxLength(254);
            entity.Property(worker => worker.JobTitle).HasMaxLength(100).IsRequired();
            entity.Property(worker => worker.Status).HasConversion<string>().HasMaxLength(20)
                .HasDefaultValue(ProjectWorkerStatus.Active).IsRequired();
            entity.Property(worker => worker.Notes).HasMaxLength(1000);
            entity.Property(worker => worker.CreatedAtUtc).HasColumnType("timestamp with time zone")
                .HasDefaultValueSql("CURRENT_TIMESTAMP").IsRequired();
            entity.Property(worker => worker.UpdatedAtUtc).HasColumnType("timestamp with time zone")
                .HasDefaultValueSql("CURRENT_TIMESTAMP").IsRequired();
            entity.Property(worker => worker.ArchivedAtUtc).HasColumnType("timestamp with time zone");
            entity.ToTable(table => table.HasCheckConstraint("CK_ProjectWorkers_Status",
                "\"Status\" IN ('Active', 'OnLeave', 'Unavailable', 'Terminated')"));
            entity.HasOne(worker => worker.Project)
                .WithMany(project => project.Workers)
                .HasForeignKey(worker => new { worker.CompanyId, worker.ProjectId })
                .HasPrincipalKey(project => new { project.CompanyId, project.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(worker => new { worker.CompanyId, worker.ProjectId, worker.Status });
            entity.HasIndex(worker => new { worker.CompanyId, worker.ProjectId, worker.FullName });
            entity.HasIndex(worker => new { worker.CompanyId, worker.ProjectId, worker.JobTitle });
            entity.HasIndex(worker => new { worker.CompanyId, worker.ProjectId, worker.EmailAddress })
                .IsUnique().HasFilter("\"EmailAddress\" IS NOT NULL AND \"ArchivedAtUtc\" IS NULL");
        });

        modelBuilder.Entity<ProjectMaterial>(entity =>
        {
            entity.HasKey(material => material.Id);
            entity.HasAlternateKey(material => new { material.CompanyId, material.ProjectId, material.Id });
            entity.Property(material => material.Name).HasMaxLength(150).IsRequired();
            entity.Property(material => material.NameKey).HasComputedColumnSql("lower(\"Name\")", stored: true);
            entity.Property(material => material.Description).HasMaxLength(1000);
            entity.Property(material => material.Category).HasMaxLength(80).IsRequired();
            entity.Property(material => material.UnitCode).HasMaxLength(24).IsRequired();
            entity.Property(material => material.CurrentQuantity).HasPrecision(18, 3).HasDefaultValue(0m);
            entity.Property(material => material.MinimumQuantity).HasPrecision(18, 3).HasDefaultValue(0m);
            entity.Property(material => material.UnitCost).HasPrecision(18, 2);
            entity.Property(material => material.CurrencyCode).HasMaxLength(3).HasDefaultValue("ETB").IsRequired();
            entity.Property(material => material.SupplierName).HasMaxLength(150);
            entity.Property(material => material.SupplierContact).HasMaxLength(254);
            entity.Property(material => material.CreatedAtUtc).HasColumnType("timestamp with time zone").HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.Property(material => material.UpdatedAtUtc).HasColumnType("timestamp with time zone").HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.Property(material => material.ArchivedAtUtc).HasColumnType("timestamp with time zone");
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_ProjectMaterials_Quantity", "\"CurrentQuantity\" >= 0 AND \"MinimumQuantity\" >= 0");
                table.HasCheckConstraint("CK_ProjectMaterials_UnitCost", "\"UnitCost\" IS NULL OR \"UnitCost\" >= 0");
                table.HasCheckConstraint("CK_ProjectMaterials_Currency", "\"CurrencyCode\" ~ '^[A-Z]{3}$'");
                table.HasCheckConstraint("CK_ProjectMaterials_UnitCode", "\"UnitCode\" IN ('kg', 'g', 'ton', 'bag', 'piece', 'm3', 'm2', 'meter', 'liter', 'set', 'other')");
            });
            entity.HasOne(material => material.Project).WithMany(project => project.Materials)
                .HasForeignKey(material => new { material.CompanyId, material.ProjectId })
                .HasPrincipalKey(project => new { project.CompanyId, project.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(material => new { material.CompanyId, material.ProjectId, material.NameKey })
                .IsUnique().HasFilter("\"ArchivedAtUtc\" IS NULL");
            entity.HasIndex(material => new { material.CompanyId, material.ProjectId, material.Category });
            entity.HasIndex(material => new { material.CompanyId, material.ProjectId, material.CurrentQuantity, material.MinimumQuantity });
        });

        modelBuilder.Entity<ProjectMaterialMovement>(entity =>
        {
            entity.HasKey(movement => movement.Id);
            entity.Property(movement => movement.Type).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(movement => movement.SequenceNumber).IsRequired();
            entity.Property(movement => movement.QuantityChange).HasPrecision(18, 3);
            entity.Property(movement => movement.ResultingBalance).HasPrecision(18, 3);
            entity.Property(movement => movement.UnitCost).HasPrecision(18, 2);
            entity.Property(movement => movement.SupplierName).HasMaxLength(150);
            entity.Property(movement => movement.Reference).HasMaxLength(120);
            entity.Property(movement => movement.Reason).HasMaxLength(300).IsRequired();
            entity.Property(movement => movement.Notes).HasMaxLength(1000);
            entity.Property(movement => movement.CreatedAtUtc).HasColumnType("timestamp with time zone").HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_ProjectMaterialMovements_Quantity", "\"QuantityChange\" <> 0 AND ((\"Type\" = 'Receipt' AND \"QuantityChange\" > 0) OR (\"Type\" = 'Issue' AND \"QuantityChange\" < 0) OR \"Type\" = 'Adjustment')");
                table.HasCheckConstraint("CK_ProjectMaterialMovements_Balance", "\"ResultingBalance\" >= 0");
                table.HasCheckConstraint("CK_ProjectMaterialMovements_UnitCost", "\"UnitCost\" IS NULL OR \"UnitCost\" >= 0");
                table.HasCheckConstraint("CK_ProjectMaterialMovements_Reason", "length(trim(\"Reason\")) > 0");
            });
            entity.HasOne(movement => movement.Material).WithMany(material => material.Movements)
                .HasForeignKey(movement => new { movement.CompanyId, movement.ProjectId, movement.MaterialId })
                .HasPrincipalKey(material => new { material.CompanyId, material.ProjectId, material.Id }).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(movement => movement.ActorCompanyMembership).WithMany()
                .HasForeignKey(movement => new { movement.CompanyId, movement.ActorCompanyMembershipId })
                .HasPrincipalKey(membership => new { membership.CompanyId, membership.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(movement => new { movement.CompanyId, movement.ProjectId, movement.MaterialId, movement.CreatedAtUtc, movement.Id });
            entity.HasIndex(movement => new { movement.CompanyId, movement.ProjectId, movement.MaterialId, movement.SequenceNumber }).IsUnique();
            entity.HasIndex(movement => movement.ActorCompanyMembershipId);
        });

        modelBuilder.Entity<ProjectEquipment>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.HasAlternateKey(item => new { item.CompanyId, item.ProjectId, item.Id });
            entity.Property(item => item.Name).HasMaxLength(150).IsRequired();
            entity.Property(item => item.Category).HasMaxLength(80).IsRequired();
            entity.Property(item => item.Description).HasMaxLength(1000);
            entity.Property(item => item.AssetIdentifier).HasMaxLength(120);
            entity.Property(item => item.Manufacturer).HasMaxLength(120);
            entity.Property(item => item.Model).HasMaxLength(120);
            entity.Property(item => item.PurchaseCost).HasPrecision(18, 2);
            entity.Property(item => item.Condition).HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(24);
            entity.Property(item => item.Notes).HasMaxLength(1000);
            entity.Property(item => item.CreatedAtUtc).HasColumnType("timestamp with time zone").HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.Property(item => item.UpdatedAtUtc).HasColumnType("timestamp with time zone").HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.Property(item => item.ArchivedAtUtc).HasColumnType("timestamp with time zone");
            entity.ToTable(table => { table.HasCheckConstraint("CK_ProjectEquipment_Cost", "\"PurchaseCost\" IS NULL OR \"PurchaseCost\" >= 0"); table.HasCheckConstraint("CK_ProjectEquipment_Status", "\"Status\" IN ('Available', 'InUse', 'UnderMaintenance', 'Retired')"); });
            entity.HasOne(item => item.Project).WithMany(project => project.Equipment).HasForeignKey(item => new { item.CompanyId, item.ProjectId }).HasPrincipalKey(project => new { project.CompanyId, project.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.CompanyId, item.ProjectId, item.AssetIdentifier }).IsUnique().HasFilter("\"AssetIdentifier\" IS NOT NULL AND \"ArchivedAtUtc\" IS NULL");
            entity.HasIndex(item => new { item.CompanyId, item.ProjectId, item.Status });
        });
        modelBuilder.Entity<ProjectEquipmentAssignment>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.Property(item => item.AssignedAtUtc).HasColumnType("timestamp with time zone");
            entity.Property(item => item.ReleasedAtUtc).HasColumnType("timestamp with time zone");
            entity.HasOne(item => item.Equipment).WithMany(equipment => equipment.Assignments).HasForeignKey(item => new { item.CompanyId, item.ProjectId, item.EquipmentId }).HasPrincipalKey(equipment => new { equipment.CompanyId, equipment.ProjectId, equipment.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Worker).WithMany().HasForeignKey(item => new { item.CompanyId, item.ProjectId, item.WorkerId }).HasPrincipalKey(worker => new { worker.CompanyId, worker.ProjectId, worker.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.CompanyId, item.ProjectId, item.EquipmentId }).IsUnique().HasFilter("\"ReleasedAtUtc\" IS NULL");
            entity.HasIndex(item => new { item.CompanyId, item.ProjectId, item.WorkerId, item.AssignedAtUtc });
        });
        modelBuilder.Entity<ProjectEquipmentMaintenance>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Type).HasMaxLength(80).IsRequired();
            entity.Property(item => item.Description).HasMaxLength(1000).IsRequired();
            entity.Property(item => item.Cost).HasPrecision(18, 2);
            entity.Property(item => item.ServiceProvider).HasMaxLength(150);
            entity.Property(item => item.Notes).HasMaxLength(1000);
            entity.Property(item => item.CreatedAtUtc).HasColumnType("timestamp with time zone");
            entity.Property(item => item.CompletedAtUtc).HasColumnType("timestamp with time zone");
            entity.ToTable(table => table.HasCheckConstraint("CK_ProjectEquipmentMaintenance_Cost", "\"Cost\" IS NULL OR \"Cost\" >= 0"));
            entity.HasOne(item => item.Equipment).WithMany(equipment => equipment.MaintenanceRecords).HasForeignKey(item => new { item.CompanyId, item.ProjectId, item.EquipmentId }).HasPrincipalKey(equipment => new { equipment.CompanyId, equipment.ProjectId, equipment.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.CompanyId, item.ProjectId, item.EquipmentId, item.MaintenanceDate });
        });

        modelBuilder.Entity<ProjectExpense>(entity =>
        {
            entity.HasKey(expense => expense.Id);
            entity.HasAlternateKey(expense => new { expense.CompanyId, expense.ProjectId, expense.Id });
            entity.HasAlternateKey(expense => new { expense.CompanyId, expense.ProjectId, expense.Id, expense.CurrencyCode });
            entity.Property(expense => expense.Description).HasMaxLength(500).IsRequired();
            entity.Property(expense => expense.Category).HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(expense => expense.Amount).HasPrecision(18, 2).IsRequired();
            entity.Property(expense => expense.CurrencyCode).HasMaxLength(3).HasDefaultValue("ETB").IsRequired();
            entity.Property(expense => expense.ExpenseDate).HasColumnType("date").IsRequired();
            entity.Property(expense => expense.SupplierName).HasMaxLength(150);
            entity.Property(expense => expense.SupplierContact).HasMaxLength(254);
            entity.Property(expense => expense.Notes).HasMaxLength(1000);
            entity.Property(expense => expense.CreatedAtUtc).HasColumnType("timestamp with time zone").HasDefaultValueSql("CURRENT_TIMESTAMP").IsRequired();
            entity.Property(expense => expense.UpdatedAtUtc).HasColumnType("timestamp with time zone").HasDefaultValueSql("CURRENT_TIMESTAMP").IsRequired();
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_ProjectExpenses_Amount", "\"Amount\" > 0");
                table.HasCheckConstraint("CK_ProjectExpenses_Category", "\"Category\" IN ('Materials', 'Labor', 'Equipment', 'Transportation', 'Fuel', 'Accommodation', 'Subcontractor', 'Other')");
                table.HasCheckConstraint("CK_ProjectExpenses_Currency", "\"CurrencyCode\" ~ '^[A-Z]{3}$'");
            });
            entity.HasOne(expense => expense.Project).WithMany(project => project.Expenses)
                .HasForeignKey(expense => new { expense.CompanyId, expense.ProjectId })
                .HasPrincipalKey(project => new { project.CompanyId, project.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(expense => new { expense.CompanyId, expense.ProjectId, expense.ExpenseDate, expense.Id });
            entity.HasIndex(expense => new { expense.CompanyId, expense.ProjectId, expense.Category, expense.ExpenseDate });
        });

        modelBuilder.Entity<ProjectExpensePayment>(entity =>
        {
            entity.HasKey(payment => payment.Id);
            entity.HasAlternateKey(payment => new { payment.CompanyId, payment.ProjectId, payment.ExpenseId, payment.Id });
            entity.Property(payment => payment.Amount).HasPrecision(18, 2).IsRequired();
            entity.Property(payment => payment.CurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(payment => payment.PaymentDate).HasColumnType("date").IsRequired();
            entity.Property(payment => payment.PaymentMethod).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(payment => payment.Reference).HasMaxLength(120);
            entity.Property(payment => payment.Notes).HasMaxLength(1000);
            entity.Property(payment => payment.ReversalReason).HasMaxLength(300);
            entity.Property(payment => payment.CreatedAtUtc).HasColumnType("timestamp with time zone").HasDefaultValueSql("CURRENT_TIMESTAMP").IsRequired();
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_ProjectExpensePayments_Amount", "\"Amount\" > 0");
                table.HasCheckConstraint("CK_ProjectExpensePayments_Method", "\"PaymentMethod\" IN ('Cash', 'BankTransfer', 'MobileMoney', 'Cheque', 'Other')");
                table.HasCheckConstraint("CK_ProjectExpensePayments_Currency", "\"CurrencyCode\" ~ '^[A-Z]{3}$'");
                table.HasCheckConstraint("CK_ProjectExpensePayments_Reversal", "(\"ReversesPaymentId\" IS NULL AND \"ReversalReason\" IS NULL) OR (\"ReversesPaymentId\" IS NOT NULL AND length(trim(\"ReversalReason\")) BETWEEN 1 AND 300)");
            });
            entity.HasOne(payment => payment.Expense).WithMany(expense => expense.Payments)
                .HasForeignKey(payment => new { payment.CompanyId, payment.ProjectId, payment.ExpenseId, payment.CurrencyCode })
                .HasPrincipalKey(expense => new { expense.CompanyId, expense.ProjectId, expense.Id, expense.CurrencyCode }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(payment => payment.RecordedByMembership).WithMany()
                .HasForeignKey(payment => new { payment.CompanyId, payment.RecordedByMembershipId })
                .HasPrincipalKey(membership => new { membership.CompanyId, membership.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(payment => payment.ReversesPayment).WithMany()
                .HasForeignKey(payment => new { payment.CompanyId, payment.ProjectId, payment.ExpenseId, payment.ReversesPaymentId })
                .HasPrincipalKey(payment => new { payment.CompanyId, payment.ProjectId, payment.ExpenseId, payment.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(payment => new { payment.CompanyId, payment.ProjectId, payment.ExpenseId, payment.CreatedAtUtc, payment.Id });
            entity.HasIndex(payment => new { payment.CompanyId, payment.ProjectId, payment.ExpenseId, payment.ReversesPaymentId })
                .IsUnique().HasFilter("\"ReversesPaymentId\" IS NOT NULL");
            entity.HasIndex(payment => payment.RecordedByMembershipId);
        });

    }
}
