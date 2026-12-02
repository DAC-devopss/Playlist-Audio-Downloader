# DAC Audio Download Station

Reconstrucción de DAC a partir de la descripción de V13. Para Windows x64 con .NET Framework 4.8. Ejecuta `DAC.exe`, pega un enlace de una canción, álbum o lista de Spotify y elige una carpeta y un formato. «Ver logs» abre el registro de la sesión en una ventana aparte. El contador indica pistas procesadas según spotDL e incluye elementos omitidos y errores. Usa DAC con audio que tengas derecho a descargar.

## Dependencias

Al pulsar «Descargar», DAC busca spotDL y FFmpeg en el PATH. Si faltan, solicita permiso para prepararlos. Descarga el ejecutable oficial de spotDL 4.6.0 en `%LOCALAPPDATA%\DAC` y verifica el SHA-256 de la versión publicada. Para FFmpeg utiliza `spotdl --download-ffmpeg` en el perfil del usuario. La versión descargada de spotDL es autónoma y funciona sin instalar Python ni WinGet por separado. DAC y sus procesos de descarga se abren sin consola.

DAC ofrece MP3, FLAC, OGG (Vorbis), OPUS, M4A (AAC) y WAV. El selector de bitrate ajusta sus valores al formato. MP3 comienza en 320 kbps y, junto con OGG, admite niveles VBR de 0 a 9. Para WAV y FLAC, DAC desactiva el ajuste de bitrate. Aumentar los kbps al recodificar no mejora la calidad del audio de origen. DAC comienza con dos descargas simultáneas y permite elegir entre una y dieciséis.

SpotDL obtiene el audio de sus proveedores, por lo que la disponibilidad depende del catálogo, el proveedor y la conexión. Algunos vídeos pueden requerir Deno.

## Compilación y firma

Ejecuta `./build.ps1` desde Windows PowerShell. El script compila, prueba el arranque en modo de verificación, valida la arquitectura y el subsistema del PE y genera `DAC.exe.sha256`. El flujo de la carpeta `.github` está preparado para GitHub Actions y deja un artefacto sin firma. Se puede ejecutar manualmente o al subir una etiqueta `v*`.

El EXE entregado carece de firma Authenticode y puede mostrar un aviso de SmartScreen. Para añadir SignPath, el proyecto debe obtener la aprobación del servicio o disponer de una organización SignPath con un certificado válido. Una vez configurados el proyecto, la política y el secreto de acceso, integra la acción oficial de SignPath para firmar el artefacto generado por el trabajo de compilación. Antes de distribuirlo, comprueba el estado `Valid` con `Get-AuthenticodeSignature` y vuelve a calcular el SHA-256 del archivo firmado.

La compilación y el arranque se verifican en Windows x64. En una prueba anterior se verificaron las instalaciones de spotDL y FFmpeg y una descarga parcial de una lista pública en MP3. Queda pendiente ejecutar el flujo de GitHub Actions.

- [Distribución oficial de spotDL 4.6.0 y sus SHA-256](https://github.com/spotDL/spotify-downloader/releases/expanded_assets/v4.6.0)
- [Instalación de FFmpeg con spotDL](https://spotdl.github.io/spotify-downloader/installation/)
