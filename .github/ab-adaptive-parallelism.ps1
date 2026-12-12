#! /usr/bin/env pwsh
# Temporary experiment: runs one already-built test project with TUnit's fixed parallelism
# and with --adaptive-parallelism, alternating which goes first each round, on the same runner.

param(
    [Parameter(Mandatory = $true)][string] $Project,
    [int] $Rounds = 4,
    [switch] $Coverage,
    [string] $Timeout = "5m"
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$name = [System.IO.Path]::GetFileNameWithoutExtension($Project)
$out = Join-Path ($env:RUNNER_TEMP ?? [System.IO.Path]::GetTempPath()) "ab-$name"
$rows = @()

foreach ($round in 1..$Rounds) {
    $modes = if ($round % 2 -eq 1) { @("fixed", "adaptive") } else { @("adaptive", "fixed") }
    foreach ($mode in $modes) {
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
        if ($mode -eq "adaptive") { $testArgs += "--adaptive-parallelism" }

        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $log = & dotnet run --project $Project --configuration Release --no-build -- @testArgs 2>&1 | ForEach-Object { "$_" }
        $exit = $LASTEXITCODE
        $sw.Stop()

        $duration = ($log | Select-String -Pattern "duration:\s*(.+)$" | Select-Object -Last 1).Matches.Groups[1].Value.Trim()
        $adaptive = ($log | Select-String -Pattern "^Adaptive parallelism" | ForEach-Object { $_.Line }) -join " "
        $row = [pscustomobject]@{ Project = $name; Round = $round; Mode = $mode; Exit = $exit; TUnit = $duration; Wall = [math]::Round($sw.Elapsed.TotalSeconds, 1); Adaptive = $adaptive }
        $rows += $row
        Write-Host "AB-RESULT $name round=$round mode=$mode exit=$exit tunit=$duration wall=$($row.Wall)s"
        if ($adaptive) { Write-Host "AB-ADAPTIVE $name round=$round $adaptive" }
        if ($exit -ne 0) { $log | Select-Object -Last 60 | Write-Host }
    }
}

if ($env:GITHUB_STEP_SUMMARY) {
    $md = @("### $name ($env:RUNNER_OS)", "", "| Round | Mode | Exit | TUnit duration | Wall (s) |", "|---|---|---|---|---|")
    $md += $rows | ForEach-Object { "| $($_.Round) | $($_.Mode) | $($_.Exit) | $($_.TUnit) | $($_.Wall) |" }
    $md += ""
    $md += $rows | Where-Object Adaptive | ForEach-Object { "- round $($_.Round): $($_.Adaptive)" }
    $md += ""
    $md -join "`n" | Out-File -FilePath $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8
}
