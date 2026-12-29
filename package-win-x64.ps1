#requires -Version 7.0
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $project = 'src/FysZeRewardOverlay.csproj'
    $version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version
    $output = "publish/v$version"
    $build = "$output/build"
    $package = "$output/FysZeRewardOverlay-v$version-win-x64.zip"

    dotnet publish $project -c Release -r win-x64 --no-self-contained -o $build
    if ($LASTEXITCODE) { throw 'Publish failed.' }

    # Older updaters only read files at the ZIP root.
    $files = @(
        "$build/FysZeRewardOverlay.exe"
        "$build/FysZeRewardOverlay.dll"
        "$build/FysZeRewardOverlay.deps.json"
        "$build/FysZeRewardOverlay.runtimeconfig.json"
        '使用说明.md'
        'ACKNOWLEDGMENTS.md'
    )
    $candidate = "$output/candidate-$([guid]::NewGuid()).zip"
    $zip = [IO.Compression.ZipFile]::Open($candidate, 'Create')
    try {
        foreach ($file in $files) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Resolve-Path $file).Path, (Split-Path $file -Leaf))
        }
    } finally {
        $zip.Dispose()
    }

    dotnet run --project tests/Overlay.Tests.csproj -c Release -- --package $candidate
    if ($LASTEXITCODE) { throw 'Release package validation failed.' }
    Move-Item -LiteralPath $candidate -Destination $package -Force
    Get-FileHash -LiteralPath $package -Algorithm SHA256
} finally {
    Pop-Location
}
