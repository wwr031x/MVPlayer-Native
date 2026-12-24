Add-Type -AssemblyName System.Drawing
$root = 'D:\MVPlayer-Native'
$outDir = Join-Path $env:TEMP 'vizshots'
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }
$settings = Join-Path $env:LOCALAPPDATA 'MVPlayerNative\settings.json'
$exe = Join-Path $root 'MVPlayer.exe'

$sig = @'
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int n);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint f,uint dx,uint dy,uint d,UIntPtr e);
public struct RECT { public int L,T,R,B; }
'@
Add-Type -MemberDefinition $sig -Name WN -Namespace UN

function ClickAt($x, $y) {
  [UN.WN]::SetCursorPos($x, $y) | Out-Null
  Start-Sleep -Milliseconds 120
  [UN.WN]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
  [UN.WN]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
  Start-Sleep -Milliseconds 150
}

\$presets = @('cover','orbit','vinyl')
foreach ($p in $presets) {
  $t = Get-Content $settings -Raw -Encoding UTF8
  $t = $t -replace '"preset":"[^"]*"', ('"preset":"' + $p + '"')
  [System.IO.File]::WriteAllText($settings, $t, (New-Object System.Text.UTF8Encoding($false)))
  Get-Process -Name MVPlayer -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep -Milliseconds 700
  Start-Process -FilePath $exe -WorkingDirectory $root
  Start-Sleep -Seconds 16
  $proc = Get-Process -Name MVPlayer -ErrorAction SilentlyContinue
  if (-not $proc) { Write-Output ($p + ' FAIL'); continue }
  $h = $proc.MainWindowHandle
  [UN.WN]::ShowWindow($h, 9) | Out-Null
  [UN.WN]::SetForegroundWindow($h) | Out-Null
  Start-Sleep -Milliseconds 900
  $r = New-Object UN.WN+RECT
  [UN.WN]::GetWindowRect($h, [ref]$r) | Out-Null
  # click the "continue playing" card (window-relative 330,219)
  ClickAt ($r.L + 330) ($r.T + 219)
  Start-Sleep -Seconds 9
  $h2 = (Get-Process -Name MVPlayer -ErrorAction SilentlyContinue).MainWindowHandle
  $r2 = New-Object UN.WN+RECT
  [UN.WN]::GetWindowRect($h2, [ref]$r2) | Out-Null
  $w = $r2.R - $r2.L; $ht = $r2.B - $r2.T
  if ($w -le 0 -or $ht -le 0) { Write-Output ($p + ' FAIL rect'); continue }
  $bmp = New-Object System.Drawing.Bitmap $w, $ht
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($r2.L, $r2.T, 0, 0, (New-Object System.Drawing.Size $w, $ht))
  $g.Dispose()
  $bmp.Save((Join-Path $outDir ($p + '.png')), [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  Write-Output ($p + ' OK')
}
Write-Output 'DONE'

