using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Contracts.Companies;
using ConstructionSite.Data;
using ConstructionSite.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresCompanyCreationTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task Successful_creation_persists_company_membership_owner_and_idempotency()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var key = Guid.NewGuid().ToString("D");
        var response = await testCase.CreateCompanyAsync(testCase.Client, key, ValidPayload());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var companyId = body.GetProperty("id").GetGuid();

        await using var db = fixture.CreateDbContext();
        var company = await db.Companies.SingleAsync(item => item.Id == companyId);
        Assert.Equal(testCase.UserId, company.CreatedByUserId);
        Assert.Equal("Africa/Addis_Ababa", company.DefaultTimeZone);
        Assert.Matches("^north-build-[0-9a-f]{32}$", company.Slug);
        var membership = await db.CompanyMemberships.SingleAsync(item => item.CompanyId == companyId);
        Assert.Equal(testCase.UserId, membership.UserId);
        Assert.Equal(CompanyMembershipStatus.Active, membership.Status);
        var owner = await db.CompanyMembershipRoles.SingleAsync(item => item.CompanyMembershipId == membership.Id);
        Assert.Equal(CompanyRoleCodes.Owner, owner.CompanyRoleCode);
        Assert.Equal(testCase.UserId, owner.AssignedByUserId);
        var record = await db.CompanyCreationIdempotencyRecords.SingleAsync(item => item.UserId == testCase.UserId);
        Assert.Equal(key, record.IdempotencyKey);
        Assert.Equal(CompanyRequestCanonicalizer.ComputeRequestHash(Normalize(ValidPayload())), record.RequestHash);
        AssertCounts(fixture, testCase.UserId, companyCount: 1, membershipCount: 1, ownerCount: 1, idempotencyCount: 1);
    }

    [PostgresFact]
    public async Task Identical_replay_returns_same_company_and_persists_one_complete_set()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var key = Guid.NewGuid().ToString("D");
        var first = await testCase.CreateCompanyAsync(testCase.Client, key, ValidPayload());
        var firstId = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var replay = await testCase.CreateCompanyAsync(testCase.Client, key, ValidPayload());
        var replayId = (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(firstId, replayId);
        AssertCounts(fixture, testCase.UserId, companyCount: 1, membershipCount: 1, ownerCount: 1, idempotencyCount: 1);
    }

    [PostgresFact]
    public async Task Different_payload_replay_conflicts_without_creating_extra_records()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var key = Guid.NewGuid().ToString("D");
        var first = await testCase.CreateCompanyAsync(testCase.Client, key, ValidPayload());
        var conflict = await testCase.CreateCompanyAsync(testCase.Client, key,
            new CreateCompanyRequest("Different Company", "different@example.test", null, null));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        AssertCounts(fixture, testCase.UserId, companyCount: 1, membershipCount: 1, ownerCount: 1, idempotencyCount: 1);
    }

    [PostgresFact]
    public async Task Concurrent_identical_requests_resolve_to_one_company()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        using var secondClient = await testCase.CreateAuthenticatedClientAsync();
        var key = Guid.NewGuid().ToString("D");
        var firstTask = testCase.CreateCompanyAsync(testCase.Client, key, ValidPayload());
        var secondTask = testCase.CreateCompanyAsync(secondClient, key, ValidPayload());
        var responses = await Task.WhenAll(firstTask, secondTask);
        var ids = new List<Guid>();
        foreach (var response in responses)
        {
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.OK });
            ids.Add((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        }

        Assert.Equal(ids[0], ids[1]);
        AssertCounts(fixture, testCase.UserId, companyCount: 1, membershipCount: 1, ownerCount: 1, idempotencyCount: 1);
    }

    [PostgresFact]
    public async Task Deterministic_slug_collision_rolls_back_first_attempt_and_retries()
    {
        var collidingId = Guid.NewGuid();
        var retryId = Guid.NewGuid();
        // This non-v4 seed ID cannot match either Guid.NewGuid candidate, isolating the slug index collision.
        var seededCompanyId = new Guid("00000000-0000-0000-0000-000000000001");
        Assert.NotEqual(collidingId, seededCompanyId);
        Assert.NotEqual(retryId, seededCompanyId);
        var generator = new SequenceCompanyIdSlugCandidateGenerator(collidingId, retryId);
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture, generator);
        var collisionOwnerId = await testCase.CreateAdditionalUserIdAsync();
        var collisionSlug = CompanyCreationService.CreateSlug("North Build", collidingId);
        await using (var db = fixture.CreateDbContext())
        {
            var membershipId = Guid.NewGuid();
            db.Companies.Add(new Company
            {
                Id = seededCompanyId,
                Name = "Existing Collision",
                Email = "collision@example.test",
                Slug = collisionSlug,
                DefaultTimeZone = "Africa/Addis_Ababa",
                CreatedByUserId = testCase.UserId
            });
            db.CompanyMemberships.Add(new CompanyMembership
            {
                Id = membershipId, CompanyId = seededCompanyId, UserId = collisionOwnerId,
                Status = CompanyMembershipStatus.Active
            });
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                CompanyId = seededCompanyId, CompanyMembershipId = membershipId,
                CompanyRoleCode = CompanyRoleCodes.Owner, AssignedByUserId = testCase.UserId
            });
            await db.SaveChangesAsync();
        }

        var key = Guid.NewGuid().ToString("D");
        var response = await testCase.CreateCompanyAsync(testCase.Client, key, ValidPayload());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(retryId, body.GetProperty("id").GetGuid());
        Assert.Equal(CompanyCreationService.CreateSlug("North Build", retryId), body.GetProperty("slug").GetString());
        AssertCounts(fixture, testCase.UserId, companyCount: 2, membershipCount: 1, ownerCount: 2, idempotencyCount: 1);
        await using var verify = fixture.CreateDbContext();
        Assert.Equal(1, await verify.CompanyMemberships.CountAsync(item => item.CompanyId == seededCompanyId && item.UserId == collisionOwnerId && item.Status == CompanyMembershipStatus.Active));
        Assert.Equal([CompanyRoleCodes.Owner], await verify.CompanyMembershipRoles.Where(item => item.CompanyId == seededCompanyId)
            .Select(item => item.CompanyRoleCode).ToArrayAsync());
        Assert.False(await verify.CompanyCreationIdempotencyRecords.AnyAsync(item => item.CompanyId == seededCompanyId));
        var seededCompany = await verify.Companies.SingleAsync(item => item.Id == seededCompanyId);
        Assert.Equal("Existing Collision", seededCompany.Name);
        Assert.Equal("collision@example.test", seededCompany.Email);
        Assert.Equal(collisionSlug, seededCompany.Slug);
        Assert.Equal(testCase.UserId, seededCompany.CreatedByUserId);
    }

    [PostgresFact]
    public async Task Owner_insert_failure_rolls_back_all_records_and_returns_generic_error()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var suffix = Guid.NewGuid().ToString("N");
        var functionName = "test_company_owner_failure_" + suffix;
        var triggerName = "test_company_owner_failure_trigger_" + suffix;
        await using var db = fixture.CreateDbContext();
        var functionCreated = false;
        var triggerCreated = false;
        try
        {
#pragma warning disable EF1002 // Generated identifiers contain only fixed text and lowercase hexadecimal UUID characters.
            await db.Database.ExecuteSqlRawAsync($"""
                CREATE FUNCTION public."{functionName}"() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'controlled company integration failure';
                END;
                $$;
                """);
            functionCreated = true;
            await db.Database.ExecuteSqlRawAsync($"""
                CREATE TRIGGER "{triggerName}"
                BEFORE INSERT ON "CompanyMembershipRoles"
                FOR EACH ROW EXECUTE FUNCTION public."{functionName}"();
                """);
            triggerCreated = true;
#pragma warning restore EF1002

            var response = await testCase.CreateCompanyAsync(testCase.Client, Guid.NewGuid().ToString("D"), ValidPayload());
            var body = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Contains("Company creation failed", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("controlled company integration failure", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PostgreSQL", body, StringComparison.OrdinalIgnoreCase);
            AssertCounts(fixture, testCase.UserId, companyCount: 0, membershipCount: 0, ownerCount: 0, idempotencyCount: 0);
        }
        finally
        {
#pragma warning disable EF1002 // Trigger identifiers are generated from lowercase hexadecimal UUID characters.
            try
            {
                if (triggerCreated)
                    await db.Database.ExecuteSqlRawAsync($"DROP TRIGGER IF EXISTS \"{triggerName}\" ON \"CompanyMembershipRoles\";");
            }
            finally
            {
                if (functionCreated)
                    await db.Database.ExecuteSqlRawAsync($"DROP FUNCTION IF EXISTS public.\"{functionName}\"();");
            }
#pragma warning restore EF1002
        }
    }

    [PostgresFact]
    public async Task Database_rejects_duplicate_keys_slugs_invalid_hashes_keys_and_foreign_keys()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var key = Guid.NewGuid().ToString("D");
        var created = await testCase.CreateCompanyAsync(testCase.Client, key, ValidPayload());
        var companyId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await using var existing = fixture.CreateDbContext();
        var company = await existing.Companies.SingleAsync(item => item.Id == companyId);

        await AssertDbWriteRejected(fixture, db => db.CompanyCreationIdempotencyRecords.Add(new CompanyCreationIdempotency
        {
            UserId = testCase.UserId, IdempotencyKey = key, RequestHash = new byte[32], CompanyId = companyId
        }));
        await AssertDbWriteRejected(fixture, db => db.Companies.Add(new Company
        {
            Id = Guid.NewGuid(), Name = "Duplicate slug", Email = "duplicate@example.test", Slug = company.Slug,
            DefaultTimeZone = "Africa/Addis_Ababa", CreatedByUserId = testCase.UserId
        }));
        await AssertDbWriteRejected(fixture, db => db.CompanyCreationIdempotencyRecords.Add(new CompanyCreationIdempotency
        {
            UserId = testCase.UserId, IdempotencyKey = "invalid-key", RequestHash = new byte[32], CompanyId = companyId
        }));
        await AssertDbWriteRejected(fixture, db => db.CompanyCreationIdempotencyRecords.Add(new CompanyCreationIdempotency
        {
            UserId = testCase.UserId, IdempotencyKey = Guid.NewGuid().ToString("D"), RequestHash = new byte[31], CompanyId = companyId
        }));
        await AssertDbWriteRejected(fixture, db => db.CompanyCreationIdempotencyRecords.Add(new CompanyCreationIdempotency
        {
            UserId = Guid.NewGuid(), IdempotencyKey = Guid.NewGuid().ToString("D"), RequestHash = new byte[32], CompanyId = companyId
        }));
        await AssertDbWriteRejected(fixture, db => db.CompanyCreationIdempotencyRecords.Add(new CompanyCreationIdempotency
        {
            UserId = testCase.UserId, IdempotencyKey = Guid.NewGuid().ToString("D"), RequestHash = new byte[32], CompanyId = Guid.NewGuid()
        }));
        AssertCounts(fixture, testCase.UserId, companyCount: 1, membershipCount: 1, ownerCount: 1, idempotencyCount: 1);
    }

    private static async Task AssertDbWriteRejected(PostgresCompanyFixture fixture, Action<ApplicationDbContext> add)
    {
        await using var db = fixture.CreateDbContext();
        add(db);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private static void AssertCounts(
        PostgresCompanyFixture fixture,
        Guid userId,
        int companyCount,
        int membershipCount,
        int ownerCount,
        int idempotencyCount)
    {
        using var db = fixture.CreateDbContext();
        var companyIds = db.Companies.Where(item => item.CreatedByUserId == userId).Select(item => item.Id);
        Assert.Equal(companyCount, db.Companies.Count(item => item.CreatedByUserId == userId));
        Assert.Equal(membershipCount, db.CompanyMemberships.Count(item => item.UserId == userId));
        Assert.Equal(ownerCount, db.CompanyMembershipRoles.Count(item => item.AssignedByUserId == userId && item.CompanyRoleCode == CompanyRoleCodes.Owner));
        Assert.Equal(idempotencyCount, db.CompanyCreationIdempotencyRecords.Count(item => item.UserId == userId));
        Assert.Equal(companyCount == 0 ? 0 : ownerCount, db.CompanyMembershipRoles.Count(item => companyIds.Contains(item.CompanyId)));
    }

    private static object ValidPayload() => new CreateCompanyRequest("North Build", "builder@example.test", "Main Road", "+1 (555) 0100");

    private static NormalizedCompanyRequest Normalize(object payload)
    {
        var request = payload as CreateCompanyRequest;
        Assert.NotNull(request);
        Assert.True(CompanyRequestCanonicalizer.TryNormalize(request, out var normalized, out _));
        return normalized!;
    }
}
