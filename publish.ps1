#!/usr/bin/env pwsh
# Publishes dbx, smgr and termex as single framework-dependent executables into publish/<rid>/ (dbx.exe, smgr.exe and termex.exe on Windows,
# dbx, smgr and termex on Linux), then installs them for the current user. termex hosts the editors cmdr, logvu, cfgedit, mdedit and csvedit, which have no executables
# of their own; the executables that earlier versions published for them are removed from publish/<rid>.
#
#   ./publish.ps1             publish for the current platform only, then install
#   ./publish.ps1 -All        publish for win-x64 and linux-x64 (and the current platform), then install
#   ./publish.ps1 -NoInstall  publish without installing
#   ./publish.ps1 -NoRestore  skip the NuGet restore (usually unnecessary; needs an earlier restore of the same RIDs)
#
# Install: on Windows, publish/<rid> is added to the user PATH (new terminals pick it up). On Linux,
# ~/.local/bin/dbx, ~/.local/bin/smgr and ~/.local/bin/termex become symbolic links to the published executables. Links that earlier versions made to the
# executables of cmdr, logvu, cfgedit, mdedit and csvedit are removed, when they point into publish/.
#
# The applications are listed in publish.proj, which publishes them all in one MSBuild run.
#
# Works from a fresh clone: it first fetches the Terminal.Gui submodule (a fork that all build from source)
# at the commit this repository records. Needs git and the .NET 10 SDK.
param(
    [switch]$All,
    [switch]$NoInstall,
    [switch]$NoRestore
)

$ErrorActionPreference = 'Stop'

$arch = switch ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture) {
    'X64' { 'x64' }
    'Arm64' { 'arm64' }
    default { Write-Error "Unsupported architecture: $_"; exit 1 }
}

if ($IsWindows) {
    $currentRid = "win-$arch"
}
elseif ($IsLinux) {
    $currentRid = "linux-$arch"
}
else {
    Write-Error "Only Windows and Linux are supported."
    exit 1
}

$rids = if ($All) { @('win-x64', 'linux-x64', $currentRid) | Select-Object -Unique } else { @($currentRid) }

# The executables that earlier versions published for the applications that termex hosts now, by their file name without the .exe suffix.
# The links in ~/.local/bin take the lower-case name.
$retiredApps = @('Cmdr', 'logvu', 'cfgedit', 'mdedit', 'csvedit')

git -C "$PSScriptRoot" submodule update --init --recursive
if ($LASTEXITCODE -ne 0) {
    Write-Error "Could not fetch the Terminal.Gui submodule (see the git output above)."
    exit $LASTEXITCODE
}

# One MSBuild run for every application and RID (publish.proj): one restore (left out with -NoRestore), and each shared project
# built once. %3B is an escaped ';', which would otherwise split the -p switch.
$msbuildArgs = @("$PSScriptRoot/publish.proj", '-m', "-p:Rids=$($rids -join '%3B')")
if (-not $NoRestore) { $msbuildArgs += '-restore' }
dotnet msbuild @msbuildArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# The executables of the retired applications are removed from each published RID, with or without the install.
foreach ($rid in $rids) {
    $ridDir = Join-Path $PSScriptRoot "publish/$rid"
    $suffix = if ($rid.StartsWith('win-')) { '.exe' } else { '' }
    foreach ($app in $retiredApps) {
        $old = Join-Path $ridDir "$app$suffix"
        if (Test-Path -LiteralPath $old -PathType Leaf) {
            Remove-Item -LiteralPath $old -Force
            Write-Host "Removed $old, an executable of an application that termex hosts now."
        }
    }
}

if ($NoInstall) {
    exit 0
}

$outputDir = [System.IO.Path]::GetFullPath("$PSScriptRoot/publish/$currentRid")

if ($IsWindows) {
    $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
    $entries = @($userPath -split ';' | Where-Object { $_ })
    $present = $entries | Where-Object { $_.TrimEnd('\') -ieq $outputDir.TrimEnd('\') }
    if ($present) {
        Write-Host "$outputDir is already on the user PATH."
    }
    else {
        [Environment]::SetEnvironmentVariable('Path', (($entries + $outputDir) -join ';'), 'User')
        $env:Path = "$env:Path;$outputDir"
        Write-Host "Added $outputDir to the user PATH. Open a new terminal to use dbx, smgr and termex."
    }
}
else {
    $binDir = Join-Path $HOME '.local/bin'
    New-Item -ItemType Directory -Force -Path $binDir | Out-Null

    # A link left by an earlier version is removed only when it is a symbolic link into this repository's publish/ folder. Anything else at
    # that name is left alone.
    $publishRoot = [System.IO.Path]::GetFullPath("$PSScriptRoot/publish").TrimEnd('/') + '/'
    foreach ($app in $retiredApps) {
        $oldLink = Join-Path $binDir $app.ToLowerInvariant()
        $item = Get-Item -LiteralPath $oldLink -Force -ErrorAction SilentlyContinue
        if (-not $item -or $item.LinkType -ne 'SymbolicLink') { continue }
        $raw = @($item.Target)[0]
        if (-not $raw) { continue }
        $target = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($binDir, $raw))
        if ($target.StartsWith($publishRoot, [StringComparison]::Ordinal)) {
            Remove-Item -LiteralPath $oldLink -Force
            Write-Host "Removed $oldLink, a link to an executable of an application that termex hosts now."
        }
    }

    $links = [ordered]@{ dbx = 'dbx'; smgr = 'smgr'; termex = 'termex' }

    # Check every link path first, so a blocked one leaves nothing half installed.
    foreach ($name in $links.Keys) {
        $link = Join-Path $binDir $name
        $existing = Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue
        if ($existing -and -not $existing.LinkType) {
            Write-Error "$link exists and is not a symbolic link; not replacing it. Remove it, or run with -NoInstall."
            exit 1
        }
    }

    foreach ($name in $links.Keys) {
        $link = Join-Path $binDir $name
        $target = Join-Path $outputDir $links[$name]
        if (Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue) {
            Remove-Item -LiteralPath $link -Force
        }

        New-Item -ItemType SymbolicLink -Path $link -Target $target | Out-Null
        Write-Host "$link -> $target"
    }

    $onPath = ($env:PATH -split ':') | Where-Object { $_.TrimEnd('/') -eq $binDir.TrimEnd('/') }
    if (-not $onPath) {
        Write-Warning "$binDir is not on PATH; add it to use dbx, smgr and termex by name."
    }
}
