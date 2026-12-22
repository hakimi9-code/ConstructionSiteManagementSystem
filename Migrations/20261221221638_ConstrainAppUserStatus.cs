using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class ConstrainAppUserStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Fail closed if an earlier deployment wrote an unknown free-form
            // status. Existing values are never rewritten or silently accepted.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "AspNetUsers" WHERE "Status" NOT IN ('Active', 'Disabled')) THEN
                        RAISE EXCEPTION 'Cannot constrain AspNetUsers.Status: existing rows contain values other than Active or Disabled';
                    END IF;
                END $$;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "AspNetUsers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Active",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AspNetUsers_Status",
                table: "AspNetUsers",
                sql: "\"Status\" IN ('Active', 'Disabled')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AspNetUsers_Status",
                table: "AspNetUsers");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "AspNetUsers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldDefaultValue: "Active");
        }
    }
}
