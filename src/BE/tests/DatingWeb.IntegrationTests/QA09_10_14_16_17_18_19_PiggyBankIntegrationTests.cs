using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.PiggyBank;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.CoupleInvitations;
using DatingWeb.Contracts.Couples;
using DatingWeb.Contracts.PiggyBank;
using DatingWeb.Contracts.Profile;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Infrastructure.PiggyBank;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DatingWeb.IntegrationTests;

public class QA09_10_14_16_17_18_19_PiggyBankIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public QA09_10_14_16_17_18_19_PiggyBankIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed record TestAccount(Guid UserId, string Email, string Token, string AuraId);

    private sealed class FaultBetweenLedgerAndGoalInterceptor : DbCommandInterceptor
    {
        public bool SawLedgerInsert { get; private set; }
        public bool SawGoalUpdate { get; private set; }
        public bool FaultTriggered { get; private set; }
        public bool SawFirstStatement => SawLedgerInsert || SawGoalUpdate;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            InspectAndMaybeFault(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            InspectAndMaybeFault(command);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            MarkExecuted(command);
            return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            MarkExecuted(command);
            return base.NonQueryExecutedAsync(command, eventData, result, cancellationToken);
        }

        private void InspectAndMaybeFault(DbCommand command)
        {
            if (FaultTriggered)
            {
                return;
            }

            if ((SawLedgerInsert && command.CommandText.Contains("UPDATE [app].[PiggyBankGoals]", StringComparison.OrdinalIgnoreCase))
                || (SawGoalUpdate && command.CommandText.Contains("INSERT INTO [app].[PiggyBankTransactions]", StringComparison.OrdinalIgnoreCase)))
            {
                FaultTriggered = true;
                throw new InvalidOperationException("Simulated fault between ledger insert and goal balance update.");
            }
        }

        private void MarkExecuted(DbCommand command)
        {
            if (command.CommandText.Contains("INSERT INTO [app].[PiggyBankTransactions]", StringComparison.OrdinalIgnoreCase))
            {
                SawLedgerInsert = true;
            }

            if (command.CommandText.Contains("UPDATE [app].[PiggyBankGoals]", StringComparison.OrdinalIgnoreCase))
            {
                SawGoalUpdate = true;
            }
        }
    }

    private sealed class FaultBeforeIdempotencyInsertInterceptor : DbCommandInterceptor
    {
        public bool SawGoalUpdate { get; private set; }
        public bool FaultTriggered { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("UPDATE [app].[PiggyBankGoals]", StringComparison.OrdinalIgnoreCase))
            {
                SawGoalUpdate = true;
            }
            return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (SawGoalUpdate
                && !FaultTriggered
                && command.CommandText.Contains("INSERT INTO [app].[IdempotencyRecords]", StringComparison.OrdinalIgnoreCase))
            {
                FaultTriggered = true;
                throw new InvalidOperationException("Simulated fault before idempotency snapshot persistence.");
            }
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (SawGoalUpdate
                && !FaultTriggered
                && command.CommandText.Contains("INSERT INTO [app].[IdempotencyRecords]", StringComparison.OrdinalIgnoreCase))
            {
                FaultTriggered = true;
                throw new InvalidOperationException("Simulated fault before idempotency snapshot persistence.");
            }
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task QA09_QA10_QA16_PiggyGoalAndLedgerLifecycle_DefaultsAndIsolation_WorksOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        // 0. Auth & unpaired baseline checks
        var lonely = await RegisterAndLoginAsync(factory, client, "g06_single");
        var unauthResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/piggy-bank/goals", null);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

        var limitedToken = await MintUserTokenWithRoleAsync(factory, lonely.UserId, AuthRoles.User, [AuthPolicies.CanUseUserApp]);
        var forbiddenResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/piggy-bank/goals", limitedToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);

        var lonelyList = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/piggy-bank/goals", lonely.Token);
        Assert.Equal(HttpStatusCode.NotFound, lonelyList.StatusCode);
        await AssertErrorCodeAsync(lonelyList, ErrorCodes.CoupleNotFound);

        var lonelyCreate = await SendJsonAsync(client, HttpMethod.Post, "/api/piggy-bank/goals", lonely.Token,
            new CreatePiggyBankGoalRequest("Lonely Goal", 1000m, "VND"));
        Assert.Equal(HttpStatusCode.NotFound, lonelyCreate.StatusCode);
        await AssertErrorCodeAsync(lonelyCreate, ErrorCodes.CoupleNotFound);

        // Setup Couple 1 (A+B), Couple 2 (C+D), plus separate ADMIN & MANAGER
        var userA = await RegisterAndLoginAsync(factory, client, "g06_a");
        var userB = await RegisterAndLoginAsync(factory, client, "g06_b");
        var couple1Id = await PairUsersAsync(client, userA, userB);

        var userC = await RegisterAndLoginAsync(factory, client, "g06_c");
        var userD = await RegisterAndLoginAsync(factory, client, "g06_d");
        await PairUsersAsync(client, userC, userD);

        var adminAccount = await RegisterAndLoginAsync(factory, client, "g06_admin");
        var managerAccount = await RegisterAndLoginAsync(factory, client, "g06_mgr");
        var adminToken = await MintUserTokenWithRoleAsync(factory, adminAccount.UserId, AuthRoles.Admin, AuthorizationPolicyNames.All);
        var managerToken = await MintUserTokenWithRoleAsync(factory, managerAccount.UserId, AuthRoles.Manager, AuthorizationPolicyNames.All);

        // 1. QA-09: Empty list, then A creates goal, B reads list & detail
        var emptyListResp = await SendJsonAsync<object>(client, HttpMethod.Get, "/api/piggy-bank/goals", userA.Token);
        Assert.Equal(HttpStatusCode.OK, emptyListResp.StatusCode);
        Assert.Empty((await emptyListResp.Content.ReadFromJsonAsync<ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>>())!.Data!);

        // Zero / negative / 3-decimal amounts rejected
        Assert.Equal(HttpStatusCode.BadRequest, (await SendJsonAsync(client, HttpMethod.Post, "/api/piggy-bank/goals", userA.Token,
            new CreatePiggyBankGoalRequest("Zero Target", 0m, "VND"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendJsonAsync(client, HttpMethod.Post, "/api/piggy-bank/goals", userA.Token,
            new CreatePiggyBankGoalRequest("Neg Target", -10m, "VND"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendJsonAsync(client, HttpMethod.Post, "/api/piggy-bank/goals", userA.Token,
            new CreatePiggyBankGoalRequest("Bad Currency", 100m, "vnd"))).StatusCode);

        var createResp = await SendJsonAsync(client, HttpMethod.Post, "/api/piggy-bank/goals", userA.Token,
            new CreatePiggyBankGoalRequest("  Da Lat Trip  ", 500.00m, "VND", new DateOnly(2027, 3, 1)));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var goal = (await createResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;
        Assert.Equal("Da Lat Trip", goal.Name);
        Assert.Equal(500.00m, goal.TargetAmount);
        Assert.Equal(0.00m, goal.CurrentAmount);
        Assert.Equal("VND", goal.CurrencyCode);
        Assert.Equal("Active", goal.Status);
        Assert.False(goal.IsCurrencyLocked);
        Assert.False(string.IsNullOrWhiteSpace(goal.RowVersion));

        // B sees A's goal in list & detail
        var listB = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/piggy-bank/goals", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>>())!.Data!;
        Assert.Single(listB);
        Assert.Equal(goal.Id, listB[0].Id);

        var detailB = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals/{goal.Id}", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;
        Assert.Equal(goal.RowVersion, detailB.RowVersion);

        // 2. Update goal before any transactions -> currency can change VND -> USD, returns NEW rowVersion
        var invalidRvUpdate = await SendJsonAsync(client, HttpMethod.Put, $"/api/piggy-bank/goals/{goal.Id}", userB.Token,
            new UpdatePiggyBankGoalRequest("Da Lat Trip", 500.00m, "USD", null, "invalid-base64!"));
        Assert.Equal(HttpStatusCode.BadRequest, invalidRvUpdate.StatusCode);

        var updateBeforeTxResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/piggy-bank/goals/{goal.Id}", userB.Token,
            new UpdatePiggyBankGoalRequest("Da Lat Luxury Trip", 500.00m, "USD", new DateOnly(2027, 4, 1), goal.RowVersion));
        Assert.Equal(HttpStatusCode.OK, updateBeforeTxResp.StatusCode);
        var goalV2 = (await updateBeforeTxResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;
        Assert.Equal("USD", goalV2.CurrencyCode);
        Assert.NotEqual(goal.RowVersion, goalV2.RowVersion);

        // Stale rowVersion on update -> 409 PIGGY_GOAL_CONCURRENCY_CONFLICT
        var staleUpdateResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/piggy-bank/goals/{goal.Id}", userA.Token,
            new UpdatePiggyBankGoalRequest("Stale", 500.00m, "USD", null, goal.RowVersion));
        Assert.Equal(HttpStatusCode.Conflict, staleUpdateResp.StatusCode);
        await AssertErrorCodeAsync(staleUpdateResp, ErrorCodes.PiggyGoalConcurrencyConflict);

        // 3. QA-16: Contribution, Withdrawal, Adjustment Increase & Decrease
        // Invalid transaction inputs (0, negative, missing direction, blank note on adjustment, direction on contribution)
        Assert.Equal(HttpStatusCode.BadRequest, (await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(0m, "Contribution", null, null, goalV2.RowVersion), Guid.NewGuid().ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(-50m, "Withdrawal", null, null, goalV2.RowVersion), Guid.NewGuid().ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(50m, "Adjustment", null, "Missing direction", goalV2.RowVersion), Guid.NewGuid().ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(50m, "Adjustment", "Increase", "   ", goalV2.RowVersion), Guid.NewGuid().ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(50m, "Contribution", "Increase", "Disallowed dir", goalV2.RowVersion), Guid.NewGuid().ToString())).StatusCode);

        // Contribution +300.50
        var tx1Resp = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(300.50m, "Contribution", null, "First save", goalV2.RowVersion), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, tx1Resp.StatusCode);
        var res1 = (await tx1Resp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
        Assert.Equal(300.50m, res1.CurrentAmount);
        Assert.Equal(300.50m, res1.Transaction.SignedDelta);
        Assert.Equal("Active", res1.Status);
        Assert.NotEqual(goalV2.RowVersion, res1.RowVersion);

        // Currency is now locked!
        var lockedCurrResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/piggy-bank/goals/{goal.Id}", userA.Token,
            new UpdatePiggyBankGoalRequest("Da Lat Luxury Trip", 500.00m, "EUR", null, res1.RowVersion));
        Assert.Equal(HttpStatusCode.Conflict, lockedCurrResp.StatusCode);
        await AssertErrorCodeAsync(lockedCurrResp, ErrorCodes.PiggyGoalCurrencyLocked);

        // Same currency PUT allowed
        var sameCurrResp = await SendJsonAsync(client, HttpMethod.Put, $"/api/piggy-bank/goals/{goal.Id}", userA.Token,
            new UpdatePiggyBankGoalRequest("Da Lat Luxury Trip v2", 500.00m, "USD", null, res1.RowVersion));
        Assert.Equal(HttpStatusCode.OK, sameCurrResp.StatusCode);
        var vAfterSamePut = (await sameCurrResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!.RowVersion;

        // Withdrawal -100.25 -> 200.25
        factory.FakeTime.Advance(TimeSpan.FromSeconds(5));
        var tx2Resp = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userB.Token,
            new CreatePiggyBankTransactionRequest(100.25m, "Withdrawal", null, "Bought luggage", vAfterSamePut), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, tx2Resp.StatusCode);
        var res2 = (await tx2Resp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
        Assert.Equal(200.25m, res2.CurrentAmount);
        Assert.Equal(-100.25m, res2.Transaction.SignedDelta);

        // Adjustment Increase +50.00 -> 250.25
        factory.FakeTime.Advance(TimeSpan.FromSeconds(5));
        var tx3Resp = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(50.00m, "Adjustment", "Increase", "Forgot cash gift", res2.RowVersion), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, tx3Resp.StatusCode);
        var res3 = (await tx3Resp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
        Assert.Equal(250.25m, res3.CurrentAmount);
        Assert.Equal("Increase", res3.Transaction.AdjustmentDirection);
        Assert.Equal(50.00m, res3.Transaction.SignedDelta);

        // Adjustment Decrease -25.25 -> 225.00
        factory.FakeTime.Advance(TimeSpan.FromSeconds(5));
        var tx4Resp = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userB.Token,
            new CreatePiggyBankTransactionRequest(25.25m, "Adjustment", "Decrease", "Corrected typo", res3.RowVersion), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, tx4Resp.StatusCode);
        var res4 = (await tx4Resp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
        Assert.Equal(225.00m, res4.CurrentAmount);
        Assert.Equal("Decrease", res4.Transaction.AdjustmentDirection);
        Assert.Equal(-25.25m, res4.Transaction.SignedDelta);

        // Overdraft blocked for both Withdrawal & Adjustment Decrease
        var overdraftWithdraw = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(225.01m, "Withdrawal", null, "Too much", res4.RowVersion), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, overdraftWithdraw.StatusCode);
        await AssertErrorCodeAsync(overdraftWithdraw, ErrorCodes.PiggyCurrentAmountNegative);

        var overdraftAdj = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(225.01m, "Adjustment", "Decrease", "Too much", res4.RowVersion), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, overdraftAdj.StatusCode);
        await AssertErrorCodeAsync(overdraftAdj, ErrorCodes.PiggyCurrentAmountNegative);

        // Over-target blocked by default (225.00 + 275.01 = 500.01 > 500.00)
        var overTargetContrib = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(275.01m, "Contribution", null, "Over target", res4.RowVersion), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, overTargetContrib.StatusCode);
        await AssertErrorCodeAsync(overTargetContrib, ErrorCodes.PiggyAmountExceedsTarget);

        var overTargetAdj = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(275.01m, "Adjustment", "Increase", "Over target adj", res4.RowVersion), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, overTargetAdj.StatusCode);
        await AssertErrorCodeAsync(overTargetAdj, ErrorCodes.PiggyAmountExceedsTarget);

        // Exact target (225.00 + 275.00 = 500.00) -> Goal transitions to Completed!
        factory.FakeTime.Advance(TimeSpan.FromSeconds(5));
        var reachTargetResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(275.00m, "Contribution", null, "Hit target!", res4.RowVersion), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, reachTargetResp.StatusCode);
        var res5 = (await reachTargetResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
        Assert.Equal(500.00m, res5.CurrentAmount);
        Assert.Equal("Completed", res5.Status);

        // Completed goal blocks transactions by default
        var completedBlocked = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userB.Token,
            new CreatePiggyBankTransactionRequest(10.00m, "Withdrawal", null, "Blocked", res5.RowVersion), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, completedBlocked.StatusCode);
        await AssertErrorCodeAsync(completedBlocked, ErrorCodes.PiggyGoalCompletedTransactionBlocked);

        // Paged transaction list & sorting & filtering
        var txPage = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals/{goal.Id}/transactions?pageNumber=1&pageSize=3&sortBy=transactionDate&sortDirection=desc", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<PiggyBankTransactionResponse>>>())!.Data!;
        Assert.Equal(5, txPage.TotalItems);
        Assert.Equal(3, txPage.Items.Count);
        Assert.True(txPage.HasNextPage);

        var badSortResp = await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals/{goal.Id}/transactions?sortBy=Amount;DROP", userA.Token);
        Assert.Equal(HttpStatusCode.BadRequest, badSortResp.StatusCode);

        // Archive goal (Completed -> Archived), hidden from default list, shown with includeArchived=true, blocks transactions
        var archiveResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/archive", userA.Token,
            new ArchivePiggyBankGoalRequest(res5.RowVersion));
        Assert.Equal(HttpStatusCode.OK, archiveResp.StatusCode);
        var archivedGoal = (await archiveResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;
        Assert.Equal("Archived", archivedGoal.Status);
        Assert.NotEqual(res5.RowVersion, archivedGoal.RowVersion);

        var defaultListAfterArchive = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/piggy-bank/goals", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>>())!.Data!;
        Assert.Empty(defaultListAfterArchive);

        var includeArchivedList = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/piggy-bank/goals?includeArchived=true", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>>())!.Data!;
        Assert.Single(includeArchivedList);

        var txOnArchived = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(10m, "Contribution", null, null, archivedGoal.RowVersion), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, txOnArchived.StatusCode);
        await AssertErrorCodeAsync(txOnArchived, ErrorCodes.PiggyGoalArchived);

        // 4. QA-10: Cross-couple & Admin/Manager BOLA isolation (always 404)
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals?coupleId={couple1Id}", userC.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals?coupleId={couple1Id}", adminToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals?coupleId={couple1Id}", managerToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals/{goal.Id}", userC.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals/{goal.Id}", adminToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals/{goal.Id}/transactions", managerToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Put, $"/api/piggy-bank/goals/{goal.Id}", userD.Token,
            new UpdatePiggyBankGoalRequest("Hijack", 999m, "USD", null, archivedGoal.RowVersion))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/archive", userC.Token,
            new ArchivePiggyBankGoalRequest(archivedGoal.RowVersion))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userC.Token,
            new CreatePiggyBankTransactionRequest(10m, "Contribution", null, null, archivedGoal.RowVersion), Guid.NewGuid().ToString())).StatusCode);

        // 5. DB assertions: ledger reconciliation & direct SQL CHECK constraints
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
        var dbGoal = await db.PiggyBankGoals.AsNoTracking().SingleAsync(g => g.Id == goal.Id);
        var dbTxs = await db.PiggyBankTransactions.AsNoTracking().Where(t => t.GoalId == goal.Id).ToListAsync();
        Assert.Equal(5, dbTxs.Count);
        Assert.All(dbTxs, t => Assert.True(t.Amount > 0m));
        Assert.Equal(500.00m, dbGoal.CurrentAmount);
        Assert.Equal(dbGoal.CurrentAmount, PiggyBankTransaction.ReconcileBalance(dbTxs));

        // Direct SQL CHECK constraints verify DB-level protection
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO app.PiggyBankGoals (CoupleId, Name, TargetAmount, CurrentAmount, CurrencyCode, CreatedByUserId) VALUES ({0}, 'Neg', 100.00, -1.00, 'VND', {1})",
            couple1Id, userA.UserId));
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO app.PiggyBankTransactions (GoalId, UserId, Amount, Type, AdjustmentDirection, Note) VALUES ({0}, {1}, 10.00, 3, NULL, 'Missing dir')",
            goal.Id, userA.UserId));
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO app.PiggyBankTransactions (GoalId, UserId, Amount, Type, AdjustmentDirection, Note) VALUES ({0}, {1}, 10.00, 3, 1, N'   \t  ')",
            goal.Id, userA.UserId));
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO app.PiggyBankTransactions (GoalId, UserId, Amount, Type, AdjustmentDirection, Note) VALUES ({0}, {1}, 10.00, 1, 1, 'Contrib with dir')",
            goal.Id, userA.UserId));
    }

    [Fact]
    public async Task QA16_PiggyBankExceptionOptionsEnabled_OverTargetAndCompletedGoalTransactions_FollowExactSpec()
    {
        _fixture.AssertAvailable();

        using var baseFactory = new CustomWebApplicationFactory(_fixture);
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PiggyBank:AllowOverTargetContribution"] = "true",
                    ["PiggyBank:AllowCompletedGoalTransaction"] = "true"
                });
            });
        });

        List<AppSetting> removedSettings;
        using (var scope = baseFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            removedSettings = await db.AppSettings
                .AsNoTracking()
                .Where(s => s.Key == AppSettingKeys.PiggyBankAllowOverTargetContribution
                    || s.Key == AppSettingKeys.PiggyBankAllowCompletedGoalTransaction)
                .ToListAsync();
            if (removedSettings.Count > 0)
            {
                await db.AppSettings
                    .Where(s => s.Key == AppSettingKeys.PiggyBankAllowOverTargetContribution
                        || s.Key == AppSettingKeys.PiggyBankAllowCompletedGoalTransaction)
                    .ExecuteDeleteAsync();
            }
        }

        try
        {
            var client = factory.CreateClient();
            var userA = await RegisterAndLoginAsync(baseFactory, client, "g06_opt_a");
            var userB = await RegisterAndLoginAsync(baseFactory, client, "g06_opt_b");
            await PairUsersAsync(client, userA, userB);

            var goal = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/piggy-bank/goals", userA.Token,
                new CreatePiggyBankGoalRequest("Flexible Goal", 1000.00m, "VND")))
                .Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;

            // 1. Contribution 800 -> Active
            var tx1 = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
                new CreatePiggyBankTransactionRequest(800.00m, "Contribution", null, "Save 1", goal.RowVersion), Guid.NewGuid().ToString()))
                .Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
            Assert.Equal("Active", tx1.Status);

            // 2. Adjustment Increase 300 -> 1100 (> 1000 target) allowed and transitions Active -> Completed
            var tx2 = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userB.Token,
                new CreatePiggyBankTransactionRequest(300.00m, "Adjustment", "Increase", "Bonus exceeds target", tx1.RowVersion), Guid.NewGuid().ToString()))
                .Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
            Assert.Equal(1100.00m, tx2.CurrentAmount);
            Assert.Equal("Completed", tx2.Status);

            // 3. Withdrawal 500 on Completed -> 600 (< 1000 target), status MUST stay Completed!
            var tx3 = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
                new CreatePiggyBankTransactionRequest(500.00m, "Withdrawal", null, "Partial withdraw", tx2.RowVersion), Guid.NewGuid().ToString()))
                .Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
            Assert.Equal(600.00m, tx3.CurrentAmount);
            Assert.Equal("Completed", tx3.Status);

            // 4. Negative balance STILL blocked even with permissive options
            var overdraftResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
                new CreatePiggyBankTransactionRequest(600.01m, "Withdrawal", null, "Overdraft", tx3.RowVersion), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.Conflict, overdraftResp.StatusCode);
            await AssertErrorCodeAsync(overdraftResp, ErrorCodes.PiggyCurrentAmountNegative);

            // 5. Archived STILL blocks all transactions even when both options are true
            var archived = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/archive", userA.Token,
                new ArchivePiggyBankGoalRequest(tx3.RowVersion)))
                .Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;
            Assert.Equal("Archived", archived.Status);

            var txOnArchived = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
                new CreatePiggyBankTransactionRequest(50.00m, "Contribution", null, "Blocked", archived.RowVersion), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.Conflict, txOnArchived.StatusCode);
            await AssertErrorCodeAsync(txOnArchived, ErrorCodes.PiggyGoalArchived);
        }
        finally
        {
            if (removedSettings.Count > 0)
            {
                using var restoreScope = baseFactory.Services.CreateScope();
                var db = restoreScope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
                var reader = restoreScope.ServiceProvider.GetRequiredService<IAppSettingReader>();
                foreach (var setting in removedSettings)
                {
                    if (!await db.AppSettings.AnyAsync(s => s.Key == setting.Key))
                    {
                        db.AppSettings.Add(AppSetting.Create(setting.Key, setting.Value, setting.ValueType, setting.GroupName, setting.Description, setting.IsSensitive));
                    }
                    reader.InvalidateKey(setting.Key);
                }
                await db.SaveChangesAsync();
            }
        }
    }

    [Fact]
    public async Task QA17_ConcurrentContributionAndWithdrawalSameVersion_AndFaultRollback_NoLostUpdateNoNegativeNoPartialLedger()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        var userA = await RegisterAndLoginAsync(factory, client, "g06_race_a");
        var userB = await RegisterAndLoginAsync(factory, client, "g06_race_b");
        await PairUsersAsync(client, userA, userB);

        var goal = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/piggy-bank/goals", userA.Token,
            new CreatePiggyBankGoalRequest("Concurrency Goal", 2000.00m, "VND")))
            .Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;

        // Seed initial balance 500.00 -> version v1
        var initialRes = (await (await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(500.00m, "Contribution", null, "Initial seed", goal.RowVersion), Guid.NewGuid().ToString()))
            .Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
        var v1 = initialRes.RowVersion;

        // Part A: 4 concurrent requests (2 Contributions, 2 Withdrawals) all sharing expectedRowVersion = v1 with distinct keys
        var operations = new[]
        {
            (Token: userA.Token, Type: "Contribution", Amount: 200.00m, Delta: 200.00m),
            (Token: userB.Token, Type: "Withdrawal", Amount: 400.00m, Delta: -400.00m),
            (Token: userA.Token, Type: "Contribution", Amount: 300.00m, Delta: 300.00m),
            (Token: userB.Token, Type: "Withdrawal", Amount: 100.00m, Delta: -100.00m)
        };

        var barrier = new Barrier(operations.Length);
        var raceTasks = operations.Select(op => Task.Run(async () =>
        {
            using var workerClient = factory.CreateClient();
            var idempKey = Guid.NewGuid().ToString();
            barrier.SignalAndWait();

            var resp = await SendJsonAsync(
                workerClient,
                HttpMethod.Post,
                $"/api/piggy-bank/goals/{goal.Id}/transactions",
                op.Token,
                new CreatePiggyBankTransactionRequest(op.Amount, op.Type, null, $"Race {op.Type} {op.Amount}", v1),
                idempKey);

            var raw = await resp.Content.ReadAsStringAsync();
            return (resp.StatusCode, op.Delta, Raw: raw);
        })).ToArray();

        var results = await Task.WhenAll(raceTasks);
        var winners = results.Where(r => r.StatusCode == HttpStatusCode.Created).ToArray();
        var conflicts = results.Where(r => r.StatusCode == HttpStatusCode.Conflict).ToArray();

        Assert.Single(winners);
        Assert.Equal(3, conflicts.Length);

        foreach (var conflict in conflicts)
        {
            var errEnv = JsonSerializer.Deserialize<ApiResponse<PiggyBankTransactionResultResponse>>(conflict.Raw, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.Equal(ErrorCodes.PiggyGoalConcurrencyConflict, errEnv!.Errors.Single().Code);
        }

        var expectedBalanceAfterRace = 500.00m + winners[0].Delta;
        var winnerEnvelope = JsonSerializer.Deserialize<ApiResponse<PiggyBankTransactionResultResponse>>(winners[0].Raw, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var v2 = winnerEnvelope.Data!.RowVersion;
        Assert.NotEqual(v1, v2);
        Assert.Equal(expectedBalanceAfterRace, winnerEnvelope.Data.CurrentAmount);

        // Verify independent DB state: exactly 2 transactions (initial + 1 winner), no lost update, no negative balance
        var dbOpts = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString)
            .Options;

        await using (var verifyDb = new DatingWebDbContext(dbOpts))
        {
            var dbGoal = await verifyDb.PiggyBankGoals.AsNoTracking().SingleAsync(g => g.Id == goal.Id);
            var dbTxs = await verifyDb.PiggyBankTransactions.AsNoTracking().Where(t => t.GoalId == goal.Id).ToListAsync();

            Assert.Equal(2, dbTxs.Count);
            Assert.True(dbGoal.CurrentAmount >= 0m);
            Assert.Equal(expectedBalanceAfterRace, dbGoal.CurrentAmount);
            Assert.Equal(dbGoal.CurrentAmount, PiggyBankTransaction.ReconcileBalance(dbTxs));
        }

        // Part B: Fault injection between INSERT PiggyBankTransactions and UPDATE PiggyBankGoals on real SQL Server!
        var ledgerFaultInterceptor = new FaultBetweenLedgerAndGoalInterceptor();
        var faultDbOpts = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString, sql => sql.MaxBatchSize(1))
            .AddInterceptors(ledgerFaultInterceptor)
            .Options;

        await using (var faultDb = new DatingWebDbContext(faultDbOpts))
        {
            var faultSvc = new PiggyBankService(
                faultDb,
                new CoupleAccessGuard(faultDb),
                new TransactionLockHelper(faultDb),
                new IdempotencyService(faultDb, factory.FakeTime),
                new AuditWriter(faultDb, factory.FakeTime),
                new DbExceptionMapper(),
                new PagingOptions(),
                Options.Create(new PiggyBankOptions()),
                factory.FakeTime);

            var faultKey = Guid.NewGuid().ToString();
            var faultResult = await faultSvc.CreateTransactionAsync(
                userA.UserId,
                goal.Id,
                faultKey,
                new CreatePiggyBankTransactionRequest(123.45m, "Contribution", null, "Should rollback on fault", v2));

            Assert.False(faultResult.IsSuccess);
            Assert.Equal(ApplicationResultStatus.InternalServerError, faultResult.Status);
            Assert.True(ledgerFaultInterceptor.SawFirstStatement);
            Assert.True(ledgerFaultInterceptor.FaultTriggered);
        }

        // Part C: Fault injection right before IdempotencyRecord insert (after first SaveChangesAsync inside transaction)
        var idempFaultInterceptor = new FaultBeforeIdempotencyInsertInterceptor();
        var idempFaultOpts = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer(_fixture.ConnectionString, sql => sql.MaxBatchSize(1))
            .AddInterceptors(idempFaultInterceptor)
            .Options;

        await using (var faultDb2 = new DatingWebDbContext(idempFaultOpts))
        {
            var faultSvc2 = new PiggyBankService(
                faultDb2,
                new CoupleAccessGuard(faultDb2),
                new TransactionLockHelper(faultDb2),
                new IdempotencyService(faultDb2, factory.FakeTime),
                new AuditWriter(faultDb2, factory.FakeTime),
                new DbExceptionMapper(),
                new PagingOptions(),
                Options.Create(new PiggyBankOptions()),
                factory.FakeTime);

            var faultResult2 = await faultSvc2.CreateTransactionAsync(
                userA.UserId,
                goal.Id,
                Guid.NewGuid().ToString(),
                new CreatePiggyBankTransactionRequest(50.00m, "Withdrawal", null, "Should rollback before commit", v2));

            Assert.False(faultResult2.IsSuccess);
            Assert.True(idempFaultInterceptor.SawGoalUpdate);
            Assert.True(idempFaultInterceptor.FaultTriggered);
        }

        // Assert ZERO partial ledger, ZERO balance change, ZERO version change, ZERO extra audit/idempotency rows
        await using (var finalVerifyDb = new DatingWebDbContext(dbOpts))
        {
            var dbGoal = await finalVerifyDb.PiggyBankGoals.AsNoTracking().SingleAsync(g => g.Id == goal.Id);
            var dbTxs = await finalVerifyDb.PiggyBankTransactions.AsNoTracking().Where(t => t.GoalId == goal.Id).ToListAsync();
            var auditCount = await finalVerifyDb.AuditLogs.AsNoTracking()
                .CountAsync(a => a.EntityName == "PiggyBankTransaction" && dbTxs.Select(t => t.Id).Contains(a.EntityId!.Value));
            var idempCount = await finalVerifyDb.IdempotencyRecords.AsNoTracking()
                .CountAsync(r => r.ResourceId == goal.Id.ToString());

            Assert.Equal(2, dbTxs.Count);
            Assert.Equal(expectedBalanceAfterRace, dbGoal.CurrentAmount);
            Assert.Equal(v2, Convert.ToBase64String(dbGoal.RowVersion));
            Assert.Equal(2, auditCount);
            Assert.Equal(2, idempCount);
            Assert.Equal(dbGoal.CurrentAmount, PiggyBankTransaction.ReconcileBalance(dbTxs));
        }
    }

    [Fact]
    public async Task QA14_PiggyTransactionIdempotency_ReplayRaceMismatchActorIsolationAndDisconnectGuard_WorksOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        var userA = await RegisterAndLoginAsync(factory, client, "g06_idem_a");
        var userB = await RegisterAndLoginAsync(factory, client, "g06_idem_b");
        await PairUsersAsync(client, userA, userB);

        var goal = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/piggy-bank/goals", userA.Token,
            new CreatePiggyBankGoalRequest("Idempotency Goal", 1000.00m, "VND")))
            .Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;

        // 1. Missing or non-v4 Idempotency-Key -> 400
        var missingKeyJson = JsonSerializer.Serialize(new
        {
            amount = 100m,
            type = "Contribution",
            note = "No key",
            expectedRowVersion = goal.RowVersion
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await SendRawJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token, missingKeyJson, null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendRawJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token, missingKeyJson, "11111111-1111-1111-8111-111111111111")).StatusCode); // UUID v1 rejected

        // 2. Concurrent replay race (5 threads at Barrier with SAME key & canonical-equivalent payload)
        var sharedKey = Guid.NewGuid().ToString();
        var payloadVariant1 = $$"""{"amount":100.00,"type":"Contribution","note":"Weekly save","expectedRowVersion":"{{goal.RowVersion}}"}""";
        var payloadVariant2 = $$"""{"expectedRowVersion":"{{goal.RowVersion}}","note":"  Weekly save  ","type":"Contribution","amount":100}""";

        var barrier = new Barrier(5);
        var raceTasks = Enumerable.Range(0, 5).Select(i => Task.Run(async () =>
        {
            using var workerClient = factory.CreateClient();
            var payload = i % 2 == 0 ? payloadVariant1 : payloadVariant2;
            barrier.SignalAndWait();
            var resp = await SendRawJsonAsync(workerClient, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token, payload, sharedKey);
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>();
            return (resp.StatusCode, body!.Data!);
        })).ToArray();

        var raceResults = await Task.WhenAll(raceTasks);
        Assert.All(raceResults, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));

        var txId = raceResults[0].Item2.Transaction.Id;
        var v2 = raceResults[0].Item2.RowVersion;
        Assert.All(raceResults, r =>
        {
            Assert.Equal(txId, r.Item2.Transaction.Id);
            Assert.Equal(100.00m, r.Item2.CurrentAmount);
            Assert.Equal(v2, r.Item2.RowVersion);
        });

        // 3. Explicit sequential HTTP replay returns X-Cache-Lookup: HIT-IDEMPOTENT with same snapshot (even though RowVersion is now v2!)
        var replayResp = await SendRawJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token, payloadVariant2, sharedKey);
        Assert.Equal(HttpStatusCode.Created, replayResp.StatusCode);
        Assert.True(replayResp.Headers.TryGetValues("X-Cache-Lookup", out var cacheHeaders));
        Assert.Contains("HIT-IDEMPOTENT", cacheHeaders);
        var replayData = (await replayResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
        Assert.Equal(txId, replayData.Transaction.Id);
        Assert.Equal(100.00m, replayData.CurrentAmount);

        // 4. Same key with changed payload -> 409 COMMON_IDEMPOTENCY_KEY_REUSE_PAYLOAD_MISMATCH
        var mismatchPayload = $$"""{"amount":200.00,"type":"Contribution","note":"Changed","expectedRowVersion":"{{goal.RowVersion}}"}""";
        var mismatchResp = await SendRawJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token, mismatchPayload, sharedKey);
        Assert.Equal(HttpStatusCode.Conflict, mismatchResp.StatusCode);
        await AssertErrorCodeAsync(mismatchResp, ErrorCodes.CommonIdempotencyKeyReusePayloadMismatch);

        // 5. Partner B using same Idempotency-Key -> scoped per actor, creates second ledger entry with v2
        var partnerPayload = $$"""{"amount":150.00,"type":"Contribution","note":"Partner save","expectedRowVersion":"{{v2}}"}""";
        var partnerResp = await SendRawJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userB.Token, partnerPayload, sharedKey);
        Assert.Equal(HttpStatusCode.Created, partnerResp.StatusCode);
        var partnerData = (await partnerResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!;
        Assert.NotEqual(txId, partnerData.Transaction.Id);
        Assert.Equal(250.00m, partnerData.CurrentAmount);

        // DB assertions: exactly 2 transactions (100 + 150 = 250) and 2 idempotency records
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
            var dbGoal = await db.PiggyBankGoals.AsNoTracking().SingleAsync(g => g.Id == goal.Id);
            var dbTxs = await db.PiggyBankTransactions.AsNoTracking().Where(t => t.GoalId == goal.Id).ToListAsync();
            Assert.Equal(2, dbTxs.Count);
            Assert.Equal(250.00m, dbGoal.CurrentAmount);
            Assert.Equal(2, await db.IdempotencyRecords.CountAsync(r => r.IdempotencyKey == Guid.Parse(sharedKey)));
        }

        // 6. Disconnect couple -> replay with same key MUST be blocked with 409 COUPLE_DISCONNECTED_READONLY!
        await DisconnectCoupleAsync(client, userA, userB);
        var replayAfterDisconnect = await SendRawJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token, payloadVariant1, sharedKey);
        Assert.Equal(HttpStatusCode.Conflict, replayAfterDisconnect.StatusCode);
        await AssertErrorCodeAsync(replayAfterDisconnect, ErrorCodes.CoupleDisconnectedReadonly);
    }

    [Fact]
    public async Task QA18_QA19_PiggyDisconnectReadOnlyHistoryReconnectAndWriteRace_EnforcedOnSqlServer()
    {
        _fixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_fixture);
        var client = factory.CreateClient();

        var userA = await RegisterAndLoginAsync(factory, client, "g06_q18_a");
        var userB = await RegisterAndLoginAsync(factory, client, "g06_q18_b");
        var couple1Id = await PairUsersAsync(client, userA, userB);

        var goal = (await (await SendJsonAsync(client, HttpMethod.Post, "/api/piggy-bank/goals", userA.Token,
            new CreatePiggyBankGoalRequest("Couple 1 Goal", 1000.00m, "VND")))
            .Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;

        var txKeyBeforeDisconnect = Guid.NewGuid().ToString();
        var txPayloadBefore = $$"""{"amount":300.00,"type":"Contribution","note":"Before disconnect","expectedRowVersion":"{{goal.RowVersion}}"}""";
        var txBeforeResp = await SendRawJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token, txPayloadBefore, txKeyBeforeDisconnect);
        Assert.Equal(HttpStatusCode.Created, txBeforeResp.StatusCode);
        var v2 = (await txBeforeResp.Content.ReadFromJsonAsync<ApiResponse<PiggyBankTransactionResultResponse>>())!.Data!.RowVersion;

        // 1. QA-19: PiggyBankService.CreateTransactionAsync racing direct Couple UPDLOCK + Disconnect
        var dbOpts = new DbContextOptionsBuilder<DatingWebDbContext>().UseSqlServer(_fixture.ConnectionString).Options;
        var lockHeldTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writeStartedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var disconnectTask = Task.Run(async () =>
        {
            await using var dDb = new DatingWebDbContext(dbOpts);
            await using var tx = await dDb.Database.BeginTransactionAsync();

            var couple = await dDb.Couples
                .FromSqlRaw("SELECT * FROM app.Couples WITH (UPDLOCK, ROWLOCK) WHERE Id = {0}", couple1Id)
                .SingleAsync();
            var members = await dDb.CoupleMembers
                .Where(m => m.CoupleId == couple1Id && m.Status == CoupleMemberStatus.Active)
                .ToListAsync();

            lockHeldTcs.SetResult(true);
            await writeStartedTcs.Task;
            await Task.Delay(150);

            var now = DateTime.UtcNow;
            couple.Disconnect(now);
            foreach (var member in members)
            {
                member.Leave(now);
            }
            await dDb.SaveChangesAsync();
            await tx.CommitAsync();
        });

        var racingKey = Guid.NewGuid().ToString();
        var racingTxTask = Task.Run(async () =>
        {
            await lockHeldTcs.Task;
            await using var wDb = new DatingWebDbContext(dbOpts);
            var svc = new PiggyBankService(
                wDb,
                new CoupleAccessGuard(wDb),
                new TransactionLockHelper(wDb),
                new IdempotencyService(wDb, factory.FakeTime),
                new AuditWriter(wDb, factory.FakeTime),
                new DbExceptionMapper(),
                new PagingOptions(),
                Options.Create(new PiggyBankOptions()),
                factory.FakeTime);

            var call = svc.CreateTransactionAsync(
                userA.UserId,
                goal.Id,
                racingKey,
                new CreatePiggyBankTransactionRequest(100.00m, "Contribution", null, "Racing tx", v2));
            writeStartedTcs.SetResult(true);
            return await call;
        });

        await Task.WhenAll(disconnectTask, racingTxTask);
        var racingResult = await racingTxTask;
        Assert.False(racingResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, racingResult.Status);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, racingResult.Error?.Code);

        // 2. QA-18: Post-disconnect HTTP writes & replay blocked; history readable
        Assert.Equal(HttpStatusCode.NotFound, (await SendJsonAsync(client, HttpMethod.Post, "/api/piggy-bank/goals", userA.Token,
            new CreatePiggyBankGoalRequest("No Couple", 100m, "VND"))).StatusCode);

        var putAfterDisconnect = await SendJsonAsync(client, HttpMethod.Put, $"/api/piggy-bank/goals/{goal.Id}", userA.Token,
            new UpdatePiggyBankGoalRequest("Edit Blocked", 1000m, "VND", null, v2));
        Assert.Equal(HttpStatusCode.Conflict, putAfterDisconnect.StatusCode);
        await AssertErrorCodeAsync(putAfterDisconnect, ErrorCodes.CoupleDisconnectedReadonly);

        var archiveAfterDisconnect = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/archive", userB.Token,
            new ArchivePiggyBankGoalRequest(v2));
        Assert.Equal(HttpStatusCode.Conflict, archiveAfterDisconnect.StatusCode);
        await AssertErrorCodeAsync(archiveAfterDisconnect, ErrorCodes.CoupleDisconnectedReadonly);

        var newTxAfterDisconnect = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userB.Token,
            new CreatePiggyBankTransactionRequest(50m, "Contribution", null, "Blocked", v2), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, newTxAfterDisconnect.StatusCode);
        await AssertErrorCodeAsync(newTxAfterDisconnect, ErrorCodes.CoupleDisconnectedReadonly);

        var replayAfterDisconnect = await SendRawJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token, txPayloadBefore, txKeyBeforeDisconnect);
        Assert.Equal(HttpStatusCode.Conflict, replayAfterDisconnect.StatusCode);
        await AssertErrorCodeAsync(replayAfterDisconnect, ErrorCodes.CoupleDisconnectedReadonly);

        // Former member B reads Couple 1 goals & transaction history
        var oldGoalsB = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals?coupleId={couple1Id}", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>>())!.Data!;
        Assert.Single(oldGoalsB);
        Assert.Equal(300.00m, oldGoalsB[0].CurrentAmount);

        var oldDetailB = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals/{goal.Id}", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PiggyBankGoalDetailResponse>>())!.Data!;
        Assert.Equal(300.00m, oldDetailB.CurrentAmount);

        var oldTxsB = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals/{goal.Id}/transactions", userB.Token))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<PiggyBankTransactionResponse>>>())!.Data!;
        Assert.Equal(1, oldTxsB.TotalItems);

        // 3. Reconnect A + B creates new Couple 2 with empty Piggy Bank (no cross-couple leakage)
        var couple2Id = await PairUsersAsync(client, userA, userB);
        Assert.NotEqual(couple1Id, couple2Id);

        var activeGoalsC2 = (await (await SendJsonAsync<object>(client, HttpMethod.Get, "/api/piggy-bank/goals", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>>())!.Data!;
        Assert.Empty(activeGoalsC2);

        // Couple 1 historical goal remains readable by A via coupleId
        var oldGoalsA = (await (await SendJsonAsync<object>(client, HttpMethod.Get, $"/api/piggy-bank/goals?coupleId={couple1Id}", userA.Token))
            .Content.ReadFromJsonAsync<ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>>())!.Data!;
        Assert.Single(oldGoalsA);

        // Couple 1 remains read-only even after reconnecting into Couple 2
        var oldGoalWriteAfterReconnect = await SendJsonAsync(client, HttpMethod.Post, $"/api/piggy-bank/goals/{goal.Id}/transactions", userA.Token,
            new CreatePiggyBankTransactionRequest(50m, "Contribution", null, "Blocked old couple", v2), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, oldGoalWriteAfterReconnect.StatusCode);
        await AssertErrorCodeAsync(oldGoalWriteAfterReconnect, ErrorCodes.CoupleDisconnectedReadonly);

        // Verify DB still has only the 1 transaction on Couple 1 goal
        await using var verifyDb = new DatingWebDbContext(dbOpts);
        Assert.Equal(1, await verifyDb.PiggyBankTransactions.CountAsync(t => t.GoalId == goal.Id));
        Assert.Equal(0, await verifyDb.IdempotencyRecords.CountAsync(r => r.IdempotencyKey == Guid.Parse(racingKey)));
    }

    private static async Task<TestAccount> RegisterAndLoginAsync(
        CustomWebApplicationFactory factory,
        HttpClient client,
        string prefix)
    {
        var unique = Guid.NewGuid().ToString("N")[..8];
        var email = $"{prefix}_{unique}@example.com";
        var username = $"{prefix}_{unique}";
        const string password = "StrongPassword@123!";
        var displayName = $"{prefix.ToUpperInvariant()} {unique}";

        var regResp = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, username, password, displayName));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        var otp = factory.EmailSender.GetLastVerificationCode(email);
        Assert.NotNull(otp);

        var verifyResp = await client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(email, otp));
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
        var tokens = (await verifyResp.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>())!.Data!;

        using var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var meResp = await client.SendAsync(meReq);
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);
        var profile = (await meResp.Content.ReadFromJsonAsync<ApiResponse<CurrentProfileResponse>>())!.Data!;

        return new TestAccount(tokens.User.Id, email, tokens.AccessToken, profile.AuraId);
    }

    private static async Task<Guid> PairUsersAsync(HttpClient client, TestAccount sender, TestAccount receiver)
    {
        var sendResp = await SendJsonAsync(client, HttpMethod.Post, "/api/couple-invitations", sender.Token,
            new SendCoupleInvitationRequest(receiver.AuraId, "Connect"));
        Assert.Equal(HttpStatusCode.Created, sendResp.StatusCode);
        var inv = (await sendResp.Content.ReadFromJsonAsync<ApiResponse<CoupleInvitationSummaryResponse>>())!.Data!;

        var accResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/couple-invitations/{inv.Id}/accept", receiver.Token,
            new AcceptCoupleInvitationRequest(new DateOnly(2025, 1, 1)));
        Assert.Equal(HttpStatusCode.OK, accResp.StatusCode);
        var couple = (await accResp.Content.ReadFromJsonAsync<ApiResponse<CoupleSummaryResponse>>())!.Data!;
        return couple.CoupleId;
    }

    private static async Task DisconnectCoupleAsync(HttpClient client, TestAccount requester, TestAccount partner)
    {
        var createResp = await SendJsonAsync(client, HttpMethod.Post, "/api/couples/current/disconnection-requests", requester.Token,
            new CreateCoupleDisconnectionRequest("Disconnecting for Piggy Bank integration test."));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var disc = (await createResp.Content.ReadFromJsonAsync<ApiResponse<CoupleDisconnectionRequestResponse>>())!.Data!;

        var respResp = await SendJsonAsync(client, HttpMethod.Post, $"/api/couples/current/disconnection-requests/{disc.Id}/respond", partner.Token,
            new RespondToCoupleDisconnectionRequest(true, "Agreed to disconnect for Piggy Bank verification."));
        Assert.Equal(HttpStatusCode.OK, respResp.StatusCode);
    }

    private static async Task<string> MintUserTokenWithRoleAsync(
        WebApplicationFactory<Program> factory,
        Guid userId,
        string roleCode,
        string[] permissions)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        return tokenService.GenerateAccessToken(user, user.UserName, [roleCode], permissions).AccessToken;
    }

    private static async Task<HttpResponseMessage> SendJsonAsync<T>(
        HttpClient client,
        HttpMethod method,
        string url,
        string? bearerToken,
        T? payload = default,
        string? idempotencyKey = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (!string.IsNullOrWhiteSpace(bearerToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        if (idempotencyKey is not null)
        {
            req.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        if (payload is not null)
        {
            req.Content = JsonContent.Create(payload);
        }

        return await client.SendAsync(req);
    }

    private static async Task<HttpResponseMessage> SendRawJsonAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        string bearerToken,
        string rawJson,
        string? idempotencyKey = null)
    {
        using var req = new HttpRequestMessage(method, url)
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        if (idempotencyKey is not null)
        {
            req.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(req);
    }

    private static async Task AssertErrorCodeAsync(HttpResponseMessage response, string expectedCode)
    {
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        Assert.NotNull(body);
        Assert.Contains(body!.Errors, e => e.Code == expectedCode);
    }
}
