using System.Diagnostics;
using System.Runtime.ExceptionServices;
using ConstructionSite;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Data;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresCompanyOwnerInvariantTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task Direct_sql_company_without_owner_fails_at_commit()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var db = fixture.CreateDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var companyId = Guid.NewGuid();
        await InsertCompanyAsync(db, companyId, testCase.UserId);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync());
        Assert.Equal("23514", exception.SqlState);
        Assert.Equal("CK_Companies_RequireActiveOwner", exception.ConstraintName);
    }

    [PostgresFact]
    public async Task Direct_sql_company_with_owner_in_same_transaction_succeeds()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var db = fixture.CreateDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var companyId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        await InsertCompanyAsync(db, companyId, testCase.UserId);
        await InsertMembershipAsync(db, companyId, membershipId, testCase.UserId, "Active");
        await InsertRoleAsync(db, companyId, membershipId, testCase.UserId, CompanyRoleCodes.Owner);

        await transaction.CommitAsync();
    }

    [PostgresFact]
    public async Task Company_id_update_is_rejected()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateOwnedCompanyAsync(testCase, fixture);
        await using var db = fixture.CreateDbContext();
        var exception = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Companies\" SET \"Id\" = {Guid.NewGuid()} WHERE \"Id\" = {companyId}"));
        Assert.Equal("23514", exception.SqlState);
    }

    [PostgresFact]
    public async Task Removing_or_suspending_the_only_active_owner_fails_at_commit()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateOwnedCompanyAsync(testCase, fixture);
        var membershipId = await FindMembershipIdAsync(fixture, companyId, testCase.UserId);

        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"CompanyMembershipRoles\" WHERE \"CompanyId\" = {companyId} AND \"CompanyMembershipId\" = {membershipId} AND \"CompanyRoleCode\" = {CompanyRoleCodes.Owner}");
            var exception = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync());
            Assert.Equal("23514", exception.SqlState);
        }

        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CompanyMemberships\" SET \"Status\" = 'Suspended' WHERE \"Id\" = {membershipId}");
            var exception = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync());
            Assert.Equal("23514", exception.SqlState);
        }

        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"CompanyMembershipRoles\" WHERE \"CompanyId\" = {companyId} AND \"CompanyMembershipId\" = {membershipId} AND \"CompanyRoleCode\" = {CompanyRoleCodes.Owner}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"CompanyMemberships\" WHERE \"Id\" = {membershipId}");
            var exception = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync());
            Assert.Equal("23514", exception.SqlState);
        }
    }

    [PostgresFact]
    public async Task Demoting_or_removing_one_owner_succeeds_with_another_active_owner_and_roleless_member_is_allowed()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var secondOwnerId = await testCase.CreateAdditionalUserIdAsync();
        var thirdOwnerId = await testCase.CreateAdditionalUserIdAsync();
        var rolelessUserId = await testCase.CreateAdditionalUserIdAsync();
        var companyId = Guid.NewGuid();
        var firstMembershipId = Guid.NewGuid();
        var secondMembershipId = Guid.NewGuid();
        var thirdMembershipId = Guid.NewGuid();
        var rolelessMembershipId = Guid.NewGuid();

        await using var db = fixture.CreateDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await InsertCompanyAsync(db, companyId, testCase.UserId);
        await InsertMembershipAsync(db, companyId, firstMembershipId, testCase.UserId, "Active");
        await InsertRoleAsync(db, companyId, firstMembershipId, testCase.UserId, CompanyRoleCodes.Owner);
        await InsertMembershipAsync(db, companyId, secondMembershipId, secondOwnerId, "Active");
        await InsertRoleAsync(db, companyId, secondMembershipId, testCase.UserId, CompanyRoleCodes.Owner);
        await InsertMembershipAsync(db, companyId, thirdMembershipId, thirdOwnerId, "Active");
        await InsertRoleAsync(db, companyId, thirdMembershipId, testCase.UserId, CompanyRoleCodes.Owner);
        await InsertMembershipAsync(db, companyId, rolelessMembershipId, rolelessUserId, "Active");
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CompanyMemberships\" SET \"Status\" = 'Suspended' WHERE \"Id\" = {firstMembershipId}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"CompanyMembershipRoles\" WHERE \"CompanyId\" = {companyId} AND \"CompanyMembershipId\" = {secondMembershipId} AND \"CompanyRoleCode\" = {CompanyRoleCodes.Owner}");

        await transaction.CommitAsync();
        Assert.Equal(0, await db.CompanyMembershipRoles.CountAsync(role => role.CompanyMembershipId == rolelessMembershipId));
    }

    [PostgresFact]
    public async Task Deleting_company_and_its_memberships_in_one_transaction_succeeds()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var db = fixture.CreateDbContext();
        var companyId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        var projectId = Guid.NewGuid();
        var projectMembershipId = Guid.NewGuid();
        var siteId = Guid.NewGuid();
        var invitationId = Guid.NewGuid();
        var idempotencyId = Guid.NewGuid();
        await using (var createTransaction = await db.Database.BeginTransactionAsync())
        {
            await InsertCompanyAsync(db, companyId, testCase.UserId);
            await InsertMembershipAsync(db, companyId, membershipId, testCase.UserId, "Active");
            await InsertRoleAsync(db, companyId, membershipId, testCase.UserId, CompanyRoleCodes.Owner);
            db.Sites.Add(new Site { Id = siteId, CompanyId = companyId, Name = "Owner invariant site" });
            db.Projects.Add(new Project
            {
                Id = projectId, CompanyId = companyId, Code = $"P-{projectId:N}",
                Name = "Owner invariant project", CreatedByUserId = testCase.UserId
            });
            db.ProjectMemberships.Add(new ProjectMembership
            {
                Id = projectMembershipId, CompanyId = companyId, ProjectId = projectId,
                CompanyMembershipId = membershipId, ProjectRoleCode = ProjectRoleCodes.ProjectMember,
                AssignedByUserId = testCase.UserId
            });
            db.CompanyInvitations.Add(new CompanyInvitation
            {
                Id = invitationId, CompanyId = companyId, NormalizedInviteeEmail = "DELETE-TEST@EXAMPLE.TEST",
                TokenHash = new byte[32], ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
                InvitedByUserId = testCase.UserId
            });
            db.CompanyCreationIdempotencyRecords.Add(new CompanyCreationIdempotency
            {
                Id = idempotencyId, UserId = testCase.UserId, CompanyId = companyId,
                IdempotencyKey = Guid.NewGuid().ToString("D"), RequestHash = new byte[32]
            });
            await db.SaveChangesAsync();
            await createTransaction.CommitAsync();
        }

        await using var deleteTransaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"ProjectMemberships\" WHERE \"CompanyId\" = {companyId}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"Projects\" WHERE \"CompanyId\" = {companyId}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"Sites\" WHERE \"CompanyId\" = {companyId}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"CompanyInvitations\" WHERE \"CompanyId\" = {companyId}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"CompanyCreationIdempotencyRecords\" WHERE \"CompanyId\" = {companyId}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"CompanyMembershipRoles\" WHERE \"CompanyId\" = {companyId}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"CompanyMemberships\" WHERE \"CompanyId\" = {companyId}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"Companies\" WHERE \"Id\" = {companyId}");
        await deleteTransaction.CommitAsync();

        Assert.False(await db.Companies.AnyAsync(company => company.Id == companyId));
        Assert.False(await db.Sites.AnyAsync(site => site.Id == siteId));
        Assert.False(await db.Projects.AnyAsync(project => project.Id == projectId));
        Assert.False(await db.ProjectMemberships.AnyAsync(membership => membership.Id == projectMembershipId));
        Assert.False(await db.CompanyInvitations.AnyAsync(invitation => invitation.Id == invitationId));
        Assert.False(await db.CompanyCreationIdempotencyRecords.AnyAsync(record => record.Id == idempotencyId));
        Assert.False(await db.CompanyMembershipRoles.AnyAsync(role => role.CompanyMembershipId == membershipId));
        Assert.False(await db.CompanyMemberships.AnyAsync(membership => membership.Id == membershipId));
    }

    [PostgresTheory]
    [InlineData(IsolationLevel.ReadCommitted)]
    [InlineData(IsolationLevel.RepeatableRead)]
    [InlineData(IsolationLevel.Serializable)]
    public async Task Concurrent_transactions_cannot_commit_removal_of_both_active_owners(IsolationLevel isolationLevel)
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var secondOwnerId = await testCase.CreateAdditionalUserIdAsync();
        var companyId = await CreateOwnedCompanyAsync(testCase, fixture);
        var firstMembershipId = await FindMembershipIdAsync(fixture, companyId, testCase.UserId);
        var secondMembershipId = Guid.NewGuid();
        await using (var seed = fixture.CreateDbContext())
        {
            await using var transaction = await seed.Database.BeginTransactionAsync();
            await InsertMembershipAsync(seed, companyId, secondMembershipId, secondOwnerId, "Active");
            await InsertRoleAsync(seed, companyId, secondMembershipId, testCase.UserId, CompanyRoleCodes.Owner);
            await transaction.CommitAsync();
        }

        await using var firstContext = fixture.CreateDbContext();
        await using var firstTransaction = await firstContext.Database.BeginTransactionAsync(isolationLevel);
        using var secondCancellation = new CancellationTokenSource();
        var secondSnapshotReady = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ConcurrentTransactionResult>? secondTask = null;
        var firstCommitted = false;
        var secondOutcomeInspected = false;
        Exception? testFailure = null;
        Exception? cleanupFailure = null;
        try
        {
            var firstBackendPid = await firstContext.Database.SqlQueryRaw<int>("SELECT pg_backend_pid() AS \"Value\"").SingleAsync();
            await firstContext.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE \"Companies\" SET \"OwnerInvariantVersion\" = \"OwnerInvariantVersion\" + 1 WHERE \"Id\" = {companyId}");

            secondTask = RunSecondTransactionAsync(
                fixture, companyId, secondMembershipId, isolationLevel, secondCancellation.Token, secondSnapshotReady);
            var secondBackendPid = await secondSnapshotReady.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await AssertBackendBlockedByAsync(fixture, secondBackendPid, firstBackendPid, secondTask, TimeSpan.FromSeconds(10));

            await firstContext.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE \"CompanyMemberships\" SET \"Status\" = 'Removed' WHERE \"Id\" = {firstMembershipId}");
            await firstTransaction.CommitAsync();
            firstCommitted = true;
            var result = await secondTask.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.False(result.Committed, $"Transaction B unexpectedly committed ({isolationLevel}).");
            Assert.Contains(ClassifySqlState(result.Exception is null ? null : GetPostgresSqlState(result.Exception)), isolationLevel == IsolationLevel.ReadCommitted
                ? new[] { ConcurrencySqlState.InvariantViolation, ConcurrencySqlState.DeadlockDetected }
                : new[] { ConcurrencySqlState.SerializationFailure, ConcurrencySqlState.DeadlockDetected });
            secondOutcomeInspected = true;

            await using var verify = fixture.CreateDbContext();
            var activeOwnerCount = await verify.CompanyMemberships
                .Where(membership => membership.CompanyId == companyId && membership.Status == CompanyMembershipStatus.Active)
                .Join(verify.CompanyMembershipRoles.Where(role => role.CompanyRoleCode == CompanyRoleCodes.Owner),
                    membership => new { membership.CompanyId, CompanyMembershipId = membership.Id },
                    role => new { role.CompanyId, role.CompanyMembershipId },
                    (membership, _) => membership.Id)
                .CountAsync();
            Assert.True(activeOwnerCount >= 1);
        }
        catch (Exception exception)
        {
            testFailure = exception;
        }
        finally
        {
            // Cancel B first so a blocked Npgsql command is interrupted, then release A's
            // row lock and join B before its context, synchronization objects, or fixture go away.
            secondCancellation.Cancel();
            if (!firstCommitted)
            {
                try { await firstTransaction.RollbackAsync(CancellationToken.None); }
                catch (Exception exception) { cleanupFailure = exception; }
            }
            if (secondTask is not null)
            {
                try
                {
                    var outcome = await secondTask;
                    var secondError = outcome.Exception;
                    var secondSqlState = secondError is null ? null : GetPostgresSqlState(secondError);
                    var expectedCancellation = secondCancellation.IsCancellationRequested &&
                        (secondError is OperationCanceledException || secondSqlState == "57014");
                    if (!secondOutcomeInspected && secondError is not null && !expectedCancellation)
                        cleanupFailure ??= secondError;
                }
                catch (Exception exception) { cleanupFailure ??= exception; }
            }
        }

        if (testFailure is not null)
        {
            if (cleanupFailure is not null) testFailure.Data["ConcurrencyCleanupFailure"] = cleanupFailure;
            ExceptionDispatchInfo.Capture(testFailure).Throw();
        }
        if (cleanupFailure is not null) ExceptionDispatchInfo.Capture(cleanupFailure).Throw();
    }

    private sealed record ConcurrentTransactionResult(bool Committed, Exception? Exception);

    private static async Task<ConcurrentTransactionResult> RunSecondTransactionAsync(
        PostgresCompanyFixture fixture,
        Guid companyId,
        Guid membershipId,
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken,
        TaskCompletionSource<int> snapshotReady)
    {
        try
        {
            await using var context = fixture.CreateDbContext();
            await using var transaction = await context.Database.BeginTransactionAsync(isolationLevel, cancellationToken);
            var backendPid = await context.Database.SqlQueryRaw<int>("SELECT pg_backend_pid() AS \"Value\"")
                .SingleAsync(cancellationToken);
            _ = await context.Companies.Where(company => company.Id == companyId)
                .Select(company => company.OwnerInvariantVersion).SingleAsync(cancellationToken);
            snapshotReady.TrySetResult(backendPid);
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE \"CompanyMemberships\" SET \"Status\" = 'Removed' WHERE \"Id\" = {membershipId}", cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new ConcurrentTransactionResult(true, null);
        }
        catch (Exception exception)
        {
            snapshotReady.TrySetException(exception);
            return new ConcurrentTransactionResult(false, exception);
        }
    }

    private enum ConcurrencySqlState { InvariantViolation, SerializationFailure, DeadlockDetected, Unexpected }

    private static ConcurrencySqlState ClassifySqlState(string? sqlState) => sqlState switch
    {
        "23514" => ConcurrencySqlState.InvariantViolation,
        "40001" => ConcurrencySqlState.SerializationFailure,
        "40P01" => ConcurrencySqlState.DeadlockDetected,
        _ => ConcurrencySqlState.Unexpected
    };

    private static string? GetPostgresSqlState(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is PostgresException postgres) return postgres.SqlState;
        return null;
    }

    private static async Task<string> AssertPostgresSqlStateAsync(Func<Task> action, string expectedSqlState)
    {
        var exception = await Record.ExceptionAsync(action);
        Assert.NotNull(exception);
        var sqlState = GetPostgresSqlState(exception!);
        Assert.Equal(expectedSqlState, sqlState);
        return sqlState!;
    }

    private static async Task AssertBackendBlockedByAsync(
        PostgresCompanyFixture fixture, int backendPid, int blockerPid, Task<ConcurrentTransactionResult> secondTask, TimeSpan timeout)
    {
        await using var observer = fixture.CreateDbContext();
        var stopwatch = Stopwatch.StartNew();
        using var timeoutCancellation = new CancellationTokenSource(timeout);
        try
        {
            while (stopwatch.Elapsed < timeout && !secondTask.IsCompleted)
            {
                var blockedByFirstDuringMembershipUpdate = await observer.Database.SqlQueryRaw<bool>(
                    "SELECT EXISTS (SELECT 1 FROM unnest(pg_blocking_pids({0})) AS blocker(pid) WHERE pid = {1}) " +
                    "AND EXISTS (SELECT 1 FROM pg_stat_activity WHERE pid = {0} AND wait_event_type = 'Lock' " +
                    "AND query LIKE 'UPDATE \"CompanyMemberships\"%') AS \"Value\"",
                    backendPid, blockerPid)
                    .SingleOrDefaultAsync(timeoutCancellation.Token);
                if (blockedByFirstDuringMembershipUpdate) return;
                await Task.Delay(TimeSpan.FromMilliseconds(25), timeoutCancellation.Token);
            }
        }
        catch (OperationCanceledException) when (timeoutCancellation.IsCancellationRequested) { }
        Assert.Fail("Transaction B was not observed waiting on the Company lock held by transaction A before the timeout.");
    }

    [PostgresFact]
    public async Task Membership_company_reassignment_checks_both_companies_and_invalid_reassignment_rolls_back()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var memberId = await testCase.CreateAdditionalUserIdAsync();
        var oldCompanyId = await CreateOwnedCompanyAsync(testCase, fixture);
        var newCompanyId = await CreateOwnedCompanyAsync(testCase, fixture);
        var movedMembershipId = Guid.NewGuid();
        await using (var seed = fixture.CreateDbContext())
        {
            await using var transaction = await seed.Database.BeginTransactionAsync();
            await InsertMembershipAsync(seed, oldCompanyId, movedMembershipId, memberId, "Active");
            await transaction.CommitAsync();
        }

        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE \"CompanyMemberships\" SET \"CompanyId\" = {newCompanyId} WHERE \"Id\" = {movedMembershipId}");
            await transaction.CommitAsync();
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, oldCompanyId);
        await AssertCompanyHasActiveOwnerAsync(fixture, newCompanyId);

        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE \"CompanyMemberships\" SET \"CompanyId\" = {Guid.NewGuid()} WHERE \"Id\" = {movedMembershipId}"));
            Assert.Equal("23503", exception.SqlState);
        }
        await using var verify = fixture.CreateDbContext();
        Assert.Equal(newCompanyId, await verify.CompanyMemberships.Where(row => row.Id == movedMembershipId)
            .Select(row => row.CompanyId).SingleAsync());
        await AssertCompanyHasActiveOwnerAsync(fixture, oldCompanyId);
        await AssertCompanyHasActiveOwnerAsync(fixture, newCompanyId);

        var movedOwnerUserId = await testCase.CreateAdditionalUserIdAsync();
        var ownerCompanyId = await CreateOwnedCompanyAsync(testCase, fixture, movedOwnerUserId);
        var ownerMembershipId = await FindMembershipIdAsync(fixture, ownerCompanyId, movedOwnerUserId);
        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM \"CompanyMembershipRoles\" WHERE \"CompanyId\" = {ownerCompanyId} AND \"CompanyMembershipId\" = {ownerMembershipId} AND \"CompanyRoleCode\" = {CompanyRoleCodes.Owner}");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE \"CompanyMemberships\" SET \"CompanyId\" = {newCompanyId} WHERE \"Id\" = {ownerMembershipId}");
            await InsertRoleAsync(db, newCompanyId, ownerMembershipId, testCase.UserId, CompanyRoleCodes.Owner);
            await AssertPostgresSqlStateAsync(() => transaction.CommitAsync(), "23514");
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, ownerCompanyId);
        await AssertCompanyHasActiveOwnerAsync(fixture, newCompanyId);
        await using var ownerVerify = fixture.CreateDbContext();
        Assert.Equal(ownerCompanyId, await ownerVerify.CompanyMemberships.Where(row => row.Id == ownerMembershipId)
            .Select(row => row.CompanyId).SingleAsync());

    }

    [PostgresFact]
    public async Task Role_company_membership_and_code_reassignment_checks_old_and_new_companies()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var secondUserId = await testCase.CreateAdditionalUserIdAsync();
        var firstCompanyId = await CreateOwnedCompanyAsync(testCase, fixture);
        var secondCompanyId = await CreateOwnedCompanyAsync(testCase, fixture);
        var firstMembershipId = await FindMembershipIdAsync(fixture, firstCompanyId, testCase.UserId);
        var secondMembershipId = await FindMembershipIdAsync(fixture, secondCompanyId, testCase.UserId);
        var secondaryMembershipId = Guid.NewGuid();
        var targetMembershipId = Guid.NewGuid();
        var movableRoleId = Guid.NewGuid();
        await using (var seed = fixture.CreateDbContext())
        {
            await using var transaction = await seed.Database.BeginTransactionAsync();
            await InsertMembershipAsync(seed, firstCompanyId, secondaryMembershipId, secondUserId, "Active");
            await InsertMembershipAsync(seed, secondCompanyId, targetMembershipId, secondUserId, "Active");
            await InsertRoleAsync(seed, secondCompanyId, targetMembershipId, testCase.UserId, CompanyRoleCodes.Admin);
            await seed.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"CompanyMembershipRoles\" (\"Id\", \"CompanyId\", \"CompanyMembershipId\", \"CompanyRoleCode\", \"AssignedByUserId\") VALUES ({movableRoleId}, {firstCompanyId}, {secondaryMembershipId}, {CompanyRoleCodes.Owner}, {testCase.UserId})");
            await transaction.CommitAsync();
        }

        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CompanyMembershipRoles\" SET \"CompanyRoleCode\" = {CompanyRoleCodes.Member} WHERE \"Id\" = {movableRoleId}");
            await transaction.CommitAsync();
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, firstCompanyId);
        await AssertCompanyHasActiveOwnerAsync(fixture, secondCompanyId);

        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CompanyMembershipRoles\" SET \"CompanyId\" = {secondCompanyId}, \"CompanyMembershipId\" = {targetMembershipId}, \"CompanyRoleCode\" = {CompanyRoleCodes.Owner} WHERE \"Id\" = {movableRoleId}");
            await transaction.CommitAsync();
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, firstCompanyId);
        await AssertCompanyHasActiveOwnerAsync(fixture, secondCompanyId);

        var onlyOwnerUserId = await testCase.CreateAdditionalUserIdAsync();
        var onlyOwnerCompanyId = await CreateOwnedCompanyAsync(testCase, fixture, onlyOwnerUserId);
        var onlyOwnerMembershipId = await FindMembershipIdAsync(fixture, onlyOwnerCompanyId, onlyOwnerUserId);
        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE \"CompanyMembershipRoles\" SET \"CompanyRoleCode\" = {CompanyRoleCodes.Member} WHERE \"CompanyId\" = {onlyOwnerCompanyId} AND \"CompanyMembershipId\" = {onlyOwnerMembershipId} AND \"CompanyRoleCode\" = {CompanyRoleCodes.Owner}");
            await AssertPostgresSqlStateAsync(() => transaction.CommitAsync(), "23514");
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, onlyOwnerCompanyId);
        await AssertCompanyHasActiveOwnerAsync(fixture, secondCompanyId);
        await using (var verify = fixture.CreateDbContext())
            Assert.True(await verify.CompanyMembershipRoles.AnyAsync(role => role.CompanyId == onlyOwnerCompanyId &&
                role.CompanyMembershipId == onlyOwnerMembershipId && role.CompanyRoleCode == CompanyRoleCodes.Owner));
    }

    [PostgresFact]
    public async Task Role_field_reassignments_are_checked_independently_and_invalid_moves_roll_back()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var otherUserId = await testCase.CreateAdditionalUserIdAsync();
        var firstCompanyId = await CreateOwnedCompanyAsync(testCase, fixture);
        var secondCompanyId = await CreateOwnedCompanyAsync(testCase, fixture);
        var firstTargetMembershipId = Guid.NewGuid();
        var secondTargetMembershipId = Guid.NewGuid();
        var movableRoleId = Guid.NewGuid();
        await using (var seed = fixture.CreateDbContext())
        {
            await using var transaction = await seed.Database.BeginTransactionAsync();
            await InsertMembershipAsync(seed, firstCompanyId, firstTargetMembershipId, otherUserId, "Active");
            await InsertRoleAsync(seed, firstCompanyId, firstTargetMembershipId, testCase.UserId, CompanyRoleCodes.Admin);
            await InsertMembershipAsync(seed, secondCompanyId, secondTargetMembershipId, otherUserId, "Active");
            await InsertRoleAsync(seed, secondCompanyId, secondTargetMembershipId, testCase.UserId, CompanyRoleCodes.Member);
            await seed.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"CompanyMembershipRoles\" (\"Id\", \"CompanyId\", \"CompanyMembershipId\", \"CompanyRoleCode\", \"AssignedByUserId\") VALUES ({movableRoleId}, {firstCompanyId}, {firstTargetMembershipId}, {CompanyRoleCodes.Owner}, {testCase.UserId})");
            await transaction.CommitAsync();
        }

        // A same-Company MembershipId reassignment is valid; the Owner moves between
        // two Active memberships while the Company retains an Owner at commit.
        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var replacementMembershipId = Guid.NewGuid();
            await InsertMembershipAsync(db, firstCompanyId, replacementMembershipId, await testCase.CreateAdditionalUserIdAsync(), "Active");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CompanyMembershipRoles\" SET \"CompanyMembershipId\" = {replacementMembershipId} WHERE \"Id\" = {movableRoleId}");
            await transaction.CommitAsync();
            firstTargetMembershipId = replacementMembershipId;
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, firstCompanyId);

        // Owner-to-non-Owner leaves the creator Owner in place; non-Owner-to-Owner
        // adds an Owner role in a separate update.
        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CompanyMembershipRoles\" SET \"CompanyRoleCode\" = {CompanyRoleCodes.Member} WHERE \"Id\" = {movableRoleId}");
            await transaction.CommitAsync();
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, firstCompanyId);
        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CompanyMembershipRoles\" SET \"CompanyRoleCode\" = {CompanyRoleCodes.Owner} WHERE \"CompanyId\" = {secondCompanyId} AND \"CompanyMembershipId\" = {secondTargetMembershipId} AND \"CompanyRoleCode\" = {CompanyRoleCodes.Member}");
            await transaction.CommitAsync();
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, secondCompanyId);

        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CompanyMembershipRoles\" SET \"CompanyRoleCode\" = {CompanyRoleCodes.Member} WHERE \"CompanyId\" = {secondCompanyId} AND \"CompanyMembershipId\" = {secondTargetMembershipId} AND \"CompanyRoleCode\" = {CompanyRoleCodes.Owner}");
            await transaction.CommitAsync();
        }
        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CompanyMembershipRoles\" SET \"CompanyRoleCode\" = {CompanyRoleCodes.Owner} WHERE \"Id\" = {movableRoleId}");
            await transaction.CommitAsync();
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, firstCompanyId);
        await AssertCompanyHasActiveOwnerAsync(fixture, secondCompanyId);

        // CompanyId and MembershipId must change together to satisfy the composite FK;
        // the role code stays Owner in this independent reassignment.
        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CompanyMembershipRoles\" SET \"CompanyId\" = {secondCompanyId}, \"CompanyMembershipId\" = {secondTargetMembershipId} WHERE \"Id\" = {movableRoleId}");
            await transaction.CommitAsync();
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, firstCompanyId);
        await AssertCompanyHasActiveOwnerAsync(fixture, secondCompanyId);

        // A role can only change CompanyId together with CompanyMembershipId because
        // those columns form the composite membership FK. This valid-FK move would
        // leave the source company without an Owner, so the deferred check must roll it back.
        var soleOwnerUserId = await testCase.CreateAdditionalUserIdAsync();
        var soleOwnerCompanyId = await CreateOwnedCompanyAsync(testCase, fixture, soleOwnerUserId);
        var soleOwnerMembershipId = await FindMembershipIdAsync(fixture, soleOwnerCompanyId, soleOwnerUserId);
        var invalidMoveTargetUserId = await testCase.CreateAdditionalUserIdAsync();
        var invalidMoveTargetMembershipId = Guid.NewGuid();
        await using (var seed = fixture.CreateDbContext())
        await using (var seedTransaction = await seed.Database.BeginTransactionAsync())
        {
            await InsertMembershipAsync(seed, secondCompanyId, invalidMoveTargetMembershipId, invalidMoveTargetUserId, "Active");
            await InsertRoleAsync(seed, secondCompanyId, invalidMoveTargetMembershipId, testCase.UserId, CompanyRoleCodes.Member);
            await seedTransaction.CommitAsync();
        }
        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE \"CompanyMembershipRoles\" SET \"CompanyId\" = {secondCompanyId}, \"CompanyMembershipId\" = {invalidMoveTargetMembershipId} WHERE \"CompanyId\" = {soleOwnerCompanyId} AND \"CompanyMembershipId\" = {soleOwnerMembershipId} AND \"CompanyRoleCode\" = {CompanyRoleCodes.Owner}");
            await AssertPostgresSqlStateAsync(() => transaction.CommitAsync(), "23514");
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, soleOwnerCompanyId);
        await AssertCompanyHasActiveOwnerAsync(fixture, secondCompanyId);
        await using (var verify = fixture.CreateDbContext())
            Assert.True(await verify.CompanyMembershipRoles.AnyAsync(role => role.CompanyId == soleOwnerCompanyId &&
                role.CompanyMembershipId == soleOwnerMembershipId && role.CompanyRoleCode == CompanyRoleCodes.Owner));
    }

    [PostgresFact]
    public async Task Multirow_membership_and_role_changes_are_checked_at_transaction_end()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var secondOwnerId = await testCase.CreateAdditionalUserIdAsync();
        var companyId = await CreateOwnedCompanyAsync(testCase, fixture);
        var firstMembershipId = await FindMembershipIdAsync(fixture, companyId, testCase.UserId);
        var secondMembershipId = Guid.NewGuid();
        await using (var seed = fixture.CreateDbContext())
        {
            await using var transaction = await seed.Database.BeginTransactionAsync();
            await InsertMembershipAsync(seed, companyId, secondMembershipId, secondOwnerId, "Active");
            await InsertRoleAsync(seed, companyId, secondMembershipId, testCase.UserId, CompanyRoleCodes.Owner);
            await transaction.CommitAsync();
        }

        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CompanyMemberships\" SET \"Status\" = 'Removed' WHERE \"Id\" = ANY({new[] { firstMembershipId, secondMembershipId }})");
            await AssertPostgresSqlStateAsync(() => transaction.CommitAsync(), "23514");
        }

        await using var verify = fixture.CreateDbContext();
        Assert.Equal(2, await verify.CompanyMemberships.CountAsync(row => row.CompanyId == companyId && row.Status == CompanyMembershipStatus.Active));

        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE \"CompanyMembershipRoles\" SET \"CompanyRoleCode\" = {CompanyRoleCodes.Member} WHERE \"CompanyId\" = {companyId} AND \"CompanyRoleCode\" = {CompanyRoleCodes.Owner}");
            await AssertPostgresSqlStateAsync(() => transaction.CommitAsync(), "23514");
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, companyId);

        await using (var db = fixture.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"CompanyMembershipRoles\" WHERE \"CompanyId\" = {companyId} AND \"CompanyRoleCode\" = {CompanyRoleCodes.Owner}");
            await InsertRoleAsync(db, companyId, firstMembershipId, testCase.UserId, CompanyRoleCodes.Owner);
            await InsertRoleAsync(db, companyId, secondMembershipId, testCase.UserId, CompanyRoleCodes.Owner);
            await transaction.CommitAsync();
        }
        await AssertCompanyHasActiveOwnerAsync(fixture, companyId);
    }

    private static async Task InsertCompanyAsync(ApplicationDbContext db, Guid companyId, Guid creatorUserId) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"Companies\" (\"Id\", \"Name\", \"Email\", \"Slug\", \"CreatedByUserId\", \"CreatedAt\") VALUES ({companyId}, {"Owner invariant " + companyId.ToString("N")}, {companyId.ToString("N") + "@example.test"}, {"owner-invariant-" + companyId.ToString("N")}, {creatorUserId}, {DateTime.UtcNow})");

    private static async Task InsertMembershipAsync(ApplicationDbContext db, Guid companyId, Guid membershipId, Guid userId, string status) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"CompanyMemberships\" (\"Id\", \"CompanyId\", \"UserId\", \"Status\") VALUES ({membershipId}, {companyId}, {userId}, {status})");

    private static async Task InsertRoleAsync(ApplicationDbContext db, Guid companyId, Guid membershipId, Guid assignedByUserId, string roleCode) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"CompanyMembershipRoles\" (\"Id\", \"CompanyId\", \"CompanyMembershipId\", \"CompanyRoleCode\", \"AssignedByUserId\") VALUES ({Guid.NewGuid()}, {companyId}, {membershipId}, {roleCode}, {assignedByUserId})");

    private static async Task<Guid> CreateOwnedCompanyAsync(PostgresCompanyTestCase testCase, PostgresCompanyFixture fixture, Guid? ownerUserId = null)
    {
        await using var db = fixture.CreateDbContext();
        var companyId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await InsertCompanyAsync(db, companyId, testCase.UserId);
        await InsertMembershipAsync(db, companyId, membershipId, ownerUserId ?? testCase.UserId, "Active");
        await InsertRoleAsync(db, companyId, membershipId, testCase.UserId, CompanyRoleCodes.Owner);
        await transaction.CommitAsync();
        return companyId;
    }

    private static async Task<Guid> FindMembershipIdAsync(PostgresCompanyFixture fixture, Guid companyId, Guid userId)
    {
        await using var db = fixture.CreateDbContext();
        return await db.CompanyMemberships.Where(membership => membership.CompanyId == companyId && membership.UserId == userId)
            .Select(membership => membership.Id).SingleAsync();
    }

    private static async Task AssertCompanyHasActiveOwnerAsync(PostgresCompanyFixture fixture, Guid companyId)
    {
        await using var db = fixture.CreateDbContext();
        var exists = await db.CompanyMemberships.AnyAsync(membership =>
            membership.CompanyId == companyId && membership.Status == CompanyMembershipStatus.Active &&
            db.CompanyMembershipRoles.Any(role => role.CompanyId == membership.CompanyId &&
                role.CompanyMembershipId == membership.Id && role.CompanyRoleCode == CompanyRoleCodes.Owner));
        Assert.True(exists);
    }
}
