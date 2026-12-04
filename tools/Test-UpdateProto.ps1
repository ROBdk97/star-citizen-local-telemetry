#Requires -Version 7
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'GameChannels.ps1')
$root = Join-Path ([IO.Path]::GetTempPath()) ("sc-proto-test-" + [guid]::NewGuid().ToString('N'))
$created = $false
try {
    New-Item -Path $root -ItemType Directory -ErrorAction Stop | Out-Null
    $created = $true
    $key = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
        [Text.Encoding]::UTF8.GetBytes('90a491d362c2c76fef086080e00b1f0ff0b79917 protobuf==7.36.2')))
    $occupied = Join-Path $root "sc_make_proto-$key"
    New-Item -Path $occupied -ItemType Directory -ErrorAction Stop | Out-Null
    $sentinel = Join-Path $occupied 'keep.txt'
    [IO.File]::WriteAllText($sentinel, 'keep')

    function Invoke-WebRequest { throw 'Unexpected network request' }
    try {
        & (Join-Path $PSScriptRoot 'Update-Proto.ps1') -CachePath $root -SkipBuild
        throw 'An occupied cache should have been rejected.'
    }
    catch {
        if ($_.Exception.Message -notmatch 'incomplete or already exists') { throw }
    }
    if ([IO.File]::ReadAllText($sentinel) -ne 'keep') { throw 'Existing cache contents were changed.' }
    Write-Host 'Occupied cache was rejected without changing its contents.'

    $live = Join-Path $root 'install\LIVE\Bin64'
    $ptu = Join-Path $root 'install\PTU\Bin64'
    New-Item -Path $live, $ptu -ItemType Directory -Force | Out-Null
    $liveExe = Join-Path $live 'StarCitizen.exe'
    $ptuExe = Join-Path $ptu 'StarCitizen.exe'
    [IO.File]::WriteAllText($liveExe, 'LIVE')
    [IO.File]::WriteAllText($ptuExe, 'PTU')
    $install = Join-Path $root 'install'
    if ((Get-ChannelExecutable 'PTU' $install) -ne $ptuExe -or
        (Get-ChannelExecutable 'LIVE' (Join-Path $install 'LIVE')) -ne $liveExe -or
        (Get-ChannelExecutable 'PTU' $ptuExe) -ne $ptuExe) {
        throw 'Channel executable selection failed.'
    }
    try {
        Get-ChannelExecutable 'LIVE' $ptuExe
        throw 'A mismatched executable should be rejected.'
    }
    catch {
        if ($_.Exception.Message -notmatch 'executable not found') { throw }
    }
    try {
        Get-ChannelExecutable 'EPTU' $install
        throw 'A missing channel should be rejected.'
    }
    catch {
        if ($_.Exception.Message -notmatch 'executable not found') { throw }
    }

    $extractor = Join-Path $root 'extractor'
    New-Item -Path $extractor -ItemType Directory | Out-Null
    @'
from pathlib import Path
def build(executable):
    channel = Path(executable).parent.parent.name
    actions = "" if channel == "LIVE" else """
  rpc TriggerGameAction(A) returns (B);
  rpc ListTriggerableActions(A) returns (B);"""
    return "1.2.3.4", f"""syntax = "proto3";
package sc.game.telemetry.v1;
// Compatible with: StarCitizen.exe file version 1.2.3.4 ({channel}).
service GameTelemetryService {{
  rpc TelemetryStream(A) returns (B);{actions}
}}
"""
'@ | Set-Content -LiteralPath (Join-Path $extractor 'make_proto.py')
    $target = Join-Path $PSScriptRoot '..\src\ROBdk97.ScLocalTelemetry\Protos\sc_telemetry_types.proto'
    $before = (Get-FileHash -LiteralPath $target).Hash
    $output = & (Join-Path $PSScriptRoot 'Update-Proto.ps1') -Channel PTU -InstallationPath $install `
        -MakeProtoPath $extractor -Python (Get-Command python -ErrorAction Stop).Source -SkipBuild -WhatIf 6>&1
    if (($output -join "`n") -notmatch 'PTU:.*PTU' -or (Get-FileHash -LiteralPath $target).Hash -ne $before) {
        throw 'PTU preview did not use the selected executable or changed the schema.'
    }
    try {
        & (Join-Path $PSScriptRoot 'Update-Proto.ps1') -Channel LIVE -InstallationPath $install `
            -MakeProtoPath $extractor -Python (Get-Command python -ErrorAction Stop).Source -SkipBuild -WhatIf
        throw 'A telemetry-only schema should not replace the bundled schema.'
    }
    catch {
        if ($_.Exception.Message -notmatch 'required by the current library') { throw }
    }
    $export = Join-Path $root 'live.proto'
    & (Join-Path $PSScriptRoot 'Update-Proto.ps1') -Channel LIVE -InstallationPath $install `
        -MakeProtoPath $extractor -Python (Get-Command python -ErrorAction Stop).Source -ExportPath $export -WhatIf
    if (Test-Path -LiteralPath $export) { throw 'WhatIf must not create the exported schema.' }
    & (Join-Path $PSScriptRoot 'Update-Proto.ps1') -Channel LIVE -InstallationPath $install `
        -MakeProtoPath $extractor -Python (Get-Command python -ErrorAction Stop).Source -ExportPath $export
    if ((Get-Content -LiteralPath $export -Raw) -notmatch '\(LIVE\)' -or
        (Get-FileHash -LiteralPath $target).Hash -ne $before) {
        throw 'LIVE export did not preserve the selected channel and bundled schema.'
    }
    try {
        & (Join-Path $PSScriptRoot 'Update-Proto.ps1') -Channel LIVE -InstallationPath $install `
            -MakeProtoPath $extractor -Python (Get-Command python -ErrorAction Stop).Source -ExportPath $export
        throw 'An existing export must not be overwritten.'
    }
    catch {
        if ($_.Exception.Message -notmatch 'destination already exists') { throw }
    }
    Write-Host 'Channel selection and PTU extraction preview passed.'
}
finally {
    if ($created) { Remove-Item -LiteralPath $root -Recurse -Force }
}
