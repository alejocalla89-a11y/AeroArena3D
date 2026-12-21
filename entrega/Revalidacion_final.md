# Revalidación final de AeroArena3D 1.0.0

Fecha local de revisión: 20 de diciembre de 2026 (Perú).

## Ocho requisitos de arquitectura

| ID | Requisito | Resultado de la revalidación |
|---|---|---|
| AR-01 | Tres proyectos y solución | Aprobado. Compilación Release con 0 errores y 0 advertencias. |
| AR-02 | Protocolo compartido público | Aprobado. Clientes del proyecto compartido conectados al proceso independiente y retransmisión recíproca de estados. |
| AR-03 | Servidor dedicado, conteo de humanos y slots | Aprobado. Slots 1 y 2; el slot 0 queda reservado. Dos pilotos se reciben mutuamente. |
| AR-04 | Configuración externa | Aprobado. Mismo binario con UDP 27415, TCP 27416, 20 Hz y mínimo 4/máximo 5; un piloto recibió tres bots. |
| AR-05 | DNS, caída y reconexión | Aprobado. Dos clientes gráficos conectados por localhost, caída abrupta y reconexión automática. |
| AR-06 | Salud, registros y apagado | Aprobado. Respuesta HTTP `ok`, registros UTC y cierre por SIGTERM con código 0. |
| AR-07 | Docker Linux sin administrador | Aprobado. Puertos publicados UDP 27015 y TCP 27016, UID 1654, estado `healthy`, dos clientes conectados y cierre 0. |
| AR-08 | Bots en servidor | Aprobado. BotState (11), cinco bots con un humano y cuatro con dos. Disparos y daño comprobados. |

Evidencias de la revalidación en `evidencias/revalidacion_final/`. El servidor dedicado implementa PvP en mapa abierto. La campaña cooperativa conserva el anfitrión gráfico.

## Entrega de Calidad de Software

| Caso | Linux | Windows |
|---|---|---|
| TC-01 Estabilidad y recursos | Aprobado | Aprobado en repetición completa; −81,77 MiB. En frío se registró +520,93 MiB, superior al umbral. |
| TC-02 Controles de vuelo y límites | Aprobado | Aprobado |
| TC-03 Red y bots | Aprobado | Aprobado |
| TC-04 Firma e integridad | Aprobado | Aprobado; instalador y ejecutable con estado Authenticode `Valid` y sello de tiempo. |
| TC-05 Portabilidad | Aprobado | Aprobado; instalación, ejecución aislada y desinstalación. Runtime, SDL2 y OpenAL cargados desde el portable, PATH limitado y DOTNET_ROOT inexistente. |

**Resultado de las suites completas:** Linux 5/5 y Windows 5/5 en la repetición final, con el mismo ejecutable y las mismas aserciones. Los reportes HTML y los ensayos previos se conservan. Se ha documentado la variación durante el arranque en frío de la VM para su confirmación en hardware Windows.

## Certificado y aceptación externa

El archivo `AeroArena3D_Cert.cer` recibido del desarrollador coincide byte a byte con el certificado público original del repositorio (SHA-256 `B3EC0AAB3FE3E9BD9982ED1D2F9A968BB18FFE26D258E9C01AE9FA1073F93A1A`). Tiene uso de firma de código. Para firmar con ese certificado se necesita su PFX y contraseña o acceso al almacén que contiene la clave privada. En los almacenes personales de la VM no se encontró ese certificado. Ambos binarios entregados tienen firma válida del certificado académico del equipo, con sello RFC 3161.

La prueba técnica de portabilidad está aprobada y `Acta_validacion_usuario_final.docx` está preparada. La constatación literal en una PC sin SDK ni IDE y la firma del evaluador externo requieren la participación real del evaluador y un equipo que cumpla esas condiciones. La VM utilizada tiene SDKs .NET 8 y 10 instalados. El despliegue a la nube está fuera del alcance de esta revisión local.
