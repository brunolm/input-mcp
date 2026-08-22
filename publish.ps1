<#
.SYNOPSIS
    Publishes input-mcp into publish\, the path MCP clients launch.

.DESCRIPTION
    A connected server holds publish\input-mcp.exe and input-mcp.dll open, so publishing fails on a
    file lock while it is running. Disconnect the "input" server in your MCP client first, or pass
    -Force to stop the process before publishing.

.EXAMPLE
    .\publish.ps1

.EXAMPLE
    .\publish.ps1 -Force
#>
[CmdletBinding()]
param(
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = $PSScriptRoot
$project = Join-Path $root 'src\InputMcp'
$output = Join-Path $root 'publish'
$exe = Join-Path $output 'input-mcp.exe'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET SDK is not on PATH. Install it, or open a shell where "dotnet" resolves.'
}

$running = @(Get-Process -Name 'input-mcp' -ErrorAction SilentlyContinue)

if ($running -and -not $Force) {
    Write-Host "input-mcp is running (PID $($running.Id -join ', ')) and holds the output files open." -ForegroundColor Yellow
    Write-Host 'Disconnect the "input" server in your MCP client, then run this again.'
    Write-Host 'Or run: .\publish.ps1 -Force'
    exit 1
}

if ($running) {
    Write-Host "Stopping input-mcp (PID $($running.Id -join ', '))." -ForegroundColor Yellow
    $running | Stop-Process -Force

    # The handles outlive process exit by a moment, and publishing into them fails if it starts too soon.
    Start-Sleep -Milliseconds 500
}

$previous = if (Test-Path $exe) { (Get-Item $exe).LastWriteTime } else { $null }

dotnet publish $project -c Release -o $output

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$published = Get-Item $exe

$commit = try { (& git -C $root rev-parse --short HEAD) } catch { $null }
$dirty = try { [bool](& git -C $root status --porcelain) } catch { $false }

Write-Host ''
Write-Host 'Published' -ForegroundColor Green
Write-Host "  path     $($published.FullName)"
Write-Host "  built    $($published.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))"

if ($previous) {
    Write-Host "  replaced $($previous.ToString('yyyy-MM-dd HH:mm:ss'))"
}

if ($commit) {
    $suffix = if ($dirty) { ' (with uncommitted changes)' } else { '' }
    Write-Host "  commit   $commit$suffix"
}

Write-Host ''
Write-Host 'Reconnect the "input" server in your MCP client to load it.' -ForegroundColor Cyan
