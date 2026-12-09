$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$fx = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fx "csc.exe"
$outExe = Join-Path $root "BeboClothesServer.exe"

$sources = @(
    (Join-Path $root "src\HttpServer.cs"),
    (Join-Path $root "src\Security.cs"),
    (Join-Path $root "src\StoreDb.cs"),
    (Join-Path $root "src\AramexService.cs"),
    (Join-Path $root "src\ApiHandlers.cs"),
    (Join-Path $root "src\Program.cs")
)

& $csc /nologo /optimize+ /target:exe /out:$outExe `
    /reference:"$fx\System.Web.Extensions.dll" `
    /reference:"$fx\System.Net.Http.dll" `
    /reference:"$fx\System.Drawing.dll" `
    $sources

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}
Write-Host "Built $outExe successfully."
