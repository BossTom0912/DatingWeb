using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using DatingWeb.Api.Controllers;
using DatingWeb.Api.Options;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Memories;
using DatingWeb.Contracts.Profile;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Auth;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Files;
using DatingWeb.Infrastructure.Memories;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Infrastructure.Profile;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace DatingWeb.UnitTests;

public class FilesApiAndCorsUnitTests
{
    private static byte[] ValidJpegBytes() => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];
    private static byte[] ValidPngBytes() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00];

    private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }

    private sealed class FaultingAfterFirstChunkStream : Stream
    {
        private readonly byte[] _firstChunk;
        private readonly Exception _exceptionToThrow;
        private bool _sentFirst;

        public FaultingAfterFirstChunkStream(byte[] firstChunk, Exception exceptionToThrow)
        {
            _firstChunk = firstChunk;
            _exceptionToThrow = exceptionToThrow;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_sentFirst)
            {
                _sentFirst = true;
                _firstChunk.AsSpan().CopyTo(buffer.Span);
                return ValueTask.FromResult(_firstChunk.Length);
            }

            return ValueTask.FromException<int>(_exceptionToThrow);
        }
    }

    private sealed class InMemoryContentStore : IFileContentStore
    {
        public string ProviderName => FileStorageProviders.Local;
        public bool ExistsResult { get; set; } = true;
        public bool CancelOnSave { get; set; }

        public Task SaveAsync(Stream content, string relativeStorageKey, long expectedSizeBytes, CancellationToken cancellationToken = default)
        {
            if (CancelOnSave)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            Assert.IsType<FileStream>(content);
            return Task.CompletedTask;
        }

        public Task<Stream?> OpenReadAsync(string relativeStorageKey, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream?>(new MemoryStream(ValidPngBytes()));

        public Task<bool> ExistsAsync(string relativeStorageKey, CancellationToken cancellationToken = default)
            => Task.FromResult(ExistsResult);

        public Task DeleteIfExistsAsync(string relativeStorageKey, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class ConcurrencyThrowingInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            throw new DbUpdateConcurrencyException("Simulated concurrency conflict.");
        }
    }

    private sealed class RecordingFileStorageService : IFileStorageService
    {
        public List<(Guid FileId, FilePurpose Purpose, Guid OwnerUserId)> ValidationCalls { get; } = [];
        public List<(IReadOnlyList<Guid> FileIds, FilePurpose Purpose, Guid OwnerUserId)> BatchValidationCalls { get; } = [];
        public FileOperationException? ExceptionToThrow { get; set; }

        public Task<UploadedFileDto> UploadAsync(
            Stream contentStream,
            string originalFileName,
            string contentType,
            FilePurpose purpose,
            Guid ownerUserId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<FileDownloadResult?> GetContentAsync(
            Guid fileId,
            Guid currentUserId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task ValidateFileOwnershipAndPurposeAsync(
            Guid fileId,
            FilePurpose expectedPurpose,
            Guid expectedOwnerUserId,
            CancellationToken cancellationToken = default)
        {
            ValidationCalls.Add((fileId, expectedPurpose, expectedOwnerUserId));
            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            return Task.CompletedTask;
        }

        public Task ValidateFilesOwnershipAndPurposeAsync(
            IReadOnlyList<Guid> fileIds,
            FilePurpose expectedPurpose,
            Guid expectedOwnerUserId,
            CancellationToken cancellationToken = default)
        {
            BatchValidationCalls.Add((fileIds, expectedPurpose, expectedOwnerUserId));
            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class StubCurrentUserService(Guid userId, params string[] permissions) : ICurrentUserService
    {
        public bool IsAuthenticated => true;
        public Guid? UserId => userId;
        public string? Email => "test@example.com";
        public string? UserName => "tester";
        public IReadOnlyCollection<string> Roles => [AuthRoles.User];
        public IReadOnlyCollection<string> Permissions => permissions;
    }

    private sealed class StubFileApplicationService : IFileApplicationService
    {
        public int UploadCalls { get; private set; }

        public Task<ApplicationResult<UploadedFileDto>> UploadAsync(
            Stream? contentStream,
            string? originalFileName,
            string? contentType,
            string? purpose,
            Guid ownerUserId,
            CancellationToken cancellationToken = default)
        {
            UploadCalls++;
            return Task.FromResult(ApplicationResult<UploadedFileDto>.Success(
                new UploadedFileDto(Guid.NewGuid(), originalFileName ?? "a.png", contentType ?? "image/png", 10, DateTime.UtcNow),
                ApplicationResultStatus.Created));
        }

        public Task<ApplicationResult<FileDownloadResult>> GetContentAsync(
            Guid fileId,
            Guid currentUserId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private static DatingWebDbContext CreateDb(string name, params IInterceptor[] interceptors)
    {
        var builder = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(name)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        if (interceptors.Length > 0)
        {
            builder.AddInterceptors(interceptors);
        }

        return new DatingWebDbContext(builder.Options);
    }

    private static async Task<User> SeedUserAsync(DatingWebDbContext db, string prefix)
    {
        var id = Guid.NewGuid().ToString("N")[..6];
        var email = $"{prefix}_{id}@example.com";
        var user = User.Create(email, email.ToUpperInvariant(), $"{prefix}_{id}", $"{prefix}_{id}".ToUpperInvariant(), "pwd", DateTime.UtcNow);
        user.ConfirmEmail(DateTime.UtcNow);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task FileValidationHelper_StreamsToTempFile_ValidatesMagicBytesAndSize_AndCleansUpTempFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"dw_helper_unit_{Guid.NewGuid():N}");
        var options = new FileStorageOptions { MaxAvatarBytes = 64 };

        try
        {
            // 1. Valid non-seekable PNG stages to temp FileStream and deletes temp file on dispose
            var pngBytes = new byte[32];
            Array.Copy(ValidPngBytes(), pngBytes, ValidPngBytes().Length);
            var expectedHash = Convert.ToHexString(SHA256.HashData(pngBytes)).ToLowerInvariant();

            await using (var payload = await FileValidationHelper.ValidateAndStageToTempFileAsync(
                new NonSeekableStream(pngBytes),
                "avatar.png",
                "image/png",
                FilePurpose.Avatar,
                options,
                CancellationToken.None,
                tempDirectory: tempDir))
            {
                Assert.IsType<FileStream>(payload.Content);
                Assert.StartsWith(Path.GetFullPath(tempDir), Path.GetFullPath(payload.TempFilePath), StringComparison.OrdinalIgnoreCase);
                Assert.True(File.Exists(payload.TempFilePath));
                Assert.Equal(expectedHash, payload.Sha256Hash);
                Assert.Equal(pngBytes.Length, payload.SizeBytes);
                Assert.Equal(0, payload.Content.Position);
            }

            Assert.Empty(Directory.GetFiles(tempDir));

            // 2. Oversized non-seekable stream cleans up temp file in finally
            var tooBig = new byte[65];
            Array.Copy(ValidPngBytes(), tooBig, ValidPngBytes().Length);
            var sizeEx = await Assert.ThrowsAsync<FileOperationException>(() =>
                FileValidationHelper.ValidateAndStageToTempFileAsync(
                    new NonSeekableStream(tooBig),
                    "big.png",
                    "image/png",
                    FilePurpose.Avatar,
                    options,
                    CancellationToken.None,
                    tempDirectory: tempDir));
            Assert.Equal(ErrorCodes.FileTooLarge, sizeEx.ErrorCode);
            Assert.Empty(Directory.GetFiles(tempDir));

            // 3. Spoofed magic bytes cleans up temp file in finally
            var spoofEx = await Assert.ThrowsAsync<FileOperationException>(() =>
                FileValidationHelper.ValidateAndStageToTempFileAsync(
                    new NonSeekableStream(Encoding.UTF8.GetBytes("<html>not a png</html>")),
                    "spoof.png",
                    "image/png",
                    FilePurpose.Avatar,
                    options,
                    CancellationToken.None,
                    tempDirectory: tempDir));
            Assert.Equal(ErrorCodes.FileMimeNotAllowed, spoofEx.ErrorCode);
            Assert.Empty(Directory.GetFiles(tempDir));

            // 4. Mid-stream IO fault & cancellation clean up temp file in finally
            await Assert.ThrowsAsync<IOException>(() =>
                FileValidationHelper.ValidateAndStageToTempFileAsync(
                    new FaultingAfterFirstChunkStream(ValidPngBytes(), new IOException("read fail")),
                    "fault.png",
                    "image/png",
                    FilePurpose.Avatar,
                    options,
                    CancellationToken.None,
                    tempDirectory: tempDir));
            Assert.Empty(Directory.GetFiles(tempDir));

            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                FileValidationHelper.ValidateAndStageToTempFileAsync(
                    new FaultingAfterFirstChunkStream(ValidPngBytes(), new OperationCanceledException()),
                    "cancel.png",
                    "image/png",
                    FilePurpose.Avatar,
                    options,
                    CancellationToken.None,
                    tempDirectory: tempDir));
            Assert.Empty(Directory.GetFiles(tempDir));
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
    public async Task FileStorageService_ValidateFileOwnershipAndPurposeAsync_IsSideEffectFree_EvenWhenModeratorChecksReportedFile()
    {
        await using var db = CreateDb(nameof(FileStorageService_ValidateFileOwnershipAndPurposeAsync_IsSideEffectFree_EvenWhenModeratorChecksReportedFile));
        var now = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var uploader = await SeedUserAsync(db, "up");
        var partner = await SeedUserAsync(db, "pt");
        var moderator = await SeedUserAsync(db, "mod");

        var modRole = Role.CreateCustom("MODERATOR", "Moderator", null, now);
        var modPerm = new Permission();
        typeof(Permission).GetProperty(nameof(Permission.Id))!.SetValue(modPerm, Guid.NewGuid());
        typeof(Permission).GetProperty(nameof(Permission.Code))!.SetValue(modPerm, AuthPolicies.CanModerateUserContent);
        typeof(Permission).GetProperty(nameof(Permission.Name))!.SetValue(modPerm, "Moderate");
        typeof(Permission).GetProperty(nameof(Permission.GroupName))!.SetValue(modPerm, "Manager");
        typeof(Permission).GetProperty(nameof(Permission.CreatedAt))!.SetValue(modPerm, now);
        db.Roles.Add(modRole);
        db.Permissions.Add(modPerm);
        db.RolePermissions.Add(RolePermission.Create(modRole.Id, modPerm.Id));
        db.UserRoles.Add(UserRole.Create(moderator.Id, modRole.Id, null, now));

        var couple = Couple.Create(DateOnly.FromDateTime(now), now);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, uploader.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, partner.Id, CoupleMemberRole.Partner, now));

        var file = UploadedFile.Create(
            Guid.NewGuid(),
            uploader.Id,
            "mem.png",
            "mem.png",
            "image/png",
            10,
            FileStorageProviders.Local,
            "memory-images/2026/12/mem.png",
            (byte)FilePurpose.MemoryImage,
            "hash",
            couple.Id,
            now);
        db.Files.Add(file);

        var memory = Memory.Create(couple.Id, "Mem", null, null, null, DateOnly.FromDateTime(now), MemoryType.Visited, null, MemoryVisibility.CoupleOnly, uploader.Id, now);
        db.Memories.Add(memory);
        db.MemoryImages.Add(MemoryImage.Create(memory.Id, file.Id, 0, null, now));
        db.Reports.Add(Report.Create(partner.Id, ReportTargetType.Memory, memory.Id, "reason", null, now));
        await db.SaveChangesAsync();

        // Stage an unsaved entity in ChangeTracker to simulate an active write-path transaction
        var unsavedProfile = UserProfile.Create(moderator.Id, "Mod", "AURA-MOD01", now);
        db.UserProfiles.Add(unsavedProfile);
        Assert.Equal(EntityState.Added, db.Entry(unsavedProfile).State);

        var clock = new FakeTimeProvider(now);
        var service = new FileStorageService(
            db,
            new InMemoryContentStore(),
            Options.Create(new FileStorageOptions()),
            clock,
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            logger: NullLogger<FileStorageService>.Instance);

        var ex = await Assert.ThrowsAsync<FileOperationException>(() =>
            service.ValidateFileOwnershipAndPurposeAsync(file.Id, FilePurpose.MemoryImage, moderator.Id));
        Assert.Equal(ErrorCodes.FileAttachInvalidProvenance, ex.ErrorCode);

        // Must NOT call SaveChangesAsync or ChangeTracker.Clear or write evidence audit!
        Assert.Equal(EntityState.Added, db.Entry(unsavedProfile).State);
        Assert.Empty(db.AuditLogs);

        // Contrast: GetContentAsync DOES record evidence audit
        db.ChangeTracker.Clear();
        var download = await ((IFileApplicationService)service).GetContentAsync(file.Id, moderator.Id);
        Assert.True(download.IsSuccess);
        Assert.Single(db.AuditLogs, a => a.Action == "Moderation.EvidenceFile.Viewed");
    }

    [Fact]
    public async Task ProfileService_And_MemoryService_DelegateToSharedFileStorageServiceValidation()
    {
        await using var db = CreateDb(nameof(ProfileService_And_MemoryService_DelegateToSharedFileStorageServiceValidation));
        var now = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var user = await SeedUserAsync(db, "prof");
        var partner = await SeedUserAsync(db, "part");
        var couple = Couple.Create(DateOnly.FromDateTime(now), now);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, user.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, partner.Id, CoupleMemberRole.Partner, now));
        db.UserProfiles.Add(UserProfile.Create(user.Id, "User", "AURA-PRF01", now));
        await db.SaveChangesAsync();

        var clock = new FakeTimeProvider(now);
        var spy = new RecordingFileStorageService
        {
            ExceptionToThrow = new FileOperationException(
                ApplicationResultStatus.NotFound,
                ErrorCodes.FileNotFound,
                "Missing file",
                "fileId")
        };

        var profileService = new ProfileService(
            db,
            new AuraIdGenerator(db, Options.Create(new AuthOptions())),
            Options.Create(new AuthOptions()),
            clock,
            fileStorageService: spy);

        var avatarId = Guid.NewGuid();
        var profResult = await profileService.UpdateProfileAsync(
            user.Id,
            new UpdateProfileRequest("User", null, null, avatarId, null),
            CancellationToken.None);

        Assert.False(profResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, profResult.Status);
        Assert.Equal(ErrorCodes.ProfileAvatarInvalidFile, profResult.Error?.Code);
        Assert.Contains((avatarId, FilePurpose.Avatar, user.Id), spy.ValidationCalls);

        var memoryService = new MemoryService(
            db,
            new CoupleAccessGuard(db),
            new TransactionLockHelper(db),
            new InMemoryContentStore(),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new PagingOptions(),
            Options.Create(new FileStorageOptions()),
            clock,
            fileStorageService: spy,
            logger: NullLogger<MemoryService>.Instance);

        var memFileId1 = Guid.NewGuid();
        var memFileId2 = Guid.NewGuid();
        var memResult = await memoryService.CreateAsync(
            user.Id,
            new CreateMemoryRequest("Trip", null, null, null, DateOnly.FromDateTime(now), "Visited", FileIds: [memFileId1, memFileId2]));

        Assert.False(memResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.NotFound, memResult.Status);
        Assert.Equal(ErrorCodes.FileNotFound, memResult.Error?.Code);
        Assert.Equal("fileIds", memResult.Error?.Field);
        Assert.Single(spy.BatchValidationCalls);
        Assert.Equal([memFileId1, memFileId2], spy.BatchValidationCalls[0].FileIds);
        Assert.Equal(FilePurpose.MemoryImage, spy.BatchValidationCalls[0].Purpose);
        Assert.Equal(user.Id, spy.BatchValidationCalls[0].OwnerUserId);
    }

    [Fact]
    public async Task FileStorageService_ValidateFilesOwnershipAndPurposeAsync_ValidatesBatchAndDetectsAllAttachmentTables()
    {
        await using var db = CreateDb(nameof(FileStorageService_ValidateFilesOwnershipAndPurposeAsync_ValidatesBatchAndDetectsAllAttachmentTables));
        var now = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var user = await SeedUserAsync(db, "batch");
        var partner = await SeedUserAsync(db, "batch_p");
        var couple = Couple.Create(DateOnly.FromDateTime(now), now);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, user.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, partner.Id, CoupleMemberRole.Partner, now));

        var validFiles = Enumerable.Range(0, 4).Select(i => UploadedFile.Create(
            Guid.NewGuid(),
            user.Id,
            $"img{i}.png",
            $"img{i}.png",
            "image/png",
            10,
            FileStorageProviders.Local,
            $"memory-images/2026/12/img{i}.png",
            (byte)FilePurpose.MemoryImage,
            $"h{i}",
            couple.Id,
            now)).ToList();

        var attachedToHeroSyncFile = UploadedFile.Create(
            Guid.NewGuid(),
            user.Id,
            "sync.png",
            "sync.png",
            "image/png",
            10,
            FileStorageProviders.Local,
            "memory-images/2026/12/sync.png",
            (byte)FilePurpose.MemoryImage,
            "hs",
            couple.Id,
            now);

        db.Files.AddRange(validFiles);
        db.Files.Add(attachedToHeroSyncFile);
        db.CoupleHeroSyncRequests.Add(CoupleHeroSyncRequest.Create(couple.Id, user.Id, partner.Id, attachedToHeroSyncFile.Id, now));
        await db.SaveChangesAsync();

        var clock = new FakeTimeProvider(now);
        var fileService = new FileStorageService(
            db,
            new InMemoryContentStore(),
            Options.Create(new FileStorageOptions()),
            clock,
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            logger: NullLogger<FileStorageService>.Instance);

        // Batch of 4 valid files succeeds in O(1) batch queries
        await fileService.ValidateFilesOwnershipAndPurposeAsync(
            validFiles.Select(f => f.Id).ToArray(),
            FilePurpose.MemoryImage,
            user.Id);

        // MemoryService (even when constructed without IFileStorageService) delegates through the shared batch path
        // and detects attachment in CoupleHeroSyncRequests (no mismatched fallback drift)
        var memoryService = new MemoryService(
            db,
            new CoupleAccessGuard(db),
            new TransactionLockHelper(db),
            new InMemoryContentStore(),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new PagingOptions(),
            Options.Create(new FileStorageOptions()),
            clock,
            logger: NullLogger<MemoryService>.Instance);

        var failResult = await memoryService.CreateAsync(
            user.Id,
            new CreateMemoryRequest(
                "Batch Fail",
                null,
                null,
                null,
                DateOnly.FromDateTime(now),
                "Visited",
                FileIds: [validFiles[0].Id, attachedToHeroSyncFile.Id]));

        Assert.False(failResult.IsSuccess);
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity, failResult.Status);
        Assert.Equal(ErrorCodes.FileAttachInvalidProvenance, failResult.Error?.Code);

        var okResult = await memoryService.CreateAsync(
            user.Id,
            new CreateMemoryRequest(
                "Batch OK",
                null,
                null,
                null,
                DateOnly.FromDateTime(now),
                "Visited",
                FileIds: validFiles.Select(f => f.Id).ToArray()));

        Assert.True(okResult.IsSuccess);
        Assert.Equal(4, okResult.Value!.Images.Count);
    }

    [Fact]
    public async Task FileStorageService_And_MemoryService_PropagateCancellation_AndMapConcurrencyToCommonConflict()
    {
        var clock = new FakeTimeProvider(new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc));

        // 1. Pre-cancelled token propagates OperationCanceledException instead of wrapping in 500
        await using (var dbCancel = CreateDb(nameof(FileStorageService_And_MemoryService_PropagateCancellation_AndMapConcurrencyToCommonConflict) + "_cancel"))
        {
            var user = await SeedUserAsync(dbCancel, "cxl");
            var couple = Couple.Create(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), clock.GetUtcNow().UtcDateTime);
            dbCancel.Couples.Add(couple);
            dbCancel.CoupleMembers.Add(CoupleMember.Create(couple.Id, user.Id, CoupleMemberRole.Owner, clock.GetUtcNow().UtcDateTime));
            await dbCancel.SaveChangesAsync();

            var fileSvc = new FileStorageService(
                dbCancel,
                new InMemoryContentStore(),
                Options.Create(new FileStorageOptions()),
                clock,
                new AuditWriter(dbCancel, clock),
                new DbExceptionMapper(),
                logger: NullLogger<FileStorageService>.Instance);

            using var cts = new CancellationTokenSource();
            await cts.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                ((IFileApplicationService)fileSvc).UploadAsync(
                    new MemoryStream(ValidPngBytes()),
                    "a.png",
                    "image/png",
                    "Avatar",
                    user.Id,
                    cts.Token));

            var memSvc = new MemoryService(
                dbCancel,
                new CoupleAccessGuard(dbCancel),
                new TransactionLockHelper(dbCancel),
                new InMemoryContentStore(),
                new AuditWriter(dbCancel, clock),
                new DbExceptionMapper(),
                new PagingOptions(),
                Options.Create(new FileStorageOptions()),
                clock,
                logger: NullLogger<MemoryService>.Instance);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                memSvc.CreateAsync(
                    user.Id,
                    new CreateMemoryRequest("Mem", null, null, null, new DateOnly(2026, 12, 1), "Visited"),
                    cts.Token));
        }

        // 2. DbUpdateConcurrencyException maps to COMMON_CONFLICT (NOT PIGGY_GOAL_CONCURRENCY_CONFLICT)
        var dbName = nameof(FileStorageService_And_MemoryService_PropagateCancellation_AndMapConcurrencyToCommonConflict) + "_conc";
        Guid seededUserId;
        await using (var setupDb = CreateDb(dbName))
        {
            var user = await SeedUserAsync(setupDb, "conc");
            var couple = Couple.Create(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), clock.GetUtcNow().UtcDateTime);
            setupDb.Couples.Add(couple);
            setupDb.CoupleMembers.Add(CoupleMember.Create(couple.Id, user.Id, CoupleMemberRole.Owner, clock.GetUtcNow().UtcDateTime));
            await setupDb.SaveChangesAsync();
            seededUserId = user.Id;
        }

        await using (var failingDb = CreateDb(dbName, new ConcurrencyThrowingInterceptor()))
        {
            var fileSvc = new FileStorageService(
                failingDb,
                new InMemoryContentStore(),
                Options.Create(new FileStorageOptions()),
                clock,
                new AuditWriter(failingDb, clock),
                new DbExceptionMapper(),
                logger: NullLogger<FileStorageService>.Instance);

            var fileRes = await ((IFileApplicationService)fileSvc).UploadAsync(
                new MemoryStream(ValidPngBytes()),
                "a.png",
                "image/png",
                "Avatar",
                seededUserId);
            Assert.False(fileRes.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Conflict, fileRes.Status);
            Assert.Equal(ErrorCodes.FileConcurrencyConflict, fileRes.Error?.Code);

            var memSvc = new MemoryService(
                failingDb,
                new CoupleAccessGuard(failingDb),
                new TransactionLockHelper(failingDb),
                new InMemoryContentStore(),
                new AuditWriter(failingDb, clock),
                new DbExceptionMapper(),
                new PagingOptions(),
                Options.Create(new FileStorageOptions()),
                clock,
                logger: NullLogger<MemoryService>.Instance);

            var memRes = await memSvc.CreateAsync(
                seededUserId,
                new CreateMemoryRequest("Mem", null, null, null, new DateOnly(2026, 12, 1), "Visited"));
            Assert.False(memRes.IsSuccess);
            Assert.Equal(ApplicationResultStatus.Conflict, memRes.Status);
            Assert.Equal(ErrorCodes.MemoryConcurrencyConflict, memRes.Error?.Code);
        }
    }

    [Fact]
    public void Controllers_HaveExpectedRbacAndRateLimitingAttributes()
    {
        var dashAuth = typeof(DashboardController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(dashAuth);
        Assert.Equal(AuthPolicies.CanUseUserApp, dashAuth!.Policy);

        var sendMethod = typeof(CoupleInvitationsController).GetMethod(nameof(CoupleInvitationsController.Send));
        Assert.NotNull(sendMethod);
        var rateLimitAttr = sendMethod!.GetCustomAttribute<EnableRateLimitingAttribute>();
        Assert.NotNull(rateLimitAttr);
        Assert.Equal(RateLimitingPolicies.CoupleInvitations, rateLimitAttr!.PolicyName);

        var defaultRateLimitOpts = new RateLimitingOptions();
        Assert.Equal(10, defaultRateLimitOpts.CoupleInvitations.PermitLimit);
        Assert.Equal(3600, defaultRateLimitOpts.CoupleInvitations.WindowSeconds);
    }

    [Theory]
    [InlineData("Avatar", AuthPolicies.CanManageOwnProfile, AuthPolicies.CanManageOwnMemories)]
    [InlineData("MemoryImage", AuthPolicies.CanManageOwnMemories, AuthPolicies.CanManageOwnProfile)]
    [InlineData("DatePlanCover", AuthPolicies.CanManageOwnDatePlans, AuthPolicies.CanManageOwnMemories)]
    [InlineData("CoupleHeroBackground", AuthPolicies.CanManageOwnCouple, AuthPolicies.CanManageOwnDatePlans)]
    [InlineData("SupportAttachment", AuthPolicies.CanCreateSupportTicket, AuthPolicies.CanManageOwnCouple)]
    [InlineData("SupportAttachment", AuthPolicies.CanManageSupportTickets, AuthPolicies.CanManageOwnCouple)]
    public async Task FilesController_Upload_EnforcesPurposeSpecificPermission(
        string purpose,
        string allowedPermission,
        string deniedPermission)
    {
        var userId = Guid.NewGuid();
        var fileStub = new StubFileApplicationService();

        var formFile = new FormFile(new MemoryStream(ValidPngBytes()), 0, ValidPngBytes().Length, "file", "test.png")
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/png"
        };

        // Denied when caller only has an unrelated permission
        var deniedCtrl = new FilesController(new StubCurrentUserService(userId, deniedPermission), fileStub)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var deniedResult = await deniedCtrl.Upload(
            new FilesController.UploadFileRequest { File = formFile, Purpose = purpose },
            CancellationToken.None);
        var forbiddenObj = Assert.IsType<ObjectResult>(deniedResult.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbiddenObj.StatusCode);
        var deniedPayload = Assert.IsType<ApiResponse<UploadedFileDto>>(forbiddenObj.Value);
        Assert.Equal(ErrorCodes.AuthPermissionRequired, deniedPayload.Errors.Single().Code);
        Assert.Equal(0, fileStub.UploadCalls);

        // Allowed when caller has the purpose-matching permission
        var allowedCtrl = new FilesController(new StubCurrentUserService(userId, allowedPermission), fileStub)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var allowedResult = await allowedCtrl.Upload(
            new FilesController.UploadFileRequest { File = formFile, Purpose = purpose },
            CancellationToken.None);
        var createdObj = Assert.IsType<ObjectResult>(allowedResult.Result);
        Assert.Equal(StatusCodes.Status201Created, createdObj.StatusCode);
        Assert.Equal(1, fileStub.UploadCalls);
    }
}
