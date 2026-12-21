# AeroArena3D

Juego 3D de combate aéreo desarrollado en **C# / MonoGame 3.8.6 (.NET 8)** con 6 aeronaves jugables, campaña cinematográfica de 3 dimensiones con jefes multifase, banda sonora adaptativa estéreo y multijugador online UDP (Coop y PvP con suplencia automática de bots).

## Características principales

- **6 Aeronaves jugables únicas:** `ARCTIC`, `RAPTOR`, `PHANTOM`, `TEMPEST`, `BASTION` y `CRUCERO`, cada una con silueta 3D propia, estadísticas y sistema de armas especial.
- **Modo Campaña — 3 Dimensiones y 3 Jefes Multifase:**
  1. **Misión 01 — Valle Antiguo:** portanaves voladores, árbol gigante y el jefe **`IRON VALKYRIE`** (salto hiperespacial, rayo lanza de plasma y drones orbitales).
  2. **Misión 02 — Cumbres Heladas:** cordillera alpina nevada con niebla ártica, 320 copos de nieve en vivo y el jefe **`GOLIATH DREADNOUGHT`** (tormenta de misiles, artillería pesada y domo EMP).
  3. **Misión 03 — Singularidad Espacial:** espacio profundo con planeta con anillos, nebulosas suaves, meteoritos 3D y el jefe **`HYPERION APEX`** (nova de plasma, pilares láser orbitales y cataclismo de meteoritos).
- **Cinemáticas 3D en tiempo real:** intro continua recorriendo las 3 dimensiones, aparición y muerte exclusiva de cada jefe, y salto estelar dimensional a bordo de tu portanaves volador.
- **Multijugador Online UDP (hasta 6 pilotos, puerto `27015`):**
  - **COOP Online:** juega la campaña de 3 dimensiones y jefes con amigos sin fuego amigo.
  - **PVP Online (Mapa Abierto):** combate todos contra todos con **suplencia automática mediante bots** cuando hay menos de 6 jugadores humanos.
- **Audio y Banda Sonora Adaptativa:** 7 pistas estéreo temáticas (Intro, Lobby, Valle, Nieve, Espacio, Jefes y Victoria/Salto Estelar) con crossfade suave y efectos de sonido procedurales.

## Controles

| Acción | Control |
| :--- | :--- |
| Girar / Apuntar | Ratón |
| Acelerar / Frenar | `W` / `S` |
| Alabeo lateral | `A` / `D` |
| Turbo | `Q` |
| Disparar | Clic Izquierdo |
| Recargar | `R` o Clic Derecho |
| Fijar blanco / Misil | `TAB` / `Espacio` |
| Bengalas / Vista trasera | `F` / `T` |
| Pantalla completa / Pausa | `F11` (o `Alt+Enter`) / `ESC` |

## Compilar y ejecutar

Requisitos: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) en Windows x64.

```powershell
dotnet run -c Release
```

Para generar el ejecutable portable autocontenido:

```powershell
dotnet publish AeroArena3D.csproj -c Release -r win-x64 --self-contained true -o Jugar
```
