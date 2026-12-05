using System.Text;
using DatingWeb.Api.Controllers;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Application.Memories;
using DatingWeb.Application.Profile;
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
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace DatingWeb.UnitTests;

public class MemoryAndFileUnitTests
{
    private static byte[] ValidJpegBytes() => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];
    private static byte[] ValidPngBytes() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00];
    private static byte[] ValidWebpBytes() => [0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50];

    private static DatingWebDbContext CreateInMemoryDbContext(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(dbName ?? Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new DatingWebDbContext(options);
    }

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "DatingWeb.UnitTests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FailingContentStore : IFileContentStore
    {
        public string ProviderName => FileStorageProviders.Local;
        public bool ThrowOnSave { get; set; }
        public int DeleteCalls { get; private set; }
        public string? LastSavedKey { get; private set; }

        public Task SaveAsync(Stream content, string relativeStorageKey, long expectedSizeBytes, CancellationToken cancellationToken = default)
        {
            if (ThrowOnSave)
            {
                throw new IOException("Simulated disk write failure.");
            }
            LastSavedKey = relativeStorageKey;
            return Task.CompletedTask;
        }

        public Task<Stream?> OpenReadAsync(string relativeStorageKey, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream?>(new MemoryStream(ValidJpegBytes()));

        public Task<bool> ExistsAsync(string relativeStorageKey, CancellationToken cancellationToken = default)
            => Task.FromResult(true);

        public Task DeleteIfExistsAsync(string relativeStorageKey, CancellationToken cancellationToken = default)
        {
            DeleteCalls++;
            return Task.CompletedTask;
        }
    }

    private sealed class FailingSaveChangesInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("Simulated DB commit failure.");
        }
    }

    private sealed class ThrowingReadStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("Simulated stream read fault.");
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => throw new IOException("Simulated stream read fault.");
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw new IOException("Simulated stream read fault.");
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void LocalFileContentStore_InsideWebRoot_ThrowsInvalidOperationException()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"webroot_guard_{Guid.NewGuid():N}");
        var hostEnv = new FakeHostEnvironment { ContentRootPath = contentRoot };
        var options = Options.Create(new FileStorageOptions { LocalRootPath = "wwwroot/uploads" });

        Assert.Throws<InvalidOperationException>(() => new LocalFileContentStore(options, hostEnv));
    }

    [Fact]
    public async Task LocalFileContentStore_SaveFailure_CleansStagingAndTarget()
    {
        var root = Path.Combine(Path.GetTempPath(), $"store_test_{Guid.NewGuid():N}");
        var hostEnv = new FakeHostEnvironment { ContentRootPath = root };
        var options = Options.Create(new FileStorageOptions { LocalRootPath = Path.Combine(root, "storage") });
        var store = new LocalFileContentStore(options, hostEnv);

        try
        {
            await Assert.ThrowsAsync<IOException>(() =>
                store.SaveAsync(new ThrowingReadStream(), "avatars/2026/11/fail.jpg", 10));

            var stagingDir = Path.Combine(root, "storage", "_staging");
            if (Directory.Exists(stagingDir))
            {
                Assert.Empty(Directory.GetFiles(stagingDir));
            }
            Assert.False(await store.ExistsAsync("avatars/2026/11/fail.jpg"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task LocalFileContentStore_RejectsPathTraversalKeys()
    {
        var root = Path.Combine(Path.GetTempPath(), $"store_traversal_{Guid.NewGuid():N}");
        var options = Options.Create(new FileStorageOptions { LocalRootPath = root });
        var store = new LocalFileContentStore(options, new FakeHostEnvironment());

        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                store.SaveAsync(new MemoryStream(ValidJpegBytes()), "../escape.jpg", ValidJpegBytes().Length));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                store.OpenReadAsync("..\\..\\secret.txt"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("SupportAttachment", "VALIDATION_INVALID_FORMAT")]
    [InlineData("1", "VALIDATION_INVALID_FORMAT")]
    [InlineData("", "VALIDATION_REQUIRED")]
    [InlineData(null, "VALIDATION_REQUIRED")]
    public async Task FileUpload_InvalidOrPhase3Purpose_Rejected(string? purpose, string expectedErrorCode)
    {
        using var db = TestDbContextFactory.Create(nameof(FileUpload_InvalidOrPhase3Purpose_Rejected) + purpose);
        var user = await SeedActiveUserAsync(db);
        var service = CreateFileStorageService(db, new FailingContentStore());

        using var ms = new MemoryStream(ValidJpegBytes());
        var result = await service.UploadAsync(ms, "photo.jpg", "image/jpeg", purpose, user.Id);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, result.Status);
        Assert.Equal(expectedErrorCode, result.Error?.Code);
    }

    [Theory]
    [InlineData("../../evil.jpg", "image/jpeg", "FILE_INVALID_FORMAT")]
    [InlineData("dir/evil.jpg", "image/jpeg", "FILE_INVALID_FORMAT")]
    [InlineData("C:\\evil.jpg", "image/jpeg", "FILE_INVALID_FORMAT")]
    [InlineData("evil\0.jpg", "image/jpeg", "FILE_INVALID_FORMAT")]
    [InlineData("shell.php.jpg", "image/jpeg", "FILE_EXTENSION_NOT_ALLOWED")]
    [InlineData("fake.png.jpg", "image/jpeg", "FILE_EXTENSION_NOT_ALLOWED")]
    [InlineData("avatar.jpg.exe", "image/jpeg", "FILE_EXTENSION_NOT_ALLOWED")]
    [InlineData("avatar.gif", "image/gif", "FILE_EXTENSION_NOT_ALLOWED")]
    [InlineData("noextension", "image/jpeg", "FILE_EXTENSION_NOT_ALLOWED")]
    [InlineData(".jpg", "image/jpeg", "FILE_EXTENSION_NOT_ALLOWED")]
    [InlineData("photo.jpg", "text/plain", "FILE_MIME_NOT_ALLOWED")]
    [InlineData("photo.png", "image/jpeg", "FILE_MIME_NOT_ALLOWED")]
    public async Task FileUpload_MaliciousFileNameExtensionOrMime_Rejected(
        string fileName,
        string contentType,
        string expectedErrorCode)
    {
        using var db = TestDbContextFactory.Create(Guid.NewGuid().ToString("N"));
        var user = await SeedActiveUserAsync(db);
        var service = CreateFileStorageService(db, new FailingContentStore());

        using var ms = new MemoryStream(ValidJpegBytes());
        var result = await service.UploadAsync(ms, fileName, contentType, "MemoryImage", user.Id);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.ValidationError, result.Status);
        Assert.Equal(expectedErrorCode, result.Error?.Code);
        Assert.Empty(db.Files);
    }

    [Fact]
    public async Task FileUpload_SpoofedSignature_Rejected()
    {
        using var db = TestDbContextFactory.Create(nameof(FileUpload_SpoofedSignature_Rejected));
        var user = await SeedActiveUserAsync(db);
        var service = CreateFileStorageService(db, new FailingContentStore());

        // PNG bytes disguised as .jpg / image/jpeg
        using var pngAsJpg = new MemoryStream(ValidPngBytes());
        var mismatch = await service.UploadAsync(pngAsJpg, "fake.jpg", "image/jpeg", "MemoryImage", user.Id);
        Assert.False(mismatch.IsSuccess);
        Assert.Equal(ErrorCodes.FileMimeNotAllowed, mismatch.Error?.Code);

        // HTML/script disguised as .png / image/png
        using var htmlBytes = new MemoryStream(Encoding.UTF8.GetBytes("<script>alert(1)</script>"));
        var scriptResult = await service.UploadAsync(htmlBytes, "xss.png", "image/png", "Avatar", user.Id);
        Assert.False(scriptResult.IsSuccess);
        Assert.Equal(ErrorCodes.FileMimeNotAllowed, scriptResult.Error?.Code);
        Assert.Empty(db.Files);
    }

    [Fact]
    public async Task FileUpload_SizeLimitsPerPurpose_EnforcedFromOptions()
    {
        using var db = TestDbContextFactory.Create(nameof(FileUpload_SizeLimitsPerPurpose_EnforcedFromOptions));
        var user = await SeedActiveUserAsync(db);
        var opts = Options.Create(new FileStorageOptions
        {
            MaxAvatarBytes = 20,
            MaxMemoryImageBytes = 40,
            MaxDatePlanCoverBytes = 40
        });
        var service = CreateFileStorageService(db, new FailingContentStore(), opts);

        var oversizedAvatar = new byte[21];
        Array.Copy(ValidPngBytes(), oversizedAvatar, ValidPngBytes().Length);
        using var avatarStream = new MemoryStream(oversizedAvatar);
        var avatarFail = await service.UploadAsync(avatarStream, "av.png", "image/png", "Avatar", user.Id);
        Assert.False(avatarFail.IsSuccess);
        Assert.Equal(ErrorCodes.FileTooLarge, avatarFail.Error?.Code);

        // Same 21-byte file succeeds for MemoryImage (limit 40)
        using var memStream = new MemoryStream(oversizedAvatar);
        var memSuccess = await service.UploadAsync(memStream, "mem.png", "image/png", "MemoryImage", user.Id);
        Assert.True(memSuccess.IsSuccess);
    }

    [Fact]
    public async Task FileUpload_StorageFailure_ReturnsFileStorageFailed_AndDoesNotPersistDbRow()
    {
        using var db = TestDbContextFactory.Create(nameof(FileUpload_StorageFailure_ReturnsFileStorageFailed_AndDoesNotPersistDbRow));
        var user = await SeedActiveUserAsync(db);
        var store = new FailingContentStore { ThrowOnSave = true };
        var service = CreateFileStorageService(db, store);

        using var ms = new MemoryStream(ValidWebpBytes());
        var result = await service.UploadAsync(ms, "cover.webp", "image/webp", "DatePlanCover", user.Id);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.InternalServerError, result.Status);
        Assert.Equal(ErrorCodes.FileStorageFailed, result.Error?.Code);
        Assert.Empty(db.Files);
    }

    [Fact]
    public async Task FileUpload_DbFailureAfterFileWrite_CleansUpStoredFile()
    {
        var root = Path.Combine(Path.GetTempPath(), $"db_rollback_store_{Guid.NewGuid():N}");
        var options = Options.Create(new FileStorageOptions { LocalRootPath = root });
        var store = new LocalFileContentStore(options, new FakeHostEnvironment());

        var dbOptions = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(nameof(FileUpload_DbFailureAfterFileWrite_CleansUpStoredFile))
            .Options;

        await using var setupDb = new DatingWebDbContext(dbOptions);
        var user = await SeedActiveUserAsync(setupDb);

        var failingOptions = new DbContextOptionsBuilder<DatingWebDbContext>()
            .UseInMemoryDatabase(nameof(FileUpload_DbFailureAfterFileWrite_CleansUpStoredFile))
            .AddInterceptors(new FailingSaveChangesInterceptor())
            .Options;

        await using var failingDb = new DatingWebDbContext(failingOptions);
        var service = CreateFileStorageService(failingDb, store, options);

        try
        {
            using var ms = new MemoryStream(ValidJpegBytes());
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                ((IFileStorageService)service).UploadAsync(ms, "pic.jpg", "image/jpeg", FilePurpose.MemoryImage, user.Id));

            Assert.Contains("Simulated DB commit failure", ex.Message);

            // Physical file must have been deleted on DB failure
            var remainingFiles = Directory.Exists(root)
                ? Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                : Array.Empty<string>();
            Assert.Empty(remainingFiles);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ValidateFileOwnershipAndPurpose_EnforcesOwnerPurposeAndCoupleProvenance()
    {
        using var db = TestDbContextFactory.Create(nameof(ValidateFileOwnershipAndPurpose_EnforcesOwnerPurposeAndCoupleProvenance));
        var userA = await SeedActiveUserAsync(db, "a");
        var userB = await SeedActiveUserAsync(db, "b");
        var oldCouple = Couple.Create(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)), DateTime.UtcNow.AddDays(-10));
        var newCouple = Couple.Create(DateOnly.FromDateTime(DateTime.UtcNow), DateTime.UtcNow);
        oldCouple.Disconnect(DateTime.UtcNow.AddDays(-2));
        db.Couples.AddRange(oldCouple, newCouple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(newCouple.Id, userA.Id, CoupleMemberRole.Owner, DateTime.UtcNow),
            CoupleMember.Create(newCouple.Id, userB.Id, CoupleMemberRole.Partner, DateTime.UtcNow));

        var fileFromOldCouple = UploadedFile.Create(
            Guid.NewGuid(), userA.Id, "old.jpg", "old.jpg", "image/jpeg", 10,
            FileStorageProviders.Local, "memory-images/2026/11/old.jpg", (byte)FilePurpose.MemoryImage,
            "abc", oldCouple.Id, DateTime.UtcNow.AddDays(-5));
        var avatarFile = UploadedFile.Create(
            Guid.NewGuid(), userA.Id, "av.png", "av.png", "image/png", 10,
            FileStorageProviders.Local, "avatars/2026/11/av.png", (byte)FilePurpose.Avatar,
            "def", null, DateTime.UtcNow);
        var validCover = UploadedFile.Create(
            Guid.NewGuid(), userA.Id, "cover.webp", "cover.webp", "image/webp", 10,
            FileStorageProviders.Local, "date-plan-covers/2026/11/cover.webp", (byte)FilePurpose.DatePlanCover,
            "ghi", newCouple.Id, DateTime.UtcNow);

        db.Files.AddRange(fileFromOldCouple, avatarFile, validCover);
        await db.SaveChangesAsync();

        var service = CreateFileStorageService(db, new FailingContentStore());

        // Valid cover passes
        await service.ValidateFileOwnershipAndPurposeAsync(validCover.Id, FilePurpose.DatePlanCover, userA.Id);

        // Partner B cannot attach A's cover file
        var notOwnerEx = await Assert.ThrowsAsync<FileOperationException>(() =>
            service.ValidateFileOwnershipAndPurposeAsync(validCover.Id, FilePurpose.DatePlanCover, userB.Id));
        Assert.Equal(ErrorCodes.FileNotFound, notOwnerEx.ErrorCode);

        // Avatar purpose cannot be attached as DatePlanCover
        var wrongPurposeEx = await Assert.ThrowsAsync<FileOperationException>(() =>
            service.ValidateFileOwnershipAndPurposeAsync(avatarFile.Id, FilePurpose.DatePlanCover, userA.Id));
        Assert.Equal(ErrorCodes.FileAttachInvalidProvenance, wrongPurposeEx.ErrorCode);

        // File from old couple cannot be attached in new couple
        var oldCoupleEx = await Assert.ThrowsAsync<FileOperationException>(() =>
            service.ValidateFileOwnershipAndPurposeAsync(fileFromOldCouple.Id, FilePurpose.MemoryImage, userA.Id));
        Assert.Equal(ErrorCodes.FileAttachInvalidProvenance, oldCoupleEx.ErrorCode);
    }

    [Fact]
    public async Task ProfileService_AvatarAttachment_EnforcesOwnershipAndPurpose_AndAllowsSingleUser()
    {
        using var db = TestDbContextFactory.Create(nameof(ProfileService_AvatarAttachment_EnforcesOwnershipAndPurpose_AndAllowsSingleUser));
        var singleUser = await SeedActiveUserAsync(db, "single");
        var otherUser = await SeedActiveUserAsync(db, "other");
        db.UserProfiles.Add(UserProfile.Create(singleUser.Id, "Single", "AURA111", DateTime.UtcNow));

        var ownAvatar = UploadedFile.Create(
            Guid.NewGuid(), singleUser.Id, "av.png", "av.png", "image/png", 10,
            FileStorageProviders.Local, "avatars/2026/11/av.png", (byte)FilePurpose.Avatar, "h1", null, DateTime.UtcNow);
        var ownMemImg = UploadedFile.Create(
            Guid.NewGuid(), singleUser.Id, "mem.jpg", "mem.jpg", "image/jpeg", 10,
            FileStorageProviders.Local, "memory-images/2026/11/mem.jpg", (byte)FilePurpose.MemoryImage, "h2", null, DateTime.UtcNow);
        var otherAvatar = UploadedFile.Create(
            Guid.NewGuid(), otherUser.Id, "o.png", "o.png", "image/png", 10,
            FileStorageProviders.Local, "avatars/2026/11/o.png", (byte)FilePurpose.Avatar, "h3", null, DateTime.UtcNow);
        db.Files.AddRange(ownAvatar, ownMemImg, otherAvatar);
        await db.SaveChangesAsync();

        var profileService = new ProfileService(
            db,
            new AuraIdGenerator(db, Options.Create(new AuthOptions())),
            Options.Create(new AuthOptions()));

        // Reject other user's avatar
        var failOther = await profileService.UpdateProfileAsync(
            singleUser.Id, new UpdateProfileRequest("Single", null, null, otherAvatar.Id, null), CancellationToken.None);
        Assert.False(failOther.IsSuccess);
        Assert.Equal(ErrorCodes.ProfileAvatarInvalidFile, failOther.Error?.Code);

        // Reject MemoryImage as avatar
        var failPurpose = await profileService.UpdateProfileAsync(
            singleUser.Id, new UpdateProfileRequest("Single", null, null, ownMemImg.Id, null), CancellationToken.None);
        Assert.False(failPurpose.IsSuccess);
        Assert.Equal(ErrorCodes.ProfileAvatarInvalidFile, failPurpose.Error?.Code);

        // Single user without couple succeeds with own Avatar
        var success = await profileService.UpdateProfileAsync(
            singleUser.Id, new UpdateProfileRequest("Single", null, null, ownAvatar.Id, null), CancellationToken.None);
        Assert.True(success.IsSuccess);
        Assert.Equal($"/api/files/{ownAvatar.Id}/content", success.Value?.AvatarUrl);
    }

    [Fact]
    public async Task MemoryService_ValidatesNoteCoordinatesPublicSharingAndImageLimit()
    {
        using var db = CreateInMemoryDbContext();
        var (userA, _, couple) = await SeedCoupleAsync(db);
        var service = CreateMemoryService(db);

        // Unpaired latitude/longitude -> 422 MEMORY_COORDINATE_INVALID
        var unpaired = await service.CreateAsync(userA.Id, new CreateMemoryRequest(
            "Trip", null, 10.5m, null, new DateOnly(2026, 11, 20), "Visited", "note"));
        Assert.False(unpaired.IsSuccess);
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity, unpaired.Status);
        Assert.Equal(ErrorCodes.MemoryCoordinateInvalid, unpaired.Error?.Code);

        // Out of range latitude -> 422 MEMORY_COORDINATE_INVALID
        var outOfRange = await service.CreateAsync(userA.Id, new CreateMemoryRequest(
            "Trip", null, 91m, 106m, new DateOnly(2026, 11, 20), "Visited", "note"));
        Assert.False(outOfRange.IsSuccess);
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity, outOfRange.Status);
        Assert.Equal(ErrorCodes.MemoryCoordinateInvalid, outOfRange.Error?.Code);

        // Public visibility rejected -> 422 MEMORY_PUBLIC_SHARING_NOT_ALLOWED
        var publicRes = await service.CreateAsync(userA.Id, new CreateMemoryRequest(
            "Trip", null, null, null, new DateOnly(2026, 11, 20), "Visited", "note", null, "Public"));
        Assert.False(publicRes.IsSuccess);
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity, publicRes.Status);
        Assert.Equal(ErrorCodes.MemoryPublicSharingNotAllowed, publicRes.Error?.Code);

        // Exceeds 10 images -> 422 MEMORY_FILE_LIMIT_EXCEEDED
        var elevenIds = Enumerable.Range(0, 11).Select(_ => Guid.NewGuid()).ToArray();
        var tooMany = await service.CreateAsync(userA.Id, new CreateMemoryRequest(
            "Trip", null, null, null, new DateOnly(2026, 11, 20), "Visited", "note", null, "CoupleOnly", elevenIds));
        Assert.False(tooMany.IsSuccess);
        Assert.Equal(ApplicationResultStatus.UnprocessableEntity, tooMany.Status);
        Assert.Equal(ErrorCodes.MemoryFileLimitExceeded, tooMany.Error?.Code);

        // Note maps to Description, optional LocationName=null and coordinates=null accepted
        var valid = await service.CreateAsync(userA.Id, new CreateMemoryRequest(
            "Da Lat", null, null, null, new DateOnly(2026, 11, 20), "Wishlist", "Dream note"));
        Assert.True(valid.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Created, valid.Status);
        Assert.Equal("Dream note", valid.Value?.Note);
        var entity = await db.Memories.SingleAsync(m => m.CoupleId == couple.Id);
        Assert.Equal("Dream note", entity.Description);
        Assert.Null(entity.LocationName);
    }

    private sealed class StubCurrentUserService(Guid userId) : ICurrentUserService
    {
        public bool IsAuthenticated => true;
        public Guid? UserId => userId;
        public string? Email => "test@example.com";
        public string? UserName => "test";
        public IReadOnlyCollection<string> Roles => [AuthRoles.User];
        public IReadOnlyCollection<string> Permissions => [AuthPolicies.CanManageOwnMemories];
    }

    private sealed class FixedBodyDetectionFeature(bool canHaveBody) : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => canHaveBody;
    }

    private sealed class NonSeekableBodyStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }

    private sealed class RecordingMemoryService : IMemoryService
    {
        public int ToggleCalls { get; private set; }
        public FavoriteMemoryRequest? LastFavoriteRequest { get; private set; }
        public bool PersistedIsFavorite { get; private set; }

        public Task<ApplicationResult<PagedResult<MemorySummaryResponse>>> ListAsync(Guid userId, MemoryQuery query, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ApplicationResult<MemoryDetailResponse>> GetByIdAsync(Guid userId, Guid memoryId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ApplicationResult<MemoryDetailResponse>> CreateAsync(Guid userId, CreateMemoryRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ApplicationResult<MemoryDetailResponse>> UpdateAsync(Guid userId, Guid memoryId, UpdateMemoryRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ApplicationResult<bool>> DeleteAsync(Guid userId, Guid memoryId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ApplicationResult<MemoryDetailResponse>> ToggleFavoriteAsync(Guid userId, Guid memoryId, FavoriteMemoryRequest? request, CancellationToken cancellationToken = default)
        {
            ToggleCalls++;
            LastFavoriteRequest = request;
            PersistedIsFavorite = request?.IsFavorite ?? !PersistedIsFavorite;

            return Task.FromResult(ApplicationResult<MemoryDetailResponse>.Success(new MemoryDetailResponse(
                memoryId,
                Guid.NewGuid(),
                "Memory",
                null,
                null,
                null,
                new DateOnly(2026, 11, 20),
                "Visited",
                null,
                PersistedIsFavorite,
                "CoupleOnly",
                "Active",
                userId,
                null,
                DateTime.UtcNow,
                null,
                [])));
        }
    }

    [Fact]
    public async Task MemoriesController_ToggleFavorite_UsesBodyDetectionFeatureForUnknownLengthBody()
    {
        var userId = Guid.NewGuid();
        var memoryId = Guid.NewGuid();
        var stubService = new RecordingMemoryService();

        HttpContext BuildHttpContext(bool? canHaveBody, string? body, string? contentType = "application/json", long? contentLength = null)
        {
            var ctx = new DefaultHttpContext();
            if (canHaveBody.HasValue)
            {
                ctx.Features.Set<IHttpRequestBodyDetectionFeature>(new FixedBodyDetectionFeature(canHaveBody.Value));
            }
            ctx.Request.Protocol = "HTTP/2";
            ctx.Request.ContentLength = contentLength;
            if (contentType is not null)
            {
                ctx.Request.ContentType = contentType;
            }
            if (body is not null)
            {
                ctx.Request.Body = new NonSeekableBodyStream(Encoding.UTF8.GetBytes(body));
            }
            return ctx;
        }

        // CanHaveBody=true, ContentLength=null, no Transfer-Encoding, body={"isFavorite":false} while false -> stays false
        var controller = new MemoriesController(new StubCurrentUserService(userId), stubService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = BuildHttpContext(true, "{\"isFavorite\":false}")
            }
        };
        var resFalse = await controller.ToggleFavorite(memoryId, CancellationToken.None);
        var okFalse = Assert.IsType<OkObjectResult>(resFalse.Result);
        var apiFalse = Assert.IsType<ApiResponse<MemoryDetailResponse>>(okFalse.Value);
        Assert.False(apiFalse.Data!.IsFavorite);
        Assert.False(stubService.PersistedIsFavorite);
        Assert.Equal(false, stubService.LastFavoriteRequest?.IsFavorite);

        // Invalid JSON with CanHaveBody=true, ContentLength=null -> 400 and service not called
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = BuildHttpContext(true, "{invalid-json")
        };
        var resInvalid = await controller.ToggleFavorite(memoryId, CancellationToken.None);
        var badInvalid = Assert.IsType<ObjectResult>(resInvalid.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badInvalid.StatusCode);
        Assert.Equal(1, stubService.ToggleCalls);
        Assert.False(stubService.PersistedIsFavorite);

        // CanHaveBody=false (no body) -> toggles false -> true
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = BuildHttpContext(false, null, contentType: null)
        };
        var resToggle = await controller.ToggleFavorite(memoryId, CancellationToken.None);
        var okToggle = Assert.IsType<OkObjectResult>(resToggle.Result);
        var apiToggle = Assert.IsType<ApiResponse<MemoryDetailResponse>>(okToggle.Value);
        Assert.True(apiToggle.Data!.IsFavorite);
        Assert.True(stubService.PersistedIsFavorite);
        Assert.Null(stubService.LastFavoriteRequest);

        // CanHaveBody=true + explicit true while already true -> stays true
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = BuildHttpContext(true, "{\"isFavorite\":true}")
        };
        var resTrue = await controller.ToggleFavorite(memoryId, CancellationToken.None);
        var okTrue = Assert.IsType<OkObjectResult>(resTrue.Result);
        Assert.True(Assert.IsType<ApiResponse<MemoryDetailResponse>>(okTrue.Value).Data!.IsFavorite);
        Assert.True(stubService.PersistedIsFavorite);
    }

    private static FileStorageService CreateFileStorageService(
        DatingWebDbContext db,
        IFileContentStore store,
        IOptions<FileStorageOptions>? options = null)
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero));
        return new FileStorageService(
            db,
            store,
            options ?? Options.Create(new FileStorageOptions()),
            clock,
            new AuditWriter(db, clock),
            new DbExceptionMapper());
    }

    private static MemoryService CreateMemoryService(DatingWebDbContext db)
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero));
        return new MemoryService(
            db,
            new CoupleAccessGuard(db),
            new TransactionLockHelper(db),
            new FailingContentStore(),
            new AuditWriter(db, clock),
            new DbExceptionMapper(),
            new PagingOptions(),
            Options.Create(new FileStorageOptions()),
            clock);
    }

    private static async Task<User> SeedActiveUserAsync(DatingWebDbContext db, string prefix = "u")
    {
        var id = Guid.NewGuid().ToString("N")[..6];
        var email = $"{prefix}_{id}@example.com";
        var user = User.Create(email, email.ToUpperInvariant(), $"{prefix}_{id}", $"{prefix}_{id}".ToUpperInvariant(), "pwd", DateTime.UtcNow);
        user.ConfirmEmail(DateTime.UtcNow);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private static async Task<(User UserA, User UserB, Couple Couple)> SeedCoupleAsync(DatingWebDbContext db)
    {
        var a = await SeedActiveUserAsync(db, "a");
        var b = await SeedActiveUserAsync(db, "b");
        var now = DateTime.UtcNow;
        var couple = Couple.Create(DateOnly.FromDateTime(now), now);
        db.Couples.Add(couple);
        db.CoupleMembers.AddRange(
            CoupleMember.Create(couple.Id, a.Id, CoupleMemberRole.Owner, now),
            CoupleMember.Create(couple.Id, b.Id, CoupleMemberRole.Partner, now));
        db.CoupleSettings.Add(CoupleSetting.Create(couple.Id));
        await db.SaveChangesAsync();
        return (a, b, couple);
    }

    [Fact]
    public async Task CoupleHeroBackground_UploadAndReadIsolation_AllowsAuthorizedAndDeniesDeclinedOrOutsider()
    {
        using var db = TestDbContextFactory.Create(nameof(CoupleHeroBackground_UploadAndReadIsolation_AllowsAuthorizedAndDeniesDeclinedOrOutsider));
        var (userA, userB, couple) = await SeedCoupleAsync(db);
        var outsider = await SeedActiveUserAsync(db, "out");
        var service = CreateFileStorageService(db, new FailingContentStore());

        using var ms = new MemoryStream(ValidPngBytes());
        var uploadResult = await service.UploadAsync(ms, "hero.png", "image/png", "CoupleHeroBackground", userA.Id);
        Assert.True(uploadResult.IsSuccess);
        var fileId = uploadResult.Value!.Id;

        var uploadedFile = await db.Files.SingleAsync(f => f.Id == fileId);
        Assert.StartsWith("couple-hero-backgrounds/", uploadedFile.StoragePath);

        // Before attaching to couple: uploader can read, outsider and unconnected partner cannot yet read.
        Assert.True((await service.GetContentAsync(fileId, userA.Id)).IsSuccess);
        Assert.False((await service.GetContentAsync(fileId, userB.Id)).IsSuccess);
        Assert.False((await service.GetContentAsync(fileId, outsider.Id)).IsSuccess);

        // While sync request is Pending targeting UserB: UserB can preview, outsider still cannot.
        var syncReq = CoupleHeroSyncRequest.Create(couple.Id, userA.Id, userB.Id, fileId, DateTime.UtcNow);
        db.CoupleHeroSyncRequests.Add(syncReq);
        var memberA = await db.CoupleMembers.SingleAsync(m => m.CoupleId == couple.Id && m.UserId == userA.Id);
        memberA.SetHeroBackgroundFile(fileId);
        await db.SaveChangesAsync();

        Assert.True((await service.GetContentAsync(fileId, userB.Id)).IsSuccess);
        Assert.False((await service.GetContentAsync(fileId, outsider.Id)).IsSuccess);

        // After UserB declines: UserB can no longer read UserA's private hero file; UserA retains access.
        syncReq.Decline(DateTime.UtcNow);
        await db.SaveChangesAsync();

        Assert.False((await service.GetContentAsync(fileId, userB.Id)).IsSuccess);
        Assert.True((await service.GetContentAsync(fileId, userA.Id)).IsSuccess);

        // If UserB later accepts (i.e. partner's HeroBackgroundFileId is set): UserB can read again.
        var memberB = await db.CoupleMembers.SingleAsync(m => m.CoupleId == couple.Id && m.UserId == userB.Id);
        memberB.SetHeroBackgroundFile(fileId);
        await db.SaveChangesAsync();

        Assert.True((await service.GetContentAsync(fileId, userB.Id)).IsSuccess);

        // Even if a Pending sync row remains, once the couple becomes Disconnected, UserB loses preview read access.
        memberB.SetHeroBackgroundFile(null);
        var pendingAfter = CoupleHeroSyncRequest.Create(couple.Id, userA.Id, userB.Id, fileId, DateTime.UtcNow);
        db.CoupleHeroSyncRequests.Add(pendingAfter);
        couple.Disconnect(DateTime.UtcNow);
        await db.SaveChangesAsync();

        Assert.False((await service.GetContentAsync(fileId, userB.Id)).IsSuccess);
    }
}
