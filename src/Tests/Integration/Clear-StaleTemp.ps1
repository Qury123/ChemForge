#Requires -Version 5.1
<#
.SYNOPSIS
    清理端到端验收留下的临时目录（%TEMP%\cf_e2e_*），以及残留的 /isolate 配置。

.DESCRIPTION
    Run-IntegrationTests.ps1 已经会在通过时自动删除本次目录、失败时最多保留 -KeepRuns 份。
    这个脚本用于手动兜底：历史遗留、异常中断、或想立刻腾空间时跑一次。

    -WhatIf 只统计不删除。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File src\Tests\Integration\Clear-StaleTemp.ps1 -WhatIf

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File src\Tests\Integration\Clear-StaleTemp.ps1
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    # 只删这么久以前的；0 = 全删
    [int]$OlderThanDays = 0,
    # 保留最近几份（无论如何不删）
    [int]$Keep = 0,
    # 顺带清理 HKCU 下的 /isolate 配置（CFE2E 保留）
    [switch]$SkipIsolateProfiles
)

$ErrorActionPreference = 'Stop'

$dirs = @(Get-ChildItem -Path $env:TEMP -Directory -Filter 'cf_e2e_*' -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending |
    Select-Object -Skip $Keep |
    Where-Object { $OlderThanDays -le 0 -or $_.LastWriteTime -lt (Get-Date).AddDays(-$OlderThanDays) })

$freed = 0
foreach ($d in $dirs) {
    $size = (Get-ChildItem -Path $d.FullName -Recurse -File -ErrorAction SilentlyContinue |
        Measure-Object -Property Length -Sum).Sum
    if (-not $size) { $size = 0 }
    if ($PSCmdlet.ShouldProcess($d.FullName, ('删除（{0:N0} MB）' -f ($size / 1MB)))) {
        Remove-Item -Path $d.FullName -Recurse -Force -ErrorAction Continue
    }
    $freed += $size
}

Write-Host ''
Write-Host ("临时目录：命中 {0} 份，累计 {1:N1} GB{2}" -f $dirs.Count, ($freed / 1GB), $(if ($WhatIfPreference) { '（-WhatIf，未删除）' } else { '，已删除' })) -ForegroundColor Cyan

if (-not $SkipIsolateProfiles) {
    $base = 'HKCU:\Software\AppDataLow\Software\Autodesk\AutoCAD\R25.0\CoreUser'
    if (Test-Path $base) {
        $stale = @(Get-ChildItem $base -ErrorAction SilentlyContinue |
            Where-Object { $_.PSChildName -like 'CF*' -and $_.PSChildName -ne 'CFE2E' })
        foreach ($key in $stale) {
            if ($PSCmdlet.ShouldProcess($key.PSPath, '删除 /isolate 配置')) {
                Remove-Item -Path $key.PSPath -Recurse -Force -ErrorAction Continue
            }
        }
        Write-Host ("隔离配置：清理 {0} 项（CFE2E 保留）" -f $stale.Count) -ForegroundColor Cyan
    }
}
