# EZ Convertidor

Convierte cualquier audio en texto dentro de tu PC. Sin internet, sin cuentas y sin suscripciones.

## Abrir la app

Necesitas Windows 10 (1809) o posterior y el SDK de .NET 10. En la carpeta del proyecto:

```powershell
dotnet run
```

La primera compilación descarga los paquetes de WinUI desde NuGet, igual que la plantilla original.
Es lo único que usa internet: la app, una vez compilada, no se conecta a nada.

## Qué hay en la carpeta `Motor`

| Archivo | Función | Licencia |
|---|---|---|
| `ffmpeg.exe` | Abre el audio de cualquier formato (FFmpeg 9.1, compilación reducida) | LGPL 2.1 |
| `ez-motor-avx2.exe` | Reconoce la voz (whisper.cpp). Para procesadores con AVX2 | MIT |
| `ez-motor-compat.exe` | Lo mismo para procesadores antiguos; es más lento | MIT |
| `modelo/ez-modelo.00X` | Modelo Whisper *small* multilingüe (q5_1), en 5 partes para que GitHub lo acepte | MIT |
| `fuente/` | Código del motor, por si quieres recompilarlo | MIT |
| `ez-voz.bin` | Detector de voz Silero: descarta silencios y ruido | MIT |

Las 5 partes del modelo deben estar juntas. El código fuente de FFmpeg está en https://ffmpeg.org.

## Más precisión

`mejorar-precision.ps1` descarga una sola vez el modelo grande (574 MB) en `Motor/modelo-preciso`.
La app lo usa si está ahí; si borras esa carpeta, vuelve al modelo rápido. Git la ignora porque supera el límite de GitHub.

## Código

- `MainPage.xaml` y `MainPage.xaml.cs`: pantalla y botones
- `Estilos/Tema.xaml`: colores, fuentes y botones
- `Servicios/Transcriptor.cs`: conversión y transcripción
- `Esquinas.cs` y `App.xaml`: garantizan que nada tenga esquinas redondeadas
