using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_Permissions_Id_Scope",
                table: "Permissions",
                columns: new[] { "Id", "Scope" });

            migrationBuilder.CreateTable(
                name: "ProjectRoleDefinitions",
                columns: table => new
                {
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectRoleDefinitions", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "Projects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Location = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Active"),
                    AccessMode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false, defaultValue: "AssignedMembers"),
                    CurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false, defaultValue: "ETB"),
                    TimeZone = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, defaultValue: "Africa/Addis_Ababa"),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects", x => x.Id);
                    table.UniqueConstraint("AK_Projects_CompanyId_Id", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_Projects_AccessMode", "\"AccessMode\" IN ('AssignedMembers', 'CompanyMembers')");
                    table.CheckConstraint("CK_Projects_CurrencyCode", "\"CurrencyCode\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("CK_Projects_Status", "\"Status\" IN ('Active', 'Paused', 'Completed', 'Archived')");
                    table.ForeignKey(
                        name: "FK_Projects_AspNetUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Projects_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProjectRolePermissions",
                columns: table => new
                {
                    ProjectRoleCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PermissionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Scope = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectRolePermissions", x => new { x.ProjectRoleCode, x.PermissionId });
                    table.CheckConstraint("CK_ProjectRolePermissions_Scope", "\"Scope\" = 'Project'");
                    table.ForeignKey(
                        name: "FK_ProjectRolePermissions_Permissions_PermissionId_Scope",
                        columns: x => new { x.PermissionId, x.Scope },
                        principalTable: "Permissions",
                        principalColumns: new[] { "Id", "Scope" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectRolePermissions_ProjectRoleDefinitions_ProjectRoleCo~",
                        column: x => x.ProjectRoleCode,
                        principalTable: "ProjectRoleDefinitions",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProjectMemberships",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyMembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectRoleCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AssignedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    AssignedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectMemberships", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProjectMemberships_AspNetUsers_AssignedByUserId",
                        column: x => x.AssignedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectMemberships_CompanyMemberships_CompanyId_CompanyMemb~",
                        columns: x => new { x.CompanyId, x.CompanyMembershipId },
                        principalTable: "CompanyMemberships",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectMemberships_ProjectRoleDefinitions_ProjectRoleCode",
                        column: x => x.ProjectRoleCode,
                        principalTable: "ProjectRoleDefinitions",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectMemberships_Projects_CompanyId_ProjectId",
                        columns: x => new { x.CompanyId, x.ProjectId },
                        principalTable: "Projects",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Id", "Code", "Description", "Scope" },
                values: new object[,]
                {
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa08"), "project.read", "Read project information.", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa09"), "project.update", "Update project information.", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0a"), "project.members.read", "Read project memberships.", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0b"), "project.members.manage_basic", "Manage basic project memberships.", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0c"), "project.tasks.manage", "Manage project tasks.", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0d"), "project.inventory.manage", "Manage project inventory.", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0e"), "project.equipment.manage", "Manage project equipment.", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0f"), "project.notifications.read", "Read project notifications.", "Project" }
                });

            migrationBuilder.InsertData(
                table: "ProjectRoleDefinitions",
                columns: new[] { "Code", "Name" },
                values: new object[,]
                {
                    { "ProjectManager", "Project Manager" },
                    { "ProjectMember", "Project Member" },
                    { "Worker", "Worker" }
                });

            migrationBuilder.InsertData(
                table: "ProjectRolePermissions",
                columns: new[] { "PermissionId", "ProjectRoleCode", "Scope" },
                values: new object[,]
                {
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa08"), "ProjectManager", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa09"), "ProjectManager", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0a"), "ProjectManager", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0b"), "ProjectManager", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0c"), "ProjectManager", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0d"), "ProjectManager", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0e"), "ProjectManager", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0f"), "ProjectManager", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa08"), "ProjectMember", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0a"), "ProjectMember", "Project" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0f"), "ProjectMember", "Project" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMemberships_AssignedByUserId",
                table: "ProjectMemberships",
                column: "AssignedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMemberships_CompanyId_CompanyMembershipId",
                table: "ProjectMemberships",
                columns: new[] { "CompanyId", "CompanyMembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMemberships_CompanyId_ProjectId",
                table: "ProjectMemberships",
                columns: new[] { "CompanyId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMemberships_ProjectId_CompanyMembershipId",
                table: "ProjectMemberships",
                columns: new[] { "ProjectId", "CompanyMembershipId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMemberships_ProjectRoleCode",
                table: "ProjectMemberships",
                column: "ProjectRoleCode");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectRolePermissions_PermissionId_Scope",
                table: "ProjectRolePermissions",
                columns: new[] { "PermissionId", "Scope" });

            migrationBuilder.CreateIndex(
                name: "IX_Projects_CompanyId_Code",
                table: "Projects",
                columns: new[] { "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Projects_CreatedByUserId",
                table: "Projects",
                column: "CreatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProjectMemberships");

            migrationBuilder.DropTable(
                name: "ProjectRolePermissions");

            migrationBuilder.DropTable(
                name: "Projects");

            migrationBuilder.DropTable(
                name: "ProjectRoleDefinitions");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Permissions_Id_Scope",
                table: "Permissions");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa08"));

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa09"));

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0a"));

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0b"));

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0c"));

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0d"));

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0e"));

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa0f"));
        }
    }
}
