function Get-GameChannelFromExecutable {
    param([string] $Path)

    if (-not $Path -or [IO.Path]::GetFileName($Path) -ine 'StarCitizen.exe') { return $null }
    $bin = [IO.Path]::GetDirectoryName($Path)
    if (-not $bin -or [IO.Path]::GetFileName($bin) -ine 'Bin64') { return $null }
    $channelDirectory = [IO.Path]::GetDirectoryName($bin)
    if (-not $channelDirectory) { return $null }
    return [IO.Path]::GetFileName($channelDirectory)
}

function Get-VerifiedActionChannelExecutable {
    param([string] $Address, [string] $Channel)

    $executable = Get-ActionSourceExecutable -Address $Address
    if (-not $executable) {
        throw "Cannot verify the '$Channel' listener at '$Address'. Start that channel locally with telemetry enabled."
    }
    $actualChannel = Get-GameChannelFromExecutable $executable
    if ($actualChannel -ine $Channel) {
        throw "The listener at '$Address' is '$actualChannel', not '$Channel' ($executable)."
    }
    return $executable
}

function Get-ChannelExecutable {
    param([string] $Channel, [string] $InstallationPath)

    if ($InstallationPath) {
        $path = [IO.Path]::GetFullPath($InstallationPath.Trim().Trim('"'))
        if ([IO.Path]::GetFileName($path) -ieq 'StarCitizen.exe') {
            $candidate = $path
        }
        elseif ([IO.Path]::GetFileName($path.TrimEnd([IO.Path]::DirectorySeparatorChar)) -ieq $Channel) {
            $candidate = Join-Path $path 'Bin64\StarCitizen.exe'
        }
        else {
            $candidate = Join-Path $path "$Channel\Bin64\StarCitizen.exe"
        }
        if ((Get-GameChannelFromExecutable $candidate) -ine $Channel -or
            -not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
            throw "Channel '$Channel' executable not found under '$InstallationPath'."
        }
        return $candidate
    }

    $candidates = @(@(
        foreach ($process in @(Get-Process -Name StarCitizen -ErrorAction SilentlyContinue)) {
            try {
                if ((Get-GameChannelFromExecutable $process.Path) -ieq $Channel) { $process.Path }
            }
            catch { }
        }
        foreach ($drive in [IO.DriveInfo]::GetDrives()) {
            if ($drive.DriveType -ne [IO.DriveType]::Fixed -or -not $drive.IsReady) { continue }
            foreach ($root in @('Roberts Space Industries\StarCitizen', 'StarCitizen', 'Games\StarCitizen', 'SC')) {
                $candidate = Join-Path $drive.RootDirectory.FullName "$root\$Channel\Bin64\StarCitizen.exe"
                if (Test-Path -LiteralPath $candidate -PathType Leaf) { $candidate }
            }
        }
        $programFiles = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFiles)
        if ($programFiles) {
            $candidate = Join-Path $programFiles "Roberts Space Industries\StarCitizen\$Channel\Bin64\StarCitizen.exe"
            if (Test-Path -LiteralPath $candidate -PathType Leaf) { $candidate }
        }
    ) | Sort-Object -Unique)
    if ($candidates.Count -ne 1) {
        throw "Found $($candidates.Count) '$Channel' executables. Specify -InstallationPath to select the installation."
    }
    return $candidates[0]
}
