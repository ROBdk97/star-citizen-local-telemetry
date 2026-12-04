function Get-ExecutableFileVersion {
    param([string] $Path)

    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($Path)
    if (($info.FileMajorPart -bor $info.FileMinorPart -bor $info.FileBuildPart -bor $info.FilePrivatePart) -eq 0) {
        return $null
    }
    return '{0}.{1}.{2}.{3}' -f $info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart, $info.FilePrivatePart
}

function Get-ActionSourceExecutable {
    param([string] $Address)

    try {
        $uri = [Uri] $Address
        if (-not $IsWindows -or -not $uri.IsLoopback) { return $null }

        $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $uri.Port -ErrorAction Stop)
        $owners = @($listeners | Select-Object -ExpandProperty OwningProcess -Unique)
        if ($owners.Count -ne 1) { return $null }

        $process = Get-Process -Id $owners[0] -ErrorAction Stop
        if ($process.ProcessName -ne 'StarCitizen' -or
            [IO.Path]::GetFileName($process.Path) -ne 'StarCitizen.exe') { return $null }

        return $process.Path
    }
    catch {
        return $null
    }
}

function Get-ActionSourceVersion {
    param([string] $Address)

    try {
        $executable = Get-ActionSourceExecutable -Address $Address
        if ($executable) { return Get-ExecutableFileVersion -Path $executable }
    }
    catch { }
    return $null
}
