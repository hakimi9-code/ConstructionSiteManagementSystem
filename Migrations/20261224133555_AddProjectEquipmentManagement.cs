using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectEquipmentManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_ProjectWorkers_CompanyId_ProjectId_Id",
                table: "ProjectWorkers",
                columns: new[] { "CompanyId", "ProjectId", "Id" });

            migrationBuilder.CreateTable(
                name: "ProjectEquipment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Category = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AssetIdentifier = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Manufacturer = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Model = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    PurchaseDate = table.Column<DateOnly>(type: "date", nullable: true),
                    PurchaseCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Condition = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    ArchivedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectEquipment", x => x.Id);
                    table.UniqueConstraint("AK_ProjectEquipment_CompanyId_ProjectId_Id", x => new { x.CompanyId, x.ProjectId, x.Id });
                    table.CheckConstraint("CK_ProjectEquipment_Cost", "\"PurchaseCost\" IS NULL OR \"PurchaseCost\" >= 0");
                    table.CheckConstraint("CK_ProjectEquipment_Status", "\"Status\" IN ('Available', 'InUse', 'UnderMaintenance', 'Retired')");
                    table.ForeignKey(
                        name: "FK_ProjectEquipment_Projects_CompanyId_ProjectId",
                        columns: x => new { x.CompanyId, x.ProjectId },
                        principalTable: "Projects",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProjectEquipmentAssignments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    EquipmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReleasedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectEquipmentAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProjectEquipmentAssignments_ProjectEquipment_CompanyId_Proj~",
                        columns: x => new { x.CompanyId, x.ProjectId, x.EquipmentId },
                        principalTable: "ProjectEquipment",
                        principalColumns: new[] { "CompanyId", "ProjectId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectEquipmentAssignments_ProjectWorkers_CompanyId_Projec~",
                        columns: x => new { x.CompanyId, x.ProjectId, x.WorkerId },
                        principalTable: "ProjectWorkers",
                        principalColumns: new[] { "CompanyId", "ProjectId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProjectEquipmentMaintenance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    EquipmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    MaintenanceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ServiceProvider = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectEquipmentMaintenance", x => x.Id);
                    table.CheckConstraint("CK_ProjectEquipmentMaintenance_Cost", "\"Cost\" IS NULL OR \"Cost\" >= 0");
                    table.ForeignKey(
                        name: "FK_ProjectEquipmentMaintenance_ProjectEquipment_CompanyId_Proj~",
                        columns: x => new { x.CompanyId, x.ProjectId, x.EquipmentId },
                        principalTable: "ProjectEquipment",
                        principalColumns: new[] { "CompanyId", "ProjectId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectEquipment_CompanyId_ProjectId_AssetIdentifier",
                table: "ProjectEquipment",
                columns: new[] { "CompanyId", "ProjectId", "AssetIdentifier" },
                unique: true,
                filter: "\"AssetIdentifier\" IS NOT NULL AND \"ArchivedAtUtc\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectEquipment_CompanyId_ProjectId_Status",
                table: "ProjectEquipment",
                columns: new[] { "CompanyId", "ProjectId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectEquipmentAssignments_CompanyId_ProjectId_EquipmentId",
                table: "ProjectEquipmentAssignments",
                columns: new[] { "CompanyId", "ProjectId", "EquipmentId" },
                unique: true,
                filter: "\"ReleasedAtUtc\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectEquipmentAssignments_CompanyId_ProjectId_WorkerId_As~",
                table: "ProjectEquipmentAssignments",
                columns: new[] { "CompanyId", "ProjectId", "WorkerId", "AssignedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectEquipmentMaintenance_CompanyId_ProjectId_EquipmentId~",
                table: "ProjectEquipmentMaintenance",
                columns: new[] { "CompanyId", "ProjectId", "EquipmentId", "MaintenanceDate" });

            migrationBuilder.Sql("""
                CREATE FUNCTION protect_project_equipment_assignment_history() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' AND current_database() = 'construction_platform_test' AND
                       current_setting('construction_site.equipment_cleanup_scope', true) IS NOT NULL AND
                       (OLD."CompanyId"::text || ':' || OLD."ProjectId"::text) = ANY(
                           string_to_array(current_setting('construction_site.equipment_cleanup_scope', true), ',')) THEN
                        RETURN OLD;
                    END IF;
                    IF TG_OP = 'UPDATE' AND OLD."ReleasedAtUtc" IS NULL AND NEW."ReleasedAtUtc" IS NOT NULL AND
                       (to_jsonb(NEW) - 'ReleasedAtUtc') = (to_jsonb(OLD) - 'ReleasedAtUtc') THEN
                        RETURN NEW;
                    END IF;
                    RAISE EXCEPTION 'Equipment assignment history is immutable except for one release transition.'
                        USING ERRCODE = '55000';
                END;
                $$;
                CREATE TRIGGER "TR_ProjectEquipmentAssignments_Immutable"
                    BEFORE UPDATE OR DELETE ON "ProjectEquipmentAssignments"
                    FOR EACH ROW EXECUTE FUNCTION protect_project_equipment_assignment_history();

                CREATE FUNCTION protect_project_equipment_maintenance_history() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' AND current_database() = 'construction_platform_test' AND
                       current_setting('construction_site.equipment_cleanup_scope', true) IS NOT NULL AND
                       (OLD."CompanyId"::text || ':' || OLD."ProjectId"::text) = ANY(
                           string_to_array(current_setting('construction_site.equipment_cleanup_scope', true), ',')) THEN
                        RETURN OLD;
                    END IF;
                    IF TG_OP = 'UPDATE' AND OLD."CompletedAtUtc" IS NULL AND NEW."CompletedAtUtc" IS NOT NULL AND
                       (to_jsonb(NEW) - 'CompletedAtUtc') = (to_jsonb(OLD) - 'CompletedAtUtc') THEN
                        RETURN NEW;
                    END IF;
                    RAISE EXCEPTION 'Equipment maintenance history is immutable except for one completion transition.'
                        USING ERRCODE = '55000';
                END;
                $$;
                CREATE TRIGGER "TR_ProjectEquipmentMaintenance_Immutable"
                    BEFORE UPDATE OR DELETE ON "ProjectEquipmentMaintenance"
                    FOR EACH ROW EXECUTE FUNCTION protect_project_equipment_maintenance_history();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "TR_ProjectEquipmentAssignments_Immutable" ON "ProjectEquipmentAssignments";
                DROP TRIGGER IF EXISTS "TR_ProjectEquipmentMaintenance_Immutable" ON "ProjectEquipmentMaintenance";
                DROP FUNCTION IF EXISTS protect_project_equipment_assignment_history();
                DROP FUNCTION IF EXISTS protect_project_equipment_maintenance_history();
                """);
            migrationBuilder.DropTable(
                name: "ProjectEquipmentAssignments");

            migrationBuilder.DropTable(
                name: "ProjectEquipmentMaintenance");

            migrationBuilder.DropTable(
                name: "ProjectEquipment");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_ProjectWorkers_CompanyId_ProjectId_Id",
                table: "ProjectWorkers");
        }
    }
}
