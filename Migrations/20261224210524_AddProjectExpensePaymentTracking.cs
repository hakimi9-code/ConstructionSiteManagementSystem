using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectExpensePaymentTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_ProjectExpenses_CompanyId_ProjectId_Id_CurrencyCode",
                table: "ProjectExpenses",
                columns: new[] { "CompanyId", "ProjectId", "Id", "CurrencyCode" });

            migrationBuilder.CreateTable(
                name: "ProjectExpensePayments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpenseId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    PaymentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PaymentMethod = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Reference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RecordedByMembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    ReversesPaymentId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReversalReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectExpensePayments", x => x.Id);
                    table.UniqueConstraint("AK_ProjectExpensePayments_CompanyId_ProjectId_ExpenseId_Id", x => new { x.CompanyId, x.ProjectId, x.ExpenseId, x.Id });
                    table.CheckConstraint("CK_ProjectExpensePayments_Amount", "\"Amount\" > 0");
                    table.CheckConstraint("CK_ProjectExpensePayments_Currency", "\"CurrencyCode\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("CK_ProjectExpensePayments_Method", "\"PaymentMethod\" IN ('Cash', 'BankTransfer', 'MobileMoney', 'Cheque', 'Other')");
                    table.CheckConstraint("CK_ProjectExpensePayments_Reversal", "(\"ReversesPaymentId\" IS NULL AND \"ReversalReason\" IS NULL) OR (\"ReversesPaymentId\" IS NOT NULL AND length(trim(\"ReversalReason\")) BETWEEN 1 AND 300)");
                    table.ForeignKey(
                        name: "FK_ProjectExpensePayments_CompanyMemberships_CompanyId_Recorde~",
                        columns: x => new { x.CompanyId, x.RecordedByMembershipId },
                        principalTable: "CompanyMemberships",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectExpensePayments_ProjectExpensePayments_CompanyId_Pro~",
                        columns: x => new { x.CompanyId, x.ProjectId, x.ExpenseId, x.ReversesPaymentId },
                        principalTable: "ProjectExpensePayments",
                        principalColumns: new[] { "CompanyId", "ProjectId", "ExpenseId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectExpensePayments_ProjectExpenses_CompanyId_ProjectId_~",
                        columns: x => new { x.CompanyId, x.ProjectId, x.ExpenseId, x.CurrencyCode },
                        principalTable: "ProjectExpenses",
                        principalColumns: new[] { "CompanyId", "ProjectId", "Id", "CurrencyCode" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectExpensePayments_CompanyId_ProjectId_ExpenseId_Create~",
                table: "ProjectExpensePayments",
                columns: new[] { "CompanyId", "ProjectId", "ExpenseId", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectExpensePayments_CompanyId_ProjectId_ExpenseId_Curren~",
                table: "ProjectExpensePayments",
                columns: new[] { "CompanyId", "ProjectId", "ExpenseId", "CurrencyCode" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectExpensePayments_CompanyId_ProjectId_ExpenseId_Revers~",
                table: "ProjectExpensePayments",
                columns: new[] { "CompanyId", "ProjectId", "ExpenseId", "ReversesPaymentId" },
                unique: true,
                filter: "\"ReversesPaymentId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectExpensePayments_CompanyId_RecordedByMembershipId",
                table: "ProjectExpensePayments",
                columns: new[] { "CompanyId", "RecordedByMembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectExpensePayments_RecordedByMembershipId",
                table: "ProjectExpensePayments",
                column: "RecordedByMembershipId");

            migrationBuilder.Sql("""
                CREATE FUNCTION protect_project_expense_payment_history() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' AND current_database() = 'construction_platform_test' AND
                       current_setting('construction_site.equipment_cleanup_scope', true) IS NOT NULL AND
                       (OLD."CompanyId"::text || ':' || OLD."ProjectId"::text) = ANY(
                           string_to_array(current_setting('construction_site.equipment_cleanup_scope', true), ',')) THEN
                        RETURN OLD;
                    END IF;
                    RAISE EXCEPTION 'Project expense payment history is immutable; append a reversal record.'
                        USING ERRCODE = '55000';
                END;
                $$;
                CREATE TRIGGER "TR_ProjectExpensePayments_Immutable"
                    BEFORE UPDATE OR DELETE ON "ProjectExpensePayments"
                    FOR EACH ROW EXECUTE FUNCTION protect_project_expense_payment_history();

                CREATE FUNCTION validate_project_expense_payment_reversal() RETURNS trigger
                LANGUAGE plpgsql AS $$
                DECLARE
                    original "ProjectExpensePayments"%ROWTYPE;
                BEGIN
                    IF NEW."ReversesPaymentId" IS NULL THEN RETURN NEW; END IF;
                    SELECT * INTO original FROM "ProjectExpensePayments"
                    WHERE "CompanyId" = NEW."CompanyId" AND "ProjectId" = NEW."ProjectId"
                      AND "ExpenseId" = NEW."ExpenseId" AND "Id" = NEW."ReversesPaymentId"
                    FOR UPDATE;
                    IF NOT FOUND OR original."ReversesPaymentId" IS NOT NULL OR
                       original."Amount" <> NEW."Amount" OR original."CurrencyCode" <> NEW."CurrencyCode" THEN
                        RAISE EXCEPTION 'Payment reversal must exactly match an unreversed original payment.'
                            USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER "TR_ProjectExpensePayments_ValidateReversal"
                    BEFORE INSERT ON "ProjectExpensePayments"
                    FOR EACH ROW EXECUTE FUNCTION validate_project_expense_payment_reversal();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "TR_ProjectExpensePayments_Immutable" ON "ProjectExpensePayments";
                DROP TRIGGER IF EXISTS "TR_ProjectExpensePayments_ValidateReversal" ON "ProjectExpensePayments";
                DROP FUNCTION IF EXISTS protect_project_expense_payment_history();
                DROP FUNCTION IF EXISTS validate_project_expense_payment_reversal();
                """);
            migrationBuilder.DropTable(
                name: "ProjectExpensePayments");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_ProjectExpenses_CompanyId_ProjectId_Id_CurrencyCode",
                table: "ProjectExpenses");
        }
    }
}
