# Installs Diffodil for this user: irm https://diffodil.glockyco.com/install.ps1 | iex
#
# It downloads the newest release from GitHub, checks its SHA-256, unpacks it to %LOCALAPPDATA%\Programs\diffodil and adds
# that folder to the user's PATH. To remove it, delete the folder and the entry.
& {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'
    $releases = if ($env:DIFFODIL_RELEASES) { $env:DIFFODIL_RELEASES } else { 'https://github.com/glockyco/diffodil/releases/latest/download' }
    $name = 'diffodil-win-x64'
    $work = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid())
    New-Item -ItemType Directory $work | Out-Null
    try {
        Invoke-WebRequest "$releases/$name.zip" -OutFile "$work/$name.zip" -UseBasicParsing
        Invoke-WebRequest "$releases/SHA256SUMS" -OutFile "$work/SHA256SUMS" -UseBasicParsing
        $line = Get-Content "$work/SHA256SUMS" | Where-Object { $_ -match "\s\*?$name\.zip$" }
        $actual = (Get-FileHash "$work/$name.zip" -Algorithm SHA256).Hash
        if (-not $line -or ($line -split '\s+')[0] -ne $actual) {
            throw 'The download is damaged: its SHA-256 does not match. Nothing was installed.'
        }

        Expand-Archive "$work/$name.zip" $work
        $target = Join-Path $env:LOCALAPPDATA 'Programs\diffodil'
        if (Test-Path $target) { Remove-Item $target -Recurse -Force }
        New-Item -ItemType Directory (Split-Path $target) -Force | Out-Null
        Move-Item "$work/$name" $target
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
        Write-Output "Installed Diffodil $(& "$target\diffodil.exe" --version) in $target. Open a new terminal to run it as diffodil."
    }
    finally {
        Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}
