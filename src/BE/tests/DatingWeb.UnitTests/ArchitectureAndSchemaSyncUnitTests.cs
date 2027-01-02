using DatingWeb.Api.Controllers;
using DatingWeb.Api.Options;
using DatingWeb.Api.Services;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Application.Reports;
using DatingWeb.Application.SupportTickets;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Reports;
using DatingWeb.Contracts.SupportTickets;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Manager;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace DatingWeb.UnitTests;

public class ArchitectureAndSchemaSyncUnitTests
{
    [Fact]
    public void ApplicationAssembly_DoesNotReferenceAspNetCore()
    {
        var referencedNames = ApplicationAssemblyReference.Assembly
            .GetReferencedAssemblies()
            .Select(a => a.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToArray();

        Assert.DoesNotContain(
            referencedNames,
            name => name!.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AuthController_InheritsApiControllerBase_AndPreservesStatusCodeMappings()
    {
        Assert.True(typeof(ApiControllerBase).IsAssignableFrom(typeof(AuthController)));

        var controller = new AuthController(new StubAuthService(), new StubCurrentUserService());

        var conflict = Assert.IsType<ObjectResult>(
            (await controller.ResendEmailVerification(new ResendEmailVerificationRequest("a@example.com"), CancellationToken.None)).Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);

        var unavailable = Assert.IsType<ObjectResult>(
            (await controller.ForgotPassword(new ForgotPasswordRequest("a@example.com"), CancellationToken.None)).Result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, unavailable.StatusCode);

        var created = Assert.IsType<ObjectResult>(
            (await controller.Register(new RegisterRequest("a@example.com", "user_a", "Pass@12345", "User A"), CancellationToken.None)).Result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
    }

    [Fact]
    public async Task ReadinessHealthService_UsesIDatabaseReadinessProbeAbstraction()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"DatingWeb_ProbeStub_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var env = new StubHostEnvironment { ContentRootPath = tempDir };
            var time = new FakeTimeProvider(new DateTimeOffset(2027, 1, 2, 0, 0, 0, TimeSpan.Zero));
            var fileOpts = Options.Create(new FileStorageOptions { LocalRootPath = tempDir });
            var readyOpts = Options.Create(new ReadinessHealthOptions { DatabaseTimeoutSeconds = 3 });

            var healthyService = new ReadinessHealthService(
                new StubDatabaseProbe(_ => Task.FromResult(true)),
                fileOpts,
                readyOpts,
                env,
                time,
                NullLogger<ReadinessHealthService>.Instance);

            var (isReady, readyPayload) = await healthyService.CheckReadinessAsync(CancellationToken.None);
            Assert.True(isReady);
            Assert.Equal(ReadinessHealthStatuses.Ready, readyPayload.Status);

            var unhealthyService = new ReadinessHealthService(
                new StubDatabaseProbe(_ => Task.FromResult(false)),
                fileOpts,
                readyOpts,
                env,
                time,
                NullLogger<ReadinessHealthService>.Instance);

            var (isUnhealthyReady, unhealthyPayload) = await unhealthyService.CheckReadinessAsync(CancellationToken.None);
            Assert.False(isUnhealthyReady);
            Assert.Equal(ReadinessHealthStatuses.Unhealthy, unhealthyPayload.Status);
            Assert.Contains(
                unhealthyPayload.Checks,
                c => c.Name == ReadinessCheckNames.Database && c.Status == ReadinessHealthStatuses.Unhealthy);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ManagerContentService_AcceptsInterfaceDependencies_ForDashboardMapping()
    {
        var opts = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase($"MgrIface_{Guid.NewGuid():N}")
            .Options;
        await using var db = new DatingWebDbContext(opts);
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 2, 0, 0, 0, TimeSpan.Zero));

        var service = new ManagerContentService(
            db,
            clock,
            new AuditWriter(db, clock),
            new StubReportService(),
            new StubSupportTicketService(),
            new DbExceptionMapper());

        var result = await service.GetDashboardAsync(Guid.NewGuid(), CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Empty(result.Value!.UrgentReports);
        Assert.Empty(result.Value.UrgentTickets);
    }

    [Fact]
    public void EfCoreSqlModel_MatchesSyncedSchemaConstraintsAndIndexes()
    {
        var opts = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseSqlServer("Server=localhost;Database=DatingWebModelCheck;Trusted_Connection=True;")
            .Options;
        using var db = new DatingWebDbContext(opts);
        var model = db.GetService<IDesignTimeModel>().Model;

        // 1. Reports
        var reportEntity = model.FindEntityType(typeof(Report))!;
        var reportChecks = reportEntity.GetCheckConstraints().Select(c => c.ModelName).ToHashSet();
        Assert.Contains("CK_Reports_Status", reportChecks);
        Assert.Contains("CK_Reports_TargetType", reportChecks);

        var reportAssignedIndex = reportEntity.GetIndexes()
            .Single(i => i.GetDatabaseName() == "IX_Reports_AssignedManager_Status");
        Assert.Null(reportAssignedIndex.GetFilter());
        Assert.Equal(
            [nameof(Report.AssignedManagerId), nameof(Report.Status), nameof(Report.CreatedAt)],
            reportAssignedIndex.Properties.Select(p => p.Name).ToArray());
        Assert.Equal([false, false, true], reportAssignedIndex.IsDescending!.ToArray());

        // 2. SupportTickets
        var ticketEntity = model.FindEntityType(typeof(SupportTicket))!;
        var ticketChecks = ticketEntity.GetCheckConstraints().Select(c => c.ModelName).ToHashSet();
        Assert.Contains("CK_SupportTickets_Status", ticketChecks);
        Assert.Contains("CK_SupportTickets_Priority", ticketChecks);

        var ticketAssignedIndex = ticketEntity.GetIndexes()
            .Single(i => i.GetDatabaseName() == "IX_SupportTickets_AssignedManager_Status");
        Assert.Null(ticketAssignedIndex.GetFilter());
        Assert.Equal(
            [nameof(SupportTicket.AssignedManagerId), nameof(SupportTicket.Status), nameof(SupportTicket.Priority), nameof(SupportTicket.CreatedAt)],
            ticketAssignedIndex.Properties.Select(p => p.Name).ToArray());
        Assert.Equal([false, false, true, true], ticketAssignedIndex.IsDescending!.ToArray());

        // 3. DatePlanDiaryNotes
        var diaryEntity = model.FindEntityType(typeof(DatePlanDiaryNote))!;
        Assert.Contains("CK_DatePlanDiaryNotes_Status", diaryEntity.GetCheckConstraints().Select(c => c.ModelName));

        // 4. AuditLogs
        var auditEntity = model.FindEntityType(typeof(AuditLog))!;
        var auditActorIndex = auditEntity.GetIndexes()
            .Single(i => i.GetDatabaseName() == "IX_AuditLogs_Actor_CreatedAt");
        Assert.Null(auditActorIndex.GetFilter());

        var auditEventIndex = auditEntity.GetIndexes()
            .Single(i => i.GetDatabaseName() == "IX_AuditLogs_EventId");
        Assert.Equal("[EventId] IS NOT NULL", auditEventIndex.GetFilter());

        var auditCorrelationIndex = auditEntity.GetIndexes()
            .Single(i => i.GetDatabaseName() == "IX_AuditLogs_CorrelationId");
        Assert.Equal("[CorrelationId] IS NOT NULL", auditCorrelationIndex.GetFilter());

        // 5. IdempotencyRecords
        var idempotencyEntity = model.FindEntityType(typeof(IdempotencyRecord))!;
        var idempotencyFk = idempotencyEntity.GetForeignKeys()
            .Single(fk => fk.GetConstraintName() == "FK_IdempotencyRecords_Users");
        Assert.Equal(typeof(User), idempotencyFk.PrincipalEntityType.ClrType);
        Assert.Equal([nameof(IdempotencyRecord.ActorUserId)], idempotencyFk.Properties.Select(p => p.Name).ToArray());
        Assert.Equal(DeleteBehavior.NoAction, idempotencyFk.DeleteBehavior);

        // 6. Users (Migration 10 check constraint + filtered status index)
        var userEntity = model.FindEntityType(typeof(User))!;
        var userStatusCheck = userEntity.GetCheckConstraints()
            .Single(c => c.ModelName == "CK_Users_Status");
        Assert.Equal("[Status] IN (1, 2, 3)", userStatusCheck.Sql);

        var userStatusIndex = userEntity.GetIndexes()
            .Single(i => i.GetDatabaseName() == "IX_Users_Status_CreatedAt");
        Assert.Equal("[IsDeleted] = 0", userStatusIndex.GetFilter());
        Assert.Equal([nameof(User.Status), nameof(User.CreatedAt)], userStatusIndex.Properties.Select(p => p.Name).ToArray());
        Assert.Equal([false, true], userStatusIndex.IsDescending!.ToArray());

        // 7. Memories (Migration 10 status check constraint + coordinate constraint)
        var memoryEntity = model.FindEntityType(typeof(Memory))!;
        var memoryChecks = memoryEntity.GetCheckConstraints().ToDictionary(c => c.ModelName, c => c.Sql);
        Assert.Contains("CK_Memories_Coordinates", memoryChecks.Keys);
        Assert.True(memoryChecks.TryGetValue("CK_Memories_Status", out var memoryStatusSql));
        Assert.Equal("[Status] IN (1, 2, 3)", memoryStatusSql);

        // 8. PendingRegistrations (DB_DATINGWEB_V1 defaults)
        var pendingEntity = model.FindEntityType(typeof(PendingRegistration))!;
        Assert.Equal(0, pendingEntity.FindProperty(nameof(PendingRegistration.FailedAttemptCount))!.GetDefaultValue());
        Assert.Equal("SYSUTCDATETIME()", pendingEntity.FindProperty(nameof(PendingRegistration.CreatedAt))!.GetDefaultValueSql());
    }

    private sealed class StubDatabaseProbe(Func<int, Task<bool>> probe) : IDatabaseReadinessProbe
    {
        public Task<bool> ProbeAsync(int timeoutSeconds, CancellationToken cancellationToken = default) => probe(timeoutSeconds);
    }

    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "DatingWeb.Api";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubCurrentUserService : ICurrentUserService
    {
        public bool IsAuthenticated => false;
        public Guid? UserId => null;
        public string? Email => null;
        public string? UserName => null;
        public IReadOnlyCollection<string> Roles => [];
        public IReadOnlyCollection<string> Permissions => [];
    }

    private sealed class StubAuthService : IAuthService
    {
        public Task<ApplicationResult<EmailVerificationDispatchResponse>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(ApplicationResult<EmailVerificationDispatchResponse>.Success(
                new EmailVerificationDispatchResponse(request.Email, DateTime.UtcNow.AddMinutes(10)),
                ApplicationResultStatus.Created));

        public Task<ApplicationResult<AuthTokenResponse>> VerifyEmailAsync(VerifyEmailRequest request, string? deviceInfo, string? ipAddress, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<ApplicationResult<EmailVerificationDispatchResponse>> ResendEmailVerificationAsync(ResendEmailVerificationRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CommonConflict,
                "Conflict"));

        public Task<ApplicationResult<AuthTokenResponse>> LoginAsync(LoginRequest request, string? deviceInfo, string? ipAddress, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<ApplicationResult<AuthTokenResponse>> RefreshAsync(RefreshTokenRequest request, string? deviceInfo, string? ipAddress, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<ApplicationResult<LogoutResponse>> LogoutAsync(Guid userId, LogoutRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<ApplicationResult<LogoutAllResponse>> LogoutAllAsync(Guid userId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<ApplicationResult<PasswordResetDispatchResponse>> ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(ApplicationResult<PasswordResetDispatchResponse>.Failure(
                ApplicationResultStatus.ServiceUnavailable,
                ErrorCodes.CommonServiceUnavailable,
                "Unavailable"));

        public Task<ApplicationResult<PasswordResetResponse>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<ApplicationResult<ChangePasswordResponse>> ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }

    private sealed class StubReportService : IReportService
    {
        public Task<ApplicationResult<UserReportDetailResponse>> CreateAsync(Guid reporterUserId, CreateReportRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<PagedResult<UserReportSummaryResponse>>> ListMyAsync(Guid reporterUserId, UserReportQuery query, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<UserReportDetailResponse>> GetMyByIdAsync(Guid reporterUserId, Guid reportId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<PagedResult<ManagerReportSummaryResponse>>> ListForManagerAsync(Guid managerUserId, ManagerReportQuery query, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<ManagerReportDetailResponse>> GetDetailForManagerAsync(Guid managerUserId, Guid reportId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<ManagerReportDetailResponse>> AssignAsync(Guid managerUserId, Guid reportId, AssignReportRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<ReportNoteResponse>> AddNoteAsync(Guid managerUserId, Guid reportId, AddReportNoteRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<ManagerReportDetailResponse>> UpdateStatusAsync(Guid managerUserId, Guid reportId, UpdateReportStatusRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<ManagerReportDetailResponse>> ModerateTargetAsync(Guid managerUserId, Guid reportId, ModerateReportTargetRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<IReadOnlyList<ManagerReportSummaryResponse>> MapManagerSummariesAsync(IReadOnlyList<Report> reports, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ManagerReportSummaryResponse>>([]);
    }

    private sealed class StubSupportTicketService : ISupportTicketService
    {
        public Task<ApplicationResult<SupportTicketDetailResponse>> CreateAsync(Guid userId, CreateSupportTicketRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<PagedResult<SupportTicketSummaryResponse>>> ListMyAsync(Guid userId, SupportTicketQuery query, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<SupportTicketDetailResponse>> GetMyByIdAsync(Guid userId, Guid ticketId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<SupportTicketMessageResponse>> ReplyByUserAsync(Guid userId, Guid ticketId, ReplySupportTicketRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<SupportTicketDetailResponse>> CloseByUserAsync(Guid userId, Guid ticketId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<PagedResult<SupportTicketSummaryResponse>>> ListForManagerAsync(Guid managerUserId, SupportTicketQuery query, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<SupportTicketDetailResponse>> GetDetailForManagerAsync(Guid managerUserId, Guid ticketId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<SupportTicketDetailResponse>> AssignAsync(Guid managerUserId, Guid ticketId, AssignSupportTicketRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<SupportTicketMessageResponse>> ReplyByManagerAsync(Guid managerUserId, Guid ticketId, ReplySupportTicketRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ApplicationResult<SupportTicketDetailResponse>> UpdateByManagerAsync(Guid managerUserId, Guid ticketId, UpdateSupportTicketRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<IReadOnlyList<SupportTicketSummaryResponse>> MapSummariesAsync(IReadOnlyList<SupportTicket> tickets, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SupportTicketSummaryResponse>>([]);
    }
}
