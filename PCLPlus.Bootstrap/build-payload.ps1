param(
    [string]$Configuration = "Release",
    [string]$ProductName = "PCL_Plus NG Dev"
)

$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent $PSScriptRoot
$mainProject = Join-Path $projectRoot "PCLPlusUITest\modern\Main\PCL-Living-Fork.Modern.csproj"
$bootstrapProject = Join-Path $PSScriptRoot "PCLPlus.Bootstrap.csproj"
$staging = Join-Path $env:TEMP "PCLPlusBootstrapPayload"
$dist = Join-Path $projectRoot "dist"
$payloadZip = Join-Path $PSScriptRoot "payload.zip"
$payloadManifest = Join-Path $PSScriptRoot "payload.manifest.json"

Write-Host "== 1/4 publish main app (framework dependent) ==" -ForegroundColor Cyan
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Path $staging -Force | Out-Null

dotnet publish $mainProject -c $Configuration -r win-x64 --self-contained false -p:PublishSingleFile=false -o $staging
if ($LASTEXITCODE -ne 0) { throw "main publish failed: $LASTEXITCODE" }

Get-ChildItem $staging -Recurse -File -Include *.pdb, *.log, *.xml | Remove-Item -Force -ErrorAction SilentlyContinue
foreach ($name in @("PCL", "PCL_Plus NG Dev.exe", "PCL_Plus NG Dev.pdb")) {
    $path = Join-Path $staging $name
    if (Test-Path $path) { Remove-Item $path -Recurse -Force }
}

Write-Host "== 2/4 build sha256 manifest ==" -ForegroundColor Cyan
$files = Get-ChildItem $staging -Recurse -File | ForEach-Object {
    $relative = $_.FullName.Substring($staging.Length + 1).Replace('\', '/')
    [pscustomobject]@{
        path   = $relative
        length = $_.Length
        sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}
$mainExeInfo = (Get-Item (Join-Path $staging "LivingPCL.exe")).VersionInfo
$manifest = [pscustomobject]@{
    entry          = "LivingPCL.exe"
    version        = $mainExeInfo.FileVersion
    productVersion = $mainExeInfo.ProductVersion
    files          = @($files)
}
$json = $manifest | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText($payloadManifest, $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("manifest files: {0}" -f $files.Count)

Write-Host "== 3/4 compress payload ==" -ForegroundColor Cyan
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
Compress-Archive -Path (Join-Path $staging "*") -DestinationPath $payloadZip -CompressionLevel Optimal

Write-Host "== 4/4 publish bootstrap ==" -ForegroundColor Cyan
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Path $dist -Force | Out-Null

dotnet publish $bootstrapProject -c $Configuration -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $dist
if ($LASTEXITCODE -ne 0) { throw "bootstrap publish failed: $LASTEXITCODE" }

$built = Join-Path $dist "PCL_Plus.Bootstrap.exe"
$final = Join-Path $dist ($ProductName + ".exe")
if (Test-Path $final) { Remove-Item $final -Force }
Move-Item $built $final

Get-ChildItem $dist -File -Include *.pdb | Remove-Item -Force -ErrorAction SilentlyContinue

$size = [math]::Round((Get-Item $final).Length / 1MB, 2)
Write-Host ""
Write-Host "done: $final ($size MB)" -ForegroundColor Green
Write-Host "payload: $payloadZip"
Write-Host "manifest: $payloadManifest"
Write-Host "Copy the exe alone into an empty folder and run it."
