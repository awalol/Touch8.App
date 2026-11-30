$ErrorActionPreference = 'Stop'

function Remove-ReleaseDirectory([string]$Path) {
    $directory = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($null -eq $directory) {
        return
    }

    if (-not $directory.PSIsContainer -or $directory.Parent.FullName -ne $outputDirectory -or
        ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unexpected release directory: $Path"
    }

    $link = Get-ChildItem -LiteralPath $directory.FullName -Recurse -Force -Attributes ReparsePoint |
        Select-Object -First 1
    if ($null -ne $link) {
        throw "Unexpected link in release directory: $($link.FullName)"
    }

    Remove-Item -LiteralPath $directory.FullName -Recurse -Force
}

$dotnet = Get-Command dotnet -CommandType Application
Add-Type -AssemblyName System.IO.Compression.FileSystem

$outputDirectory = Join-Path $PSScriptRoot 'bin'
$output = Get-Item -LiteralPath $outputDirectory -Force -ErrorAction SilentlyContinue
if ($null -eq $output) {
    $output = New-Item -Path $outputDirectory -ItemType Directory
}
if (-not $output.PSIsContainer -or ($output.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw "Unexpected release output directory: $outputDirectory"
}
$outputDirectory = $output.FullName

$projectPath = Join-Path $PSScriptRoot 'src\Touch8.App\Touch8.App.csproj'
$archivePath = Join-Path $outputDirectory 'Touch8-win-x64.zip'
$buildDirectory = Join-Path $outputDirectory '.release-build'
$publishDirectory = Join-Path $buildDirectory 'Touch8-win-x64'
$artifactsDirectory = Join-Path $buildDirectory 'artifacts'
$stagedArchive = Join-Path $buildDirectory 'Touch8-win-x64.zip'
$lockPath = Join-Path $outputDirectory '.release-build.lock'
$buildLock = [IO.FileStream]::new($lockPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write,
    [IO.FileShare]::None, 4096, [IO.FileOptions]::DeleteOnClose)

try {
    Remove-ReleaseDirectory $buildDirectory
    Remove-ReleaseDirectory (Join-Path $outputDirectory 'release-win-x64')
    [IO.File]::Delete($archivePath)

    try {
        & $dotnet.Source publish $projectPath -c Release -r win-x64 --self-contained true `
            --artifacts-path $artifactsDirectory --output $publishDirectory
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet publish failed with exit code $LASTEXITCODE."
        }

        foreach ($requiredFile in 'Touch8.App.exe', 'Touch8.App.pri') {
            if (-not (Test-Path -LiteralPath (Join-Path $publishDirectory $requiredFile) -PathType Leaf)) {
                throw "Publish output is missing $requiredFile."
            }
        }

        Get-ChildItem -LiteralPath $publishDirectory -Recurse -File -Force -Filter '*.pdb' |
            ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }

        [IO.Compression.ZipFile]::CreateFromDirectory($publishDirectory, $stagedArchive,
            [IO.Compression.CompressionLevel]::Optimal, $true)
        Move-Item -LiteralPath $stagedArchive -Destination $archivePath
    }
    finally {
        Remove-ReleaseDirectory $buildDirectory
    }
}
finally {
    $buildLock.Dispose()
}

Write-Host "Release package: $archivePath"
