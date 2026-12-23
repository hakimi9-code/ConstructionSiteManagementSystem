using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectWorkerManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProjectWorkers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    FullName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    PhoneNumber = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    EmailAddress = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    JobTitle = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Active"),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    ArchivedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectWorkers", x => x.Id);
                    table.CheckConstraint("CK_ProjectWorkers_Status", "\"Status\" IN ('Active', 'OnLeave', 'Unavailable', 'Terminated')");
                    table.ForeignKey(
                        name: "FK_ProjectWorkers_Projects_CompanyId_ProjectId",
                        columns: x => new { x.CompanyId, x.ProjectId },
                        principalTable: "Projects",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Id", "Code", "Description", "Scope" },
                values: new object[] { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa10"), "project.workers.manage", "Manage operational workers assigned to projects.", "Project" });

            migrationBuilder.InsertData(
                table: "ProjectRolePermissions",
                columns: new[] { "PermissionId", "ProjectRoleCode", "Scope" },
                values: new object[] { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa10"), "ProjectManager", "Project" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectWorkers_CompanyId_ProjectId_EmailAddress",
                table: "ProjectWorkers",
                columns: new[] { "CompanyId", "ProjectId", "EmailAddress" },
                unique: true,
                filter: "\"EmailAddress\" IS NOT NULL AND \"ArchivedAtUtc\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectWorkers_CompanyId_ProjectId_FullName",
                table: "ProjectWorkers",
                columns: new[] { "CompanyId", "ProjectId", "FullName" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectWorkers_CompanyId_ProjectId_JobTitle",
                table: "ProjectWorkers",
                columns: new[] { "CompanyId", "ProjectId", "JobTitle" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectWorkers_CompanyId_ProjectId_Status",
                table: "ProjectWorkers",
                columns: new[] { "CompanyId", "ProjectId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProjectWorkers");

            migrationBuilder.DeleteData(
                table: "ProjectRolePermissions",
                keyColumns: new[] { "PermissionId", "ProjectRoleCode" },
                keyValues: new object[] { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa10"), "ProjectManager" });

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa10"));
        }
    }
}
