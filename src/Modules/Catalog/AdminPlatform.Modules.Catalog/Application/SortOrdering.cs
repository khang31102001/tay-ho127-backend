using AdminPlatform.SharedKernel;

namespace AdminPlatform.Modules.Catalog.Application;

/// <summary>Thứ tự mới cho kéo-thả: bản ghi theo đúng thứ tự id gửi lên, bản ghi không được gửi nối sau
/// và giữ thứ tự hiện có (danh sách cũ ở client không làm mất bản ghi vừa được người khác thêm).</summary>
internal static class SortOrdering
{
    public static List<T> Apply<T>(IReadOnlyList<T> current, IReadOnlyList<Guid> orderedIds, Func<T, Guid> getId, string foreignIdMessage)
    {
        var byId = current.ToDictionary(getId);
        var requested = orderedIds.Distinct().ToList();

        if (requested.Any(id => !byId.ContainsKey(id)))
        {
            throw new BusinessRuleValidationException(foreignIdMessage);
        }

        var requestedSet = requested.ToHashSet();
        return requested.Select(id => byId[id])
            .Concat(current.Where(item => !requestedSet.Contains(getId(item))))
            .ToList();
    }
}
