# Installs or updates Diffodil for this user: irm https://diffodil.glockyco.com/install.ps1 | iex
#
# It downloads the newest release from GitHub, checks its SHA-256, unpacks it to %LOCALAPPDATA%\Programs\diffodil and adds
# that folder to the user's PATH. To remove it, delete the folder and the entry. Saved builds of games are in another
# folder, which this script never touches.
& {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'
    $releases = if ($env:DIFFODIL_RELEASES) { $env:DIFFODIL_RELEASES } else { 'https://github.com/glockyco/diffodil/releases/latest/download' }
    $name = 'diffodil-win-x64'
    $programs = Join-Path $env:LOCALAPPDATA 'Programs'
    $target = Join-Path $programs 'diffodil'
    # Beside the target, so that the new version is complete before it replaces the old one.
    $work = Join-Path $programs ".diffodil-$([Guid]::NewGuid())"
    # A version that was still running during an update could not be deleted then.
    Get-ChildItem $programs -Filter '.diffodil-*' -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory $work -Force | Out-Null
    try {
        Invoke-WebRequest "$releases/$name.zip" -OutFile "$work/$name.zip" -UseBasicParsing
        Invoke-WebRequest "$releases/SHA256SUMS" -OutFile "$work/SHA256SUMS" -UseBasicParsing
        $line = Get-Content "$work/SHA256SUMS" | Where-Object { $_ -match "\s\*?$name\.zip$" }
        $actual = (Get-FileHash "$work/$name.zip" -Algorithm SHA256).Hash
        if (-not $line -or ($line -split '\s+')[0] -ne $actual) {
            throw 'The download is damaged: its SHA-256 does not match. Nothing was changed.'
        }

        Expand-Archive "$work/$name.zip" $work
        $version = & "$work/$name/diffodil.exe" --version
        if ($LASTEXITCODE -ne 0) { throw 'The program does not start on this computer. Nothing was changed.' }
        if (Test-Path $target) {
            # Windows allows this while the program runs, but not while a file or the folder is open elsewhere.
            try { Move-Item $target "$work/old" -ErrorAction Stop }
            catch { throw "The old version in $target can't be replaced. Close programs that use this folder, and try again. Nothing was changed." }
        }
        try { Move-Item "$work/$name" $target -ErrorAction Stop }
        catch {
            if (Test-Path "$work/old") { Move-Item "$work/old" $target }
            throw
        }
        # Read and write the registry, because [Environment] would replace entries such as %USERPROFILE%\bin with their value.
        $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
        $path = [string]$key.GetValue('Path', '', 'DoNotExpandEnvironmentNames')
        if (($path -split ';') -notcontains $target) {
            $kind = if ($path) { $key.GetValueKind('Path') } else { 'ExpandString' }
            $key.SetValue('Path', "$path;$target".TrimStart(';'), $kind)
            # Tells running programs about the change. The variable itself doesn't exist.
            [Environment]::SetEnvironmentVariable('DIFFODIL_INSTALLED', $null, 'User')
        }
        $key.Close()

        $env:Path = "$env:Path;$target"
        Write-Output "Installed Diffodil $version as $target\diffodil.exe. Open a new terminal to run it as diffodil."
    }
    finally {
        Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}
