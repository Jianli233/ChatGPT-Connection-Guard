param([switch]$Test)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $compiler)) { throw 'Install .NET Framework 4.8 on Windows x64.' }
Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force -Path bin | Out-Null
    $common = @('/nologo', '/codepage:65001', '/platform:x64', '/optimize+')
    & $compiler @common /target:winexe /win32icon:Lele.ico /out:bin\ChatGPT-Connection-Guard.exe Engine.cs Review.cs Guard.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    Write-Host 'Built bin\ChatGPT-Connection-Guard.exe'
    if ($Test) {
        & $compiler @common /out:bin\Tests.exe Engine.cs Review.cs Tests.cs
        if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
        $db = Join-Path $PSScriptRoot ('bin\fixture-' + [guid]::NewGuid().ToString('N') + '.sqlite')
        try {
            & node .\fixture.cjs $db
            if ($LASTEXITCODE -ne 0) { throw 'Fixture failed. Use Node.js 24.' }
            & .\bin\Tests.exe $db
            if ($LASTEXITCODE -ne 0) { throw 'Test failed.' }
        } finally {
            if (Test-Path -LiteralPath $db) { Remove-Item -LiteralPath $db }
        }
    }
} finally {
    Pop-Location
}
