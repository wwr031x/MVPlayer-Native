# MVPlayer 正式版打包脚本
#
#   powershell -ExecutionPolicy Bypass -File release.ps1
#   powershell -ExecutionPolicy Bypass -File release.ps1 -SkipPlugins   # 只重打主程序
#
# 产出：
#   dist\MVPlayer-<版本>-win64\        解压即用的绿色目录
#   dist\MVPlayer-<版本>-win64.zip     发给用户的就是这个
#
# 分发结构（解压后）：
#   MVPlayer.exe       主程序（单文件，无第三方 DLL）
#   plugins\*.dll      官方可视化 + 四个平台插件（首次启动自动补进 %LOCALAPPDATA%）
#   使用说明.txt

param(
    [switch]$SkipPlugins
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

# ---------- 版本号：唯一来源是 src\AppInfo.cs 的 AssemblyVersion ----------
$info = Join-Path $root 'src\AppInfo.cs'
if (-not (Test-Path $info)) { throw "找不到 $info" }
$m = Select-String -Path $info -Pattern 'AssemblyVersion\("([\d\.]+)"\)' | Select-Object -First 1
if (-not $m) { throw "AppInfo.cs 里没有 AssemblyVersion" }
$ver = $m.Matches[0].Groups[1].Value
$shortVer = ($ver -split '\.')[0..2] -join '.'
Write-Host "版本：$ver" -ForegroundColor Cyan

# ---------- 1. 主程序 ----------
Write-Host ""
Write-Host "===== 1/3 编译主程序 =====" -ForegroundColor Cyan
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'build.ps1')
if ($LASTEXITCODE -ne 0) { throw "主程序编译失败" }

# ---------- 2. 插件 ----------
if (-not $SkipPlugins) {
    Write-Host ""
    Write-Host "===== 2/3 编译插件 =====" -ForegroundColor Cyan
    $pluginSrc = Join-Path $root 'plugins-src'
    $dirs = Get-ChildItem -Path $pluginSrc -Directory | Sort-Object Name
    if ($dirs.Count -eq 0) { throw "plugins-src 下没有插件目录" }
    foreach ($d in $dirs) {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'build-plugin.ps1') ("plugins-src\" + $d.Name)
        if ($LASTEXITCODE -ne 0) { throw ("插件编译失败：" + $d.Name) }
    }
} else {
    Write-Host ""
    Write-Host "===== 2/3 跳过插件编译（-SkipPlugins） =====" -ForegroundColor Yellow
}

# ---------- 3. 组装分发包 ----------
Write-Host ""
Write-Host "===== 3/3 组装分发包 =====" -ForegroundColor Cyan

$distRoot = Join-Path $root 'dist'
$pkgName = "MVPlayer-$shortVer-win64"
$pkg = Join-Path $distRoot $pkgName
if (Test-Path $pkg) { Remove-Item -Path $pkg -Recurse -Force }
New-Item -ItemType Directory -Path $pkg -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $pkg 'plugins') -Force | Out-Null

Copy-Item (Join-Path $root 'build\MVPlayer.exe') (Join-Path $pkg 'MVPlayer.exe') -Force

$localPlugins = Join-Path $env:LOCALAPPDATA 'MVPlayerNative\plugins'
$count = 0
if (Test-Path $localPlugins) {
    foreach ($dll in (Get-ChildItem -Path $localPlugins -Filter '*.dll')) {
        Copy-Item $dll.FullName (Join-Path $pkg ('plugins\' + $dll.Name)) -Force
        $count++
    }
}
Write-Host ("内置插件 {0} 个" -f $count) -ForegroundColor Green

# 使用说明
$readme = @"
$($pkgName)
=======================

MVPlayer Native —— 第三方音乐播放器，把网易云 / QQ 音乐 / 酷狗 / 汽水四个平台的
歌单汇成一张，带 3D 可视化与滚动歌词。

一、怎么用
  1. 解压整个文件夹（不要只拖 exe 出来，plugins 目录要跟着）
  2. 双击 MVPlayer.exe
  3. 首次启动会自动把内置插件装到：
     %LOCALAPPDATA%\MVPlayerNative\plugins
     （已有同名插件不会覆盖，你自己编的插件永远优先）
  4. 右上角头像 → 切换账号 → 登录四个平台（扫码 / 粘贴 Cookie 都可以）
  5. 按空格播放，方向键快进快退，滚轮调歌词偏移

二、数据放在哪
  %LOCALAPPDATA%\MVPlayerNative\
    settings.json   设置与登录态
    cache\          封面、歌词、音频缓存
    logs\app.log    运行日志（反馈问题时把最后 200 行发出来）

三、常见问题
  · 某首歌点了没反应 / 只能试听：那是平台侧的 VIP 或版权限制，
    播放条上的提示会说明原因（免费试听 / 需要会员 / 需要付费）。
  · 汽水音乐已接入扫码登录：右上角头像 → 切换账号 → 汽水音乐 → 扫码确认。
    如果二维码过期或平台风控验证失败，刷新二维码重试，或用「粘贴 Cookie 登录」：
    在浏览器登录 qishui.com 后，把 Cookie 整段贴进去即可。
  · 界面卡顿：设置里把"可视化预设"切到 classic 最省，
    插件可视化更耗显卡。

四、版本
  版本号：$ver
  这不是官方客户端，仅用于个人学习研究。
"@
$readmePath = Join-Path $pkg '使用说明.txt'
[System.IO.File]::WriteAllText($readmePath, $readme, (New-Object System.Text.UTF8Encoding($false)))

# 打 zip —— 先在临时目录生成，再移进 dist。
# 直接 CreateFromDirectory(dist, dist\xx.zip) 会「自己打包自己」，文件被占用必炸。
$zip = Join-Path $distRoot ($pkgName + '.zip')
if (Test-Path $zip) { Remove-Item $zip -Force }
$tmpZip = Join-Path $env:TEMP ($pkgName + '.zip')
if (Test-Path $tmpZip) { Remove-Item $tmpZip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($pkg, $tmpZip, [System.IO.Compression.CompressionLevel]::Optimal, $true)
Move-Item -Path $tmpZip -Destination $zip -Force

$exeSize = [math]::Round((Get-Item (Join-Path $pkg 'MVPlayer.exe')).Length / 1KB, 1)
$zipSize = [math]::Round((Get-Item $zip).Length / 1KB, 1)

Write-Host ""
Write-Host "======================================" -ForegroundColor Green
Write-Host ("发布包就绪  v{0}" -f $shortVer) -ForegroundColor Green
Write-Host ("  目录：{0}" -f $pkg)
Write-Host ("  ZIP ：{0}  ({1} KB)" -f $zip, $zipSize)
Write-Host ("  主程序 {0} KB / 插件 {1} 个" -f $exeSize, $count)
Write-Host "======================================" -ForegroundColor Green
