using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectExpenseManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProjectExpenses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Category = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false, defaultValue: "ETB"),
                    ExpenseDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SupplierName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    SupplierContact = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectExpenses", x => x.Id);
                    table.UniqueConstraint("AK_ProjectExpenses_CompanyId_ProjectId_Id", x => new { x.CompanyId, x.ProjectId, x.Id });
                    table.CheckConstraint("CK_ProjectExpenses_Amount", "\"Amount\" > 0");
                    table.CheckConstraint("CK_ProjectExpenses_Category", "\"Category\" IN ('Materials', 'Labor', 'Equipment', 'Transportation', 'Fuel', 'Accommodation', 'Subcontractor', 'Other')");
                    table.CheckConstraint("CK_ProjectExpenses_Currency", "\"CurrencyCode\" ~ '^[A-Z]{3}$'");
                    table.ForeignKey(
                        name: "FK_ProjectExpenses_Projects_CompanyId_ProjectId",
                        columns: x => new { x.CompanyId, x.ProjectId },
                        principalTable: "Projects",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Id", "Code", "Description", "Scope" },
                values: new object[] { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa11"), "project.expenses.manage", "Manage project expenses.", "Project" });

            migrationBuilder.InsertData(
                table: "ProjectRolePermissions",
                columns: new[] { "PermissionId", "ProjectRoleCode", "Scope" },
                values: new object[] { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa11"), "ProjectManager", "Project" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectExpenses_CompanyId_ProjectId_Category_ExpenseDate",
                table: "ProjectExpenses",
                columns: new[] { "CompanyId", "ProjectId", "Category", "ExpenseDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectExpenses_CompanyId_ProjectId_ExpenseDate_Id",
                table: "ProjectExpenses",
                columns: new[] { "CompanyId", "ProjectId", "ExpenseDate", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProjectExpenses");

            migrationBuilder.DeleteData(
                table: "ProjectRolePermissions",
                keyColumns: new[] { "PermissionId", "ProjectRoleCode" },
                keyValues: new object[] { new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa11"), "ProjectManager" });

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("96b46b90-5ae9-4fb5-8d12-1d6b8ef7aa11"));
        }
    }
}
