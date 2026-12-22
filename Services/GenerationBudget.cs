// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

namespace asaasinator.Services;

/// <summary>
/// Chooses the app-generation time budget for this machine. Local models run on
/// the CPU, so the same prompt can take an order of magnitude longer on a weak
/// VM than on a fast workstation. The default scales with the hardware profile
/// and with durations actually measured on this machine - never with invented
/// speed - while an explicit user setting always wins.
/// </summary>
public static class GenerationBudget
{
    public const int MinSeconds = 60;
    public const int MaxSeconds = 3600;

    /// <summary>Baseline budget before any measured build duration is known.</summary>
    public static int HardwareDefaultSeconds(int processorCount, long memoryBytes)
    {
        double gigabytes = memoryBytes <= 0 ? 0 : memoryBytes / (1024.0 * 1024 * 1024);
        if (processorCount <= 2 || gigabytes <= 3) return 900;   // weak VM: small local models are slow
        if (processorCount <= 4 || gigabytes <= 8) return 450;   // mid machine
        return 240;                                              // fast machine: keep it tight
    }

    /// <summary>Parses the rolling list of recent build durations (milliseconds).</summary>
    public static List<long> ParseDurations(string? csv) =>
        (csv ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => long.TryParse(part, out long ms) ? ms : 0)
            .Where(ms => ms > 0)
            .ToList();

    /// <summary>Appends one measured duration, keeping only the most recent entries.</summary>
    public static string AppendDuration(string? csv, long elapsedMs, int keep = 10)
    {
        if (elapsedMs <= 0) return csv ?? string.Empty;
        var list = ParseDurations(csv);
        list.Add(elapsedMs);
        return string.Join(",", list.TakeLast(Math.Max(1, keep)));
    }

    /// <summary>
    /// The effective budget in seconds: a positive user setting always wins;
    /// otherwise the hardware baseline, raised when builds on this machine
    /// already took longer (1.5x headroom over the longest recent one).
    /// </summary>
    public static int EffectiveSeconds(int configuredSeconds, int processorCount, long memoryBytes,
        IEnumerable<long>? previousBuildMs = null)
    {
        if (configuredSeconds > 0) return Math.Clamp(configuredSeconds, MinSeconds, MaxSeconds);
        int budget = HardwareDefaultSeconds(processorCount, memoryBytes);
        long longest = previousBuildMs?.DefaultIfEmpty(0).Max() ?? 0;
        if (longest > 0)
            budget = Math.Max(budget, (int)Math.Ceiling(longest / 1000.0 * 1.5));
        return Math.Clamp(budget, MinSeconds, MaxSeconds);
    }
}
