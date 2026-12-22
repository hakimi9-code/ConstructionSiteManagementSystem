using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyTenantFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "PhoneNumber",
                table: "Companies",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(30)",
                oldMaxLength: 30);

            migrationBuilder.AlterColumn<string>(
                name: "Address",
                table: "Companies",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(250)",
                oldMaxLength: 250);

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByUserId",
                table: "Companies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DefaultTimeZone",
                table: "Companies",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "Africa/Addis_Ababa");

            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "Companies",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            // Existing companies predate slugs. Give each a readable lowercase
            // prefix plus its UUID so the backfill is deterministic and unique.
            migrationBuilder.Sql("""
                UPDATE "Companies"
                SET "Slug" = left(
                    coalesce(
                        nullif(trim(both '-' from regexp_replace(lower("Name"), '[^a-z0-9]+', '-', 'g')), ''),
                        'company'),
                    47) || '-' || replace("Id"::text, '-', '')
                WHERE "Slug" IS NULL;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Slug",
                table: "Companies",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80,
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "CompanyMemberships",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Active"),
                    JoinedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyMemberships", x => x.Id);
                    table.UniqueConstraint("AK_CompanyMemberships_CompanyId_Id", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_CompanyMemberships_Status", "\"Status\" IN ('Active', 'Suspended', 'Removed')");
                    table.ForeignKey(
                        name: "FK_CompanyMemberships_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyMemberships_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CompanyRoleDefinitions",
                columns: table => new
                {
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyRoleDefinitions", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "Permissions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    Scope = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Permissions", x => x.Id);
                    table.CheckConstraint("CK_Permissions_Scope", "\"Scope\" IN ('Company', 'Project')");
                });

            migrationBuilder.CreateTable(
                name: "CompanyMembershipRoles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyMembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyRoleCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AssignedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    AssignedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyMembershipRoles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompanyMembershipRoles_AspNetUsers_AssignedByUserId",
                        column: x => x.AssignedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyMembershipRoles_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyMembershipRoles_CompanyMemberships_CompanyId_Company~",
                        columns: x => new { x.CompanyId, x.CompanyMembershipId },
                        principalTable: "CompanyMemberships",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyMembershipRoles_CompanyRoleDefinitions_CompanyRoleCo~",
                        column: x => x.CompanyRoleCode,
                        principalTable: "CompanyRoleDefinitions",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CompanyRolePermissions",
                columns: table => new
                {
                    CompanyRoleCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PermissionId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyRolePermissions", x => new { x.CompanyRoleCode, x.PermissionId });
                    table.ForeignKey(
                        name: "FK_CompanyRolePermissions_CompanyRoleDefinitions_CompanyRoleCo~",
                        column: x => x.CompanyRoleCode,
                        principalTable: "CompanyRoleDefinitions",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyRolePermissions_Permissions_PermissionId",
                        column: x => x.PermissionId,
                        principalTable: "Permissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "CompanyRoleDefinitions",
                columns: new[] { "Code", "Name" },
                values: new object[,]
                {
                    { "Admin", "Admin" },
                    { "Owner", "Owner" }
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Id", "Code", "Description", "Scope" },
                values: new object[,]
                {
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa01"), "company.read", "Read company information.", "Company" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa02"), "company.update", "Update company information.", "Company" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa03"), "company.members.read", "Read company memberships.", "Company" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa04"), "company.members.invite_ordinary", "Invite ordinary company members.", "Company" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa05"), "company.members.manage_ordinary", "Manage ordinary company memberships.", "Company" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa06"), "company.members.manage_admin", "Grant or remove the Admin role; Owner only.", "Company" },
                    { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa07"), "company.projects.create_manage", "Create and manage company projects.", "Company" }
                });

            migrationBuilder.InsertData(
                table: "CompanyRolePermissions",
                columns: new[] { "CompanyRoleCode", "PermissionId" },
                values: new object[,]
                {
                    { "Admin", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa01") },
                    { "Admin", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa02") },
                    { "Admin", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa03") },
                    { "Admin", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa04") },
                    { "Admin", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa05") },
                    { "Admin", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa07") },
                    { "Owner", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa01") },
                    { "Owner", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa02") },
                    { "Owner", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa03") },
                    { "Owner", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa04") },
                    { "Owner", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa05") },
                    { "Owner", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa06") },
                    { "Owner", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa07") }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Companies_CreatedByUserId",
                table: "Companies",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Companies_Slug",
                table: "Companies",
                column: "Slug",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Companies_Slug_Lowercase",
                table: "Companies",
                sql: "\"Slug\" = lower(\"Slug\")");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyMembershipRoles_AssignedByUserId",
                table: "CompanyMembershipRoles",
                column: "AssignedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyMembershipRoles_CompanyId_CompanyMembershipId",
                table: "CompanyMembershipRoles",
                columns: new[] { "CompanyId", "CompanyMembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyMembershipRoles_CompanyMembershipId_CompanyRoleCode",
                table: "CompanyMembershipRoles",
                columns: new[] { "CompanyMembershipId", "CompanyRoleCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompanyMembershipRoles_CompanyRoleCode",
                table: "CompanyMembershipRoles",
                column: "CompanyRoleCode");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyMemberships_CompanyId_UserId",
                table: "CompanyMemberships",
                columns: new[] { "CompanyId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompanyMemberships_UserId_Status",
                table: "CompanyMemberships",
                columns: new[] { "UserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyRolePermissions_PermissionId",
                table: "CompanyRolePermissions",
                column: "PermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_Permissions_Code",
                table: "Permissions",
                column: "Code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Companies_AspNetUsers_CreatedByUserId",
                table: "Companies",
                column: "CreatedByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Companies_AspNetUsers_CreatedByUserId",
                table: "Companies");

            migrationBuilder.DropTable(
                name: "CompanyMembershipRoles");

            migrationBuilder.DropTable(
                name: "CompanyRolePermissions");

            migrationBuilder.DropTable(
                name: "CompanyMemberships");

            migrationBuilder.DropTable(
                name: "CompanyRoleDefinitions");

            migrationBuilder.DropTable(
                name: "Permissions");

            migrationBuilder.DropIndex(
                name: "IX_Companies_CreatedByUserId",
                table: "Companies");

            migrationBuilder.DropIndex(
                name: "IX_Companies_Slug",
                table: "Companies");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Companies_Slug_Lowercase",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "DefaultTimeZone",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "Companies");

            // Rolling back to the original required columns maps newly allowed
            // null contact values to the original model's empty-string values.
            migrationBuilder.Sql("""
                UPDATE "Companies"
                SET "Address" = COALESCE("Address", ''),
                    "PhoneNumber" = COALESCE("PhoneNumber", '');
                """);

            migrationBuilder.AlterColumn<string>(
                name: "PhoneNumber",
                table: "Companies",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(30)",
                oldMaxLength: 30,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Address",
                table: "Companies",
                type: "character varying(250)",
                maxLength: 250,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(250)",
                oldMaxLength: 250,
                oldNullable: true);
        }
    }
}
