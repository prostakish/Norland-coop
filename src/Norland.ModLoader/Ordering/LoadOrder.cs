using Norland.ModLoader.Diagnostics;
using Norland.ModLoader.Model;

namespace Norland.ModLoader.Ordering;

public static class LoadOrder
{
    public static List<ModInfo> Resolve(
        IReadOnlyList<string> activeIds,
        IReadOnlyDictionary<string, ModInfo> modsById,
        DiagnosticBag diagnostics)
    {
        var ordered = new List<ModInfo>(activeIds.Count);
        var position = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < activeIds.Count; i++)
        {
            string id = activeIds[i];

            if (!modsById.ContainsKey(id))
            {
                diagnostics.Error("MOD_NOT_FOUND", $"Active mod '{id}' was not found in the mods directory.");
                continue;
            }

            if (position.ContainsKey(id))
            {
                diagnostics.Warning("MOD_DUPLICATE_ACTIVE", $"Mod '{id}' is listed more than once and is used once.");
                continue;
            }

            position[id] = i;
        }

        var nodes = position.Keys.Select(id => modsById[id]).ToList();

        var edges = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in position.Keys)
        {
            edges[id] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        foreach (ModInfo mod in nodes)
        {
            foreach (string after in mod.About.LoadAfter)
            {
                if (IsSelf(after, mod.Id))
                {
                    continue;
                }

                if (position.ContainsKey(after))
                {
                    edges[after].Add(mod.Id);
                }
                else if (!modsById.ContainsKey(after))
                {
                    diagnostics.Warning(
                        "ORDER_UNKNOWN_MOD",
                        $"'{mod.Id}' wants to load after '{after}', which is not installed.");
                }
            }

            foreach (string before in mod.About.LoadBefore)
            {
                if (IsSelf(before, mod.Id))
                {
                    continue;
                }

                if (position.ContainsKey(before))
                {
                    edges[mod.Id].Add(before);
                }
                else if (!modsById.ContainsKey(before))
                {
                    diagnostics.Warning(
                        "ORDER_UNKNOWN_MOD",
                        $"'{mod.Id}' wants to load before '{before}', which is not installed.");
                }
            }
        }

        var incoming = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in position.Keys)
        {
            incoming[id] = 0;
        }

        foreach (var pair in edges)
        {
            foreach (string target in pair.Value)
            {
                incoming[target]++;
            }
        }

        var ready = new SortedSet<int>();
        var idByPosition = position.ToDictionary(p => p.Value, p => p.Key);

        foreach (var pair in incoming)
        {
            if (pair.Value == 0)
            {
                ready.Add(position[pair.Key]);
            }
        }

        while (ready.Count > 0)
        {
            int next = ready.Min;
            ready.Remove(next);

            string id = idByPosition[next];
            ordered.Add(modsById[id]);

            foreach (string target in edges[id])
            {
                incoming[target]--;
                if (incoming[target] == 0)
                {
                    ready.Add(position[target]);
                }
            }
        }

        if (ordered.Count != position.Count)
        {
            var stuck = incoming
                .Where(p => p.Value > 0)
                .Select(p => p.Key)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase);

            diagnostics.Error(
                "ORDER_CYCLE",
                $"Load order has a cycle involving: {string.Join(", ", stuck)}.");
        }

        return ordered;
    }

    private static bool IsSelf(string id, string self)
    {
        return string.Equals(id, self, StringComparison.OrdinalIgnoreCase);
    }
}
