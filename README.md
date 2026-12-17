# RazzbarOS

Un navegador ligero para Windows, sin bloatware: pestañas, buscador de Google, accesos rápidos personalizables y gestor de contraseñas cifrado. Nada más.

![RazzbarOS](docs/inicio.png)

## Descargar

1. Ve a **[Releases](../../releases/latest)** y descarga `RazzbarOS-windows.zip`.
2. Descomprímelo donde quieras.
3. Abre `RazzbarOS.exe`.

No hace falta instalar nada: funciona en Windows 10 y 11 (usa el motor WebView2 que ya trae Windows).

> Windows puede avisar con "Windows protegió su PC" porque el programa no está firmado. Pulsa **Más información → Ejecutar de todas formas**.

## Qué tiene

- **Pestañas**: `Ctrl+T` nueva, `Ctrl+W` cerrar (o clic con la rueda), `Ctrl+Shift+T` recuperar la que acabas de cerrar, `Ctrl+Tab` cambiar.
- **Pestañas que se duermen**: las que no usas en 10 minutos se descargan de la memoria (su nombre se ve en gris) y se recargan al pulsarlas. Nunca se duerme la que estás viendo, una que esté sonando ni ninguna mientras haya una descarga en curso.
- **Barra de direcciones**: escribe una web (`youtube.com`) o lo que quieras buscar en Google. `Ctrl+L` para ir a ella.
- **Pantalla de inicio** con accesos rápidos: pulsa **+** para añadir cualquier web por su URL y la **✕** para quitarla.
- **Gestor de contraseñas** (botón 🔑): guarda sitio, usuario y contraseña, genera contraseñas seguras y las copia con un clic. Se guardan cifradas con la protección de Windows (DPAPI): solo tu usuario de Windows puede abrirlas, y las webs no tienen acceso.
- **Importa tus contraseñas** de Opera, Chrome o Edge: expórtalas a `.csv` desde ese navegador y pulsa **📥 Importar** en el gestor. Borra el `.csv` después, porque guarda las contraseñas sin cifrar.
- Además, al iniciar sesión en una web te ofrece guardar la contraseña y la rellena sola la próxima vez.

![Contraseñas](docs/contrasenas.png)

- **Descargas** (la rueda ↓ de la barra): la rueda se va rellenando a medida que avanzan tus descargas, gira si no se sabe el tamaño y se pone verde al terminar. Al pulsarla ves las descargas **en curso** (porcentaje, velocidad y cuánto queda, con pausar, reanudar y cancelar) y las **completadas** (abrir, mostrar en la carpeta y quitar del historial).

![Descargas](docs/descargas.png)

- **VPN para todo el PC** (botón 🛡 de la barra): activa una VPN que cubre todo el ordenador, no solo el navegador. Funciona con [WireGuard](https://www.wireguard.com/install/) (gratis) y un archivo de conexión de tu proveedor de VPN. Con [Proton VPN](https://account.protonvpn.com/downloads), incluida la cuenta gratis: **Downloads → WireGuard configuration**, elige Windows y un servidor, descarga el `.conf` e impórtalo en la página de la VPN. El escudo se pone verde mientras está activada. Al activarla o desactivarla, Windows pide permiso de administrador. RazzbarOS rechaza los archivos que intentan ejecutar comandos.

![VPN](docs/vpn.png)

## Usarlo como navegador predeterminado

Para que los enlaces de otras aplicaciones (Discord, el correo…) y los PDF se abran en RazzbarOS:

1. En la carpeta descomprimida, haz clic derecho en `instalar-razzbaros.ps1` → **Ejecutar con PowerShell**. Lo copia a `AppData\Local\Programs\RazzbarOS`, le pone acceso en el menú Inicio y lo registra en Windows. No necesita permisos de administrador.
2. Se abre **Configuración → Aplicaciones predeterminadas**: pulsa **Explorador web** y elige **RazzbarOS**.
3. Para los PDF: **Elegir aplicaciones predeterminadas por tipo de archivo** → **.pdf** → **RazzbarOS**.

Los enlaces y archivos se abren en una pestaña nueva de la ventana que ya tienes abierta. Para quitarlo todo, ejecuta `desinstalar-razzbaros.ps1` (tus datos se conservan).

## Compilar desde el código

Necesitas el [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet run
```

---

Hecho por [@adri_rgmez](https://www.instagram.com/adri_rgmez/)
