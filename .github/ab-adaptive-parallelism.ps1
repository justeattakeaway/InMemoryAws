#! /usr/bin/env pwsh
# Temporary experiment: runs one already-built test project with TUnit's fixed parallelism,
# with --adaptive-parallelism, and with --adaptive-parallelism plus a warm --adaptive-profile,
# rotating which goes first each round, on the same runner.

param(
    [Parameter(Mandatory = $true)][string] $Project,
    [int] $Rounds = 3,
    [switch] $Coverage,
    [string] $Timeout = "5m"
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$name = [System.IO.Path]::GetFileNameWithoutExtension($Project)
$out = Join-Path ($env:RUNNER_TEMP ?? [System.IO.Path]::GetTempPath()) "ab-$name"
$profilePath = Join-Path $out "adaptive-profile.tsv"
New-Item -ItemType Directory -Force -Path $out | Out-Null
Remove-Item $profilePath -ErrorAction SilentlyContinue
$rows = @()

function Invoke-TestRun([string] $mode, [string] $round) {
    $testArgs = @(
        "--results-directory"; (Join-Path $out "$mode-$round")
        "--timeout"; $Timeout
        "--no-progress"
        "--log-level"; "Information"
    )
    if ($Coverage) {
        $testArgs += @(
            "--coverage"
            "--coverage-output-format"; "cobertura"
            "--coverage-output"; "coverage.cobertura.xml"
            "--coverage-settings"; (Join-Path $root "codecoverage.runsettings")
        )
    }
    if ($mode -ne "fixed") { $testArgs += "--adaptive-parallelism" }
    if ($mode -eq "profile") { $testArgs += @("--adaptive-profile"; $profilePath) }

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $log = & dotnet run --project $Project --configuration Release --no-build -- @testArgs 2>&1 | ForEach-Object { "$_" }
    $exit = $LASTEXITCODE
    $sw.Stop()

    $duration = ($log | Select-String -Pattern "duration:\s*(.+)$" | Select-Object -Last 1).Matches.Groups[1].Value.Trim()
    $adaptive = ($log | Select-String -Pattern "^Adaptive (parallelism|profile)" | ForEach-Object { $_.Line }) -join " "
    $row = [pscustomobject]@{ Project = $name; Round = $round; Mode = $mode; Exit = $exit; TUnit = $duration; Wall = [math]::Round($sw.Elapsed.TotalSeconds, 1); Adaptive = $adaptive }
    Write-Host "AB-RESULT $name round=$round mode=$mode exit=$exit tunit=$duration wall=$($row.Wall)s"
    if ($adaptive) { Write-Host "AB-ADAPTIVE $name round=$round mode=$mode $adaptive" }
    if ($exit -ne 0) { $log | Select-Object -Last 60 | Write-Host }
    return $row
}

# Untimed: fills the profile, as a cache restored from an earlier CI run would.
$rows += Invoke-TestRun "profile" "prime"
if (Test-Path $profilePath) { Write-Host "AB-PROFILE $((Get-Item $profilePath).Length) bytes, $((Get-Content $profilePath).Count) lines" }

$order = @("fixed", "adaptive", "profile")
foreach ($round in 1..$Rounds) {
    $shift = ($round - 1) % $order.Count
    $modes = $order[$shift..($order.Count - 1)] + $(if ($shift -gt 0) { $order[0..($shift - 1)] } else { @() })
    foreach ($mode in $modes) { $rows += Invoke-TestRun $mode "$round" }
}

if ($env:GITHUB_STEP_SUMMARY) {
    $md = @("### $name ($env:RUNNER_OS)", "", "| Round | Mode | Exit | TUnit duration | Wall (s) |", "|---|---|---|---|---|")
    $md += $rows | ForEach-Object { "| $($_.Round) | $($_.Mode) | $($_.Exit) | $($_.TUnit) | $($_.Wall) |" }
    $md += ""
    $md += $rows | Where-Object Adaptive | ForEach-Object { "- round $($_.Round) $($_.Mode): $($_.Adaptive)" }
    $md += ""
    $md -join "`n" | Out-File -FilePath $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8
}
