using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectMaterialInventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProjectMaterials",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    NameKey = table.Column<string>(type: "text", nullable: false, computedColumnSql: "lower(\"Name\")", stored: true),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Category = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    UnitCode = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    CurrentQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false, defaultValue: 0m),
                    MinimumQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false, defaultValue: 0m),
                    UnitCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    CurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false, defaultValue: "ETB"),
                    SupplierName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    SupplierContact = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    ArchivedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectMaterials", x => x.Id);
                    table.UniqueConstraint("AK_ProjectMaterials_CompanyId_ProjectId_Id", x => new { x.CompanyId, x.ProjectId, x.Id });
                    table.CheckConstraint("CK_ProjectMaterials_Currency", "\"CurrencyCode\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("CK_ProjectMaterials_Quantity", "\"CurrentQuantity\" >= 0 AND \"MinimumQuantity\" >= 0");
                    table.CheckConstraint("CK_ProjectMaterials_UnitCost", "\"UnitCost\" IS NULL OR \"UnitCost\" >= 0");
                    table.CheckConstraint("CK_ProjectMaterials_UnitCode", "\"UnitCode\" IN ('kg', 'g', 'ton', 'bag', 'piece', 'm3', 'm2', 'meter', 'liter', 'set', 'other')");
                    table.ForeignKey(
                        name: "FK_ProjectMaterials_Projects_CompanyId_ProjectId",
                        columns: x => new { x.CompanyId, x.ProjectId },
                        principalTable: "Projects",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProjectMaterialMovements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    MaterialId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorCompanyMembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    SequenceNumber = table.Column<long>(type: "bigint", nullable: false),
                    Type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    QuantityChange = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    ResultingBalance = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    UnitCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    SupplierName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Reference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectMaterialMovements", x => x.Id);
                    table.CheckConstraint("CK_ProjectMaterialMovements_Balance", "\"ResultingBalance\" >= 0");
                    table.CheckConstraint("CK_ProjectMaterialMovements_Quantity", "\"QuantityChange\" <> 0 AND ((\"Type\" = 'Receipt' AND \"QuantityChange\" > 0) OR (\"Type\" = 'Issue' AND \"QuantityChange\" < 0) OR \"Type\" = 'Adjustment')");
                    table.CheckConstraint("CK_ProjectMaterialMovements_Reason", "length(trim(\"Reason\")) > 0");
                    table.CheckConstraint("CK_ProjectMaterialMovements_UnitCost", "\"UnitCost\" IS NULL OR \"UnitCost\" >= 0");
                    table.ForeignKey(
                        name: "FK_ProjectMaterialMovements_CompanyMemberships_CompanyId_Actor~",
                        columns: x => new { x.CompanyId, x.ActorCompanyMembershipId },
                        principalTable: "CompanyMemberships",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectMaterialMovements_ProjectMaterials_CompanyId_Project~",
                        columns: x => new { x.CompanyId, x.ProjectId, x.MaterialId },
                        principalTable: "ProjectMaterials",
                        principalColumns: new[] { "CompanyId", "ProjectId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMaterialMovements_ActorCompanyMembershipId",
                table: "ProjectMaterialMovements",
                column: "ActorCompanyMembershipId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMaterialMovements_CompanyId_ActorCompanyMembershipId",
                table: "ProjectMaterialMovements",
                columns: new[] { "CompanyId", "ActorCompanyMembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMaterialMovements_CompanyId_ProjectId_MaterialId_Cre~",
                table: "ProjectMaterialMovements",
                columns: new[] { "CompanyId", "ProjectId", "MaterialId", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMaterialMovements_CompanyId_ProjectId_MaterialId_Seq~",
                table: "ProjectMaterialMovements",
                columns: new[] { "CompanyId", "ProjectId", "MaterialId", "SequenceNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMaterials_CompanyId_ProjectId_Category",
                table: "ProjectMaterials",
                columns: new[] { "CompanyId", "ProjectId", "Category" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMaterials_CompanyId_ProjectId_CurrentQuantity_Minimu~",
                table: "ProjectMaterials",
                columns: new[] { "CompanyId", "ProjectId", "CurrentQuantity", "MinimumQuantity" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMaterials_CompanyId_ProjectId_NameKey",
                table: "ProjectMaterials",
                columns: new[] { "CompanyId", "ProjectId", "NameKey" },
                unique: true,
                filter: "\"ArchivedAtUtc\" IS NULL");

            migrationBuilder.Sql("""
                CREATE FUNCTION enforce_project_material_movement_immutability() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' AND pg_trigger_depth() > 1 THEN
                        RETURN OLD;
                    END IF;
                    RAISE EXCEPTION 'Project material movements are immutable; append a compensating movement.'
                        USING ERRCODE = '55000';
                END;
                $$;
                CREATE TRIGGER TR_ProjectMaterialMovements_Immutable
                    BEFORE UPDATE OR DELETE ON "ProjectMaterialMovements"
                    FOR EACH ROW EXECUTE FUNCTION enforce_project_material_movement_immutability();

                CREATE FUNCTION validate_project_material_ledger() RETURNS trigger
                LANGUAGE plpgsql AS $$
                DECLARE
                    target_company uuid;
                    target_project uuid;
                    target_material uuid;
                    material_balance numeric(18,3);
                    movement_count bigint;
                    maximum_sequence bigint;
                    expected_sequence bigint := 0;
                    running_balance numeric(18,3) := 0;
                    movement_row record;
                BEGIN
                    target_company := NEW."CompanyId";
                    target_project := NEW."ProjectId";
                    IF TG_TABLE_NAME = 'ProjectMaterials' THEN
                        target_material := NEW."Id";
                    ELSE
                        target_material := NEW."MaterialId";
                    END IF;

                    SELECT "CurrentQuantity" INTO material_balance
                    FROM "ProjectMaterials"
                    WHERE "CompanyId" = target_company AND "ProjectId" = target_project AND "Id" = target_material;
                    IF NOT FOUND THEN RETURN NULL; END IF;

                    SELECT count(*), COALESCE(max("SequenceNumber"), 0)
                    INTO movement_count, maximum_sequence
                    FROM "ProjectMaterialMovements"
                    WHERE "CompanyId" = target_company AND "ProjectId" = target_project AND "MaterialId" = target_material;
                    IF movement_count <> maximum_sequence THEN
                        RAISE EXCEPTION 'Project material ledger sequence is incomplete.' USING ERRCODE = '23514';
                    END IF;

                    FOR movement_row IN
                        SELECT "SequenceNumber", "QuantityChange", "ResultingBalance"
                        FROM "ProjectMaterialMovements"
                        WHERE "CompanyId" = target_company AND "ProjectId" = target_project AND "MaterialId" = target_material
                        ORDER BY "SequenceNumber"
                    LOOP
                        expected_sequence := expected_sequence + 1;
                        IF movement_row."SequenceNumber" <> expected_sequence OR
                           movement_row."ResultingBalance" <> running_balance + movement_row."QuantityChange" OR
                           movement_row."ResultingBalance" < 0 THEN
                            RAISE EXCEPTION 'Project material ledger balance does not reconcile.' USING ERRCODE = '23514';
                        END IF;
                        running_balance := movement_row."ResultingBalance";
                    END LOOP;
                    IF material_balance <> running_balance THEN
                        RAISE EXCEPTION 'Project material balance requires a matching ledger movement.' USING ERRCODE = '23514';
                    END IF;
                    RETURN NULL;
                END;
                $$;
                CREATE CONSTRAINT TRIGGER TR_ProjectMaterials_LedgerConsistency
                    AFTER INSERT OR UPDATE ON "ProjectMaterials"
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW
                    EXECUTE FUNCTION validate_project_material_ledger();
                CREATE CONSTRAINT TRIGGER TR_ProjectMaterialMovements_LedgerConsistency
                    AFTER INSERT ON "ProjectMaterialMovements"
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW
                    EXECUTE FUNCTION validate_project_material_ledger();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS TR_ProjectMaterialMovements_Immutable ON "ProjectMaterialMovements";
                DROP TRIGGER IF EXISTS TR_ProjectMaterials_LedgerConsistency ON "ProjectMaterials";
                DROP TRIGGER IF EXISTS TR_ProjectMaterialMovements_LedgerConsistency ON "ProjectMaterialMovements";
                DROP FUNCTION IF EXISTS enforce_project_material_movement_immutability();
                DROP FUNCTION IF EXISTS validate_project_material_ledger();
                """);
            migrationBuilder.DropTable(
                name: "ProjectMaterialMovements");

            migrationBuilder.DropTable(
                name: "ProjectMaterials");
        }
    }
}
