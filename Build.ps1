param(
    [string]$WrathInstallDir,
    [string[]]$Additional3R = @()
)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    if (-not $WrathInstallDir -and (Test-Path -LiteralPath 'GamePath.props')) {
        $WrathInstallDir = ([xml](Get-Content -LiteralPath 'GamePath.props' -Raw)).Project.PropertyGroup.WrathInstallDir
    }
    if (-not $WrathInstallDir) { throw 'Pass -WrathInstallDir or create GamePath.props.' }
    $game = (Resolve-Path -LiteralPath $WrathInstallDir).Path
    dotnet build QqyxCore.slnx -c Release "-p:WrathInstallDir=$game"
    if ($LASTEXITCODE) { throw 'Compilation failed.' }
    $checks = 'tests\bin\Release\net481\QqyxCore.Checks.exe'
    & $checks $game
    if ($LASTEXITCODE) { throw 'Standalone checks failed.' }
    $installed = Join-Path $game 'Mods\Qqyx3RExpansion\Qqyx3RExpansion.dll'
    $libraries = @($Additional3R)
    if (Test-Path -LiteralPath $installed) { $libraries += $installed }
    foreach ($library in ($libraries | Select-Object -Unique)) {
        & $checks $game $library
        if ($LASTEXITCODE) { throw "Core-first checks failed ($library)." }
        & $checks $game $library reverse
        if ($LASTEXITCODE) { throw "3R-first checks failed ($library)." }
    }

    dotnet build src -c Release -t:PackageMod --no-restore "-p:WrathInstallDir=$game"
    if ($LASTEXITCODE) { throw 'Packaging failed.' }
    $out = New-Item -ItemType Directory -Path 'artifacts' -Force
    $core = Get-Content -LiteralPath 'src\Info.json' -Raw -Encoding UTF8 | ConvertFrom-Json
    $example = Get-Content -LiteralPath 'example\Info.json' -Raw -Encoding UTF8 | ConvertFrom-Json
    $name = "$($core.Id)-$($core.Version).zip"
    Copy-Item -LiteralPath (Join-Path 'src\bin\Release' $name) -Destination $out.FullName -Force
    $demo = New-Item -ItemType Directory -Path (Join-Path $out.FullName $example.Id) -Force
    Copy-Item -LiteralPath 'example\Info.json', 'LICENSE', 'example\bin\Release\net481\QqyxCore.Example.dll' -Destination $demo.FullName -Force
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $demoZip = Join-Path $out.FullName "$($example.Id)-$($example.Version).zip"
    Compress-Archive -LiteralPath $demo.FullName -DestinationPath $demoZip -Force
    foreach ($info in @($core,$example)) {
        $file = Join-Path $out.FullName "$($info.Id)-$($info.Version).zip"
        $zip = [IO.Compression.ZipFile]::OpenRead($file)
        try {
            $expected = @('Info.json','LICENSE',$info.AssemblyName) | ForEach-Object { "$($info.Id)/$_" }
            $actual = $zip.Entries | ForEach-Object { $_.FullName.Replace('\','/') }
            if (Compare-Object -ReferenceObject $expected -DifferenceObject $actual -CaseSensitive) {
                throw "Unexpected archive contents in $file"
            }
            $entry = $zip.Entries | Where-Object Name -eq $info.AssemblyName
            $memory = New-Object System.IO.MemoryStream
            $stream = $entry.Open()
            try { $stream.CopyTo($memory) } finally { $stream.Dispose() }
            $dll = [Reflection.Assembly]::Load($memory.ToArray()).GetName()
            $memory.Dispose()
            if ($dll.Name -cne $info.Id -or $dll.Version -ne [version]$info.Version) { throw "Metadata mismatch in $file" }
            Write-Output "Verified $file"
        } finally { $zip.Dispose() }
    }
} finally { Pop-Location }
