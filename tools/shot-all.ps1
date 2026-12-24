Add-Type -AssemblyName System.Drawing
$root = 'D:\MVPlayer-Native'
$outDir = Join-Path $env:TEMP 'vizshots'
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }
$settings = Join-Path $env:LOCALAPPDATA 'MVPlayerNative\settings.json'
$exe = Join-Path $root 'MVPlayer.exe'
$presets = @('cover','silk','tunnel','orbit','void','vinyl','wallpaper','skull','bars','eclipse','rain','prism','abyss')
foreach ($p in $presets) {
  $t = Get-Content $settings -Raw -Encoding UTF8
  $t = $t -replace '"preset":"[^"]*"', ('"preset":"' + $p + '"')
  [System.IO.File]::WriteAllText($settings, $t, (New-Object System.Text.UTF8Encoding($false)))
  Get-Process -Name MVPlayer -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep -Milliseconds 700
  Start-Process -FilePath $exe -WorkingDirectory $root
  Start-Sleep -Seconds 15
  $proc = Get-Process -Name MVPlayer -ErrorAction SilentlyContinue
  if (-not $proc) { Write-Output ($p + ' FAIL запуск'); continue }
  $h = $proc.MainWindowHandle
  $sig = '[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int n); [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r); public struct RECT { public int L,T,R,B; }'
  Add-Type -MemberDefinition $sig -Name WM -Namespace UM
  [UM.WM]::ShowWindow($h, 9) | Out-Null
  Start-Sleep -Milliseconds 900
  $r = New-Object UM.WM+RECT
  [UM.WM]::GetWindowRect($h, [ref]$r) | Out-Null
  $w = $r.R - $r.L; $ht = $r.B - $r.T
  if ($w -le 0 -or $ht -le 0) { Write-Output ($p + ' FAIL rect'); continue }
  $bmp = New-Object System.Drawing.Bitmap $w, $ht
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size $w, $ht))
  $g.Dispose()
  $bmp.Save((Join-Path $outDir ($p + '.png')), [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  Write-Output ($p + ' OK ' + $w + 'x' + $ht)
}
Write-Output 'DONE'
