# Installs RazzbarOS for the current user and registers it with Windows as a browser (links, .pdf, .html).
# Everything goes under HKCU / the user's folders: no administrator needed. Undo with desinstalar-razzbaros.ps1.
$ErrorActionPreference = 'Stop'
$src  = Join-Path $PSScriptRoot 'RazzbarOS'
$dest = Join-Path $env:LOCALAPPDATA 'Programs\RazzbarOS'
$exe  = Join-Path $dest 'RazzbarOS.exe'

# Close an installed copy that is running, so its files can be replaced.
Get-Process RazzbarOS -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } |
    ForEach-Object { $_.CloseMainWindow() | Out-Null; $_.WaitForExit(10000) | Out-Null }

New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item (Join-Path $src '*') $dest -Recurse -Force
Write-Host "Copiado a $dest"

# Creates the key only if missing (never wipes an existing key), then sets the given values.
function Set-Values($path, $values) {
    if (-not (Test-Path $path)) { New-Item -Path $path -Force | Out-Null }
    foreach ($name in $values.Keys) { Set-ItemProperty -Path $path -Name $name -Value $values[$name] }
}

$icon = Join-Path $dest 'icon.ico'  # a separate .ico, so Windows never reuses an old cached icon of the exe
$cls  = 'HKCU:\Software\Classes\RazzbarOSHTML'
Set-Values $cls                      @{ '(default)' = 'Documento de RazzbarOS' }
Set-Values "$cls\DefaultIcon"        @{ '(default)' = $icon }
Set-Values "$cls\Application"        @{ ApplicationName = 'RazzbarOS'; ApplicationIcon = $icon }
Set-Values "$cls\shell\open\command" @{ '(default)' = "`"$exe`" `"%1`"" }

$app = 'HKCU:\Software\Clients\StartMenuInternet\RazzbarOS'
Set-Values $app                       @{ '(default)' = 'RazzbarOS' }
Set-Values "$app\DefaultIcon"         @{ '(default)' = $icon }
Set-Values "$app\shell\open\command"  @{ '(default)' = "`"$exe`"" }
Set-Values "$app\Capabilities"        @{ ApplicationName = 'RazzbarOS'; ApplicationDescription = 'Navegador ligero sin bloatware'; ApplicationIcon = $icon }
Set-Values "$app\Capabilities\URLAssociations"  @{ http = 'RazzbarOSHTML'; https = 'RazzbarOSHTML' }
Set-Values "$app\Capabilities\FileAssociations" @{ '.pdf' = 'RazzbarOSHTML'; '.htm' = 'RazzbarOSHTML'; '.html' = 'RazzbarOSHTML' }
Set-Values "$app\Capabilities\StartMenu"        @{ StartMenuInternet = 'RazzbarOS' }
Set-Values 'HKCU:\Software\RegisteredApplications' @{ RazzbarOS = 'Software\Clients\StartMenuInternet\RazzbarOS\Capabilities' }

# Show RazzbarOS in "Abrir con" for these files.
foreach ($ext in '.pdf', '.htm', '.html') { Set-Values "HKCU:\Software\Classes\$ext\OpenWithProgids" @{ RazzbarOSHTML = '' } }
Write-Host 'Registrado en Windows como navegador'

$lnk = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\RazzbarOS.lnk'
$sc = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
$sc.TargetPath = $exe; $sc.WorkingDirectory = $dest; $sc.IconLocation = $icon; $sc.Save()
Write-Host 'Acceso directo creado en el menu Inicio'

Start-Process 'ms-settings:defaultapps'
Write-Host ''
Write-Host 'Listo. En la ventana de Aplicaciones predeterminadas, pulsa "Explorador web" y elige RazzbarOS.'
Read-Host 'Pulsa Enter para cerrar'
