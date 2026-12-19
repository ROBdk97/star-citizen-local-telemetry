#Requires -Version 7
<#
.SYNOPSIS
    Regenerates src\ROBdk97.ScLocalTelemetry\Actions\GameActions.cs from the running game.

.DESCRIPTION
    Runs tools\GameActionsGenerator, which only calls ListTriggerableActions (it never
    triggers an action), prints added/removed/changed actions and rewrites GameActions.cs.
    For a local endpoint, reads the listening StarCitizen.exe file version when available.
    The telemetry service does not verify the version. The game must be running with telemetry enabled.
    When -Channel is supplied, the local listener must be identified in that channel's folder.

.EXAMPLE
    .\tools\Update-Actions.ps1

.EXAMPLE
    .\tools\Update-Actions.ps1 -Check

.EXAMPLE
    .\tools\Update-Actions.ps1 -Channel LIVE -Check

.EXAMPLE
    .\tools\Update-Actions.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string] $Address = 'http://127.0.0.1:2942',
    [ValidateSet('LIVE', 'PTU', 'EPTU', 'TECH-PREVIEW', 'HOTFIX')]
    [string] $Channel,
    [string] $Version,
    [switch] $Check
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$generator = Join-Path $PSScriptRoot 'GameActionsGenerator\GameActionsGenerator.csproj'
$output = Join-Path $repoRoot 'src\ROBdk97.ScLocalTelemetry\Actions\GameActions.cs'
. (Join-Path $PSScriptRoot 'Get-ActionSourceVersion.ps1')
. (Join-Path $PSScriptRoot 'GameChannels.ps1')

if ($Channel) {
    $executable = Get-VerifiedActionChannelExecutable -Address $Address -Channel $Channel
    Write-Host "Selected channel: $Channel ($executable)."
}

$arguments = @('--output', $output, '--address', $Address)
if ($Channel) { $arguments += @('--channel', $Channel) }
if ($PSBoundParameters.ContainsKey('Version')) {
    $arguments += @('--version', $Version)
}
elseif ($version = Get-ActionSourceVersion -Address $Address) {
    Write-Host "Local listener executable file version: $version (not verified by the telemetry service)."
    $arguments += @('--executable-version', $version)
}
else {
    Write-Warning 'Could not identify the local game listener; the catalog version will be unknown.'
}
if ($Check) { $arguments += '--check' }

if ($Check -or $PSCmdlet.ShouldProcess($output, 'Regenerate game actions and update public API records')) {
    dotnet run -c Release --project $generator -- @arguments
    $exitCode = $LASTEXITCODE
    if ($exitCode -eq 0 -and -not $Check) {
        # GameActions constants are public API: record added (RS0016) and removed (RS0017) ones.
        $library = Join-Path $repoRoot 'src\ROBdk97.ScLocalTelemetry\ROBdk97.ScLocalTelemetry.csproj'
        dotnet format analyzers $library --diagnostics RS0016 RS0017 --severity info
        $exitCode = $LASTEXITCODE
        git -C $repoRoot --no-pager diff --stat -- $output (Join-Path $repoRoot 'src\ROBdk97.ScLocalTelemetry\PublicAPI.Unshipped.txt')
    }
}
else {
    $exitCode = 0
}
exit $exitCode
