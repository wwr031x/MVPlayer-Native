# MVPlayer 插件编译脚本
#
# 用法：
#   .\build-plugin.ps1 plugins-src\SampleViz
#
# 它把指定目录下所有 .cs 编成一个 dll，输出到
#   %LOCALAPPDATA%\MVPlayerNative\plugins\<目录名>.dll
# 然后重启 MVPlayer 就会自动加载。
#
# 原理：插件通过 /r:MVPlayer.exe 引用宿主的契约类型（MVPluginBase / IPluginHost ...）。

param(
    [Parameter(Mandatory = $true)]
    [string]$SrcDir
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $root 'MVPlayer.exe'

if (-not (Test-Path $exe)) {
    throw "找不到 $exe —— 先跑一次 build.ps1 把主程序编出来（插件要引用它）"
}

$src = Join-Path $root $SrcDir
if (-not (Test-Path $src)) {
    throw "找不到源码目录 $src"
}

$files = Get-ChildItem -Path $src -Filter *.cs -Recurse -File
if ($files.Count -eq 0) {
    throw "$src 里没有 .cs 文件"
}

# 找 csc
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) { throw "找不到 csc.exe（需要 .NET Framework 4.x）" }

$pluginDir = Join-Path $env:LOCALAPPDATA 'MVPlayerNative\plugins'
if (-not (Test-Path $pluginDir)) { New-Item -ItemType Directory -Path $pluginDir -Force | Out-Null }

$name = Split-Path -Leaf $src
$out = Join-Path $pluginDir ($name + '.dll')

$refs = @(
    "$fw\System.dll",
    "$fw\System.Core.dll",
    "$fw\System.Drawing.dll",
    "$fw\System.Windows.Forms.dll",
    "$fw\System.Numerics.dll",
    "$fw\System.Net.Http.dll",
    "$fw\System.Management.dll",
    "$fw\System.Security.dll",
    "$fw\System.Xml.dll",
    $exe
)

$args = @('/nologo', '/target:library', '/optimize+', '/warn:0', "/out:$out")
foreach ($r in $refs) { $args += "/r:$r" }
foreach ($f in $files) { $args += $f.FullName }

Write-Host "编译 $name ..." -ForegroundColor Cyan
$log = Join-Path $env:TEMP ("plugin-build-" + $name + ".txt")
& $csc $args 2>&1 | Out-File -FilePath $log -Encoding utf8
$errors = Select-String -Path $log -Pattern 'error CS'
if ($errors) {
    Write-Host "编译失败：" -ForegroundColor Red
    $errors | ForEach-Object { Write-Host $_.Line -ForegroundColor Red }
    exit 1
}

if (-not (Test-Path $out)) {
    Write-Host "没有产出 dll，看日志：$log" -ForegroundColor Red
    exit 1
}

$size = [math]::Round((Get-Item $out).Length / 1KB, 1)
Write-Host ""
Write-Host "OK  $name.dll  $size KB" -ForegroundColor Green
Write-Host "输出：$out"
Write-Host "重启 MVPlayer 生效。插件日志在 app.log 里搜 [plugin]。" -ForegroundColor Yellow
