# GUI smoke test: launch driverpack_creator.exe with a source, click one button, screenshot, close.
#   powershell -ExecutionPolicy Bypass -File tools\gui-smoke.ps1 -Source <folder|pack> -Shot out.png
#   powershell -ExecutionPolicy Bypass -File tools\gui-smoke.ps1 -Source <pack> -Shot out.png -Button 설치 -Yes
# Keep this file UTF-8 *with BOM*: Windows PowerShell 5.1 reads BOM-less scripts as ANSI and garbles the Korean names.
# Buttons are clicked by screen position: PowerShell's managed UI Automation client sees WinForms
# buttons as plain panes without an Invoke pattern.
# -Button 설치 -Yes really installs: use a pack that matches nothing (pnputil is then never called) unless you mean it.
param(
  [string]$Exe,   # default: ..\bin\driverpack_creator.exe next to this script
  [Parameter(Mandatory = $true)][string]$Source,
  [Parameter(Mandatory = $true)][string]$Shot,
  [string]$Button = "미리보기 (설치 안 함)",
  [switch]$Yes,  # press Enter on the confirmation dialog (its default button is Yes)
  [int]$Wait = 3 # seconds to wait after the click (a .7z preview takes longer)
)
$ErrorActionPreference = 'Stop'
# $PSScriptRoot is empty inside param defaults on PowerShell 5.1, so resolve here.
if (-not $Exe) { $Exe = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) '..\bin\driverpack_creator.exe' }
$Exe = (Resolve-Path $Exe).Path
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class W {
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rt, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(int f, int x, int y, int d, int e);
}
"@
[W]::SetProcessDPIAware() | Out-Null
$p = Start-Process -FilePath $Exe -ArgumentList "`"$Source`"" -PassThru
for ($i = 0; $i -lt 40 -and $p.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $p.Refresh() }
if ($p.MainWindowHandle -eq 0) { throw "GUI window did not appear" }
Start-Sleep -Seconds 3   # initial device scan

$win = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$cond = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, $Button)
$btn = $win.FindFirst([Windows.Automation.TreeScope]::Descendants, $cond)
if (-not $btn) { $p.Kill(); throw "button not found: $Button" }
$b = $btn.Current.BoundingRectangle
[W]::SetForegroundWindow($p.MainWindowHandle) | Out-Null; Start-Sleep -Milliseconds 300
[W]::SetCursorPos([int]($b.X + $b.Width / 2), [int]($b.Y + $b.Height / 2)) | Out-Null
[W]::mouse_event(2, 0, 0, 0, 0); [W]::mouse_event(4, 0, 0, 0, 0)   # left button down, up
if ($Yes) { Start-Sleep -Seconds 1; (New-Object -ComObject WScript.Shell).SendKeys("{ENTER}") }
Start-Sleep -Seconds $Wait

[W]::SetForegroundWindow($p.MainWindowHandle) | Out-Null; Start-Sleep -Milliseconds 500
$r = New-Object W+R; [W]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
$bmp = New-Object Drawing.Bitmap ($r.Rt - $r.L), ($r.B - $r.T)
$g = [Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size)
$bmp.Save($Shot); $g.Dispose(); $bmp.Dispose()
$p.CloseMainWindow() | Out-Null
if (-not $p.WaitForExit(5000)) { $p.Kill() }
"screenshot: $Shot"
