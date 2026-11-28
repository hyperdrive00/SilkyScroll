# Builds SilkyScroll.exe with the C# compiler that ships with Windows (.NET Framework 4.x). No install needed.
#   .\build.ps1            build only
#   .\build.ps1 -Restart   build, then replace the running SilkyScroll with the new one
#                          (updates the installed copy if SilkyScroll is installed)
#   .\build.ps1 -Install   build, then install for this Windows user and start it in the tray
param([switch]$Restart, [switch]$Install)
$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$bin = Join-Path $root 'bin'
$exe = Join-Path $bin 'SilkyScroll.exe'
$ico = Join-Path $bin 'SilkyScroll.ico'
$tmp = Join-Path $bin 'SilkyScroll.icongen.exe'
New-Item -ItemType Directory -Force $bin | Out-Null

$running = Get-Process SilkyScroll -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
if ($running) {
    if (-not $Restart) { throw "SilkyScroll is running from $exe. Exit it from the tray icon, or run .\build.ps1 -Restart." }
    $running | Stop-Process -Force
    $running | Wait-Process -Timeout 5 -ErrorAction SilentlyContinue
}

$src = @(Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName })
$common = @('/nologo', '/optimize+', '/target:winexe', '/platform:anycpu', '/utf8output',
            '/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:Microsoft.VisualBasic.dll')

# Pass 1 renders the icon, pass 2 embeds it.
& $csc @common "/out:$tmp" @src
if ($LASTEXITCODE -ne 0) { throw "Compile failed." }
& $tmp --export-icon $ico | Out-Null
Remove-Item $tmp -Force

& $csc @common "/out:$exe" "/win32icon:$ico" @src
if ($LASTEXITCODE -ne 0) { throw "Compile failed." }
Write-Host "Built $exe"

$installed = Join-Path $env:LOCALAPPDATA 'Programs\SilkyScroll\SilkyScroll.exe'
if ($Install -or ($Restart -and (Test-Path $installed))) {
    # Closes the running copy, copies the new exe into place and starts it in the tray.
    $p = Start-Process $exe -ArgumentList "--install", "--quiet" -PassThru
    $p.WaitForExit()  # not -Wait: that would also wait for the installed copy it starts
    if ($p.ExitCode -ne 0) { throw "Install failed." }
    Write-Host "Installed to $installed and started in the tray."
}
elseif ($Restart) { Start-Process $exe -ArgumentList '--takeover', '--tray'; Write-Host "Started SilkyScroll in the tray (not installed; no install question)." }
