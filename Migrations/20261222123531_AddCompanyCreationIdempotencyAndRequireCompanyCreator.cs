using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyCreationIdempotencyAndRequireCompanyCreator : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Preserve existing company ownership. Do not infer or fabricate a
            // creator for historical rows; abort before schema changes if any
            // row cannot satisfy the new required relationship.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "Companies" WHERE "CreatedByUserId" IS NULL) THEN
                        RAISE EXCEPTION 'Cannot require Companies.CreatedByUserId: existing companies have no recorded creator';
                    END IF;
                END $$;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "CreatedByUserId",
                table: "Companies",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "CompanyCreationIdempotencyRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    RequestHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyCreationIdempotencyRecords", x => x.Id);
                    table.CheckConstraint("CK_CompanyCreationIdempotency_IdempotencyKey_UuidV4", "\"IdempotencyKey\" ~ '^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$'");
                    table.CheckConstraint("CK_CompanyCreationIdempotency_RequestHash_Length", "octet_length(\"RequestHash\") = 32");
                    table.ForeignKey(
                        name: "FK_CompanyCreationIdempotencyRecords_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyCreationIdempotencyRecords_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyCreationIdempotencyRecords_CompanyId",
                table: "CompanyCreationIdempotencyRecords",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyCreationIdempotencyRecords_UserId_IdempotencyKey",
                table: "CompanyCreationIdempotencyRecords",
                columns: new[] { "UserId", "IdempotencyKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompanyCreationIdempotencyRecords");

            migrationBuilder.AlterColumn<Guid>(
                name: "CreatedByUserId",
                table: "Companies",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");
        }
    }
}
