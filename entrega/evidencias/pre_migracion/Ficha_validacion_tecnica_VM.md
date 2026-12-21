# Ficha de validación técnica en VM

| Campo | Evidencia registrada |
|---|---|
| Sistema y versión | AeroArena3D 1.0.0, publicación autocontenida win-x64 |
| Equipo | Máquina virtual Windows 11 Pro, versión 10.0.26200, arquitectura x64, adaptador Red Hat VirtIO / Microsoft Remote Display |
| Entorno de desarrollo | SDK .NET 8.0.425 y 10.0.402 presentes. Python 3.12.10 utilizado para Pytest. Por ello la VM no acredita un entorno limpio según el requisito del docente. |
| Firma | `Get-AuthenticodeSignature` reportó **Valid** tanto para `AeroArena3D.exe` como para `Instalar_AeroArena3D.exe`. Sellado RFC 3161 de Sectigo. |
| Instalación | TC-05 instaló mediante el asistente NSIS en un directorio aislado de usuario, abrió el juego y ejecutó el desinstalador. Ver `windows/TC05.json`. |
| Control y red | TC-02 y TC-03 aprobadas en Windows. Se comprobaron diez entradas, límites, red UDP y sustitución de bots. |
| Estabilidad | El reporte completo registró un incremento de memoria por encima de 250 MiB en el arranque en frío de la VM con Mesa. La repetición aislada registró 173,18 MiB y fue aprobada. Ver los reportes HTML. |
| Responsable de evaluación externa | Pendiente de la prueba independiente y firma. |

La ficha documenta resultados técnicos observados y debe acompañarse del acta firmada de un equipo limpio para cerrar la aceptación académica final.
