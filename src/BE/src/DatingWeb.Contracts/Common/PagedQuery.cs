namespace DatingWeb.Contracts.Common;

public class PagedQuery
{
    public int PageNumber { get; init; } = 1;

    public int PageSize { get; init; } = 20;

    public string? SortBy { get; init; }

    public string? SortDirection { get; init; } = "desc";

    public string? Keyword { get; init; }
}
