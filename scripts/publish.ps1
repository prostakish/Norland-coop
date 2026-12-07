param(
    [string]$Output = 'dist',
    [switch]$FrameworkDependent
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root

try {
    $selfContained = (-not $FrameworkDependent).ToString().ToLowerInvariant()

    $publishArgs = @(
        '-c', 'Release',
        '-r', 'win-x64',
        '--self-contained', $selfContained,
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:DebugType=None',
        '-p:DebugSymbols=false',
        '-v', 'quiet',
        '--nologo'
    )

    if (Test-Path $Output) {
        Remove-Item $Output -Recurse -Force
    }

    dotnet publish 'src\Norland.ModLoader.Manager\Norland.ModLoader.Manager.csproj' @publishArgs -o "$Output\manager"
    dotnet publish 'src\Norland.ModLoader.Cli\Norland.ModLoader.Cli.csproj' @publishArgs -o "$Output\cli"

    Copy-Item "$Output\manager\Norland.ModLoader.Manager.exe" "$Output\NorlandMods.exe" -Force
    Copy-Item "$Output\cli\Norland.ModLoader.Cli.exe" "$Output\norland-mods.exe" -Force
    Remove-Item "$Output\manager" -Recurse -Force
    Remove-Item "$Output\cli" -Recurse -Force

    Copy-Item 'docs\dist-readme.txt' "$Output\README.txt" -Force

    Write-Host "Built: $Output"
}
finally {
    Pop-Location
}
