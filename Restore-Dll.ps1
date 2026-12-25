param(
    [string]$OutFile = (Join-Path $PSScriptRoot 'DefibMonitor.dll')
)

$ErrorActionPreference = 'Stop'

$expectedSha256 = '766CFC898ECB8B84C782D7094E0475300F74786A58FC3B9D144BF1B16D26FC00'
$b64Path = Join-Path $PSScriptRoot 'DefibMonitor.dll.gz.b64'
if (-not (Test-Path -LiteralPath $b64Path)) {
    throw "找不到备份文件：$b64Path"
}

$b64 = (Get-Content -LiteralPath $b64Path -Raw).Trim()
$compressed = [Convert]::FromBase64String($b64)
$inputStream = New-Object IO.MemoryStream(,$compressed)
$outputStream = New-Object IO.MemoryStream
$gzipStream = New-Object IO.Compression.GZipStream($inputStream, [IO.Compression.CompressionMode]::Decompress)
try {
    $gzipStream.CopyTo($outputStream)
}
finally {
    $gzipStream.Dispose()
    $inputStream.Dispose()
}
$bytes = $outputStream.ToArray()
$outputStream.Dispose()

[IO.File]::WriteAllBytes($OutFile, $bytes)
$actualSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $OutFile).Hash
if ($actualSha256 -ne $expectedSha256) {
    throw "SHA256 校验失败：期望 $expectedSha256，实际 $actualSha256"
}

Write-Output "已还原：$OutFile（$($bytes.Length) 字节）"
Write-Output "SHA256：$actualSha256"
