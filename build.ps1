# MVPlayer Native build script - plain csc, single exe, no MSBuild / no NuGet / no third-party DLL
#
#   powershell -ExecutionPolicy Bypass -File build.ps1
#   powershell -ExecutionPolicy Bypass -File build.ps1 -Run
#
param(
    [switch]$Run
)

$ErrorActionPreference = 'Stop'

$root   = Split-Path -Parent ((Resolve-Path -LiteralPath $MyInvocation.MyCommand.Path).Path)
$src    = Join-Path $root 'src'
$outDir = Join-Path $root 'build'
$exe    = Join-Path $outDir 'MVPlayer.exe'
$icon   = Join-Path $root 'assets\app.ico'

$fw  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) {
    $csc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) { throw "csc.exe not found (.NET Framework 4.x missing)" }

if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }

# kill running instance first, otherwise the exe file is locked
Get-Process -Name 'MVPlayer' -ErrorAction SilentlyContinue | ForEach-Object {
    try { $_.Kill(); } catch { }
}
Start-Sleep -Milliseconds 250

$refs = @(
    'System.dll',
    'System.Core.dll',
    'System.Drawing.dll',
    'System.Windows.Forms.dll',
    'System.Net.Http.dll',
    'System.Web.Extensions.dll',
    'System.Runtime.Serialization.dll',
    'System.Xml.dll',
    'System.Numerics.dll',
    'System.IO.Compression.dll',
    'System.IO.Compression.FileSystem.dll',
    (Join-Path $fw 'WPF\PresentationCore.dll'),
    (Join-Path $fw 'WPF\WindowsBase.dll')
)

$mediaWinmd  = Join-Path $env:WINDIR 'System32\WinMetadata\Windows.Media.winmd'
$foundWinmd  = Join-Path $env:WINDIR 'System32\WinMetadata\Windows.Foundation.winmd'
$winRtInterop = Join-Path $fw 'System.Runtime.InteropServices.WindowsRuntime.dll'
$hasWinRt = (Test-Path $mediaWinmd) -and (Test-Path $foundWinmd) -and (Test-Path $winRtInterop)
if ($hasWinRt) {
    $refs += (Join-Path $fw 'System.Runtime.dll')
    $refs += $winRtInterop
    $refs += $mediaWinmd
    $refs += $foundWinmd
}

$cscArgs = @('/nologo', '/target:winexe', '/optimize+', '/warn:4', "/out:$exe")
if ($hasWinRt) { $cscArgs += '/define:HAS_WINRT' }
foreach ($r in $refs) { $cscArgs += "/r:$r" }
if (Test-Path $icon) { $cscArgs += "/win32icon:$icon" }
$manifest = Join-Path $root 'assets\app.manifest'
if (Test-Path $manifest) { $cscArgs += "/win32manifest:$manifest" }
$cscArgs += "/recurse:$src\*.cs"

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$output = & $csc @cscArgs 2>&1
$code = $LASTEXITCODE
$sw.Stop()

$files = @(Get-ChildItem -Path $src -Recurse -Filter '*.cs' -ErrorAction SilentlyContinue)
$lines = 0
foreach ($f in $files) { $lines += @(Get-Content -LiteralPath $f.FullName -ErrorAction SilentlyContinue).Count }

if ($code -ne 0) {
    Write-Host "==== BUILD FAILED ($($files.Count) files / $lines lines) ====" -ForegroundColor Red
    $output | ForEach-Object { Write-Host $_ }
    exit 1
}

if ($output) {
    $output | ForEach-Object { Write-Host $_ -ForegroundColor Yellow }
}

$size = [math]::Round((Get-Item $exe).Length / 1KB, 1)
Write-Host ("BUILD OK  {0}   {1} KB   {2} files / {3} lines / {4:n1}s" -f `
    (Split-Path $exe -Leaf), $size, $files.Count, $lines, $sw.Elapsed.TotalSeconds) -ForegroundColor Green

# 同步到根目录：插件用 /r:MVPlayer.exe 引用的是根目录的 exe，
# 不拷的话插件编译会报 CS0234（找不到新增的接口类型）
$rootExe = Join-Path $root 'MVPlayer.exe'
try {
    Copy-Item $exe $rootExe -Force
} catch {
    Write-Host "警告：拷贝到根目录失败：$($_.Exception.Message)" -ForegroundColor Yellow
}

# 桌面上的 MVPlayer.exe 是用户常用的启动入口；插件目录是全局共享的，
# 如果桌面 exe 比插件旧，会出现 MissingMethodException（新旧版本混用）。
# 所以桌面若已有副本，构建时一并覆盖，避免两处 exe 版本分叉。
$desktopDir = [System.IO.Path]::GetDirectoryName($root)
if ([System.IO.Path]::GetFileName($desktopDir) -ne 'Desktop') {
    $desktopDir = if ($env:USERPROFILE) { Join-Path $env:USERPROFILE 'Desktop' } else { $null }
}
if ($desktopDir) {
    $desktopExe = Join-Path $desktopDir 'MVPlayer.exe'
    if ((Test-Path -LiteralPath $desktopExe) -and ($desktopExe -ne $rootExe)) {
        try {
            Copy-Item $exe $desktopExe -Force
        } catch {
            Write-Host "警告：同步桌面 MVPlayer.exe 失败：$($_.Exception.Message)" -ForegroundColor Yellow
        }
    }
}

if ($Run) {
    Write-Host "launching $exe ..."
    Start-Process -FilePath $exe -WorkingDirectory $outDir
}
