#Requires -Version 7
<#
.SYNOPSIS
    Updates the library's Star Citizen telemetry protobuf schema.

.DESCRIPTION
    Replaces src\ROBdk97.ScLocalTelemetry\Protos\sc_telemetry_types.proto with a schema
    extracted from StarCitizen.exe by sc_make_proto (https://github.com/Purzifal/sc_make_proto),
    validates it, shows the diff and rebuilds the library so incompatible changes surface as
    compile errors in TelemetryMapper.cs.

    Without parameters the script downloads sc_make_proto (pinned to -MakeProtoRef) into
    -CachePath (default: .tools\sc_make_proto in the repository, git-ignored), creates a Python
    virtual environment there with the pinned protobuf package, and runs make_proto.py. This
    needs Python 3 on PATH and the game running (make_proto.py waits for StarCitizen.exe).

    With -Channel, it extracts the selected installed executable without running the game.
    -ExportPath writes the schema separately rather than updating the library.

    Alternatively pass an already extracted file with -Source, or your own sc_make_proto
    checkout with -MakeProtoPath.

.EXAMPLE
    .\tools\Update-Proto.ps1

.EXAMPLE
    .\tools\Update-Proto.ps1 -Source D:\SC-Telemetry\sc_telemetry_5.0.202.10025.proto

.EXAMPLE
    .\tools\Update-Proto.ps1 -Channel PTU -InstallationPath C:\Games\StarCitizen

.EXAMPLE
    .\tools\Update-Proto.ps1 -Channel LIVE -ExportPath "$env:TEMP\live-telemetry.proto"

.EXAMPLE
    .\tools\Update-Proto.ps1 -MakeProtoPath D:\SC-Telemetry\sc_make_proto -Python D:\SC-Telemetry\.venv\Scripts\python.exe
#>
[CmdletBinding(DefaultParameterSetName = 'Download', SupportsShouldProcess)]
param(
    [Parameter(ParameterSetName = 'Download')]
    [string] $CachePath,

    [Parameter(ParameterSetName = 'Download')]
    [string] $MakeProtoRef = '90a491d362c2c76fef086080e00b1f0ff0b79917',

    [Parameter(ParameterSetName = 'Download')]
    [string] $ProtobufVersion = '7.36.2',

    [Parameter(ParameterSetName = 'Download')]
    [Parameter(ParameterSetName = 'MakeProto')]
    [ValidateSet('LIVE', 'PTU', 'EPTU', 'TECH-PREVIEW', 'HOTFIX')]
    [string] $Channel,

    [Parameter(ParameterSetName = 'Download')]
    [Parameter(ParameterSetName = 'MakeProto')]
    [string] $InstallationPath,

    [Parameter(ParameterSetName = 'Download')]
    [Parameter(ParameterSetName = 'MakeProto')]
    [string] $ExportPath,

    [Parameter(Mandatory, ParameterSetName = 'Source')]
    [string] $Source,

    [Parameter(Mandatory, ParameterSetName = 'MakeProto')]
    [string] $MakeProtoPath,

    [Parameter(ParameterSetName = 'MakeProto')]
    [Parameter(ParameterSetName = 'Download')]
    [string] $Python = 'python',

    [switch] $SkipBuild
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$target = Join-Path $repoRoot 'src\ROBdk97.ScLocalTelemetry\Protos\sc_telemetry_types.proto'
$project = Join-Path $repoRoot 'src\ROBdk97.ScLocalTelemetry\ROBdk97.ScLocalTelemetry.csproj'
. (Join-Path $PSScriptRoot 'GameChannels.ps1')

if ($InstallationPath -and -not $Channel) { throw '-InstallationPath requires -Channel.' }
if ($ExportPath -and -not $Channel) { throw '-ExportPath requires -Channel.' }
$channelExecutable = if ($Channel) { Get-ChannelExecutable -Channel $Channel -InstallationPath $InstallationPath }

function Get-SchemaVersion([string] $Text, [string] $FileName) {
    if ($Text -match 'file version\s+([\d.]+\d)') { return $Matches[1] }
    if ($FileName -match '_(\d+(?:\.\d+)+)\.proto$') { return $Matches[1] }
    return 'unknown'
}

if ($PSCmdlet.ParameterSetName -eq 'Download') {
    if (-not $CachePath) { $CachePath = Join-Path $repoRoot '.tools\sc_make_proto' }
    $CachePath = [IO.Path]::GetFullPath($CachePath)
    $cacheKey = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
        [Text.Encoding]::UTF8.GetBytes("$MakeProtoRef protobuf==$ProtobufVersion")))
    $toolPath = Join-Path $CachePath "sc_make_proto-$cacheKey"
    $refFile = Join-Path $toolPath '.ref'
    $venvPython = Join-Path $toolPath '.venv\Scripts\python.exe'
    $ready = (Test-Path $venvPython) -and (Test-Path $refFile) -and
        ((Get-Content $refFile -Raw).Trim() -eq "$MakeProtoRef protobuf==$ProtobufVersion")

    if (-not $ready) {
        if (Test-Path -LiteralPath $toolPath) {
            throw "The tool cache '$toolPath' is incomplete or already exists. Choose another -CachePath or inspect it before removing it."
        }
        if (-not $PSCmdlet.ShouldProcess($toolPath, "Download sc_make_proto $MakeProtoRef and install protobuf==$ProtobufVersion")) { return }
        if (-not (Get-Command $Python -ErrorAction SilentlyContinue)) { throw "Python '$Python' was not found. Install Python 3 or pass -Python <path to python.exe>." }

        New-Item $CachePath -ItemType Directory -Force | Out-Null
        $extract = Join-Path $CachePath (".sc_make_proto-" + [guid]::NewGuid().ToString('N'))
        $zip = Join-Path $extract 'source.zip'
        $createdExtract = $false
        try {
            New-Item -Path $extract -ItemType Directory -ErrorAction Stop | Out-Null
            $createdExtract = $true
            Write-Host "Downloading sc_make_proto $MakeProtoRef..."
            Invoke-WebRequest "https://github.com/Purzifal/sc_make_proto/archive/$MakeProtoRef.zip" -OutFile $zip
            Expand-Archive $zip (Join-Path $extract 'source')
            $content = Get-ChildItem (Join-Path $extract 'source') -Directory | Select-Object -First 1
            if (-not $content -or -not (Test-Path (Join-Path $content.FullName 'make_proto.py'))) { throw 'The downloaded archive does not contain make_proto.py.' }

            [IO.Directory]::Move($content.FullName, $toolPath)
        }
        finally {
            if ($createdExtract) { Remove-Item -LiteralPath $extract -Recurse -Force }
        }

        Write-Host 'Creating the Python environment...'
        & $Python -m venv (Join-Path $toolPath '.venv')
        if ($LASTEXITCODE -ne 0) { throw "Creating the virtual environment failed with exit code $LASTEXITCODE." }
        & $venvPython -m pip install --disable-pip-version-check --quiet "protobuf==$ProtobufVersion"
        if ($LASTEXITCODE -ne 0) { throw "Installing protobuf failed with exit code $LASTEXITCODE." }
        Set-Content $refFile "$MakeProtoRef protobuf==$ProtobufVersion"
    }

    $MakeProtoPath = $toolPath
    $Python = $venvPython
}

if ($channelExecutable) {
    $script = Join-Path $MakeProtoPath 'make_proto.py'
    if (-not (Test-Path -LiteralPath $script -PathType Leaf)) { throw "make_proto.py not found in '$MakeProtoPath'." }
    $temporary = Join-Path ([IO.Path]::GetTempPath()) ("sc-channel-proto-" + [guid]::NewGuid().ToString('N'))
    $createdTemporary = $false
    try {
        New-Item -Path $temporary -ItemType Directory -ErrorAction Stop -WhatIf:$false | Out-Null
        $createdTemporary = $true
        $sourceFile = Join-Path $temporary 'schema.proto'
        & $Python (Join-Path $PSScriptRoot 'Extract-ChannelProto.py') $script $channelExecutable $sourceFile
        if ($LASTEXITCODE -ne 0) { throw "Schema extraction failed with exit code $LASTEXITCODE for '$channelExecutable'." }
        $Source = $sourceFile
        $text = Get-Content -LiteralPath $Source -Raw
    }
    finally {
        if ($createdTemporary) { Remove-Item -LiteralPath $temporary -Recurse -Force -WhatIf:$false }
    }
}
elseif ($PSCmdlet.ParameterSetName -in 'MakeProto', 'Download') {
    if (-not (Get-Process StarCitizen -ErrorAction SilentlyContinue)) { Write-Host 'Waiting for StarCitizen.exe to start (make_proto.py reads the running game)...' }
    $script = Join-Path $MakeProtoPath 'make_proto.py'
    if (-not (Test-Path $script)) { throw "make_proto.py not found in '$MakeProtoPath'." }
    $started = Get-Date
    Push-Location $MakeProtoPath
    try {
        & $Python $script
        if ($LASTEXITCODE -ne 0) { throw "make_proto.py failed with exit code $LASTEXITCODE (is StarCitizen.exe running?)." }
    }
    finally { Pop-Location }
    $Source = Get-ChildItem $MakeProtoPath -Filter 'sc_telemetry_*.proto' -File |
        Where-Object LastWriteTime -ge $started.AddSeconds(-5) |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1 -ExpandProperty FullName
    if (-not $Source) { throw "make_proto.py did not write a new sc_telemetry_*.proto in '$MakeProtoPath'." }
}

if (-not $channelExecutable) {
    $Source = (Resolve-Path $Source).Path
    $text = Get-Content $Source -Raw
}
foreach ($required in 'syntax\s*=\s*"proto3"', 'package\s+sc\.game\.telemetry\.v1\s*;', 'service\s+GameTelemetryService\b',
                      'rpc\s+TelemetryStream\b') {
    if ($text -notmatch $required) { throw "'$Source' does not look like the telemetry schema (missing /$required/)." }
}

$newVersion = Get-SchemaVersion $text (Split-Path $Source -Leaf)
if ($ExportPath) {
    $destination = [IO.Path]::GetFullPath($ExportPath)
    if (Test-Path -LiteralPath $destination) { throw "Export destination already exists: '$destination'." }
    Write-Host "Exporting $Channel schema $newVersion from $channelExecutable."
    if ($PSCmdlet.ShouldProcess($destination, 'Export channel telemetry schema')) {
        $stream = [IO.File]::Open($destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        try {
            $writer = [IO.StreamWriter]::new($stream, [Text.UTF8Encoding]::new($false))
            try { $writer.Write($text) }
            finally { $writer.Dispose() }
        }
        finally { $stream.Dispose() }
    }
    return
}

foreach ($required in 'rpc\s+TriggerGameAction\b', 'rpc\s+ListTriggerableActions\b') {
    if ($text -notmatch $required) {
        throw "The selected schema is missing /$required/ required by the current library; it was not applied. Use -Channel <name> -ExportPath <new file> to export it separately."
    }
}

$oldText = Get-Content $target -Raw
$oldVersion = Get-SchemaVersion $oldText ''
Write-Host "Current schema: $oldVersion"
Write-Host "New schema:     $newVersion $(if ($channelExecutable) { "($Channel`: $channelExecutable)" } else { "($Source)" })"

if ($oldText -eq $text) {
    Write-Host 'The schema is unchanged.'
    return
}
elseif ($PSCmdlet.ShouldProcess($target, 'Replace telemetry schema')) {
    Set-Content $target $text -NoNewline
    $schemaFile = Join-Path $repoRoot 'src\ROBdk97.ScLocalTelemetry\Protocol\TelemetrySchema.cs'
    if ($newVersion -match '^\d+\.\d+\.\d+\.\d+$') {
        $schemaText = Get-Content $schemaFile -Raw
        $schemaText = $schemaText -replace 'BundledGameVersion \{ get; \} = new\([\d, ]+\);', "BundledGameVersion { get; } = new($($newVersion -replace '\.', ', '));"
        Set-Content $schemaFile $schemaText -NoNewline
    }
    git -C $repoRoot --no-pager diff --stat -- $target $schemaFile
}

if (-not $SkipBuild -and -not $WhatIfPreference) {
    dotnet build $project
    if ($LASTEXITCODE -ne 0) {
        throw 'Build failed. Update the Models files and Protocol\TelemetryMapper.cs for the schema changes shown above.'
    }
}

Write-Host @"

Next steps:
  - Review the diff: git diff -- src/ROBdk97.ScLocalTelemetry/Protos
  - Map new or changed fields in Models\ and Protocol\TelemetryMapper.cs.
  - Update documentation and regenerate Actions\GameActions.cs when the action catalog changes (TelemetrySchema.cs is updated automatically).
  - New public API needs entries in PublicAPI.Unshipped.txt (see CONTRIBUTING.md).
  - Add a CHANGELOG.md entry.
  - Run: dotnet test --solution .\ROBdk97.ScLocalTelemetry.slnx -c Release
"@
