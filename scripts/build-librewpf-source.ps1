#Requires -Version 5.1
<#
.SYNOPSIS
Builds the LibreWPF and ProGPU source clones under Dependences/ and stages the
managed assemblies consumed by OngekiFumenEditor (LibreWPF.Sdk LocalArtifacts).

.DESCRIPTION
The main WPF application consumes LibreWPF through LibreWPF.Sdk in LocalArtifacts
mode. This script compiles the checked-out LibreWPF (progpu-rendering-port) and
ProGPU (commit pinned by LibreWPF) sources, then copies the outputs to:

  Dependences/LibreWPF/artifacts/progpu-wpf-managed
  Dependences/ProGPU/artifacts/progpu-managed

No package-managed LibreWPF/ProGPU managed assemblies are downloaded here.
#>
param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

function Write-Step([string]$Message) {
    Write-Host "==> $Message"
}

function Invoke-Native {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][string[]]$ArgumentList
    )
    & $FilePath @ArgumentList
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed ($LASTEXITCODE): $FilePath $($ArgumentList -join ' ')"
    }
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $scriptDir
$wpfRoot = Join-Path $repoRoot "Dependences\LibreWPF"
$progpuRoot = Join-Path $repoRoot "Dependences\ProGPU"

if (-not (Test-Path (Join-Path $wpfRoot "src\ProGPU.Wpf\ProGPU.Wpf.csproj"))) {
    throw "LibreWPF source checkout was not found at $wpfRoot. Run git submodule update --init --recursive first."
}
if (-not (Test-Path (Join-Path $progpuRoot "src\ProGPU.Backend\ProGPU.Backend.csproj"))) {
    throw "ProGPU source checkout was not found at $progpuRoot. Run git submodule update --init --recursive first."
}

# LibreWPF's project files expect the pinned ProGPU checkout at external/ProGPU.
# Point that path at the Dependences/ProGPU clone so both repositories use one source tree.
$progpuLink = Join-Path $wpfRoot "external\ProGPU"
$expectedProgpuProject = Join-Path $progpuLink "src\ProGPU.Backend\ProGPU.Backend.csproj"
$linkNeedsRepair = $true
if (Test-Path $expectedProgpuProject) {
    $linkItem = Get-Item -LiteralPath $progpuLink -Force
    if (($linkItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
        $target = @($linkItem.Target) | Select-Object -First 1
        if (-not [string]::IsNullOrWhiteSpace($target)) {
            $resolvedTarget = [System.IO.Path]::GetFullPath($target)
            $resolvedExpected = [System.IO.Path]::GetFullPath($progpuRoot)
            if ($resolvedTarget.TrimEnd('\') -ieq $resolvedExpected.TrimEnd('\')) {
                $linkNeedsRepair = $false
            }
        }
    }
}
if ($linkNeedsRepair) {
    Write-Step "Linking LibreWPF/external/ProGPU -> $progpuRoot"
    if (Test-Path $progpuLink) {
        $linkItem = Get-Item -LiteralPath $progpuLink -Force
        if (($linkItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            & cmd.exe /c "rmdir `"$progpuLink`"" | Out-Null
        } else {
            # A fresh recursive submodule update may populate LibreWPF/external/ProGPU
            # with its own nested ProGPU clone. Keep the single Dependences/ProGPU tree.
            Remove-Item -LiteralPath $progpuLink -Recurse -Force
        }
    }
    $externalDir = Split-Path -Parent $progpuLink
    if (-not (Test-Path $externalDir)) {
        New-Item -ItemType Directory -Path $externalDir -Force | Out-Null
    }
    New-Item -ItemType Junction -Path $progpuLink -Target $progpuRoot | Out-Null
}

# Locate the .NET SDK selected by LibreWPF/global.json.
$dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
Push-Location $wpfRoot
try {
    $sdkVersion = (& $dotnet --version | Select-Object -Last 1).Trim()
} finally {
    Pop-Location
}
if ([string]::IsNullOrWhiteSpace($sdkVersion)) {
    throw "Unable to determine the .NET SDK version for $wpfRoot."
}
$dotnetRoot = Split-Path -Parent $dotnet
$sdkDirectory = Join-Path $dotnetRoot "sdk\$sdkVersion"
if (-not (Test-Path (Join-Path $sdkDirectory "Sdks\Microsoft.NET.Sdk\Sdk"))) {
    throw "The .NET SDK $sdkVersion selected by LibreWPF was not found under $dotnetRoot."
}

# LibreWPF's Windows PresentationCore build produces the C++/CLI DirectWriteForwarder,
# which requires the full Visual Studio MSBuild with the C++ toolset.
$vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) {
    $vswhereCommand = Get-Command vswhere.exe -ErrorAction SilentlyContinue
    if ($null -eq $vswhereCommand) {
        throw "vswhere.exe was not found. Install Visual Studio with the C++ x64 build tools."
    }
    $vswhere = $vswhereCommand.Source
}
$vsPath = (& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1)
if ([string]::IsNullOrWhiteSpace($vsPath)) {
    throw "Visual Studio with Microsoft.VisualStudio.Component.VC.Tools.x86.x64 was not found."
}
$msbuild = Join-Path $vsPath.Trim() "MSBuild\Current\Bin\amd64\MSBuild.exe"
if (-not (Test-Path $msbuild)) {
    throw "Visual Studio MSBuild was not found at $msbuild."
}

# WindowsBase generates XML tables with Perl. Prefer a path without spaces because
# the WPF targets invoke $(PerlCommand) unquoted.
function Get-ShortPath([string]$Path) {
    if ($Path -notmatch '\s') {
        return $Path
    }
    $short = & cmd.exe /c "for %I in (`"$Path`") do @echo %~sI" 2>$null
    $shortPath = ($short | Select-Object -First 1)
    if (-not [string]::IsNullOrWhiteSpace($shortPath) -and (Test-Path $shortPath.Trim())) {
        return $shortPath.Trim()
    }
    return $Path
}

$perlCandidates = @()
$wherePerl = & where.exe perl 2>$null
if ($wherePerl) {
    $perlCandidates += ($wherePerl | Where-Object { $_ -and (Test-Path $_.Trim()) } | ForEach-Object { $_.Trim() })
}
$perl = $null
foreach ($candidate in $perlCandidates) {
    $short = Get-ShortPath $candidate
    if ($short -notmatch '\s') {
        $perl = $short
        break
    }
}
if ($null -eq $perl -and $perlCandidates.Count -gt 0) {
    $perl = Get-ShortPath $perlCandidates[0]
}
if ($null -eq $perl) {
    throw "perl.exe was not found. Install Git for Windows or Strawberry Perl."
}

# IJW host needed by the DirectWriteForwarder C++/CLI link step.
$ijwCandidates = @()
$hostPackageRoot = Join-Path $env:USERPROFILE ".nuget\packages\microsoft.netcore.app.host.win-x64"
if (Test-Path $hostPackageRoot) {
    $hostPackages = Get-ChildItem -LiteralPath $hostPackageRoot -Directory -ErrorAction SilentlyContinue |
        Sort-Object {
            $name = $_.Name
            $numeric = ($name -split '-')[0]
            try { [version]$numeric } catch { [version]"0.0.0" }
        } -Descending
    foreach ($package in $hostPackages) {
        $candidate = Join-Path $package.FullName "runtimes\win-x64\native\ijwhost.dll"
        if (Test-Path $candidate) {
            $ijwCandidates += $candidate
        }
    }
}
if ($ijwCandidates.Count -eq 0) {
    $restoreRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("librewpf-ijw-restore-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $restoreRoot -Force | Out-Null
    try {
        $restoreProject = Join-Path $restoreRoot "IjwHostRestore.csproj"
        @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageDownload Include="Microsoft.NETCore.App.Host.win-x64" Version="[10.0.15]" />
  </ItemGroup>
</Project>
"@ | Set-Content -Path $restoreProject -Encoding ASCII
        Invoke-Native $dotnet @("restore", $restoreProject, "--configfile", (Join-Path $wpfRoot "NuGet.config"), "--no-cache")
    } finally {
        Remove-Item -Path $restoreRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
    $hostPackages = Get-ChildItem -LiteralPath $hostPackageRoot -Directory -ErrorAction SilentlyContinue |
        Sort-Object {
            $name = $_.Name
            $numeric = ($name -split '-')[0]
            try { [version]$numeric } catch { [version]"0.0.0" }
        } -Descending
    foreach ($package in $hostPackages) {
        $candidate = Join-Path $package.FullName "runtimes\win-x64\native\ijwhost.dll"
        if (Test-Path $candidate) {
            $ijwCandidates += $candidate
            break
        }
    }
}
if ($ijwCandidates.Count -eq 0) {
    throw "ijwhost.dll was not found for win-x64."
}
$ijwHost = $ijwCandidates[0]

$env:ProGpuSourceRoot = $progpuRoot.TrimEnd('\') + '\'
$env:LibreWpfSourceRoot = $wpfRoot.TrimEnd('\') + '\'
$env:LibreWinFormsSourceRoot = (Join-Path $wpfRoot "external\LibreWinForms").TrimEnd('\') + '\'
$env:DOTNET_ROOT = $dotnetRoot
$env:DOTNET_HOST_PATH = $dotnet
$env:MSBuildSDKsPath = Join-Path $sdkDirectory "Sdks"
$env:MSBuildEnableWorkloadResolver = "false"

Write-Step "Using MSBuild $msbuild"
Write-Step "Using .NET SDK $sdkVersion, Perl $perl, IJW host $ijwHost"
Write-Host "    Configuration=$Configuration"

$commonProps = @(
    "-p:Configuration=$Configuration",
    "-p:Platform=x64",
    "-p:RuntimeIdentifier=win-x64",
    "-p:AppendRuntimeIdentifierToOutputPath=false",
    "-p:RunNetFrameworkApiCompat=false",
    "-p:RunRefApiCompat=false",
    "-p:BuildWithNetFrameworkHostedCompiler=false",
    "-p:PerlCommand=$perl",
    "-p:IjwHostSourcePath=$ijwHost",
    "-verbosity:minimal",
    "-nodeReuse:false"
)

function Invoke-SourceBuild {
    param(
        [Parameter(Mandatory = $true)][string]$Project,
        [Parameter(Mandatory = $true)][string]$Directory,
        [string[]]$ExtraProperties = @(),
        [switch]$UseDotNet
    )
    Push-Location $Directory
    try {
        if ($UseDotNet) {
            Invoke-Native $dotnet (@("msbuild", $Project, "-t:Restore") + $commonProps + $ExtraProperties)
            Invoke-Native $dotnet (@("msbuild", $Project, "-t:Build") + $commonProps + $ExtraProperties)
        } else {
            Invoke-Native $msbuild (@($Project, "-t:Restore") + $commonProps + $ExtraProperties)
            Invoke-Native $msbuild (@($Project, "-t:Build") + $commonProps + $ExtraProperties)
        }
    } finally {
        Pop-Location
    }
}

$wpfSourceDir = Join-Path $wpfRoot "src\Microsoft.DotNet.Wpf\src"

Write-Step "Building PresentationBuildTasks"
Invoke-SourceBuild (Join-Path $wpfSourceDir "PresentationBuildTasks\PresentationBuildTasks.csproj") $wpfRoot

Write-Step "Building WindowsBase/PresentationCore (Windows portable transport)"
Invoke-SourceBuild (Join-Path $wpfSourceDir "PresentationCore\PresentationCore.csproj") $wpfRoot

Write-Step "Building PresentationFramework/ReachFramework"
Invoke-SourceBuild (Join-Path $wpfSourceDir "PresentationFramework\PresentationFramework.csproj") $wpfRoot

Write-Step "Building System.Windows.Presentation"
Invoke-SourceBuild (Join-Path $wpfSourceDir "System.Windows.Presentation\System.Windows.Presentation.csproj") $wpfRoot

Write-Step "Building PresentationUI (portable path)"
Invoke-SourceBuild (Join-Path $wpfSourceDir "PresentationUI\PresentationUI.csproj") $wpfRoot @("-p:OS=Unix", "-p:BuildProjectReferences=false")

Write-Step "Building WPF themes"
$themeProjects = @(
    "PresentationFramework.Aero",
    "PresentationFramework.Aero2",
    "PresentationFramework.AeroLite",
    "PresentationFramework.Classic",
    "PresentationFramework.Fluent",
    "PresentationFramework.Luna",
    "PresentationFramework.Royale"
)
foreach ($theme in $themeProjects) {
    $themeProject = Join-Path $wpfSourceDir "Themes\$theme\$theme.csproj"
    Invoke-SourceBuild $themeProject $wpfRoot @("-p:BuildProjectReferences=false")
}
Invoke-SourceBuild (Join-Path $wpfSourceDir "System.Windows.Controls.Ribbon\System.Windows.Controls.Ribbon.csproj") $wpfRoot @("-p:BuildProjectReferences=false")

Write-Step "Building ProGPU.Wpf and ProGPU source dependencies"
Invoke-SourceBuild (Join-Path $wpfRoot "src\ProGPU.Wpf\ProGPU.Wpf.csproj") $wpfRoot -UseDotNet

function Resolve-WpfOutput([string]$ProjectName, [string]$FileName = "$ProjectName.dll", [string]$ProjectDirectory = $null) {
    if ([string]::IsNullOrWhiteSpace($ProjectDirectory)) {
        $ProjectDirectory = $ProjectName
    }
    $direct = Join-Path $wpfRoot "artifacts\bin\$ProjectDirectory\x64\$Configuration\net10.0\$FileName"
    if (Test-Path $direct) {
        return $direct
    }
    $base = Join-Path $wpfRoot "artifacts\bin\$ProjectDirectory\x64\$Configuration"
    $candidate = Get-ChildItem -LiteralPath $base -Recurse -Filter $FileName -File -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch '\\ref\\' -and $_.FullName -notmatch '\\win-x64\\' } |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if ($null -eq $candidate) {
        throw "Built WPF assembly $FileName was not found under $base."
    }
    return $candidate.FullName
}

function Resolve-ProGpuOutput([string]$ProjectName, [string]$ProjectDirectory) {
    $candidates = @(
        (Join-Path $progpuRoot "src\$ProjectDirectory\bin\x64\$Configuration\net10.0\$ProjectName.dll"),
        (Join-Path $progpuRoot "src\$ProjectDirectory\bin\$Configuration\net10.0\$ProjectName.dll")
    )
    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) {
            return $candidate
        }
    }
    throw "Built ProGPU assembly $ProjectName was not found under $progpuRoot\src\$ProjectDirectory\bin."
}

$wpfStage = Join-Path $wpfRoot "artifacts\progpu-wpf-managed"
$progpuStage = Join-Path $progpuRoot "artifacts\progpu-managed"
Write-Step "Staging WPF managed assemblies in $wpfStage"
if (Test-Path $wpfStage) {
    Remove-Item -LiteralPath $wpfStage -Recurse -Force
}
New-Item -ItemType Directory -Path $wpfStage -Force | Out-Null
if (Test-Path $progpuStage) {
    Remove-Item -LiteralPath $progpuStage -Recurse -Force
}
New-Item -ItemType Directory -Path $progpuStage -Force | Out-Null

$wpfAssemblies = @(
    "WindowsBase",
    "Microsoft.Win32.SystemEvents",
    "System.Xaml",
    "PresentationCore",
    "PresentationFramework",
    "PresentationUI",
    "ReachFramework",
    "UIAutomationTypes",
    "UIAutomationProvider",
    "System.Windows.Input.Manipulations",
    "System.Windows.Primitives",
    "PresentationFramework.Aero",
    "PresentationFramework.Aero2",
    "PresentationFramework.AeroLite",
    "PresentationFramework.Classic",
    "PresentationFramework.Fluent",
    "PresentationFramework.Luna",
    "PresentationFramework.Royale",
    "System.Windows.Controls.Ribbon",
    "System.Windows.Presentation"
)
foreach ($assembly in $wpfAssemblies) {
    $source = Resolve-WpfOutput $assembly
    Copy-Item -LiteralPath $source -Destination (Join-Path $wpfStage "$assembly.dll") -Force
}

$printingSource = Join-Path $wpfRoot "artifacts\bin\System.Printing-PresentationFramework-api-cycle\x64\$Configuration\net10.0\System.Printing.dll"
if (-not (Test-Path $printingSource)) {
    throw "Built System.Printing.dll was not found at $printingSource."
}
Copy-Item -LiteralPath $printingSource -Destination (Join-Path $wpfStage "System.Printing.dll") -Force

$directWriteSource = Join-Path $wpfRoot "artifacts\bin\DirectWriteForwarder\x64\$Configuration\net10.0\DirectWriteForwarder.dll"
if (-not (Test-Path $directWriteSource)) {
    throw "Built DirectWriteForwarder.dll was not found at $directWriteSource."
}
Copy-Item -LiteralPath $directWriteSource -Destination (Join-Path $wpfStage "DirectWriteForwarder.dll") -Force

$fontDirectory = Join-Path $wpfStage "LibreWPF\Fonts"
New-Item -ItemType Directory -Path $fontDirectory -Force | Out-Null
$fontSource = Join-Path $wpfSourceDir "PresentationCore\Fonts\LibreWPF.FluentSymbols\LibreWPF.FluentSymbols.ttf"
Copy-Item -LiteralPath $fontSource -Destination (Join-Path $fontDirectory "LibreWPF.FluentSymbols.ttf") -Force

Write-Step "Staging ProGPU managed assemblies in $progpuStage"
$progpuFromWpf = @(
    (Join-Path $wpfRoot "src\ProGPU.Wpf\bin\x64\$Configuration\net10.0\ProGPU.Wpf.dll"),
    (Join-Path $wpfRoot "src\ProGPU.Wpf.Interop\bin\x64\$Configuration\net10.0\ProGPU.Wpf.Interop.dll")
)
foreach ($source in $progpuFromWpf) {
    if (-not (Test-Path $source)) {
        throw "Built ProGPU.Wpf assembly was not found at $source."
    }
    Copy-Item -LiteralPath $source -Destination (Join-Path $progpuStage (Split-Path -Leaf $source)) -Force
}
$progpuProjects = @(
    "ProGPU.Backend",
    "ProGPU.Backend.Native",
    "ProGPU.Backend.Dawn",
    "ProGPU.DirectX",
    "ProGPU.Scene",
    "ProGPU.Scene.Native",
    "ProGPU.Vector",
    "ProGPU.Text",
    "ProGPU.Text.Shaping",
    "ProGPU.Compute",
    "ProGPU.Transpiler",
    "ProGPU.WinRT"
)
foreach ($project in $progpuProjects) {
    $source = Resolve-ProGpuOutput $project $project
    Copy-Item -LiteralPath $source -Destination (Join-Path $progpuStage "$project.dll") -Force
}

$stamp = Get-Date -Format "o"
Set-Content -LiteralPath (Join-Path $wpfStage "build.stamp") -Value $stamp -Encoding ASCII
Set-Content -LiteralPath (Join-Path $progpuStage "build.stamp") -Value $stamp -Encoding ASCII
Write-Step "Done: staged $(@(Get-ChildItem -LiteralPath $wpfStage -Filter *.dll).Count) WPF and $(@(Get-ChildItem -LiteralPath $progpuStage -Filter *.dll).Count) ProGPU assemblies."
