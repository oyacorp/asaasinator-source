// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Diagnostics;

namespace asaasinator.Services;

/// <summary>What could be detected about this machine (best effort, never blocking).</summary>
public sealed record HardwareProfile(int ProcessorCount, long MemoryBytes, string GpuName, long VramBytes)
{
    public double MemoryGb => MemoryBytes / (1024.0 * 1024 * 1024);
    public double VramGb => VramBytes / (1024.0 * 1024 * 1024);
}

/// <summary>A local model the guided setup can offer.</summary>
public sealed record LocalModelOption(string Tag, string Label, long ApproxBytes);

/// <summary>Theoretical recommendation with its honest disclaimer.</summary>
public sealed record ModelRecommendation(
    LocalModelOption Recommended,
    IReadOnlyList<LocalModelOption> Alternatives,
    string Reason,
    string Disclaimer);

/// <summary>
/// Guided local-model setup: per-OS Ollama install instructions, hardware
/// detection and a size recommendation. The app still never installs anything
/// by itself - the user runs the installer/command and the shell only detects
/// the result. Recommendations are estimates from detected hardware.
/// </summary>
public static class OllamaSetup
{
    public const string Disclaimer =
        "Theoretical estimate from the detected hardware - real-world speed and quality vary by model, driver and workload.";

    /// <summary>Approximate on-disk sizes of the models the setup offers.</summary>
    public static readonly LocalModelOption[] Models =
    {
        new("qwen2.5-coder:0.5b", "Qwen2.5 Coder 0.5B", 397L * 1024 * 1024),
        new("qwen2.5-coder:1.5b", "Qwen2.5 Coder 1.5B", 986L * 1024 * 1024),
        new("qwen2.5-coder:3b", "Qwen2.5 Coder 3B", 1900L * 1024 * 1024),
        new("qwen2.5-coder:7b", "Qwen2.5 Coder 7B", 4700L * 1024 * 1024),
        new("qwen2.5-coder:14b", "Qwen2.5 Coder 14B", 9000L * 1024 * 1024)
    };

    public sealed record OllamaInstallPlan(string Os, string Url, string Command, IReadOnlyList<string> Steps);

    /// <summary>Install guidance for the OS this shell runs on.</summary>
    public static OllamaInstallPlan InstallPlan()
    {
        if (OperatingSystem.IsWindows())
            return new("Windows", "https://ollama.com/download/windows",
                "winget install Ollama.Ollama",
                new[]
                {
                    "Download the Windows installer from ollama.com (or run the winget command).",
                    "Run it - Ollama starts in the notification area when it finishes.",
                    "Come back here and choose \"I installed it - check again\"."
                });
        if (OperatingSystem.IsMacOS())
            return new("macOS", "https://ollama.com/download/mac",
                "brew install ollama && brew services start ollama",
                new[]
                {
                    "Download the macOS app from ollama.com (or run the brew command).",
                    "Open Ollama once - the daemon starts with it.",
                    "Come back here and choose \"I installed it - check again\"."
                });
        return new("Linux", "https://ollama.com/download/linux",
            "curl -fsSL https://ollama.com/install.sh | sh",
            new[]
            {
                "Run the official install command (it asks for your password once).",
                "The installer starts the Ollama service automatically.",
                "Come back here and choose \"I installed it - check again\"."
            });
    }

    /// <summary>Detects CPU/RAM and, where possible, the GPU and its VRAM.</summary>
    public static HardwareProfile DetectHardware()
    {
        int cores = Environment.ProcessorCount;
        long memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var (gpu, vram) = DetectGpu();
        return new HardwareProfile(cores, memory, gpu, vram);
    }

    private static (string Name, long VramBytes) DetectGpu()
    {
        // NVIDIA's tool is the one reliable VRAM source across OSes.
        try
        {
            var info = new ProcessStartInfo("nvidia-smi")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            info.ArgumentList.Add("--query-gpu=name,memory.total");
            info.ArgumentList.Add("--format=csv,noheader,nounits");
            using var process = Process.Start(info);
            if (process is not null)
            {
                string line = process.StandardOutput.ReadLine() ?? string.Empty;
                if (!process.WaitForExit(3000)) { try { process.Kill(true); } catch { } }
                string[] parts = line.Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length >= 2 && long.TryParse(parts[1], out long mib))
                    return (parts[0], mib * 1024 * 1024);
            }
        }
        catch { /* no NVIDIA tool */ }

        // Otherwise the adapter name is still useful; VRAM stays unknown.
        try
        {
            ProcessStartInfo info;
            if (OperatingSystem.IsLinux())
            {
                info = new ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                info.ArgumentList.Add("-c");
                info.ArgumentList.Add("lspci 2>/dev/null | grep -i -m1 -E 'vga|3d|display'");
            }
            else if (OperatingSystem.IsWindows())
            {
                info = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                info.ArgumentList.Add("-NoProfile");
                info.ArgumentList.Add("-Command");
                info.ArgumentList.Add("(Get-CimInstance Win32_VideoController | Select-Object -First 1).Name");
            }
            else return (string.Empty, 0);

            using var process = Process.Start(info);
            string? line = process?.StandardOutput.ReadLine();
            if (!process?.WaitForExit(3000) ?? true) { try { process?.Kill(true); } catch { } }
            if (!string.IsNullOrWhiteSpace(line)) return (line.Trim(), 0);
        }
        catch { }
        return (string.Empty, 0);
    }

    /// <summary>
    /// Theoretical recommendation: the largest model that comfortably fits the
    /// detected memory (RAM or VRAM), offered first, with smaller and larger
    /// alternatives and their sizes.
    /// </summary>
    public static ModelRecommendation Recommend(HardwareProfile hardware)
    {
        double capacityGb = Math.Max(hardware.MemoryGb, hardware.VramGb);
        LocalModelOption recommended = capacityGb switch
        {
            < 3 => Models[1],   // 1.5B fits a 2 GB machine; 3B was OOM-killed there
            < 6 => Models[2],   // 3B
            < 12 => Models[3],  // 7B
            _ => Models[4]      // 14B
        };
        var alternatives = Models.Where(m => m.Tag != recommended.Tag)
            .OrderBy(m => Math.Abs(Array.IndexOf(Models, m) - Array.IndexOf(Models, recommended)))
            .ToArray();

        string memory = $"{capacityGb:0.#} GB of {(hardware.VramGb > hardware.MemoryGb ? "video" : "system")} memory";
        string gpu = string.IsNullOrWhiteSpace(hardware.GpuName)
            ? "No GPU details detected."
            : $"GPU: {hardware.GpuName}{(hardware.VramGb > 0 ? $" ({hardware.VramGb:0.#} GB VRAM)" : " (VRAM unknown)")}.";
        return new ModelRecommendation(recommended, alternatives,
            $"{hardware.ProcessorCount} CPU core(s), {hardware.MemoryGb:0.#} GB RAM. {gpu} Recommended for {memory}.",
            Disclaimer);
    }
}
