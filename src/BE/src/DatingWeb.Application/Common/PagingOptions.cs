namespace DatingWeb.Application.Common;

public sealed class PagingOptions
{
    public const string SectionName = "Paging";

    public int DefaultPageNumber { get; set; } = 1;
    public int DefaultPageSize { get; set; } = 20;
    public int MaxPageSize { get; set; } = 100;

    public (int PageNumber, int PageSize) Normalize(int? pageNumber, int? pageSize)
    {
        var page = pageNumber is null or < 1 ? DefaultPageNumber : pageNumber.Value;
        var size = pageSize is null or < 1 ? DefaultPageSize : Math.Min(pageSize.Value, MaxPageSize);
        return (page, size);
    }

    public ApplicationError? Validate(int pageNumber, int pageSize)
    {
        if (pageNumber < 1)
        {
            return new ApplicationError(ErrorCodes.ValidationOutOfRange, "pageNumber must be greater than or equal to 1.");
        }

        if (pageSize < 1 || pageSize > MaxPageSize)
        {
            return new ApplicationError(ErrorCodes.ValidationOutOfRange, $"pageSize must be between 1 and {MaxPageSize}.");
        }

        return null;
    }

    /// <summary>
    /// Computes a safe 32-bit EF Core Skip offset without overflowing signed 32-bit integer arithmetic.
    /// Returns false when the requested page starts past totalItems or exceeds int.MaxValue.
    /// </summary>
    public static bool TryComputeSkipOffset(int pageNumber, int pageSize, int totalItems, out int skipOffset)
    {
        if (pageNumber < 1 || pageSize < 1)
        {
            skipOffset = 0;
            return false;
        }

        var offsetLong = ((long)pageNumber - 1L) * pageSize;
        if (offsetLong >= totalItems || offsetLong > int.MaxValue)
        {
            skipOffset = 0;
            return false;
        }

        skipOffset = (int)offsetLong;
        return true;
    }
}
