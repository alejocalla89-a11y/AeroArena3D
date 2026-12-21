# Entrega académica AeroArena3D 1.0.0

## Documentación

- `Informe_final_AeroArena3D.docx` y PDF.
- `Matriz_de_cumplimiento.docx`, PDF y Markdown (cinco casos académicos y ocho requisitos de arquitectura dedicada).
- `Acta_validacion_usuario_final.docx` y PDF, preparada para completar por el evaluador externo.
- `Diagnostico_arquitectura.md`, descripción técnica de la solución cliente, biblioteca compartida y servidor dedicado.
- `Presentacion_final_AeroArena3D.html`, exposición de los cinco criterios académicos con navegación por diapositivas y simulación de suplencia de bots.
- `Guia_validacion_externa.html`, instrucciones independientes para la demostración manual, comprobación de los casos Pytest y aceptación del usuario final.

## Pruebas de la versión actual

- `../test_preproduccion_aviones.py`, cinco casos de Pytest.
- `reporte_calidad_linux.html`, 5/5 casos aprobados en Linux.
- `reporte_calidad_final.html`, **5/5 pruebas aprobadas en Windows en la revalidación completa**. TC-01 registró −81,77 MiB en la repetición. Se conserva el ensayo en frío de 520,93 MiB (fallo) y los intentos anteriores en `evidencias/revalidacion_final/` y `evidencias/windows_arranque_frio/`.
- `../qa/validar-servidor-red.sh both`, integración de red y Docker, con registros y resultados en `evidencias/arquitectura/`.
- `../qa/validar-servidor-grafico.py`, dos clientes gráficos, DNS, cinco y cuatro bots según ocupación, caída y reconexión automática. Evidencias en `evidencias/servidor-grafico/`.
- `../qa/verificar-portable-windows.ps1`, comprobación complementaria del runtime local con PATH aislado y DOTNET_ROOT inexistente; resultado aprobado, cierre 0.
- `Revalidacion_final.md`, cierre de la revisión conjunta y evidencias actualizadas.
- `evidencias/pre_migracion/`, resultados históricos del cliente anfitrión previo a la separación de los tres proyectos.

## Instalador y publicación

- `../dist/Instalar_AeroArena3D.exe`, instalador Windows firmado.
- `../dist/win-x64/AeroArena3D.exe`, binario firmado junto a las DLL y recursos. Conservar toda la carpeta para la modalidad portable.
- `../dist/CertificadoAeroArena3D.cer`, certificado público académico. En el laboratorio, importar el certificado cuya huella coincide con la evidencia SHA-256 para validar la firma autofirmada.
- `../dist/SHA256SUMS.txt`, verificación de los artefactos.
- `../dist/AeroArena3D_codigo_fuente.zip`, código de los tres proyectos, recursos y scripts de reproducción.
- `../dist/AeroArena3D_1.0.0_Portable_Windows_x64.zip`, distribución portable completa.
- `../Server/Dockerfile`, construcción y despliegue del servicio PvP Linux. Ver comandos y variables en `../README.md`.

Los ocho requisitos de migración se implementaron y aprobaron en las pruebas locales. Se volvió a comprobar la compilación y la ejecución del servidor dedicado. El servidor dedicado gestiona PvP; la campaña cooperativa sigue disponible con anfitrión gráfico. El despliegue en la nube se realizará en una etapa posterior.

El certificado público original recibido del desarrollador coincide con el del repositorio. Está habilitado para firma de código, pero se requiere su PFX o acceso a la clave privada para firmar con él. La distribución está firmada con el certificado académico y ambos binarios obtuvieron estado Valid en Windows.

La comprobación literal en un equipo Windows sin SDK ni IDE y el acta firmada por un evaluador externo requieren un equipo de usuario final y su firma. La VM actual cuenta con SDK instalado; la independencia del paquete se comprobó mediante la carga de sus propias bibliotecas y la instalación/desinstalación.
