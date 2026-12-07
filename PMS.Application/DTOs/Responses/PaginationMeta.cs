namespace PMS.Application.DTOs.Responses;

/// <summary>The pagination block every list response carries (api-design.md).</summary>
public sealed record PaginationMeta(int Page, int PageSize, int TotalItems, int TotalPages)
{
    public static PaginationMeta For(int skip, int take, int total) =>
        new(take > 0 ? skip / take + 1 : 1, take, total, take > 0 ? (int)Math.Ceiling(total / (double)take) : 0);
}
