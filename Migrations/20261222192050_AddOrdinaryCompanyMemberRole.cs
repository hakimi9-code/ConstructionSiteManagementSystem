using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddOrdinaryCompanyMemberRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "CompanyRoleDefinitions",
                columns: new[] { "Code", "Name" },
                values: new object[] { "Member", "Member" });

            migrationBuilder.InsertData(
                table: "CompanyRolePermissions",
                columns: new[] { "CompanyRoleCode", "PermissionId" },
                values: new object[,]
                {
                    { "Member", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa01") },
                    { "Member", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa03") }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "CompanyRolePermissions",
                keyColumns: new[] { "CompanyRoleCode", "PermissionId" },
                keyValues: new object[] { "Member", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa01") });

            migrationBuilder.DeleteData(
                table: "CompanyRolePermissions",
                keyColumns: new[] { "CompanyRoleCode", "PermissionId" },
                keyValues: new object[] { "Member", new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa03") });

            migrationBuilder.DeleteData(
                table: "CompanyRoleDefinitions",
                keyColumn: "Code",
                keyValue: "Member");
        }
    }
}
