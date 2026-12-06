param([switch]$SkipLaunch)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Definition

$dotnetExe = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnetExe -and (Test-Path (Join-Path $env:USERPROFILE '.dotnet\tools\dotnet.exe'))) {
  $dotnetExe = Join-Path $env:USERPROFILE '.dotnet\tools\dotnet.exe'
}
if (-not $dotnetExe) { $dotnetExe = 'dotnet' }
Set-Location $root
$reportPath = Join-Path $root 'docs\qa-report.html'
$stamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
$results = New-Object System.Collections.Generic.List[object]

function Add-Result {
    param([string]$Name, [string]$Status, [string]$Detail)
    $results.Add([pscustomobject]@{ Name = $Name; Status = $Status; Detail = $Detail })
}

function Invoke-Step {
    param([string]$Name, [string]$Exe, [string[]]$Arguments)
    $output = & $Exe @Arguments 2>&1 | Out-String
    $code = $LASTEXITCODE
    $tail = ($output -split "`n" | Where-Object { $_.Trim().Length -gt 0 } | Select-Object -Last 6) -join "`n"
    if ($code -eq 0) { Add-Result $Name 'PASS' $tail }
    else { Add-Result $Name 'FAIL' "exit=$code`n$tail" }
    return $output
}

Write-Host '[QA] 1/8 build'
$null = Invoke-Step -Name 'dotnet build (Debug)' -Exe $dotnetExe -Arguments @('build','AppHost.csproj','-c','Debug','--nologo')

Write-Host '[QA] 2/8 tests (includes full product flow)'
$testOutput = Invoke-Step -Name 'dotnet test (xUnit suite incl. end-to-end flow)' -Exe $dotnetExe -Arguments @('test','AppHost.Tests\AppHost.Tests.csproj','--nologo')
$summary = [regex]::Match($testOutput, 'Passed!.*')
if ($summary.Success) { Add-Result 'Test summary' 'INFO' $summary.Value }

Write-Host '[QA] 3/8 catalog'
try {
    $catalog = Get-Content (Join-Path $root 'config\llm-catalog.json') -Raw | ConvertFrom-Json
    $counts = $catalog | Group-Object tier | ForEach-Object { "$($_.Name)=$($_.Count)" }
    $ok = ((@($catalog | Where-Object { $_.tier -eq 'free' }).Count) -eq 10) -and
          ((@($catalog | Where-Object { $_.tier -eq 'paid' }).Count) -eq 5) -and
          ((@($catalog | Where-Object { $_.tier -eq 'extra' }).Count) -eq 3) -and
          ((@($catalog | Where-Object { $_.tier -eq 'local' }).Count) -eq 1) -and
          ((@($catalog | Where-Object { $_.tier -eq 'test' }).Count) -eq 2)
    Add-Result 'LLM catalog tiers' $(if ($ok) { 'PASS' } else { 'FAIL' }) ($counts -join ', ')
} catch { Add-Result 'LLM catalog tiers' 'FAIL' $_.Exception.Message }

$shellHtml = Get-Content (Join-Path $root 'wwwroot\index.html') -Raw
$i18nOk = $shellHtml.Contains('data-lang="he"') -and $shellHtml.Contains("lang==='he'?'rtl':'ltr'") -and $shellHtml.Contains('עברית')
Add-Result 'Language switcher (EN / RTL Hebrew)' $(if ($i18nOk) { 'PASS' } else { 'FAIL' }) $(if ($i18nOk) { 'navbar switch + Hebrew dictionary + RTL direction present' } else { 'missing language UI' })

$csprojRaw = Get-Content (Join-Path $root 'AppHost.csproj') -Raw
$embedOk = $csprojRaw.Contains('asaasinator.wwwroot.index.html') -and $csprojRaw.Contains('asaasinator.config.llm-catalog.json')
Add-Result 'Embedded single-file resources' $(if ($embedOk) { 'PASS' } else { 'FAIL' }) $(if ($embedOk) { 'shell HTML and model catalog embedded' } else { 'missing EmbeddedResource entries' })

Write-Host '[QA] 4/8 required files'
$required = @(
  'AppHost.csproj','Program.cs','README.md','CHANGELOG.md','docs\OLLAMA.md','run.bat','install.bat','run.sh','install.sh','install-mac.sh','build-single.bat','build-single.sh','qa.ps1',
  'config\llm-catalog.json','wwwroot\index.html','Models\AppManifest.cs','Models\AppModels.cs',
  'Services\DataService.cs','Services\LlmService.cs','Services\SeedCatalog.cs','Services\RandomLlmProvider.cs',
  'Services\StorageService.cs','Services\DuckDbAnalytics.cs','Services\BrowserService.cs',
  'Services\AppRegistry.cs','Services\PaymentService.cs','Services\PluginLoader.cs',
  'AppHost.Tests\AppHost.Tests.csproj','AppHost.Tests\FlowTests.cs',
  'docs\HOW_TO_RUN.md','docs\FULL_DOCS.md','docs\BACKEND_CONTRACT.md','docs\ROADMAP.md','docs\FUTURE_CONSIDERATIONS.md',
  'docs\SUPPORT.md','docs\LEGAL_PRIVACY.md','docs\SECURITY_AUDIT.md','docs\I18N.md','docs\LIVE_DEMO.md','docs\VIDEO_SCRIPT.md','docs\tutorial\tutorial.html',
  'examples\stock-watch.asaapp','examples\tech-news.asaapp','examples\game-releases.asaapp','examples\ltt-feed.asaapp','examples\veritasium-feed.asaapp',
  'examples\silver-pruta.asaapp','examples\gold-pruta.asaapp','examples\metal-ratio.asaapp','examples\btc-in-silver.asaapp','examples\vat-fx.asaapp',
  'examples\crypto-pulse-instinct.asaapp','examples\quake-watch.asaapp','examples\weather-lens.asaapp',
  'docs\tutorial\hello-world\hello-world.mp4','docs\tutorial\hello-world\README.md',
  '.github\workflows\ci.yml','examples\weather-now.asaapp'
)
$missing = @($required | Where-Object { -not (Test-Path (Join-Path $root $_)) })
Add-Result 'Required deliverables' $(if ($missing.Count -eq 0) { 'PASS' } else { 'FAIL' }) $(if ($missing.Count -eq 0) { "$($required.Count) files present" } else { "missing: $($missing -join ', ')" })

Write-Host '[QA] 5/8 launch scripts'
$scriptDetail = @()
foreach ($f in @('run.bat','install.bat')) {
    $bytes = [IO.File]::ReadAllBytes((Join-Path $root $f))
    $text = [Text.Encoding]::ASCII.GetString($bytes)
    $scriptDetail += "$f CRLF=$($text.Contains("`r`n"))"
}
foreach ($f in @('run.sh','install.sh')) {
    $text = Get-Content (Join-Path $root $f) -TotalCount 1
    $scriptDetail += "$f shebang=$($text.StartsWith('#!'))"
}
$node = 'C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Microsoft\VisualStudio\NodeJs\node.exe'
if (Test-Path $node) {
    $html = Get-Content (Join-Path $root 'wwwroot\index.html') -Raw
    $m = [regex]::Match($html, '(?s)<script>(.*?)</script>')
    $tmp = Join-Path $env:TEMP 'qa-shell.js'
    [IO.File]::WriteAllText($tmp, $m.Groups[1].Value)
    $jsOut = & $node --check $tmp 2>&1 | Out-String
    Add-Result 'Shell JavaScript syntax' $(if ($LASTEXITCODE -eq 0) { 'PASS' } else { 'FAIL' }) $(if ($LASTEXITCODE -eq 0) { 'node --check clean' } else { $jsOut })
    $scriptDetail += 'JS syntax checked'
} else { $scriptDetail += 'JS syntax check skipped (no node)' }
Add-Result 'run/install scripts' 'INFO' ($scriptDetail -join ' · ')

Write-Host '[QA] 5b/8 secret hygiene'
$secretPatterns = @(
  'sk-[A-Za-z0-9]{20,}',
  'gho_[A-Za-z0-9]{20,}',
  'xox[baprs]-[A-Za-z0-9-]{10,}',
  'AIza[0-9A-Za-z_-]{30,}',
  '-----BEGIN [A-Z ]*PRIVATE KEY-----'
)
$gitCmd = Get-Command git -ErrorAction SilentlyContinue
$gitExe = if ($gitCmd -and (Test-Path $gitCmd.Source)) { $gitCmd.Source } elseif (Test-Path 'C:\Program Files\Git\bin\git.exe') { 'C:\Program Files\Git\bin\git.exe' } else { '' }
$tracked = if ($gitExe) { & $gitExe ls-files } else { Get-ChildItem -File -Recurse | Where-Object { $_.FullName -notmatch '\\(bin|obj|dist|build|tools|rootfs)\\' } | ForEach-Object { $_.FullName.Replace("$root\", '').Replace('\', '/') } }
$secretHits = @()
foreach ($file in $tracked) {
  if ($file -eq 'qa.ps1' -or $file -eq 'docs/SECURITY_AUDIT.md') { continue }
  if ($file -match '\.(jpeg|jpg|png|pdf|dll|exe|zip)$') { continue }
  $content = Get-Content (Join-Path $root $file) -Raw -ErrorAction SilentlyContinue
  if (-not $content) { continue }
  foreach ($pattern in $secretPatterns) {
    if ([regex]::IsMatch($content, $pattern)) { $secretHits += "$file :: $pattern" }
  }
}
Add-Result 'Secret hygiene scan' $(if ($secretHits.Count -eq 0) { 'PASS' } else { 'FAIL' }) $(if ($secretHits.Count -eq 0) { 'no credential-like strings in tracked text files' } else { ($secretHits -join ' | ') })

Write-Host '[QA] 6/8 install artifacts'
$installDir = Join-Path $env:LOCALAPPDATA 'asaasinator\app'
$published = Test-Path (Join-Path $installDir 'AppHost.dll')
$proto = $false
try { $proto = [bool](reg query 'HKCU\Software\Classes\asaasinator\shell\open\command' 2>$null) } catch { }
if ($published -and $proto) { Add-Result 'Windows install (publish + protocol)' 'PASS' "$installDir; protocol registered" }
else { Add-Result 'Windows install (publish + protocol)' 'WARN' "published=$published protocol=$proto (run install.bat to complete)" }

Write-Host '[QA] 7/8 GUI smoke'
if ($SkipLaunch) {
    Add-Result 'Photino host smoke' 'SKIP' '-SkipLaunch supplied'
} else {
    $exe = Join-Path $root 'bin\Debug\net8.0\AppHost.exe'
    $log = Join-Path $env:TEMP 'qa-host.log'
    $errLog = "$log.err"
    $proc = Start-Process -FilePath $exe -PassThru -RedirectStandardOutput $log -RedirectStandardError $errLog
    Start-Sleep -Seconds 8
    $proc.Refresh()
    $alive = -not $proc.HasExited
    if ($alive) { & taskkill /T /F /PID $proc.Id 2>&1 | Out-Null }
    $stdout = if (Test-Path $log) { Get-Content $log -Raw } else { '' }
    $stderr = if (Test-Path $errLog) { Get-Content $errLog -Raw } else { '' }
    $ready = $stdout -match '"type":"hostReady"'
    $loaded = $stdout -match 'LoadRawString|Load\(file:'
    $startupOk = $alive -and $loaded -and [string]::IsNullOrWhiteSpace($stderr)
    Add-Result 'Photino startup smoke' $(if ($startupOk) { 'PASS' } else { 'FAIL' }) "alive=$alive shellLoaded=$loaded stderr=$(if([string]::IsNullOrWhiteSpace($stderr)){'none'}else{$stderr})"
    if ($ready) {
        Add-Result 'IPC hostReady observed' 'PASS' 'page bridge delivered ready and host replied'
    } else {
        Add-Result 'IPC hostReady observed' 'WARN' 'app started and loaded shell, but the WebView bridge message was not observed in this session — treat IPC readiness as untested here'
    }
}

Write-Host '[QA] 8/8 report'
$pass = @($results | Where-Object Status -eq 'PASS').Count
$fail = @($results | Where-Object Status -eq 'FAIL').Count
$warn = @($results | Where-Object Status -eq 'WARN').Count
$overall = if ($fail -eq 0) { 'PASS' } else { 'FAIL' }

$rows = foreach ($r in $results) {
    $cls = switch ($r.Status) { 'PASS' {'ok'} 'FAIL' {'bad'} 'WARN' {'warn'} default {'info'} }
    $detail = [Net.WebUtility]::HtmlEncode($r.Detail).Replace("`n", '<br>')
    "<tr><td><strong>$([Net.WebUtility]::HtmlEncode($r.Name))</strong></td><td><span class='badge $cls'>$($r.Status)</span></td><td class='detail'>$detail</td></tr>"
}

$html = @"
<!doctype html>
<html lang='en'><head><meta charset='utf-8'><title>aSaaSinator QA report</title>
<style>
:root{--bg:#f1f3f6;--card:#fff;--text:#202124;--muted:#5f6368;--line:#d9dee6;--blue:#1a73e8;--ok:#188038;--bad:#d93025;--warn:#e37400}
*{box-sizing:border-box}body{margin:0;padding:38px;background:var(--bg);color:var(--text);font-family:"Segoe UI",system-ui,sans-serif}
.wrap{max-width:1100px;margin:auto}header{display:flex;justify-content:space-between;align-items:flex-end;gap:20px;margin-bottom:26px}
h1{margin:0;font-size:27px}sub{color:var(--muted);font-size:13px}
.cards{display:grid;grid-template-columns:repeat(4,1fr);gap:14px;margin-bottom:22px}
.card{background:var(--card);border:1px solid var(--line);border-radius:12px;padding:16px;box-shadow:0 1px 3px rgba(60,64,67,.12)}
.card b{display:block;font-size:26px;margin-top:4px}.card span{font-size:11px;color:var(--muted);text-transform:uppercase;letter-spacing:.1em}
table{width:100%;border-collapse:collapse;background:var(--card);border:1px solid var(--line);border-radius:12px;overflow:hidden}
th{text-align:left;background:#f8f9fb;font-size:11px;text-transform:uppercase;letter-spacing:.1em;color:var(--muted);padding:12px}
td{padding:12px;border-top:1px solid var(--line);vertical-align:top;font-size:13px}
td:first-child{width:260px}.detail{font-family:Consolas,monospace;font-size:11.5px;color:var(--muted);line-height:1.5}
.badge{display:inline-block;padding:3px 9px;border-radius:999px;font:700 10px Consolas,monospace;letter-spacing:.08em}
.ok{background:rgba(24,128,56,.12);color:var(--ok)}.bad{background:rgba(217,48,37,.12);color:var(--bad)}
.warn{background:rgba(227,116,0,.15);color:var(--warn)}.info{background:rgba(26,115,232,.12);color:var(--blue)}
footer{margin-top:24px;color:var(--muted);font-size:11px}
</style></head><body><div class='wrap'>
<header><div><h1>aSaaSinator — QA report</h1><sub>Generated $stamp</sub></div><span class='badge $(if($overall -eq 'PASS'){'ok'}else{'bad'})'>$overall</span></header>
<div class='cards'>
<div class='card'><span>Overall</span><b>$overall</b></div>
<div class='card'><span>Passed</span><b style='color:var(--ok)'>$pass</b></div>
<div class='card'><span>Failed</span><b style='color:var(--bad)'>$fail</b></div>
<div class='card'><span>Warnings</span><b style='color:var(--warn)'>$warn</b></div>
</div>
<table><thead><tr><th>Check</th><th>Status</th><th>Details</th></tr></thead><tbody>
$($rows -join "`n")
</tbody></table>
<footer>Full product flow: offline generation → manifest validation → save/resolve URI → C# fetch → seeded storefront → payment placeholders. Backend repo was not modified.</footer>
</div></body></html>
"@
[IO.File]::WriteAllText($reportPath, $html, [Text.UTF8Encoding]::new($false))
Write-Host "[QA] Report: $reportPath ($overall; $pass pass / $fail fail / $warn warn)"
