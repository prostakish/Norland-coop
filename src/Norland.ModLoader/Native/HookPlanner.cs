namespace Norland.ModLoader.Native;

public sealed class HookCandidate
{
    public required string TargetName { get; init; }

    public required uint TargetRva { get; init; }

    public required uint CallSiteRva { get; init; }

    public required string CallerName { get; init; }
}

public sealed class HookPlan
{
    public required string TargetName { get; init; }

    public required uint TargetRva { get; init; }

    public required IReadOnlyList<HookCandidate> Candidates { get; init; }

    public HookCandidate? Selected { get; init; }
}

/// <summary>
/// Finds a direct call to a named function and the function that contains the call.
/// </summary>
public static class HookPlanner
{
    public static HookPlan? Resolve(
        PeImage image,
        IReadOnlyList<YycSymbolEntry> functions,
        string targetName,
        string? callerName)
    {
        YycSymbolEntry? target = null;

        foreach (YycSymbolEntry entry in functions)
        {
            if (string.Equals(entry.Name, targetName, StringComparison.Ordinal))
            {
                target = entry;
                break;
            }
        }

        if (target is null)
        {
            return null;
        }

        var candidates = new List<HookCandidate>();

        foreach (uint site in CodeScan.FindDirectCalls(image, target.Rva))
        {
            candidates.Add(new HookCandidate
            {
                TargetName = target.Name,
                TargetRva = target.Rva,
                CallSiteRva = site,
                CallerName = Enclosing(functions, site),
            });
        }

        HookCandidate? selected = null;

        if (callerName is null)
        {
            if (candidates.Count > 0)
            {
                selected = candidates[0];
            }
        }
        else
        {
            foreach (HookCandidate candidate in candidates)
            {
                bool matches = string.Equals(candidate.CallerName, callerName, StringComparison.Ordinal)
                               || candidate.CallerName.Contains(callerName, StringComparison.Ordinal);

                if (matches)
                {
                    selected = candidate;
                    break;
                }
            }
        }

        return new HookPlan
        {
            TargetName = target.Name,
            TargetRva = target.Rva,
            Candidates = candidates,
            Selected = selected,
        };
    }

    private static string Enclosing(IReadOnlyList<YycSymbolEntry> functions, uint site)
    {
        YycSymbolEntry? best = null;
        long bestSpan = long.MaxValue;

        foreach (YycSymbolEntry entry in functions)
        {
            if (entry.Rva > site || entry.EndRva is not uint end || site >= end)
            {
                continue;
            }

            long span = end - entry.Rva;

            if (span < bestSpan)
            {
                best = entry;
                bestSpan = span;
            }
        }

        if (best is not null)
        {
            return best.Name;
        }

        uint nearest = 0;
        string name = "";

        foreach (YycSymbolEntry entry in functions)
        {
            if (entry.Rva <= site && entry.Rva >= nearest)
            {
                nearest = entry.Rva;
                name = entry.Name;
            }
        }

        return name;
    }
}
