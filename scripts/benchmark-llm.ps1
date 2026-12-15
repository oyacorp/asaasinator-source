param(
    [int]$Runs = 3,
    [string]$Prompt = 'In one short paragraph, explain what a local-first micro-app runtime is.',
    [string]$OllamaModel = 'qwen2.5:0.5b',
    [string]$OpenRouterModel = 'liquid/lfm-3-1.7b:free',
    [string]$GeminiModel = 'gemini-flash-lite-latest',
    [string]$Out = 'docs/llm-benchmark.html'
)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
$report = Join-Path $root $Out

function Get-Sample {
    $cpu = 0.0
    try { $cpu = (Get-Counter '\Processor(_Total)\% Processor Time' -ErrorAction Stop).CounterSamples[0].CookedValue } catch { }
    $os = Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue
    $ramUsed = if ($os) { [math]::Round(($os.TotalVisibleMemorySize - $os.FreePhysicalMemory) / 1024, 1) } else { -1 }
    [pscustomobject]@{ CPU = [math]::Round($cpu, 1); RAM_MB = $ramUsed }
}

function Measure-Call {
    param([scriptblock]$Call)
    $before = Get-Sample
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $result = & $Call
    $sw.Stop()
    $after = Get-Sample
    [pscustomobject]@{
        Ms = [math]::Round($sw.Elapsed.TotalMilliseconds, 0)
        CpuAvg = [math]::Round(($before.CPU + $after.CPU) / 2, 1)
        RamDeltaMB = [math]::Round($after.RAM_MB - $before.RAM_MB, 1)
        Result = $result
    }
}

$rows = @()
$blockers = @()

function Test-Ollama {
    try {
        $tags = Invoke-RestMethod -Uri 'http://127.0.0.1:11434/api/tags' -TimeoutSec 5 -ErrorAction Stop
    } catch {
        $script:blockers += "Ollama unavailable at localhost:11434 — $($_.Exception.Message)"
        Write-Host "OLLAMA_UNAVAILABLE: $($_.Exception.Message)"
        return
    }
    $names = @($tags.models | ForEach-Object { $_.name })
    $model = if ($names -contains $OllamaModel) { $OllamaModel } elseif ($names.Count) { $names[0] } else { $null }
    if (-not $model) { Write-Host 'OLLAMA_NO_MODELS'; return }
    for ($i = 1; $i -le $Runs; $i++) {
        $m = Measure-Call {
            Invoke-RestMethod -Uri 'http://127.0.0.1:11434/api/generate' -Method Post -TimeoutSec 300 `
                -ContentType 'application/json' `
                -Body (@{ model = $model; prompt = $Prompt; stream = $false } | ConvertTo-Json -Compress)
        }
        $evalCount = $m.Result.eval_count
        $evalMs = [math]::Round($m.Result.eval_duration / 1000000, 0)
        $tps = if ($evalMs -gt 0) { [math]::Round(($evalCount / $evalMs) * 1000, 1) } else { 0 }
        $script:rows += [pscustomobject]@{
            Provider='Ollama (local)'; Model=$model; Kind='local'; Run=$i; Ms=$m.Ms
            Tokens=$evalCount; TokensPerSec=$tps; CpuPct=$m.CpuAvg; RamDeltaMB=$m.RamDeltaMB
            Status='PASS'; Note='native localhost:11434'
        }
    }
}

function Test-OpenRouter {
    $key = [Environment]::GetEnvironmentVariable('OPENROUTER_API_KEY')
    if (-not $key) { $script:blockers += 'OpenRouter: OPENROUTER_API_KEY not set'; Write-Host 'OPENROUTER_NO_KEY'; return }
    for ($i = 1; $i -le $Runs; $i++) {
        try {
            $m = Measure-Call {
                Invoke-RestMethod -Uri 'https://openrouter.ai/api/v1/chat/completions' -Method Post -TimeoutSec 180 `
                    -Headers @{ Authorization = "Bearer $key"; 'HTTP-Referer' = 'https://asaasinator.oyacorp.com' } `
                    -ContentType 'application/json' `
                    -Body (@{ model = $OpenRouterModel; messages = @(@{ role='user'; content=$Prompt }) } | ConvertTo-Json -Depth 5 -Compress)
            }
            $tokens = $m.Result.usage.completion_tokens
            $script:rows += [pscustomobject]@{
                Provider='OpenRouter (BYOK)'; Model=$OpenRouterModel; Kind='remote'; Run=$i; Ms=$m.Ms
                Tokens=$tokens; TokensPerSec=[math]::Round(($tokens / ($m.Ms / 1000)), 1)
                CpuPct=$m.CpuAvg; RamDeltaMB=$m.RamDeltaMB; Status='PASS'; Note='free-tier model'
            }
        } catch {
            $script:rows += [pscustomobject]@{ Provider='OpenRouter (BYOK)';Model=$OpenRouterModel;Kind='remote';Run=$i;Ms=0;Tokens=0;TokensPerSec=0;CpuPct=0;RamDeltaMB=0;Status='FAIL';Note=$_.Exception.Message }
        }
    }
}

function Test-Gemini {
    $key = [Environment]::GetEnvironmentVariable('GOOGLE_API_KEY')
    if (-not $key) { $key = [Environment]::GetEnvironmentVariable('GEMINI_API_KEY') }
    if (-not $key) { $script:blockers += 'Gemini: GOOGLE_API_KEY / GEMINI_API_KEY not set'; Write-Host 'GEMINI_NO_KEY'; return }
    for ($i = 1; $i -le $Runs; $i++) {
        try {
            $m = Measure-Call {
                Invoke-RestMethod -Uri "https://generativelanguage.googleapis.com/v1beta/models/$GeminiModel`:generateContent?key=$key" -Method Post -TimeoutSec 180 `
                    -ContentType 'application/json' `
                    -Body (@{ contents = @(@{ role='user'; parts=@(@{ text=$Prompt }) }) } | ConvertTo-Json -Depth 6 -Compress)
            }
            $tokens = $m.Result.usageMetadata.candidatesTokenCount
            $script:rows += [pscustomobject]@{
                Provider='Gemini (BYOK)'; Model=$GeminiModel; Kind='remote'; Run=$i; Ms=$m.Ms
                Tokens=$tokens; TokensPerSec=[math]::Round(($tokens / ($m.Ms / 1000)), 1)
                CpuPct=$m.CpuAvg; RamDeltaMB=$m.RamDeltaMB; Status='PASS'; Note='free tier'
            }
        } catch {
            $script:rows += [pscustomobject]@{ Provider='Gemini (BYOK)';Model=$GeminiModel;Kind='remote';Run=$i;Ms=0;Tokens=0;TokensPerSec=0;CpuPct=0;RamDeltaMB=0;Status='FAIL';Note=$_.Exception.Message }
        }
    }
}

Test-Ollama
Test-OpenRouter
Test-Gemini

$envInfo = [pscustomobject]@{
    Host = $env:COMPUTERNAME
    Date = (Get-Date).ToString('u')
    OS = (Get-CimInstance Win32_OperatingSystem).Caption
    CPUs = (Get-CimInstance Win32_ComputerSystem).NumberOfLogicalProcessors
    RAM_GB = [math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB, 1)
    Prompt = $Prompt
    RunsPerProvider = $Runs
}

$tbody = ($rows | ForEach-Object {
    "<tr><td>$($_.Provider)</td><td>$($_.Model)</td><td>$($_.Kind)</td><td>$($_.Run)</td><td>$($_.Ms)</td><td>$($_.Tokens)</td><td>$($_.TokensPerSec)</td><td>$($_.CpuPct)</td><td>$($_.RamDeltaMB)</td><td class='$($_.Status.ToLower())'>$($_.Status)</td><td>$([System.Net.WebUtility]::HtmlEncode([string]$_.Note))</td></tr>"
}) -join "`n"

if (-not $tbody) { $tbody = "<tr><td colspan='11'>No provider was available. See setup notes below.</td></tr>" }

$html = @"
<!doctype html><html><head><meta charset='utf-8'><title>aSaaSinator LLM benchmark</title>
<style>
body{font-family:system-ui,sans-serif;background:#0b0f17;color:#e8eefb;margin:0;padding:28px}
h1{font-size:26px;margin:0 0 4px} .sub{color:#8fa0bd;margin-bottom:20px}
table{border-collapse:collapse;width:100%;background:#111827;border-radius:10px;overflow:hidden}
th,td{padding:9px 11px;text-align:left;border-bottom:1px solid #26324a;font-size:13px}
th{background:#16203a;color:#9fc5ff} tr:hover{background:#16203a}
.pass{color:#5ee08a}.fail{color:#ff7b7b}
.note{background:#111827;border:1px solid #26324a;border-radius:10px;padding:14px;margin-top:20px;color:#b9c7d6}
code{background:#16203a;padding:2px 5px;border-radius:4px}
</style></head><body>
<h1>aSaaSinator — Ollama vs BYOK LLM benchmark</h1>
<div class='sub'>Generated $($envInfo.Date) · $($envInfo.Host) · $($envInfo.OS) · $($envInfo.CPUs) logical CPUs · $($envInfo.RAM_GB) GB RAM · $($envInfo.RunsPerProvider) run(s) per provider</div>
<table><thead><tr><th>Provider</th><th>Model</th><th>Kind</th><th>Run</th><th>Wall ms</th><th>Output tokens</th><th>tok/s</th><th>CPU %</th><th>RAM Δ MB</th><th>Status</th><th>Note</th></tr></thead>
<tbody>$tbody</tbody></table>
<div class='note'>
<b>Blockers on this run.</b> $(if ($blockers.Count) { ($blockers -join '<br>') } else { 'none — all configured providers were measured' })<br><br>
<b>Method.</b> Fixed prompt: <i>$([System.Net.WebUtility]::HtmlEncode($Prompt))</i>. Wall time measured with Stopwatch; CPU% sampled before/after each call; RAM delta from Win32_OperatingSystem. Ollama tokens/s uses the engine's <code>eval_duration</code>; remote tokens/s uses completion tokens / wall seconds (network included).<br><br>
<b>Setup notes.</b> Ollama must be listening on <code>http://127.0.0.1:11434</code>. BYOK providers require <code>OPENROUTER_API_KEY</code> or <code>GOOGLE_API_KEY</code>/<code>GEMINI_API_KEY</code> in the environment; keys are never written to this report.<br><br>
Run with: <code>powershell -File scripts/benchmark-llm.ps1 -Runs 3</code>
</div></body></html>
"@

Set-Content -Path $report -Value $html -Encoding UTF8
Write-Host "REPORT: $report"
$rows | Format-Table -AutoSize
