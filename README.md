# Playlist Audio Downloader

Aplicación de escritorio de **DAC** para guardar el audio de canciones, álbumes y listas en Windows. Pega un enlace, elige el formato y la carpeta de destino, y sigue el progreso desde la ventana principal.

## Descargar

Abre la [última versión estable](https://github.com/DAC-devopss/Playlist-Audio-Downloader/releases/latest) y descarga el archivo `.exe` para **Windows x64**. Requiere **.NET Framework 4.8** y conexión a Internet. El ejecutable se distribuye sin firma digital, por lo que SmartScreen puede mostrar un aviso. El archivo `.sha256` de la misma versión permite verificar la descarga.

## Cómo usarlo

1. Abre el ejecutable y pega un enlace de una canción, álbum o lista de Spotify.
2. Selecciona el formato de audio, el bitrate y la carpeta de destino.
3. Pulsa **Descargar**. Si faltan spotDL o FFmpeg, el programa te ofrecerá prepararlos en tu perfil.
4. Consulta el contador de pistas procesadas o abre **Ver logs** para ver el detalle de la sesión. También puedes pulsar **Cancelar** durante la descarga.
5. Al terminar, revisa cuántas pistas se descargaron, se omitieron o fallaron. **Reintentar fallidas** vuelve a intentar únicamente las pistas registradas como fallidas en esa descarga y usa el mismo formato y carpeta.

## Formatos y calidad

| Formato | Ajuste de bitrate |
| --- | --- |
| MP3, OGG | Bitrate fijo o calidad variable (VBR) |
| M4A, OPUS | Bitrate configurable según el formato |
| FLAC, WAV | Formatos sin pérdida, con el selector de bitrate desactivado |

El programa empieza con **MP3 a 320 kbps** y **dos descargas simultáneas**. Puedes elegir entre una y dieciséis. Recodificar a un bitrate mayor no recupera calidad que el audio original haya perdido.

## Cómo obtiene el audio

El enlace identifica las pistas en Spotify. **spotDL** busca el audio en proveedores externos y **FFmpeg** lo convierte al formato elegido. La disponibilidad depende del catálogo, el proveedor y la conexión. Si spotDL avisa de que puede hacer falta Deno al fallar una pista, el programa ofrece instalarlo en tu perfil antes de reintentar. El contador de progreso incluye pistas omitidas o con error. Usa el programa con audio que tengas derecho a descargar.

El programa reutiliza spotDL y FFmpeg cuando los encuentra. Si instala spotDL 4.6.0, guarda el ejecutable oficial en `%LOCALAPPDATA%\DAC` y verifica su SHA-256. FFmpeg se prepara con el instalador incorporado en spotDL. Esta instalación funciona sin Python ni WinGet por separado.

## Compilar

Desde Windows PowerShell, ejecuta `./build.ps1`. El script incorpora el icono del programa, compila el ejecutable de Windows x64, prueba el arranque y escribe el archivo SHA-256. GitHub Actions realiza la misma compilación al ejecutar el flujo manualmente o al publicar una etiqueta `v*`.

## Versiones

- **1.2** incluye un resumen de descargas, reintento de pistas fallidas e instalación opcional de Deno cuando spotDL indica que puede necesitarlo.
- **1.1** incorpora el icono de chip con onda de audio en el ejecutable y en la ventana, y reorganiza esta guía.
- **1.0** es la primera versión estable del proyecto.
- **13.3** se conserva en GitHub como versión preliminar.
