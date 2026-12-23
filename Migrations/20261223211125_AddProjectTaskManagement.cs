using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectTaskManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProjectTasks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Priority = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Pending"),
                    DueAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AssigneeCompanyMembershipId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectTasks", x => x.Id);
                    table.CheckConstraint("CK_ProjectTasks_Priority", "\"Priority\" IN ('Low', 'Medium', 'High')");
                    table.CheckConstraint("CK_ProjectTasks_Status", "\"Status\" IN ('Pending', 'InProgress', 'Completed')");
                    table.CheckConstraint("CK_ProjectTasks_CompletedAtUtc", "(\"Status\" = 'Completed' AND \"CompletedAtUtc\" IS NOT NULL) OR (\"Status\" <> 'Completed' AND \"CompletedAtUtc\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_ProjectTasks_AspNetUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectTasks_CompanyMemberships_CompanyId_AssigneeCompanyMe~",
                        columns: x => new { x.CompanyId, x.AssigneeCompanyMembershipId },
                        principalTable: "CompanyMemberships",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectTasks_Projects_CompanyId_ProjectId",
                        columns: x => new { x.CompanyId, x.ProjectId },
                        principalTable: "Projects",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectTasks_CompanyId_AssigneeCompanyMembershipId",
                table: "ProjectTasks",
                columns: new[] { "CompanyId", "AssigneeCompanyMembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectTasks_CompanyId_ProjectId_AssigneeCompanyMembershipId",
                table: "ProjectTasks",
                columns: new[] { "CompanyId", "ProjectId", "AssigneeCompanyMembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectTasks_CompanyId_ProjectId_Priority",
                table: "ProjectTasks",
                columns: new[] { "CompanyId", "ProjectId", "Priority" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectTasks_CompanyId_ProjectId_Status",
                table: "ProjectTasks",
                columns: new[] { "CompanyId", "ProjectId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectTasks_CreatedByUserId",
                table: "ProjectTasks",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectTasks_DueAtUtc",
                table: "ProjectTasks",
                column: "DueAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProjectTasks");
        }
    }
}
