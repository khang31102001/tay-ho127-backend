namespace AdminPlatform.Modules.Catalog.Application.SalesMenuProducts;

/// <summary>PriceOverride null = the product's own price applies on this menu.</summary>
public sealed record CreateSalesMenuProductRequest(Guid SalesMenuId, Guid ProductId, decimal? PriceOverride, int SortOrder, bool IsAvailable);

public sealed record UpdateSalesMenuProductRequest(Guid SalesMenuId, Guid ProductId, decimal? PriceOverride, int SortOrder, bool IsAvailable);

/// <summary>Kéo-thả sắp xếp món trong một thực đơn: Backend đánh lại SortOrder 1..n theo thứ tự gửi lên;
/// món của thực đơn không có trong danh sách xếp sau, giữ thứ tự cũ.</summary>
public sealed record ReorderSalesMenuProductsRequest(Guid SalesMenuId, IReadOnlyList<Guid> OrderedIds);

public sealed record SalesMenuProductResponse(
    Guid Id,
    Guid SalesMenuId,
    Guid ProductId,
    decimal? PriceOverride,
    int SortOrder,
    bool IsAvailable,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc);
