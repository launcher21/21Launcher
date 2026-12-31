namespace Launcher21.Models.Devices;

/// <summary>Transfers the order of the visible tiles after a drag to the complete device list.</summary>
internal static class DeviceTileOrder
{
    /// <param name="items">Complete list, including tiles that are not visible (other rooms, collapsed groups).</param>
    /// <param name="section">Section a tile belongs to; tiles are only reordered within their section.</param>
    /// <param name="visibleIds">IDs of the visible tiles from top to bottom.</param>
    /// <param name="sectionOrder">Order of the group headers; null keeps the positions of the sections.
    /// Sections that are not listed are placed first (tiles without a group).</param>
    public static List<T> Apply<T>(IReadOnlyList<T> items, Func<T, string> id, Func<T, string> section,
        IReadOnlyList<string> visibleIds, IReadOnlyList<string>? sectionOrder)
    {
        List<T> result = [.. items];
        if (sectionOrder is not null)
        {
            var ranks = new Dictionary<string, int>();
            for (int i = 0; i < sectionOrder.Count; i++) ranks.TryAdd(sectionOrder[i], i);
            result = [.. result.OrderBy(x => ranks.GetValueOrDefault(section(x), -1))];
        }

        var positions = new Dictionary<string, int>();
        for (int i = 0; i < visibleIds.Count; i++) positions.TryAdd(visibleIds[i], i);

        // Visible tiles only swap the slots they already occupy, so invisible ones keep their place
        var slots = Enumerable.Range(0, result.Count).Where(i => positions.ContainsKey(id(result[i])))
            .GroupBy(i => section(result[i])).Select(g => g.ToList()).ToList();
        foreach (var slot in slots)
        {
            var sorted = slot.Select(i => result[i]).OrderBy(x => positions[id(x)]).ToList();
            for (int i = 0; i < slot.Count; i++) result[slot[i]] = sorted[i];
        }
        return result;
    }
}
