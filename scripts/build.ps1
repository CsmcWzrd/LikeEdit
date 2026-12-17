<#
.SYNOPSIS
Builds the complete LikeEdit solution and runs its portable regression suite.
.EXAMPLE
.\scripts\build.ps1 -Framework net8.0
.EXAMPLE
.\scripts\build.ps1 -Framework net10.0 -RunGuiTests -Publish -Runtime win-x64
.NOTES
RunGuiTests requires Windows and an interactive desktop. It is intentionally opt-in.
The GUI test application opens real controls and tests focus and keyboard behavior.
Published applications require the matching .NET Windows Desktop Runtime on Windows.
#>
[CmdletBinding()]
param(
    [Alias('TargetFramework')]
    [ValidateSet('net8.0', 'net10.0')]
    [string]$Framework = 'net8.0',

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [string]$DotNet = 'dotnet',

    [string]$Python = 'python',

    [switch]$RunGuiTests,
    [switch]$RunConsoleTests,
    [switch]$Publish,
    [switch]$ReleaseGate,

    [ValidateSet('win-x64', 'win-x86', 'win-arm64')]
    [string]$Runtime = 'win-x64'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$onWindows = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT

function Invoke-CheckedDotNet {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)
    & $DotNet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet exited with code $LASTEXITCODE. Arguments: $($Arguments -join ' ')"
    }
}

try {
    if (-not (Get-Command -Name $DotNet -ErrorAction SilentlyContinue)) {
        throw "The .NET SDK executable '$DotNet' was not found. Install the SDK for $Framework or pass -DotNet with its path."
    }
    if ($RunGuiTests -and -not $onWindows) {
        throw '-RunGuiTests requires Windows. The portable tests and cross-build can run on this platform.'
    }
    if ($RunGuiTests -and -not [Environment]::UserInteractive) {
        throw '-RunGuiTests requires an interactive Windows desktop; this process is running without one.'
    }
    if ($RunConsoleTests -and $onWindows) {
        throw '-RunConsoleTests uses Unix pseudo-terminals. Run tests/console_pty_smoke.py on Linux/macOS; use -RunGuiTests for the native Windows control tests.'
    }

    if (-not (Get-Command -Name $Python -ErrorAction SilentlyContinue)) {
        throw "Python 3 is required to record source-bound build evidence. Install Python or pass -Python with its executable path."
    }
    if ($ReleaseGate -and $Framework -ne 'net10.0') {
        throw 'Production qualification uses net10.0; net8.0 is a compatibility target.'
    }
    & $Python (Join-Path $projectRoot 'tests/test_release_gate.py')
    if ($LASTEXITCODE -ne 0) { throw 'Release-gate validator regressions failed.' }
    $reportDirectory = Join-Path $projectRoot "artifacts/tests/$Framework"
    New-Item -ItemType Directory -Path $reportDirectory -Force | Out-Null
    $sourceFingerprint = & $Python (Join-Path $projectRoot 'scripts/source_fingerprint.py') --root $projectRoot --json (Join-Path $reportDirectory 'source-fingerprint.json')
    if ($LASTEXITCODE -ne 0 -or $sourceFingerprint -notmatch '^[0-9a-f]{64}$') { throw 'Source fingerprint generation failed.' }
    $portableReport = Join-Path $reportDirectory 'portable.json' 
    $solution = Join-Path $projectRoot 'LikeEdit.Notepad.sln'
    Invoke-CheckedDotNet -Arguments @(
        'build', $solution, '-c', $Configuration,
        "-p:LikeEditTargetFramework=$Framework", "-p:LikeEditSourceFingerprint=$sourceFingerprint", '-m:1', '-nr:false', '--nologo'
    )

    $portableAssembly = Join-Path $projectRoot "tests/LikeEdit.Tests/bin/$Configuration/$Framework/LikeEdit.Tests.dll"
    Invoke-CheckedDotNet -Arguments @($portableAssembly, '--json', $portableReport)

    $comparisonAssembly = Join-Path $projectRoot "src/LikeEdit.Console/bin/$Configuration/$Framework/LikeEdit.Console.dll"
    & $Python (Join-Path $projectRoot 'tests/comparison_cli_smoke.py') --dotnet $DotNet --assembly $comparisonAssembly --report (Join-Path $reportDirectory 'comparison-cli.json')
    if ($LASTEXITCODE -ne 0) { throw "Comparison command-line tests exited with code $LASTEXITCODE." }

    if ($RunConsoleTests) {
        $python = Get-Command -Name 'python3' -ErrorAction Stop
        $consoleAssembly = Join-Path $projectRoot "src/LikeEdit.Console/bin/$Configuration/$Framework/LikeEdit.Console.dll"
        $consoleTest = Join-Path $projectRoot 'tests/console_pty_smoke.py'
        & $python.Source $consoleTest --dotnet $DotNet --assembly $consoleAssembly --report (Join-Path $reportDirectory 'console-pty.json')
        if ($LASTEXITCODE -ne 0) { throw "Console PTY tests exited with code $LASTEXITCODE." }
    }

    if ($RunGuiTests) {
        $guiAssembly = Join-Path $projectRoot "tests/LikeEdit.WinForms.Tests/bin/$Configuration/$Framework-windows/LikeEdit.WinForms.Tests.dll"
        Invoke-CheckedDotNet -Arguments @($guiAssembly, '--json', (Join-Path $reportDirectory 'native-windows.json'))
    }

    if ($Publish) {
        $publishRoot = Join-Path $projectRoot "artifacts/$Framework/$Runtime"
        foreach ($item in @(
            @{ Project = 'src/LikeEdit.Notepad/LikeEdit.Notepad.csproj'; Directory = 'gui' },
            @{ Project = 'src/LikeEdit.Console/LikeEdit.Console.csproj'; Directory = 'console' }
        )) {
            Invoke-CheckedDotNet -Arguments @(
                'publish', (Join-Path $projectRoot $item.Project), '-c', $Configuration,
                "-p:LikeEditTargetFramework=$Framework", "-p:LikeEditSourceFingerprint=$sourceFingerprint", '-r', $Runtime,
                '--self-contained', 'false', '-p:UseAppHost=true',
                '-o', (Join-Path $publishRoot $item.Directory), '-m:1', '-nr:false', '--nologo'
            )
        }
        Write-Host "Published framework-dependent Windows applications: $publishRoot"
    }
    $finalFingerprint = & $Python (Join-Path $projectRoot 'scripts/source_fingerprint.py') --root $projectRoot
    if ($LASTEXITCODE -ne 0 -or $finalFingerprint -ne $sourceFingerprint) {
        throw 'Source/build inputs changed during verification. Rebuild before relying on these reports.'
    }
    if ($ReleaseGate) {
        & $Python (Join-Path $projectRoot 'scripts/release_gate.py') --root $projectRoot --reports $reportDirectory --output (Join-Path $reportDirectory 'release-gate.json')
        if ($LASTEXITCODE -ne 0) { throw 'Production release gate is blocked. Read release-gate.json for the missing or failed evidence.' }
    }
    Write-Host "Build and requested tests succeeded for $Framework. Portable report: $portableReport"
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
