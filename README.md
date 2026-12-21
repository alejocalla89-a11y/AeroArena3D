# AeroArena3D

Juego 3D de combate aéreo desarrollado en **C# / MonoGame 3.8.6 (.NET 8)** con 6 aeronaves jugables, campaña cinematográfica de 3 dimensiones con jefes multifase, banda sonora adaptativa estéreo y multijugador online UDP (Coop y PvP con suplencia automática de bots). Incluye un servidor dedicado PvP independiente del videojuego gráfico.

## Características principales

- **6 Aeronaves jugables únicas:** `ARCTIC`, `RAPTOR`, `PHANTOM`, `TEMPEST`, `BASTION` y `CRUCERO`, cada una con silueta 3D propia, estadísticas y sistema de armas especial.
- **Modo Campaña — 3 Dimensiones y 3 Jefes Multifase:**
  1. **Misión 01 — Valle Antiguo:** portanaves voladores, árbol gigante y el jefe **`IRON VALKYRIE`** (salto hiperespacial, rayo lanza de plasma y drones orbitales).
  2. **Misión 02 — Cumbres Heladas:** cordillera alpina nevada con niebla ártica, 320 copos de nieve en vivo y el jefe **`GOLIATH DREADNOUGHT`** (tormenta de misiles, artillería pesada y domo EMP).
  3. **Misión 03 — Singularidad Espacial:** espacio profundo con planeta con anillos, nebulosas suaves, meteoritos 3D y el jefe **`HYPERION APEX`** (nova de plasma, pilares láser orbitales y cataclismo de meteoritos).
- **Cinemáticas 3D en tiempo real:** intro continua recorriendo las 3 dimensiones, aparición y muerte exclusiva de cada jefe, y salto estelar dimensional a bordo de tu portanaves volador.
- **Multijugador Online UDP (hasta 6 pilotos por defecto, puerto `27015`):**
  - **COOP Online:** juega la campaña de 3 dimensiones y jefes con amigos sin fuego amigo.
  - **PVP Online (Mapa Abierto):** combate todos contra todos con **suplencia automática mediante bots** cuando hay menos de 6 jugadores humanos.
- **Audio y Banda Sonora Adaptativa:** 9 pistas estéreo (Intro, Lobby, Valle, Nieve, Espacio, un tema propio para cada uno de los 3 jefes y Victoria/Salto Estelar) con crossfade suave y efectos de sonido procedurales. Ver [Créditos musicales](#créditos-musicales).

## Controles

| Acción | Control |
| :--- | :--- |
| Girar / Apuntar | Ratón |
| Acelerar / Frenar | `W` / `S` o flechas arriba/abajo |
| Alabeo lateral | `A` / `D` o flechas izquierda/derecha |
| Turbo | `Q` |
| Disparar | Clic izquierdo o `Espacio` |
| Recargar | `R` o Clic Derecho |
| Fijar blanco / Misil | `TAB` / `M` |
| Controles gráficos | `F3` activa el cursor y permite pulsar los cinco botones del HUD |
| Bengalas / Vista trasera | `F` / `T` |
| Pantalla completa / Pausa | `F11` (o `Alt+Enter`) / `ESC` |

## Arquitectura y modos de juego

La solución `AeroArena3D.sln` reúne tres proyectos .NET 8.

| Proyecto | Responsabilidad |
|---|---|
| `AeroArena3D.csproj` | Cliente gráfico MonoGame, controles, campaña, HUD, audio y representación de aeronaves. También admite crear una sala con un anfitrión jugador (Listen Server). |
| `Shared/AeroArena3D.Shared.csproj` | Configuración externa, protocolo UDP, `NetworkSession` y tipos de mensajes públicos para ambos ejecutables. |
| `Server/AeroArena3D.Server.csproj` | Consola de servidor dedicado PvP, simulación de bots, bucle a frecuencia fija, salud HTTP y registros con fecha. Puede funcionar sin ventana ni audio. |

Los clientes se conectan a la dirección del anfitrión gráfico o del servidor dedicado. En la sala dedicada, la plaza 0 se reserva para mensajes de control, los humanos ocupan las plazas 1 a N y los bots se identifican a partir de 32. El servidor contabiliza únicamente a los clientes humanos y sincroniza las posiciones y estados de sus bots con todos ellos mediante el nuevo paquete `BotState`. Las salas con anfitrión gráfico conservan el paquete `RoomState`. Si se desconecta un humano, vuelve a completar la sala hasta el mínimo configurado. El cliente detecta una pérdida del servidor y reintenta la conexión al mismo destino.

La campaña local, la campaña cooperativa con anfitrión gráfico y las salas PvP con anfitrión gráfico siguen disponibles. El servidor dedicado ofrece PvP en mapa abierto con una IA simplificada, sin las colisiones con edificios del juego gráfico. Los clientes aún simulan su propio vuelo y el servidor retransmite estados humanos. La simulación centralizada de los bots no equivale a autoridad completa del servidor sobre todo el juego.

## Compilar y ejecutar

Requisitos de desarrollo: .NET 8 SDK en Windows o Linux. En Linux, la compilación de los efectos de MonoGame necesita un prefijo Wine configurado mediante `MGFXC_WINE_PATH`.

```bash
dotnet tool restore
dotnet build AeroArena3D.sln -c Release
dotnet run --project AeroArena3D.csproj -c Release
```

Para usar el servidor dedicado, abrir otra terminal desde la raíz del repositorio.

```bash
dotnet run --project Server/AeroArena3D.Server.csproj -c Release
```

En el cliente, entrar al menú **Online**, editar la dirección del servidor (`127.0.0.1` si ambos procesos están en el mismo equipo, la IP o el nombre DNS si están en equipos diferentes) y seleccionar la opción de unión a la partida. El puerto del cliente se toma de `AEROARENA_PORT`. Con un humano conectado, la configuración predeterminada completa la sala con cinco bots. Para comprobar la salud del servidor y detenerlo:

```bash
curl http://127.0.0.1:27016/health
```

La respuesta esperada es `ok`. Pulsar `Ctrl+C` en la consola del servidor provoca un cierre ordenado. En Linux también acepta `SIGTERM`.

### Configuración de red

| Variable de entorno | Valor predeterminado | Descripción |
|---|---:|---|
| `AEROARENA_PORT` | `27015` | Puerto UDP del juego, debe coincidir en cliente y servidor. |
| `AEROARENA_MIN_PLAYERS` | `6` | Total de plazas objetivo contando humanos y bots. |
| `AEROARENA_MAX_PLAYERS` | `6` | Capacidad máxima de participantes humanos. |
| `AEROARENA_TICK_RATE` | `30` | Frecuencia de actualización en Hz. |
| `AEROARENA_PEER_TIMEOUT` | `8` | Segundos sin comunicación antes de detectar la desconexión. |
| `AEROARENA_HEALTH_PORT` | `27016` | Puerto TCP HTTP de salud del servidor dedicado. |
| `AEROARENA_RECONNECT_DELAY` | `0.6` | Segundos entre intentos de conexión. |

El mínimo debe ser menor o igual al máximo, ambos entre 1 y 31. La configuración se valida al arrancar. El servidor comunica las capacidades de la sala al cliente al aceptar la conexión. Ejemplo de puerto alternativo y sala de cuatro participantes, sin recompilar:

```bash
AEROARENA_PORT=28015 AEROARENA_HEALTH_PORT=28016 AEROARENA_MIN_PLAYERS=4 AEROARENA_MAX_PLAYERS=4 \
  dotnet run --project Server/AeroArena3D.Server.csproj -c Release

# En otra terminal
AEROARENA_PORT=28015 dotnet run --project AeroArena3D.csproj -c Release
```

En PowerShell, establecer la variable con `$env:AEROARENA_PORT = '28015'` antes del comando correspondiente.

### Servidor en Docker (Linux)

Desde la raíz del repositorio, construir y ejecutar la imagen. El contenedor usa .NET 8 y el usuario sin privilegios de la imagen de runtime.

```bash
docker build -f Server/Dockerfile -t aeroarena3d-server:local .
docker run --rm --name aeroarena3d-server -p 27015:27015/udp -p 27016:27016/tcp aeroarena3d-server:local
```

En otra terminal consultar `curl http://127.0.0.1:27016/health`, conectar el cliente a `127.0.0.1` y detener el servicio con `docker stop aeroarena3d-server`. Para ajustar los participantes, añadir `-e AEROARENA_MIN_PLAYERS=4 -e AEROARENA_MAX_PLAYERS=4` al comando `docker run`.

### Distribución para Windows

Para generar el ejecutable del cliente portable autocontenido:

```powershell
dotnet publish AeroArena3D.csproj -c Release -r win-x64 --self-contained true -o Jugar
```

## Entrega de Calidad de Software (v1.0.0)

La distribución de evaluación se genera en `dist/` con `packaging/build-release.sh`.
El instalador NSIS `Instalar_AeroArena3D.exe` incluye la publicación autocontenida,
los recursos, accesos directos y desinstalador. El ejecutable y el instalador se
firman mediante Authenticode SHA-256 con sello RFC 3161. El certificado público
se exporta como `CertificadoAeroArena3D.cer`. La clave privada PFX y su contraseña
se conservan fuera del repositorio. El certificado `AeroArena3D_Cert.cer` del
repositorio original se conserva como referencia histórica.

En Linux se necesitan `makensis` (NSIS) y `osslsigncode`. Las variables
`AEROARENA_PFX` y `AEROARENA_PFX_PASSWORD_FILE` apuntan a archivos privados
externos. Para incluir el renderizador opcional se puede ejecutar
`packaging/prepare-renderer.sh` y utilizar la ruta devuelta en
`AEROARENA_SOFTWARE_RENDERER_DIR`. El script verifica la firma de ambos binarios
y registra sus hashes en `dist/SHA256SUMS.txt`.

Para máquinas Windows sin aceleración OpenGL, el paquete admite un renderizador
Mesa opcional con `--software-renderer` o `AEROARENA_SOFTWARE_RENDERER=1`.
En Linux, la compilación de los efectos necesita el prefijo de Wine configurado
para MonoGame (`MGFXC_WINE_PATH`).

### Pruebas de calidad

En Windows, desde la raíz del proyecto:

```powershell
python -m pip install -r qa/requirements.txt
python -m pytest test_preproduccion_aviones.py -v -s --html=entrega/reporte_calidad_final.html --self-contained-html
```

El certificado académico debe importarse en el almacén de confianza del equipo
de laboratorio antes de comprobar el estado Authenticode. El script
`qa/ejecutar-windows.ps1` permite ejecutar la suite y recopilar evidencias con
el parámetro explícito `-TrustAcademicCertificate`.

Las pruebas de portabilidad reproducen la ejecución aislada y, en Windows,
la instalación y desinstalación del paquete. El acta de aceptación exige la
comprobación adicional en un equipo sin IDE ni SDK, con firma del evaluador externo.

## Créditos musicales

Música de **Kevin MacLeod** ([incompetech.com](https://incompetech.com)), recortada en bucles, normalizada y comprimida en OGG Vorbis para el juego.
Licencia: [Creative Commons: By Attribution 4.0](http://creativecommons.org/licenses/by/4.0/).

| Pista en el juego | Archivo | Tema original |
| :--- | :--- | :--- |
| Intro | `intro_theme.ogg` | "Heroic Age" |
| Lobby / Hangar | `lobby_theme.ogg` | "Gathering Darkness" |
| Misión 01 — Valle Antiguo | `combat_theme.ogg` | "Clash Defiant" |
| Misión 02 — Cumbres Heladas | `snow_theme.ogg` | "Strength of the Titans" |
| Misión 03 — Singularidad Espacial | `space_theme.ogg` | "Black Vortex" |
| Jefe IRON VALKYRIE | `boss_theme.ogg` | "Killers" |
| Jefe GOLIATH DREADNOUGHT | `boss_snow_theme.ogg` | "Crusade - Heavy Industry" |
| Jefe HYPERION APEX | `boss_space_theme.ogg` | "Final Battle of the Dark Wizards" |
| Victoria / Salto Estelar | `warp_victory.ogg` | "Hero Theme" |

Cada tema: "<Título>" Kevin MacLeod (incompetech.com) — Licensed under Creative Commons: By Attribution 4.0 License — http://creativecommons.org/licenses/by/4.0/
