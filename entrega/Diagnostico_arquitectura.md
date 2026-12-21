# Diagnóstico de arquitectura de AeroArena3D

AeroArena3D 1.0.0 implementa dos modalidades cliente-servidor sobre UDP. En el modo Listen Server, el anfitrión sigue siendo un jugador y ejecuta la coordinación de la sala. En el modo dedicado, un proceso .NET 8 independiente mantiene la sala PvP, recibe las conexiones y ejecuta la simulación de bots sin crear una ventana ni un dispositivo de audio. La migración organiza la solución en tres proyectos y conserva los modos gráficos de juego.

La interfaz del videojuego utiliza MonoGame DesktopGL. El código no emplea Windows Forms. La guía académica adjunta exige controles gráficos y por teclado, conexión, bots, firma y portabilidad; no prescribe Windows Forms como tecnología de interfaz.

## Cumplimiento de la propuesta de migración

| Requisito | Implementación y estado |
|---|---|
| 1. Solución y tres proyectos | Implementado en `AeroArena3D.sln`. El cliente conserva `AeroArena3D.csproj` y referencia a `Shared/AeroArena3D.Shared.csproj`. El servicio referencia al mismo proyecto desde `Server/AeroArena3D.Server.csproj`. |
| 2. Red y paquetes compartidos | `Shared/NetworkSession.cs` define públicamente las operaciones de red y los tipos de los mensajes. Ambos ejecutables usan el mismo transporte UDP. La biblioteca compartida conserva MonoGame como dependencia para `Vector3`, `Color` y tipos matemáticos. |
| 3. Servidor dedicado | `Server/Program.cs` inicia una sala PvP y ejecuta `Poll` periódicamente. Reserva la plaza 0 para control y utiliza plazas 1 a N para humanos. El anfitrión dedicado no se cuenta como jugador. |
| 4. Configuración externa | `NetworkConfiguration.FromEnvironment()` admite puerto UDP, mínimo, máximo, frecuencia, tiempo de espera, puerto de salud e intervalo de reconexión. Los límites de sala se anuncian al cliente en el mensaje de aceptación. |
| 5. Direcciones y reconexión | El cliente admite IP y DNS. `NetworkSession` detecta la pérdida del servidor mediante mensaje de desconexión o tiempo de espera y reintenta la conexión. La desconexión manual detiene los reintentos. |
| 6. Cierre, salud y registros | La consola admite `Ctrl+C` y `SIGTERM`, cancela el bucle, envía la desconexión y libera el socket. El servicio HTTP de salud escucha por defecto en TCP 27016. Los cambios de sala y eventos del servicio tienen fecha UTC. |
| 7. Contenedor Linux | `Server/Dockerfile` compila el servidor y la biblioteca compartida, publica UDP 27015 y TCP 27016 y ejecuta el proceso con el usuario no privilegiado del runtime .NET. |
| 8. Simulación de bots sin interfaz gráfica | `Server/BotSimulation.cs` completa las plazas de una sala con humanos, actualiza posiciones y acciones autónomas, gestiona bajas y publica el nuevo paquete dedicado `BotState` (11). El modo Listen Server conserva `RoomState` (10). El cliente representa estas aeronaves en su mundo gráfico. Los identificadores de bots comienzan en 32, separados de las plazas humanas. |

## Flujo de mensajes y alcance de la autoridad

1. El cliente resuelve la dirección y envía `JoinRequest`. El servidor devuelve `JoinAccept` con la plaza asignada, el modo y los límites de sala.
2. El cliente publica estados de vuelo y eventos de juego. El servidor valida el remitente y su plaza antes de retransmitirlos a los otros clientes.
3. En el modo dedicado, el servidor calcula el número de bots según los humanos conectados. `BotState` (dedicado) y `RoomState` (Listen Server) contienen la cantidad de humanos y las instantáneas de los bots para que el cliente los muestre.
4. Cuando un participante sale, el servidor informa a los restantes y recalcula la suplencia. Si se pierde el servidor, el cliente elimina las referencias de la sesión y vuelve a intentar conectarse.

La simulación de bots dedicada es sencilla y no incluye colisiones contra edificios. El modo dedicado se limita a PvP en mapa abierto. El vuelo humano se calcula en los clientes y sus estados se retransmiten centralizadamente. La campaña cooperativa conserva la modalidad con anfitrión gráfico. Estas decisiones delimitan el alcance de la separación arquitectónica y de las pruebas; el servidor dedicado no implementa toda la física y lógica de campaña en una simulación autoritativa central.

## Verificación técnica realizada

La biblioteca compartida compiló en Release sin errores ni advertencias. Un programa de prueba temporal de .NET, ejecutado en Linux con un puerto UDP disponible asignado dinámicamente, verificó las siguientes operaciones sin utilizar la interfaz gráfica:

- Anfitrión dedicado con cero humanos al iniciar y dos clientes admitidos mediante DNS e IP.
- Asignación de plazas 1 y 2 y propagación de metadatos con mínimo 3 y máximo 4.
- Retransmisión de estados de vuelo entre los clientes y recepción del estado de sala.
- Desconexión explícita del anfitrión y reconexión al reiniciar el servidor en la misma dirección y puerto.
- Detección de pérdida por tiempo de espera y reanudación de conexión.
- Detención manual de la sesión y comprobación del conteo de un anfitrión jugador en Listen Server.

El resultado del programa fue `Shared UDP dedicated/listen, room metadata, relay, disconnect, and reconnection passed.` La prueba confirma la lógica del transporte compartido.

En Linux también se ejecutó el proceso de servidor dedicado, configurado con UDP 27115 y TCP 27116. Una prueba adicional sobre el mismo binario utilizó UDP 27415, TCP 27416, 20 Hz, mínimo 4 y máximo 5. El primer cliente recibió los metadatos anunciados y el paquete BotState con un humano y tres bots, confirmando el cambio de configuración sin recompilar. Dos clientes de prueba comprobaron la entrega recíproca de estados, la transición de cinco a cuatro bots al ingresar el segundo humano, la restitución de cinco bots al desconectarse, el disparo y daño de los bots, la respuesta HTTP `ok` y la salida con código 0 tras `SIGTERM`.

La imagen Docker se compiló y ejecutó con UDP 27015 y TCP 27016 expuestos mediante los puertos locales 27115 y 27116. Se verificaron nuevamente las transiciones de sala, comunicación entre clientes y disparo y daño de bots. El contenedor se ejecutó con UID/GID 1654 y respondió correctamente al endpoint de salud. Terminó con código 0 tras `docker stop`. Estas pruebas corresponden al protocolo y al servicio real. La prueba gráfica final utilizó dos clientes MonoGame reales en pantallas Xvfb independientes, conectados por DNS localhost al puerto UDP 27315. Se observó un humano con cinco bots y disparos de IA, dos humanos con cuatro bots y plazas recíprocas, caída abrupta del proceso, retorno a la sala de reconexión de ambos clientes, reinicio del servidor y recuperación automática de la partida. El servidor terminó con código 0 después de SIGTERM. Las capturas y métricas se encuentran en `evidencias/servidor-grafico/integracion.json`; la prueba se reproduce con `python qa/validar-servidor-grafico.py`. La prueba de red y Docker se reproduce con `qa/validar-servidor-red.sh both` y conserva sus registros en `evidencias/arquitectura/`.

## Reproducción del servicio

```bash
dotnet build AeroArena3D.sln -c Release
dotnet run --project Server/AeroArena3D.Server.csproj -c Release
curl http://127.0.0.1:27016/health
```

En otra terminal se ejecuta `dotnet run --project AeroArena3D.csproj -c Release` y se conecta el cliente al servidor mediante el menú Online. Para comprobar un puerto distinto, establecer `AEROARENA_PORT` en ambos procesos y `AEROARENA_HEALTH_PORT` en el servidor.

El contenedor se puede construir desde la raíz con `docker build -f Server/Dockerfile -t aeroarena3d-server:local .` y ejecutar mediante `docker run --rm --name aeroarena3d-server -p 27015:27015/udp -p 27016:27016/tcp aeroarena3d-server:local`.

La guía académica exige red funcional, suplencia automática de bots, estabilidad, controles, firma digital y portabilidad. La migración a servidor dedicado amplía la arquitectura. Los binarios distribuidos deben generarse a partir de la versión definitiva, volver a firmarse después de recompilar y quedar respaldados por las pruebas correspondientes a esa misma versión.
