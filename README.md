# RazzbarOS

Un navegador ligero para Windows, sin bloatware: pestañas, buscador de Google, accesos rápidos personalizables, bloqueador de anuncios, gestor de contraseñas cifrado y VPN.

![RazzbarOS](docs/inicio.png)

## Descargar

1. Ve a **[Releases](../../releases/latest)** y descarga `RazzbarOS-windows.zip`.
2. Descomprímelo donde quieras.
3. Abre `RazzbarOS.exe`.

No hace falta instalar nada: funciona en Windows 10 y 11 (usa el motor WebView2 que ya trae Windows).

> Windows puede avisar con "Windows protegió su PC" porque el programa no está firmado. Pulsa **Más información → Ejecutar de todas formas**.

## Qué tiene

- **Pestañas**: `Ctrl+T` nueva, `Ctrl+W` cerrar (o clic con la rueda), `Ctrl+Shift+T` recuperar la que acabas de cerrar, `Ctrl+Tab` cambiar.
- **Todas las pestañas a la vista**: se estrechan para caber en la ventana. Si aun así no caben, muévelas con la rueda del ratón o elige una en la lista de la flecha **⌄**.
- **Abrir sin moverte**: pulsa un enlace con la rueda y se abre en otra pestaña mientras sigues en la página donde estabas.
- **Recargar**: `F5` o `Ctrl+R`.
- **Pestañas que se duermen**: las que no usas en 10 minutos se descargan de la memoria (su nombre se ve en gris) y se recargan al pulsarlas. Nunca se duerme la que estás viendo, una que esté sonando ni ninguna mientras haya una descarga en curso.
- **Barra de direcciones**: escribe una web (`youtube.com`) o lo que quieras buscar en Google. `Ctrl+L` para ir a ella.
- **Pantalla de inicio** con accesos rápidos: pulsa **+** para añadir cualquier web por su URL y la **✕** para quitarla.
- **Bloqueador de anuncios y rastreadores** (botón ⊘ de la barra), apagado hasta que tú lo enciendas. Puedes permitir los anuncios en las webs que quieras. Usa los dominios de las listas EasyList, y no quita todos los anuncios: los de YouTube, por ejemplo, salen del mismo sitio que los vídeos.
- **Gestor de contraseñas** (botón de la llave): guarda sitio, usuario y contraseña, genera contraseñas seguras y las copia con un clic. Se guardan cifradas con la protección de Windows (DPAPI): solo tu usuario de Windows puede abrirlas, y las webs no tienen acceso.
- **Importa tus contraseñas** de Opera, Chrome o Edge: expórtalas a `.csv` desde ese navegador y pulsa **Importar** en el gestor. Borra el `.csv` después, porque guarda las contraseñas sin cifrar.
- Además, al iniciar sesión en una web te ofrece guardar la contraseña y la rellena sola la próxima vez.

![Contraseñas](docs/contrasenas.png)

- **Historial** (botón del reloj o `Ctrl+H`): las páginas que has visitado, por días y con buscador. Puedes quitar una o borrarlo todo. Se guarda solo en tu PC.
- **Forzar página oscura**: clic derecho en cualquier web → **Forzar página oscura**. Se recuerda para ese sitio; repítelo para quitarlo.
- **Actualizaciones**: si hay una versión nueva, te avisa al abrir el navegador. Pulsa **Actualizar** y se descarga, se instala y se reinicia solo.
- **Descargas** (la flecha ↓ de la barra): a su alrededor, una rueda se va rellenando a medida que avanzan tus descargas, gira si no se sabe el tamaño y se pone verde al terminar. Al pulsarla ves las descargas **en curso** (porcentaje, velocidad y cuánto queda, con pausar, reanudar y cancelar) y las **completadas** (abrir, mostrar en la carpeta y quitar del historial).

![Descargas](docs/descargas.png)

- **VPN para todo el PC** (botón del escudo): activa una VPN que cubre todo el ordenador, no solo el navegador. Funciona con [WireGuard](https://www.wireguard.com/install/) (gratis) y un archivo de conexión de tu proveedor de VPN. Con [Proton VPN](https://account.protonvpn.com/downloads), incluida la cuenta gratis: **Downloads → WireGuard configuration**, elige Windows y un servidor, descarga el `.conf` e impórtalo en la página de la VPN. El escudo se pone verde mientras está activada. Al activarla o desactivarla, Windows pide permiso de administrador. RazzbarOS rechaza los archivos que intentan ejecutar comandos.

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

`python scripts/actualizar-lista.py` vuelve a descargar los dominios del bloqueador.

La lista de `blocklist.txt` se genera a partir de [EasyList, EasyPrivacy y EasyList Spanish](https://easylist.to), de The EasyList authors, con licencia [CC BY-SA 3.0](https://creativecommons.org/licenses/by-sa/3.0/).

---

Hecho por [@adri_rgmez](https://www.instagram.com/adri_rgmez/)
