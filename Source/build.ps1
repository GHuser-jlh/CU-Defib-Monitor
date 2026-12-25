param(
    [string]$GameDir = 'D:\Game data\steamapps\common\Casualties Unknown',
    [string]$OutFile = (Join-Path (Split-Path -Parent $PSScriptRoot) 'DefibMonitor.dll')
)

$ErrorActionPreference = 'Stop'

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw "找不到 .NET Framework 4.x 编译器：$compiler"
}

$bepInExCore = Join-Path $GameDir 'BepInEx\core'
$managed = Join-Path $GameDir 'CasualtiesUnknown_Data\Managed'
$required = @(
    (Join-Path $bepInExCore 'BepInEx.dll'),
    (Join-Path $managed 'Assembly-CSharp.dll'),
    (Join-Path $managed 'UnityEngine.CoreModule.dll'),
    (Join-Path $managed 'UnityEngine.AudioModule.dll')
)
foreach ($file in $required) {
    if (-not (Test-Path -LiteralPath $file)) {
        throw "找不到依赖：$file（请用 -GameDir 指定游戏目录）"
    }
}

$references = @(
    (Join-Path $framework 'mscorlib.dll'),
    (Join-Path $framework 'System.dll'),
    (Join-Path $framework 'System.Core.dll'),
    (Join-Path $framework 'netstandard.dll'),
    (Join-Path $bepInExCore 'BepInEx.dll'),
    (Join-Path $bepInExCore '0Harmony.dll'),
    (Join-Path $managed 'Assembly-CSharp.dll'),
    (Join-Path $managed 'UnityEngine.dll'),
    (Join-Path $managed 'UnityEngine.CoreModule.dll'),
    (Join-Path $managed 'UnityEngine.AudioModule.dll'),
    (Join-Path $managed 'UnityEngine.UI.dll'),
    (Join-Path $managed 'Unity.TextMeshPro.dll')
)

$sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter *.cs | Sort-Object Name
$responseFile = Join-Path ([IO.Path]::GetTempPath()) 'DefibMonitor.build.rsp'
$lines = @(
    '/nologo',
    '/target:library',
    '/platform:x64',
    '/optimize+',
    '/nostdlib+',
    '/codepage:65001',
    '/nowarn:1684',
    "/out:`"$OutFile`""
)
foreach ($reference in $references) {
    $lines += "/reference:`"$reference`""
}
foreach ($source in $sources) {
    $lines += "`"$($source.FullName)`""
}
[IO.File]::WriteAllLines($responseFile, $lines, [Text.UTF8Encoding]::new($false))

& $compiler /noconfig "@$responseFile"
if ($LASTEXITCODE -ne 0) {
    throw "编译失败（csc 退出码 $LASTEXITCODE）"
}

$built = Get-Item -LiteralPath $OutFile
$hash = (Get-FileHash -LiteralPath $OutFile -Algorithm SHA256).Hash
Write-Output "编译完成：$($built.FullName)（$($built.Length) 字节）"
Write-Output "SHA256：$hash"
