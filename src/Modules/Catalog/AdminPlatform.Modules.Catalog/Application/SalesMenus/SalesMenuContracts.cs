namespace AdminPlatform.Modules.Catalog.Application.SalesMenus;

public sealed record CreateSalesMenuRequest(string Code, string Name, bool IsActive);

/// <summary>Code is immutable after creation (the website looks menus up by it).</summary>
public sealed record UpdateSalesMenuRequest(string Name, bool IsActive);

/// <summary>Kéo-thả trên danh sách thực đơn: Backend đánh lại SortOrder 1..n theo đúng thứ tự gửi lên;
/// thực đơn không có trong danh sách xếp sau, giữ thứ tự cũ.</summary>
public sealed record ReorderSalesMenusRequest(IReadOnlyList<Guid> OrderedIds);

public sealed record SalesMenuResponse(
    Guid Id,
    string Code,
    string Name,
    bool IsActive,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc,
    int SortOrder = 0);
