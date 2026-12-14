param([switch]$Test, [switch]$DesktopTest)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$localSdk = Join-Path $env:LOCALAPPDATA 'DesktopMemoBuild\dotnet'
if (Test-Path -LiteralPath "$localSdk\dotnet.exe") {
    $env:DOTNET_ROOT = $localSdk
    $env:PATH = "$localSdk;$env:PATH"
}
Push-Location -LiteralPath $PSScriptRoot
try {
    if ($Test -or $DesktopTest) {
        $testArgs = @((Join-Path $PSScriptRoot 'build\checks'))
        if ($DesktopTest) { $testArgs += '--desktop' }
        dotnet run --project .\Memo.Tests -c Release -- @testArgs
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }
    dotnet publish .\DesktopMemo\DesktopMemo.csproj -r win-x64 -c Release --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -p:DebugType=None -o .\build\publish
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
    $exe = (Get-ChildItem -LiteralPath '.\build\publish' -File -Filter '*.exe' | Select-Object -First 1)
    if (!$exe) { throw 'Application binary missing.' }
    Copy-Item -LiteralPath $exe.FullName -Destination (Join-Path $PSScriptRoot $exe.Name) -Force
    $archive = Join-Path $PSScriptRoot 'DesktopMemo-Win10-x64-1.6.0.zip'
    Compress-Archive -LiteralPath @($exe.FullName, "$PSScriptRoot\使用说明.txt", "$PSScriptRoot\licenses") -DestinationPath $archive -Force
    Get-Item -LiteralPath $archive, (Join-Path $PSScriptRoot $exe.Name) | Select-Object Name, Length
}
finally { Pop-Location }
