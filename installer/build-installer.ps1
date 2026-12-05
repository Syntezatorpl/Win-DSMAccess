<#
.SYNOPSIS
Builds the installer of DSM Access for Windows (BUILD.md, "Installer").

.DESCRIPTION
Publishes DsmAccess.WinForms as for the release ZIP (framework-dependent, win-x64) into a new temporary folder and compiles
installer\DsmAccess.iss with the Inno Setup compiler (ISCC.exe). The version comes from <Version> in Directory.Build.props. The
result is Win-DSMAccess_<version>_x64_setup.exe in the output folder.

A publish with -r win-x64 adds a win-x64 section to two lock files. When they had no changes before, the script undoes that change.

.PARAMETER OutputDir
The folder for the installer. Default: artifacts\installer in the repository (ignored by Git).

.PARAMETER PublishDir
An existing publish folder to package instead of publishing again. It must contain dsm-access.exe from a framework-dependent
win-x64 publish.

.PARAMETER Iscc
The path of ISCC.exe. Default: ISCC.exe on PATH, then the usual folders of Inno Setup 7 and 6.
#>
[CmdletBinding()]
param(
    [string]$OutputDir,
    [string]$PublishDir,
    [string]$Iscc
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$script = Join-Path $PSScriptRoot 'DsmAccess.iss'
if (-not $OutputDir) {
    $OutputDir = Join-Path $repo 'artifacts\installer'
}
$OutputDir = [IO.Path]::GetFullPath($OutputDir)

function Find-Iscc {
    if ($Iscc) {
        if (-not (Test-Path -LiteralPath $Iscc -PathType Leaf)) {
            throw "ISCC.exe not found: $Iscc"
        }
        return $Iscc
    }
    $command = Get-Command 'ISCC.exe' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) {
        return $command.Source
    }
    $roots = @($env:ProgramFiles, ${env:ProgramFiles(x86)}, (Join-Path $env:LOCALAPPDATA 'Programs')) | Where-Object { $_ }
    foreach ($edition in 'Inno Setup 7', 'Inno Setup 6') {
        foreach ($root in $roots) {
            $candidate = Join-Path $root "$edition\ISCC.exe"
            if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                return $candidate
            }
        }
    }
    throw 'ISCC.exe not found. Install Inno Setup (https://jrsoftware.org/isdl.php) or pass -Iscc.'
}

# The version of the release, as in the name of the release ZIP. The file version of setup.exe has numbers only.
$props = [xml](Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw)
$versionNode = $props.SelectSingleNode('/Project/PropertyGroup/Version')
if ($null -eq $versionNode -or $versionNode.InnerText -notmatch '^(\d+\.\d+\.\d+)(-[0-9A-Za-z.-]+)?$') {
    throw 'Directory.Build.props has no <Version> of the form 1.2.3 or 1.2.3-suffix.'
}
$version = $versionNode.InnerText
$fileVersion = $Matches[1]

$iscc = Find-Iscc
$ownPublishDir = $false
try {
    if (-not $PublishDir) {
        $PublishDir = Join-Path ([IO.Path]::GetTempPath()) ('dsmaccess-publish-' + [guid]::NewGuid().ToString('N'))
        $ownPublishDir = $true
        $lockFiles = @('DsmAccess.Core/packages.lock.json', 'DsmAccess.WinForms/packages.lock.json')
        $git = Get-Command 'git' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        $lockFilesClean = $false
        if ($git) {
            & $git.Source -C $repo diff --quiet -- @lockFiles
            $lockFilesClean = $LASTEXITCODE -eq 0
        }

        # From the repository, so that global.json picks the SDK.
        Push-Location -LiteralPath $repo
        try {
            & dotnet publish DsmAccess.WinForms -c Release -r win-x64 --self-contained false `
                -p:ContinuousIntegrationBuild=true -o $PublishDir
            if ($LASTEXITCODE -ne 0) {
                throw "dotnet publish failed with exit code $LASTEXITCODE."
            }
        }
        finally {
            Pop-Location
        }

        if ($lockFilesClean) {
            & $git.Source -C $repo restore -- @lockFiles
        }
        elseif ($git) {
            Write-Warning 'The lock files had changes before the publish; undo the win-x64 section yourself (BUILD.md, "Restore").'
        }
    }
    $PublishDir = [IO.Path]::GetFullPath($PublishDir)

    # Setup installs the .NET runtime itself only for a framework-dependent program; a self-contained one must not be packaged here.
    $runtimeConfig = Join-Path $PublishDir 'dsm-access.runtimeconfig.json'
    if (-not (Test-Path -LiteralPath (Join-Path $PublishDir 'dsm-access.exe') -PathType Leaf) -or
        -not (Test-Path -LiteralPath $runtimeConfig -PathType Leaf)) {
        throw "No framework-dependent publish of dsm-access.exe in $PublishDir."
    }
    if ((Get-Content -LiteralPath $runtimeConfig -Raw) -match 'includedFrameworks') {
        throw "$PublishDir holds a self-contained publish; the installer packages the framework-dependent one."
    }

    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
    & $iscc /Q "/DAppVersion=$version" "/DAppFileVersion=$fileVersion" "/DPublishDir=$PublishDir" "/DOutputDir=$OutputDir" $script
    if ($LASTEXITCODE -ne 0) {
        throw "ISCC.exe failed with exit code $LASTEXITCODE."
    }
}
finally {
    if ($ownPublishDir -and (Test-Path -LiteralPath $PublishDir)) {
        Remove-Item -LiteralPath $PublishDir -Recurse -Force
    }
}

$setup = Join-Path $OutputDir "Win-DSMAccess_${version}_x64_setup.exe"
if (-not (Test-Path -LiteralPath $setup -PathType Leaf)) {
    throw "The installer was not created: $setup"
}
$hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash
Write-Host "Installer: $setup"
Write-Host "SHA-256: $hash"
