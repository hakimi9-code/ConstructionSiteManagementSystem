using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class EnforceCompanyPermissionScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CompanyRolePermissions_Permissions_PermissionId",
                table: "CompanyRolePermissions");

            migrationBuilder.DropIndex(
                name: "IX_CompanyRolePermissions_PermissionId",
                table: "CompanyRolePermissions");

            migrationBuilder.AddColumn<string>(
                name: "Scope",
                table: "CompanyRolePermissions",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Company");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyRolePermissions_PermissionId_Scope",
                table: "CompanyRolePermissions",
                columns: new[] { "PermissionId", "Scope" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyRolePermissions_Scope",
                table: "CompanyRolePermissions",
                sql: "\"Scope\" = 'Company'");

            migrationBuilder.AddForeignKey(
                name: "FK_CompanyRolePermissions_Permissions_PermissionId_Scope",
                table: "CompanyRolePermissions",
                columns: new[] { "PermissionId", "Scope" },
                principalTable: "Permissions",
                principalColumns: new[] { "Id", "Scope" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CompanyRolePermissions_Permissions_PermissionId_Scope",
                table: "CompanyRolePermissions");

            migrationBuilder.DropIndex(
                name: "IX_CompanyRolePermissions_PermissionId_Scope",
                table: "CompanyRolePermissions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyRolePermissions_Scope",
                table: "CompanyRolePermissions");

            migrationBuilder.DropColumn(
                name: "Scope",
                table: "CompanyRolePermissions");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyRolePermissions_PermissionId",
                table: "CompanyRolePermissions",
                column: "PermissionId");

            migrationBuilder.AddForeignKey(
                name: "FK_CompanyRolePermissions_Permissions_PermissionId",
                table: "CompanyRolePermissions",
                column: "PermissionId",
                principalTable: "Permissions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
