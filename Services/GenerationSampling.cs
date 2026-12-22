// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

namespace asaasinator.Services;

/// <summary>Sampling options sent to a local Ollama model (null = provider default).</summary>
public readonly record struct OllamaSampling(double? Temperature, double? RepeatPenalty);

/// <summary>
/// Sampling for local app generation, derived from the same hardware profile as
/// <see cref="GenerationBudget"/>. Weak hardware usually runs tiny local models,
/// which loop without a lower temperature and a stronger repeat penalty; stronger
/// machines keep the provider's own defaults. A manual setting always wins.
/// </summary>
public static class GenerationSampling
{
    public const string Auto = "auto";
    public const string Deterministic = "deterministic";
    public const string Balanced = "balanced";
    public const string Creative = "creative";

    /// <summary>Accepted setting values; anything else means auto.</summary>
    public static string Normalize(string? mode) => mode switch
    {
        Deterministic => Deterministic,
        Balanced => Balanced,
        Creative => Creative,
        _ => Auto
    };

    /// <summary>
    /// Hardware-derived pair. The weak tier (same cores/RAM test as the time
    /// budget) gets the values proven against qwen2.5-coder:1.5b; other tiers
    /// omit the fields so the provider defaults apply unchanged.
    /// </summary>
    public static OllamaSampling ForHardware(int processorCount, long memoryBytes)
    {
        double gigabytes = memoryBytes <= 0 ? 0 : memoryBytes / (1024.0 * 1024 * 1024);
        bool weak = processorCount <= 2 || gigabytes <= 3;
        return weak ? new OllamaSampling(0.4, 1.3) : new OllamaSampling(null, null);
    }

    /// <summary>The effective pair: a manual preset wins, otherwise the hardware default.</summary>
    public static OllamaSampling Effective(string? mode, int processorCount, long memoryBytes) => Normalize(mode) switch
    {
        Deterministic => new OllamaSampling(0.4, 1.3),
        Balanced => new OllamaSampling(0.8, 1.1),
        Creative => new OllamaSampling(1.0, 1.05),
        _ => ForHardware(processorCount, memoryBytes)
    };
}
