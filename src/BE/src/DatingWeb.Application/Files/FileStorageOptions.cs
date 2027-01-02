namespace DatingWeb.Application.Files;

public sealed class FileStorageOptions
{
    public const string SectionName = "FileStorage";

    public string Provider { get; set; } = FileStorageProviders.Local;
    public string LocalRootPath { get; set; } = "App_Data/Uploads";
    public long MaxAvatarBytes { get; set; } = 3 * 1024 * 1024;
    public long MaxMemoryImageBytes { get; set; } = 10 * 1024 * 1024;
    public long MaxDatePlanCoverBytes { get; set; } = 10 * 1024 * 1024;
    public long MaxCoupleHeroBackgroundBytes { get; set; } = 10 * 1024 * 1024;
    public long MaxSupportAttachmentBytes { get; set; } = 10 * 1024 * 1024;
    public int MaxImagesPerMemory { get; set; } = 10;
    public int MaxUnattachedFilesPerUser { get; set; } = 30;
    public string[] AllowedExtensions { get; set; } = [".jpg", ".jpeg", ".png", ".webp"];
    public string[] AllowedContentTypes { get; set; } = ["image/jpeg", "image/png", "image/webp"];
    public bool AllowMultipleDotsInFileName { get; set; } = false;

    public long GetMaxSizeBytes(FilePurpose purpose)
    {
        return purpose switch
        {
            FilePurpose.Avatar => MaxAvatarBytes,
            FilePurpose.MemoryImage => MaxMemoryImageBytes,
            FilePurpose.DatePlanCover => MaxDatePlanCoverBytes,
            FilePurpose.CoupleHeroBackground => MaxCoupleHeroBackgroundBytes,
            FilePurpose.SupportAttachment => MaxSupportAttachmentBytes,
            _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unsupported file purpose.")
        };
    }
}
