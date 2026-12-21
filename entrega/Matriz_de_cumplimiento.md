# Matriz de cumplimiento — AeroArena3D 1.0.0

| Caso | Requisito | Criterio | Trazabilidad | Evidencia Linux | Evidencia Windows |
|---|---|---|---|---|---|
| TC-01 | RNF-01 Fiabilidad | 50 s, variación RSS <250 MiB y cierre normal | Program.cs; FullFlightGame.World.cs; FullFlightGame.cs | Linux APROBADA: Δ -42.48 MiB | Windows APROBADA: Δ -81.77 MiB; último arranque en frío 520.93 MiB (falló) |
| TC-02 | RF-01 a RF-05 Controles y límites | Cinco acciones por teclado y pantalla, cambio visual >0,05 % y posición dentro del mapa | FullFlightGame.Controls.cs; Gameplay.cs; Hud.cs | Linux APROBADA: 10 acciones y 236 límites | Windows APROBADA: 10 acciones |
| TC-03 | RF-06 Red y RF-07 Bots | UDP activo, movimiento y disparo autónomos, suplencia hasta seis | Shared/NetworkSession.cs; Server/BotSimulation.cs; FullFlightGame.Multiplayer.cs | Linux APROBADA: 3 disparos, puerto 27015 | Windows APROBADA: 2 disparos |
| TC-04 | RNF-02 Integridad | Ejecutable e instalador Authenticode válidos con sello de tiempo | packaging/build-release.sh; AeroArena3D.nsi | Linux APROBADA: validación SHA-256 con certificado académico | Windows APROBADA: estado Authenticode comprobado |
| TC-05 | RNF-03 Portabilidad | Publicación autocontenida, directorio aislado, instalación y cierre | AeroArena3D.csproj; packaging/AeroArena3D.nsi | Linux APROBADA: ejecución aislada | Windows APROBADA: instalación y desinstalación en VM según TC-05. Equipo limpio y acta pendientes |

**Aceptación externa:** pendiente de comprobar en una PC sin SDK ni IDE y de obtener la firma del evaluador. El informe, la suite, los reportes generados y el instalador firmado forman parte de la entrega.

## Requisitos de arquitectura dedicada

| ID | Requisito | Trazabilidad | Resultado |
|---|---|---|---|
| AR-01 | Tres proyectos y solución | AeroArena3D.sln; compilación Release y TC-03 | APROBADO |
| AR-02 | Red y paquetes compartidos públicos | Shared/NetworkSession.cs; conexión y retransmisión UDP | APROBADO |
| AR-03 | Servidor dedicado, slot 0 reservado | Server/Program.cs; dos clientes (slots 1 y 2) | APROBADO |
| AR-04 | Configuración externa | Shared/NetworkConfiguration.cs; puerto alternativo y mínimo configurable | APROBADO |
| AR-05 | DNS, detección de caída y reconexión | FullFlightGame.Multiplayer.cs; prueba gráfica y de transporte | APROBADO |
| AR-06 | SIGTERM, salud TCP y registros UTC | Server/Program.cs; HTTP 200 y salida 0 | APROBADO |
| AR-07 | Docker Linux sin administrador | Server/Dockerfile; UDP publicado, salud y UID de aplicación | APROBADO |
| AR-08 | Bots del servidor y paquete BotState | Server/BotSimulation.cs; clientes reciben 5 y 4 bots según ocupación | APROBADO |
