namespace ObFramework.Cli.Commands.Plugin;

public static class PluginGraph
{
    private sealed class PriorityComparer : IComparer<(int LoadOrder, string Id)>
    {
        public static readonly PriorityComparer Instance = new();

        public int Compare((int LoadOrder, string Id) x, (int LoadOrder, string Id) y)
        {
            int cmp = x.LoadOrder.CompareTo(y.LoadOrder);
            return cmp != 0 ? cmp : StringComparer.OrdinalIgnoreCase.Compare(x.Id, y.Id);
        }
    }

    public static IReadOnlyList<PluginItem> SortEnabled(IReadOnlyList<PluginItem> compatibleItems)
    {
        var allById = compatibleItems.ToDictionary(x => x.Manifest.Id, StringComparer.OrdinalIgnoreCase);
        var enabledById = compatibleItems
            .Where(x => x.IsEnabled)
            .ToDictionary(x => x.Manifest.Id, StringComparer.OrdinalIgnoreCase);

        var inDegree = enabledById.Keys.ToDictionary(k => k, _ => 0, StringComparer.OrdinalIgnoreCase);
        var dependents = enabledById.Keys.ToDictionary(k => k, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);

        foreach (var item in enabledById.Values)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rawDep in item.Manifest.Dependencies)
            {
                string depId = rawDep.Trim();
                if (!seen.Add(depId))
                    continue;

                if (!allById.TryGetValue(depId, out var dep))
                    throw new InvalidOperationException($"Plugin '{item.Manifest.Id}' depends on missing plugin '{depId}'.");
                if (!dep.IsEnabled)
                    throw new InvalidOperationException($"Plugin '{item.Manifest.Id}' depends on disabled plugin '{depId}'.");

                dependents[depId].Add(item.Manifest.Id);
                inDegree[item.Manifest.Id]++;
            }
        }

        var ready = new PriorityQueue<PluginItem, (int LoadOrder, string Id)>(PriorityComparer.Instance);
        foreach (var (id, deg) in inDegree)
        {
            if (deg == 0)
            {
                var item = enabledById[id];
                ready.Enqueue(item, (item.Manifest.LoadOrder, item.Manifest.Id));
            }
        }

        var ordered = new List<PluginItem>(enabledById.Count);
        while (ready.Count > 0)
        {
            var current = ready.Dequeue();
            ordered.Add(current);

            foreach (string nextId in dependents[current.Manifest.Id])
            {
                if (--inDegree[nextId] == 0)
                {
                    var next = enabledById[nextId];
                    ready.Enqueue(next, (next.Manifest.LoadOrder, next.Manifest.Id));
                }
            }
        }

        if (ordered.Count != enabledById.Count)
        {
            var cycle = inDegree.Where(x => x.Value > 0).Select(x => x.Key);
            throw new InvalidOperationException($"Circular plugin dependency detected: {string.Join(", ", cycle)}.");
        }

        return ordered;
    }

    public static IReadOnlyList<string> FindEnabledDependents(IReadOnlyList<PluginItem> items, string targetId)
    {
        return items
            .Where(x => x.IsEnabled &&
                        x.Manifest.Dependencies.Any(d => string.Equals(d.Trim(), targetId, StringComparison.OrdinalIgnoreCase)))
            .Select(x => x.Manifest.Id)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}