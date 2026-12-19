#Requires -Version 7
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Get-ActionSourceVersion.ps1')
. (Join-Path $PSScriptRoot 'GameChannels.ps1')

if ($IsWindows) {
    $currentExecutable = [Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
    if ((Get-ExecutableFileVersion -Path $currentExecutable) -notmatch '^\d+\.\d+\.\d+\.\d+$') {
        throw 'Executable file version was not read as a four-part version.'
    }
}

function Get-NetTCPConnection {
    [CmdletBinding()]
    param($State, $LocalPort)
    if ($script:failLookup) { throw 'Access denied' }
    return $script:listeners
}

function Get-Process {
    [CmdletBinding()]
    param($Id)
    return $script:process
}

function Get-ExecutableFileVersion {
    param($Path)
    if ($Path -ne 'C:\Game\LIVE\Bin64\StarCitizen.exe') { throw 'Unexpected executable' }
    return '4.10.201.48085'
}

if ($IsWindows) {
    $script:listeners = @([pscustomobject]@{ OwningProcess = 42 })
    $script:process = [pscustomobject]@{ ProcessName = 'StarCitizen'; Path = 'C:\Game\LIVE\Bin64\StarCitizen.exe' }
    if ((Get-ActionSourceVersion 'http://127.0.0.1:2942') -ne '4.10.201.48085') {
        throw 'Local game listener version was not read.'
    }
    if ($null -ne (Get-ActionSourceVersion 'http://example.com:2942')) {
        throw 'A remote endpoint must not use a local executable version.'
    }
    if ((Get-VerifiedActionChannelExecutable 'http://127.0.0.1:2942' 'LIVE') -ne $script:process.Path) {
        throw 'Matching channel listener was not selected.'
    }
    try {
        Get-VerifiedActionChannelExecutable 'http://127.0.0.1:2942' 'PTU'
        throw 'A mismatched channel should be rejected.'
    }
    catch {
        if ($_.Exception.Message -notmatch "not 'PTU'") { throw }
    }
    try {
        Get-VerifiedActionChannelExecutable 'http://example.com:2942' 'LIVE'
        throw 'A remote listener should not be verified.'
    }
    catch {
        if ($_.Exception.Message -notmatch 'Cannot verify') { throw }
    }
    $script:listeners += [pscustomobject]@{ OwningProcess = 43 }
    if ($null -ne (Get-ActionSourceVersion 'http://localhost:2942')) {
        throw 'Ambiguous listeners must not select a version.'
    }
    $script:listeners = @([pscustomobject]@{ OwningProcess = 42 })
    $script:process = [pscustomobject]@{ ProcessName = 'Other'; Path = 'C:\Game\Other.exe' }
    if ($null -ne (Get-ActionSourceVersion 'http://127.0.0.1:2942')) {
        throw 'A non-game listener must not supply a version.'
    }
    $script:failLookup = $true
    if ($null -ne (Get-ActionSourceVersion 'http://127.0.0.1:2942')) {
        throw 'An inaccessible listener must leave the version unknown.'
    }

    $root = Join-Path ([IO.Path]::GetTempPath()) ("sc-action-channel-test-" + [guid]::NewGuid().ToString('N'))
    $created = $false
    try {
        New-Item -Path $root -ItemType Directory -ErrorAction Stop | Out-Null
        $created = $true
        $bin = Join-Path $root 'LIVE\Bin64'
        New-Item -Path $bin -ItemType Directory -Force | Out-Null
        $gameExe = Join-Path $bin 'StarCitizen.exe'
        Copy-Item -LiteralPath ([Diagnostics.Process]::GetCurrentProcess().MainModule.FileName) -Destination $gameExe
        $env:ACTION_TEST_EXE = $gameExe
        $env:ACTION_TEST_SCRIPT = Join-Path $PSScriptRoot 'Update-Actions.ps1'
        $command = @'
function Get-NetTCPConnection {
    [CmdletBinding()] param($State, $LocalPort)
    [pscustomobject]@{ OwningProcess = 42 }
}
function Get-Process {
    [CmdletBinding()] param($Id)
    [pscustomobject]@{ ProcessName = 'StarCitizen'; Path = $env:ACTION_TEST_EXE }
}
function dotnet {
    $global:actionDotnetCalled = $true
    if ($args -notcontains '--channel' -or $args -notcontains 'LIVE' -or
        $args -notcontains '--executable-version' -or $args -notcontains '--check' -or
        $args -contains '--proto') { $global:LASTEXITCODE = 1; return }
    $global:LASTEXITCODE = 0
    Write-Host 'Channel arguments forwarded to generator.'
}
$global:actionDotnetCalled = $false
& $env:ACTION_TEST_SCRIPT -Channel LIVE -WhatIf
if ($global:actionDotnetCalled) { throw 'WhatIf must not run the generator or formatter.' }
& $env:ACTION_TEST_SCRIPT -Channel LIVE -Check
'@
        $output = & pwsh -NoProfile -Command $command 2>&1
        if ($LASTEXITCODE -ne 0 -or ($output -join "`n") -notmatch 'Channel arguments forwarded') {
            throw "Channel script did not forward the verified listener: $output"
        }
    }
    finally {
        if ($created) { Remove-Item -LiteralPath $root -Recurse -Force }
        Remove-Item Env:\ACTION_TEST_EXE, Env:\ACTION_TEST_SCRIPT -ErrorAction SilentlyContinue
    }
}
else {
    if ($null -ne (Get-ActionSourceVersion 'http://127.0.0.1:2942')) {
        throw 'Automatic listener inspection is Windows-only.'
    }
}
Write-Host 'Action source version detection checks passed.'
