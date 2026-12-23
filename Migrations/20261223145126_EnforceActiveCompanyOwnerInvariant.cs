using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConstructionSiteWeb.Migrations
{
    /// <inheritdoc />
    public partial class EnforceActiveCompanyOwnerInvariant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $owner_preflight$
                DECLARE ownerless_companies text;
                BEGIN
                    SELECT string_agg(format('%s (%s)', company."Id", company."Name"), E'\n' ORDER BY company."Id")
                    INTO ownerless_companies
                    FROM "Companies" AS company
                    WHERE NOT EXISTS (
                        SELECT 1
                        FROM "CompanyMemberships" AS membership
                        JOIN "CompanyMembershipRoles" AS membership_role
                          ON membership_role."CompanyId" = membership."CompanyId"
                         AND membership_role."CompanyMembershipId" = membership."Id"
                        WHERE membership."CompanyId" = company."Id"
                          AND membership."Status" = 'Active'
                          AND membership_role."CompanyRoleCode" = 'Owner'
                    );

                    IF ownerless_companies IS NOT NULL THEN
                        RAISE EXCEPTION USING
                            ERRCODE = '23514',
                            MESSAGE = 'Cannot enforce the Active Company Owner invariant; ownerless Companies exist.',
                            DETAIL = ownerless_companies,
                            HINT = 'Assign an authorized Active Owner or explicitly resolve each listed Company, then retry the migration.';
                    END IF;
                END
                $owner_preflight$;
                """);

            migrationBuilder.AddColumn<long>(
                name: "OwnerInvariantVersion",
                table: "Companies",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.Sql("""
                CREATE FUNCTION "EnforceCompanyOwnerInvariantLock"()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $owner_lock$
                DECLARE
                    old_company_id uuid;
                    new_company_id uuid;
                    affected_company_id uuid;
                BEGIN
                    -- The Company UPDATE below fires this trigger recursively. The nested
                    -- invocation must return without taking another lock or incrementing again.
                    IF pg_trigger_depth() > 1 THEN
                        IF TG_OP = 'DELETE' THEN RETURN OLD; ELSE RETURN NEW; END IF;
                    END IF;

                    IF TG_TABLE_NAME = 'Companies' THEN
                        IF TG_OP = 'UPDATE' AND NEW."Id" IS DISTINCT FROM OLD."Id" THEN
                            RAISE EXCEPTION USING
                                ERRCODE = '23514',
                                MESSAGE = 'Company IDs cannot be changed.';
                        END IF;

                        -- Company INSERT/DELETE already writes and locks its row. The
                        -- row itself is the serialization object for those operations.
                        IF TG_OP = 'DELETE' THEN RETURN OLD; ELSE RETURN NEW; END IF;
                    END IF;

                    IF TG_TABLE_NAME = 'CompanyMemberships' THEN
                        IF TG_OP = 'INSERT' THEN
                            new_company_id := NEW."CompanyId";
                        ELSIF TG_OP = 'DELETE' THEN
                            old_company_id := OLD."CompanyId";
                        ELSE
                            IF NEW."CompanyId" IS NOT DISTINCT FROM OLD."CompanyId"
                               AND NEW."Status" IS NOT DISTINCT FROM OLD."Status" THEN
                                RETURN NEW;
                            END IF;
                            old_company_id := OLD."CompanyId";
                            new_company_id := NEW."CompanyId";
                        END IF;
                    ELSIF TG_TABLE_NAME = 'CompanyMembershipRoles' THEN
                        IF TG_OP = 'INSERT' THEN
                            new_company_id := NEW."CompanyId";
                        ELSIF TG_OP = 'DELETE' THEN
                            old_company_id := OLD."CompanyId";
                        ELSE
                            IF NEW."CompanyId" IS NOT DISTINCT FROM OLD."CompanyId"
                               AND NEW."CompanyMembershipId" IS NOT DISTINCT FROM OLD."CompanyMembershipId"
                               AND NEW."CompanyRoleCode" IS NOT DISTINCT FROM OLD."CompanyRoleCode" THEN
                                RETURN NEW;
                            END IF;
                            old_company_id := OLD."CompanyId";
                            new_company_id := NEW."CompanyId";
                        END IF;
                    END IF;

                    -- A single reassignment can affect two Companies. Always update
                    -- their serialization rows in UUID order to avoid lock-order inversions.
                    FOR affected_company_id IN
                        SELECT DISTINCT candidate.company_id
                        FROM unnest(ARRAY[old_company_id, new_company_id]) AS candidate(company_id)
                        WHERE candidate.company_id IS NOT NULL
                        ORDER BY candidate.company_id
                    LOOP
                        UPDATE "Companies"
                        SET "OwnerInvariantVersion" = "OwnerInvariantVersion" + 1
                        WHERE "Id" = affected_company_id;
                    END LOOP;

                    IF TG_OP = 'DELETE' THEN RETURN OLD; ELSE RETURN NEW; END IF;
                END
                $owner_lock$;
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_Companies_OwnerInvariantLock"
                BEFORE INSERT OR UPDATE OR DELETE ON "Companies"
                FOR EACH ROW EXECUTE FUNCTION "EnforceCompanyOwnerInvariantLock"();

                CREATE TRIGGER "TR_CompanyMemberships_OwnerInvariantLock"
                BEFORE INSERT OR UPDATE OR DELETE ON "CompanyMemberships"
                FOR EACH ROW EXECUTE FUNCTION "EnforceCompanyOwnerInvariantLock"();

                CREATE TRIGGER "TR_CompanyMembershipRoles_OwnerInvariantLock"
                BEFORE INSERT OR UPDATE OR DELETE ON "CompanyMembershipRoles"
                FOR EACH ROW EXECUTE FUNCTION "EnforceCompanyOwnerInvariantLock"();
                """);

            migrationBuilder.Sql("""
                CREATE FUNCTION "CheckCompanyActiveOwnerInvariant"()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $owner_check$
                DECLARE
                    old_company_id uuid;
                    new_company_id uuid;
                    affected_company_id uuid;
                BEGIN
                    IF TG_TABLE_NAME = 'Companies' THEN
                        IF TG_OP = 'INSERT' THEN
                            new_company_id := NEW."Id";
                        ELSIF TG_OP = 'DELETE' THEN
                            old_company_id := OLD."Id";
                        ELSE
                            old_company_id := OLD."Id";
                            new_company_id := NEW."Id";
                        END IF;
                    ELSE
                        IF TG_OP = 'INSERT' THEN
                            new_company_id := NEW."CompanyId";
                        ELSIF TG_OP = 'DELETE' THEN
                            old_company_id := OLD."CompanyId";
                        ELSE
                            old_company_id := OLD."CompanyId";
                            new_company_id := NEW."CompanyId";
                        END IF;
                    END IF;

                    FOR affected_company_id IN
                        SELECT DISTINCT candidate.company_id
                        FROM unnest(ARRAY[old_company_id, new_company_id]) AS candidate(company_id)
                        WHERE candidate.company_id IS NOT NULL
                        ORDER BY candidate.company_id
                    LOOP
                        IF EXISTS (SELECT 1 FROM "Companies" WHERE "Id" = affected_company_id)
                           AND NOT EXISTS (
                               SELECT 1
                               FROM "CompanyMemberships" AS membership
                               JOIN "CompanyMembershipRoles" AS membership_role
                                 ON membership_role."CompanyId" = membership."CompanyId"
                                AND membership_role."CompanyMembershipId" = membership."Id"
                               WHERE membership."CompanyId" = affected_company_id
                                 AND membership."Status" = 'Active'
                                 AND membership_role."CompanyRoleCode" = 'Owner'
                           ) THEN
                            RAISE EXCEPTION USING
                                ERRCODE = '23514',
                                CONSTRAINT = 'CK_Companies_RequireActiveOwner',
                                MESSAGE = format('Company %s must have at least one Active Owner membership.', affected_company_id);
                        END IF;
                    END LOOP;

                    RETURN NULL;
                END
                $owner_check$;
                """);

            migrationBuilder.Sql("""
                CREATE CONSTRAINT TRIGGER "CT_Companies_RequireActiveOwner"
                AFTER INSERT OR UPDATE OR DELETE ON "Companies"
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW EXECUTE FUNCTION "CheckCompanyActiveOwnerInvariant"();

                CREATE CONSTRAINT TRIGGER "CT_CompanyMemberships_RequireActiveOwner"
                AFTER INSERT OR UPDATE OR DELETE ON "CompanyMemberships"
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW EXECUTE FUNCTION "CheckCompanyActiveOwnerInvariant"();

                CREATE CONSTRAINT TRIGGER "CT_CompanyMembershipRoles_RequireActiveOwner"
                AFTER INSERT OR UPDATE OR DELETE ON "CompanyMembershipRoles"
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW EXECUTE FUNCTION "CheckCompanyActiveOwnerInvariant"();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "CT_CompanyMembershipRoles_RequireActiveOwner" ON "CompanyMembershipRoles";
                DROP TRIGGER IF EXISTS "CT_CompanyMemberships_RequireActiveOwner" ON "CompanyMemberships";
                DROP TRIGGER IF EXISTS "CT_Companies_RequireActiveOwner" ON "Companies";
                DROP TRIGGER IF EXISTS "TR_CompanyMembershipRoles_OwnerInvariantLock" ON "CompanyMembershipRoles";
                DROP TRIGGER IF EXISTS "TR_CompanyMemberships_OwnerInvariantLock" ON "CompanyMemberships";
                DROP TRIGGER IF EXISTS "TR_Companies_OwnerInvariantLock" ON "Companies";
                DROP FUNCTION IF EXISTS "CheckCompanyActiveOwnerInvariant"();
                DROP FUNCTION IF EXISTS "EnforceCompanyOwnerInvariantLock"();
                """);

            migrationBuilder.DropColumn(
                name: "OwnerInvariantVersion",
                table: "Companies");
        }
    }
}
