namespace ObFramework.Cli.Commands.Plugin;

using ObFramework.Core.Plugins.Ini;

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

    internal static IReadOnlyList<PluginItem> SortDistribution(IReadOnlyList<PluginItem> items)
    {
        // Visit roots first to preserve complete dependency paths before excluding Editor entries.
        var byId = items.Where(x => x.IsCompatible).ToDictionary(x => x.Manifest.Id, StringComparer.OrdinalIgnoreCase);
        var eligible = byId.Values.Where(x => x.Manifest.Required != PluginRequirement.Editor).ToList();
        var dependedOn = eligible.Where(x => x.IsEnabled)
            .SelectMany(x => x.Manifest.Dependencies).Select(d => d.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var path = new List<string>();
        void Visit(PluginItem item)
        {
            if (!visited.Add(item.Manifest.Id)) return;
            path.Add(item.Manifest.Id);
            if (item.Manifest.Required == PluginRequirement.Editor)
                throw new InvalidOperationException($"Distribution cannot depend on an Editor plugin: {string.Join(" -> ", path)}.");
            if (item.IsEnabled)
                foreach (string id in item.Manifest.Dependencies)
                    if (byId.TryGetValue(id.Trim(), out var dependency))
                        Visit(dependency);
            path.RemoveAt(path.Count - 1);
        }

        foreach (var item in eligible.Where(x => x.IsEnabled).OrderBy(x => dependedOn.Contains(x.Manifest.Id)))
            Visit(item);
        return SortEnabled(eligible);
    }

    public static IReadOnlyList<PluginItem> SortEnabled(IReadOnlyList<PluginItem> compatibleItems)
    {
        var allById = compatibleItems.Where(x => x.IsCompatible).ToDictionary(x => x.Manifest.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var item in allById.Values)
            if (!item.IsEnabled && item.Manifest.Required != PluginRequirement.Optional)
                throw new InvalidOperationException($"Required plugin '{item.Manifest.Id}' is disabled. Run 'ob plugin enable {item.Manifest.Id}'.");
        var enabledById = allById.Values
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
            .Where(x => x.IsCompatible && x.IsEnabled &&
                        x.Manifest.Dependencies.Any(d => string.Equals(d.Trim(), targetId, StringComparison.OrdinalIgnoreCase)))
            .Select(x => x.Manifest.Id)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
