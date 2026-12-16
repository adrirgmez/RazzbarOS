# Removes what instalar-razzbaros.ps1 added. Keeps your data (logins, passwords, apps) in AppData\Local\WachichaRazzbar.
$dest = Join-Path $env:LOCALAPPDATA 'Programs\RazzbarOS'
$exe  = Join-Path $dest 'RazzbarOS.exe'

Get-Process RazzbarOS -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } |
    ForEach-Object { $_.CloseMainWindow() | Out-Null; $_.WaitForExit(10000) | Out-Null }

Remove-Item 'HKCU:\Software\Classes\RazzbarOSHTML' -Recurse -ErrorAction SilentlyContinue
Remove-Item 'HKCU:\Software\Clients\StartMenuInternet\RazzbarOS' -Recurse -ErrorAction SilentlyContinue
Remove-ItemProperty 'HKCU:\Software\RegisteredApplications' -Name RazzbarOS -ErrorAction SilentlyContinue
foreach ($ext in '.pdf', '.htm', '.html') {
    Remove-ItemProperty "HKCU:\Software\Classes\$ext\OpenWithProgids" -Name RazzbarOSHTML -ErrorAction SilentlyContinue
}
Remove-Item (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\RazzbarOS.lnk') -ErrorAction SilentlyContinue
Remove-Item $dest -Recurse -Force -ErrorAction SilentlyContinue

Write-Host 'RazzbarOS desinstalado. Elige otro navegador en Configuracion > Aplicaciones predeterminadas.'
Read-Host 'Pulsa Enter para cerrar'
