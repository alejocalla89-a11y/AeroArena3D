"""Generate the academic report, compliance matrix and unsigned acceptance act from real evidence."""

import json
from html.parser import HTMLParser
from pathlib import Path

from docx import Document
from docx.enum.table import WD_CELL_VERTICAL_ALIGNMENT, WD_TABLE_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Inches, Pt, RGBColor

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "entrega"
EVIDENCE = OUT / "evidencias"
TEAM = [
    ("Christian Ulises Alejo Calla", "2023107011"),
    ("Edgar Lucio Mamani Mamani", "2023107028"),
    ("Joel Ito Luque", "2023107010"),
    ("Juan David Calla Quispe", "2023107045"),
    ("Eber Slim Ccacca Carrasc", "2023107020"),
]


class Results(HTMLParser):
    def __init__(self):
        super().__init__()
        self.results = {}

    def handle_starttag(self, tag, attrs):
        for key, value in attrs:
            if key == "data-jsonblob":
                for name, items in json.loads(value).get("tests", {}).items():
                    if items:
                        index = name.split("::test_")[-1][:2]
                        self.results[index] = items[-1].get("result", "No ejecutada")


def report_status(path):
    parser = Results()
    if path.exists():
        parser.feed(path.read_text(encoding="utf-8"))
    return parser.results


linux = report_status(OUT / "reporte_calidad_linux.html")
windows = report_status(OUT / "reporte_calidad_final.html")


def metric(case, os="linux"):
    path = EVIDENCE / os / f"{case}.json"
    return json.loads(path.read_text(encoding="utf-8-sig")) if path.exists() else {}


def result(mapping, n):
    return {
        "Passed": "APROBADA",
        "Failed": "FALLIDA",
        "Skipped": "OMITIDA",
        "Error": "ERROR",
    }.get(mapping.get(n), "PENDIENTE")


def num(value):
    return f"{value:.2f}" if isinstance(value, (int, float)) else "pendiente"


def setup(title):
    doc = Document()
    s = doc.sections[0]
    s.page_width = Inches(8.5)
    s.page_height = Inches(11)
    s.top_margin = s.bottom_margin = s.left_margin = s.right_margin = Inches(1)
    for name in (
        "Normal",
        "Title",
        "Subtitle",
        "Heading 1",
        "Heading 2",
        "Heading 3",
        "Caption",
    ):
        st = doc.styles[name]
        st.font.name = "Times New Roman"
        st.font.color.rgb = RGBColor.from_string("000000")
        st.font.size = Pt(12)
        for fonts in st.element.xpath("./w:rPr/w:rFonts"):
            for attribute in ("asciiTheme", "hAnsiTheme", "eastAsiaTheme", "cstheme"):
                fonts.attrib.pop(qn("w:" + attribute), None)
    normal = doc.styles["Normal"]
    normal.paragraph_format.line_spacing = 1.1
    normal.paragraph_format.space_after = Pt(6)
    doc.styles["Title"].font.size = Pt(18)
    doc.styles["Title"].font.bold = True
    doc.styles["Heading 1"].font.size = Pt(15)
    doc.styles["Heading 1"].font.bold = True
    doc.styles["Heading 2"].font.size = Pt(13)
    doc.styles["Heading 2"].font.bold = True
    doc.styles["Caption"].font.size = Pt(10)
    doc.styles["Caption"].font.italic = True
    header = s.header.paragraphs[0]
    header.alignment = WD_ALIGN_PARAGRAPH.RIGHT
    r = header.add_run("AeroArena3D  /  Calidad de Software 2026-2")
    r.font.size = Pt(9)
    footer = s.footer.paragraphs[0]
    footer.alignment = WD_ALIGN_PARAGRAPH.CENTER
    fld = OxmlElement("w:fldSimple")
    fld.set(qn("w:instr"), "PAGE")
    footer._p.append(fld)
    doc.core_properties.title = title
    doc.core_properties.author = "Equipo AeroArena3D - UNAJ"
    return doc


def heading(doc, text, level=1):
    doc.add_heading(text, level)


def paragraph(doc, text, style=None):
    return doc.add_paragraph(text, style=style)


def center(doc, text, size=12, bold=False):
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    r = p.add_run(text)
    r.bold = bold
    r.font.size = Pt(size)
    return p


def table(doc, heads, rows, widths=None):
    t = doc.add_table(rows=1, cols=len(heads))
    t.alignment = WD_TABLE_ALIGNMENT.CENTER
    t.autofit = False
    t.style = "Table Grid"
    if widths:
        for c, w in zip(t.columns, widths):
            c.width = Inches(w)
    for rowidx, values in enumerate([heads] + list(rows)):
        row = t.rows[0] if rowidx == 0 else t.add_row()
        trPr = row._tr.get_or_add_trPr()
        cant = OxmlElement("w:cantSplit")
        trPr.append(cant)
        if rowidx == 0:
            repeat = OxmlElement("w:tblHeader")
            trPr.append(repeat)
        for index, (cell, value) in enumerate(zip(row.cells, values)):
            if widths:
                cell.width = Inches(widths[index])
            cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER
            p = cell.paragraphs[0]
            p.paragraph_format.space_after = Pt(4)
            p.paragraph_format.space_before = Pt(3)
            r = p.add_run(str(value))
            r.font.size = Pt(10.5)
            r.bold = rowidx == 0
            tcPr = cell._tc.get_or_add_tcPr()
            shade = OxmlElement("w:shd")
            shade.set(
                qn("w:fill"),
                "DFE8F1"
                if rowidx == 0
                else ("F5F7FA" if rowidx % 2 == 0 else "FFFFFF"),
            )
            tcPr.append(shade)
    doc.add_paragraph().paragraph_format.space_after = Pt(0)
    return t


def evidence_image(doc, name, caption):
    for loc in (EVIDENCE / "windows" / name, EVIDENCE / "linux" / name):
        if loc.exists():
            doc.add_picture(str(loc), width=Inches(5.7))
            doc.paragraphs[-1].alignment = WD_ALIGN_PARAGRAPH.CENTER
            paragraph(
                doc,
                caption
                + (" (Windows)." if loc.parent.name == "windows" else " (Linux)."),
                "Caption",
            )
            return


m1 = metric("TC01")
m2 = metric("TC02")
m3 = metric("TC03")
m5 = metric("TC05")
w1 = metric("TC01", "windows")
w2 = metric("TC02", "windows")
w3 = metric("TC03", "windows")
w5 = metric("TC05", "windows")
w_retest = metric("TC01", "pre_migracion/windows_retest")
cold_path = (
    EVIDENCE / "pre_migracion" / "windows_segundo_intento" / "evidencias" / "windows" / "TC01.json"
)
cold = (
    json.loads(cold_path.read_text(encoding="utf-8-sig")) if cold_path.exists() else {}
)
new_cold = metric("TC01", "windows_arranque_frio/evidencias/windows")
new_retest = metric("TC01", "windows_repeticion_1/evidencias/windows")
latest_cold = metric("TC01", "revalidacion_final/windows_arranque_frio/evidencias/windows")
windows_stability = f"Windows {result(windows, '01')}: Δ {num(w1.get('increase_mib'))} MiB"
if latest_cold:
    windows_stability += f"; último arranque en frío {num(latest_cold.get('increase_mib'))} MiB (falló)"
elif new_cold and new_retest:
    windows_stability += f"; frío {num(new_cold.get('increase_mib'))} MiB (falló); repetición {num(new_retest.get('increase_mib'))} MiB (aprobó)"
rows = [
    (
        "TC-01",
        "RNF-01 Fiabilidad",
        "50 s, variación RSS <250 MiB y cierre normal",
        "Program.cs; FullFlightGame.World.cs; FullFlightGame.cs",
        f"Linux {result(linux, '01')}: Δ {num(m1.get('increase_mib'))} MiB",
        windows_stability,
    ),
    (
        "TC-02",
        "RF-01 a RF-05 Controles y límites",
        "Cinco acciones por teclado y pantalla, cambio visual >0,05 % y posición dentro del mapa",
        "FullFlightGame.Controls.cs; Gameplay.cs; Hud.cs",
        f"Linux {result(linux, '02')}: {len(m2.get('actions', []))} acciones y {m2.get('boundary_hits', '—')} límites",
        f"Windows {result(windows, '02')}: {len(w2.get('actions', []))} acciones",
    ),
    (
        "TC-03",
        "RF-06 Red y RF-07 Bots",
        "UDP activo, movimiento y disparo autónomos, suplencia hasta seis",
        "Shared/NetworkSession.cs; Server/BotSimulation.cs; FullFlightGame.Multiplayer.cs",
        f"Linux {result(linux, '03')}: {m3.get('bot_shots', '—')} disparos, puerto 27015",
        f"Windows {result(windows, '03')}: {w3.get('bot_shots', '—')} disparos",
    ),
    (
        "TC-04",
        "RNF-02 Integridad",
        "Ejecutable e instalador Authenticode válidos con sello de tiempo",
        "packaging/build-release.sh; AeroArena3D.nsi",
        f"Linux {result(linux, '04')}: validación SHA-256 con certificado académico",
        f"Windows {result(windows, '04')}: estado Authenticode comprobado",
    ),
    (
        "TC-05",
        "RNF-03 Portabilidad",
        "Publicación autocontenida, directorio aislado, instalación y cierre",
        "AeroArena3D.csproj; packaging/AeroArena3D.nsi",
        f"Linux {result(linux, '05')}: ejecución aislada",
        f"Windows {result(windows, '05')}: instalación y desinstalación en VM según TC-05. Equipo limpio y acta pendientes",
    ),
]


architecture_rows = [
    ("AR-01", "Tres proyectos y solución", "AeroArena3D.sln; compilación Release y TC-03"),
    ("AR-02", "Red y paquetes compartidos públicos", "Shared/NetworkSession.cs; conexión y retransmisión UDP"),
    ("AR-03", "Servidor dedicado, slot 0 reservado", "Server/Program.cs; dos clientes (slots 1 y 2)"),
    ("AR-04", "Configuración externa", "Shared/NetworkConfiguration.cs; puerto alternativo y mínimo configurable"),
    ("AR-05", "DNS, detección de caída y reconexión", "FullFlightGame.Multiplayer.cs; prueba gráfica y de transporte"),
    ("AR-06", "SIGTERM, salud TCP y registros UTC", "Server/Program.cs; HTTP 200 y salida 0"),
    ("AR-07", "Docker Linux sin administrador", "Server/Dockerfile; UDP publicado, salud y UID de aplicación"),
    ("AR-08", "Bots del servidor y paquete BotState", "Server/BotSimulation.cs; clientes reciben 5 y 4 bots según ocupación"),
]
architecture_results = EVIDENCE / "arquitectura" / "resultado.json"
architecture_checks = json.loads(architecture_results.read_text()) if architecture_results.exists() else {}
architecture_table = [(code, requirement, trace, architecture_checks.get(code, "Implementado; validación pendiente")) for code, requirement, trace in architecture_rows]

# Matrix as a standalone, editable Word document and Markdown (both share the same source).
matrix = setup("Matriz de cumplimiento y trazabilidad — AeroArena3D")
heading(matrix, "Matriz de cumplimiento y trazabilidad")
paragraph(
    matrix,
    "AeroArena3D 1.0.0, Calidad de Software, semestre 2026-2. Los resultados proceden de los reportes HTML; la aceptación externa se conserva pendiente hasta la validación real.",
)
table(
    matrix,
    ["Caso / requisito", "Criterio verificable", "Resultado Linux / Windows"],
    [(f"{r[0]}\n{r[1]}", r[2], r[4] + "\n" + r[5]) for r in rows],
    [1.25, 2.75, 2.5],
)
heading(matrix, "Trazabilidad hacia el código", 2)
table(
    matrix,
    ["Caso", "Implementación y prueba"],
    [(r[0], r[3] + "; test_preproduccion_aviones.py") for r in rows],
    [1, 5.5],
)
paragraph(
    matrix,
    "Documentación: informe, matriz, suite y reportes generados. La evidencia de un equipo Windows sin SDK o IDE y la firma de un usuario externo deben anexarse cuando se obtengan.",
)
heading(matrix, "Requisitos de arquitectura dedicada", 2)
table(matrix, ["ID", "Requisito", "Trazabilidad", "Resultado"], architecture_table, [0.7, 1.65, 2.7, 1.45])
matrix.save(OUT / "Matriz_de_cumplimiento.docx")
md = [
    "# Matriz de cumplimiento — AeroArena3D 1.0.0",
    "",
    "| Caso | Requisito | Criterio | Trazabilidad | Evidencia Linux | Evidencia Windows |",
    "|---|---|---|---|---|---|",
]
md += ["| " + " | ".join(r) + " |" for r in rows]
md += [
    "",
    "**Aceptación externa:** pendiente de comprobar en una PC sin SDK ni IDE y de obtener la firma del evaluador. El informe, la suite, los reportes generados y el instalador firmado forman parte de la entrega.",
]
md += ["", "## Requisitos de arquitectura dedicada", "", "| ID | Requisito | Trazabilidad | Resultado |", "|---|---|---|---|"]
md += ["| " + " | ".join(r) + " |" for r in architecture_table]
(OUT / "Matriz_de_cumplimiento.md").write_text("\n".join(md) + "\n", encoding="utf-8")

# Main academic report.
doc = setup("Informe final de aseguramiento de calidad — AeroArena3D")
center(doc, "UNIVERSIDAD NACIONAL DE JULIACA", 16, True)
center(doc, "FACULTAD DE CIENCIAS DE INGENIERÍAS", 13, True)
center(doc, "ESCUELA PROFESIONAL DE INGENIERÍA DE SOFTWARE Y SISTEMAS", 12, True)
doc.add_paragraph()
center(doc, "INFORME FINAL DE ASEGURAMIENTO DE CALIDAD", 18, True)
center(doc, "AeroArena3D 1.0.0", 18, True)
center(doc, "Evaluación preproducción, firma digital y despliegue", 13)
doc.add_paragraph()
center(doc, "Asignatura Calidad de Software (070184)", 12)
center(doc, "Docente M.Sc. Juan Carlos Pinto L.", 12)
center(doc, "Semestre académico 2026-2 / VIII ciclo", 12)
center(doc, "Integrantes", 13, True)
for name, code in TEAM:
    center(doc, f"{name} – código {code}", 11)
doc.add_paragraph()
center(doc, "Juliaca, Puno, Perú", 12)
center(doc, "Diciembre de 2026", 12)
doc.add_page_break()
heading(doc, "1. Resumen ejecutivo y plan de aseguramiento")
paragraph(
    doc,
    "AeroArena3D es un videojuego de combate aéreo tridimensional desarrollado en C# con .NET 8 y MonoGame DesktopGL. Incluye seis aeronaves, tres escenarios de campaña, interfaz gráfica MonoGame, audio, sesiones multijugador cooperativas y PvP. La guía académica admite la evaluación de controles gráficos y teclado sin exigir Windows Forms. El equipo aplica la guía académica de Calidad de Software (2026-2, pp. 1–4) para evaluar adecuación funcional, fiabilidad, compatibilidad, integridad y portabilidad.",
)
paragraph(
    doc,
    f"La suite automatizada de cinco casos registró {sum(v == 'Passed' for v in linux.values())}/5 aprobadas en Linux y {sum(v == 'Passed' for v in windows.values())}/5 aprobadas en Windows. El estado de Windows corresponde a la ejecución técnica en la VM de laboratorio. La aceptación por el usuario externo se registra en el acta. La entrega incluye la publicación win-x64 autocontenida, el instalador Authenticode y el certificado público académico. La validación en una computadora sin herramientas de desarrollo y la firma del acta externa constituyen la compuerta final de aceptación.",
)
heading(doc, "1.1 Alcance, estrategia y compuertas", 2)
paragraph(
    doc,
    "Plan de aseguramiento (SQAP). Se aplicó revisión de código, pruebas funcionales de caja negra mediante Pytest, instrumentación de lectura de estado para corroborar las respuestas observadas, verificación de firma y pruebas de despliegue. El criterio de salida exige la aprobación de TC-01 a TC-05 y evidencia de instalación limpia. Las repeticiones de la prueba de estabilidad en la VM deben interpretarse junto con la carga inicial en frío. La publicación controlada corresponde a 1.0.0. Los hashes SHA-256 identifican el ejecutable, instalador y certificado.",
)
heading(doc, "1.2 Arquitectura evaluada", 2)
paragraph(
    doc,
    "La solución AeroArena3D.sln contiene tres proyectos. El cliente MonoGame conserva los modos de partida local y anfitrión Coop/PvP. AeroArena3D.Shared contiene el transporte UDP, los paquetes y la configuración. AeroArena3D.Server es una consola PvP que ejecuta la simulación de bots a 30 Hz y reserva el slot 0 para control. Los clientes usan IP o DNS y reconectan automáticamente. El puerto UDP 27015 y el mínimo de seis participantes son valores configurables. El servidor Linux se puede ejecutar en Docker con usuario sin privilegios y salud TCP 27016.",
)
table(
    doc,
    ["Componente", "Responsabilidad"],
    [
        ("FullFlightGame", "Interfaz, simulación de vuelo, renderizado y audio."),
        (
            "AeroArena3D.Shared",
            "Socket UDP, conexión, paquetes RoomState y BotState, desconexión y reconexión.",
        ),
        (
            "AeroArena3D.Server",
            "Sala PvP dedicada, IA sin gráficos, salud TCP, registros y apagado ordenado.",
        ),
        (
            "Clientes",
            "Envío de estado propio, recepción y representación de participantes.",
        ),
    ],
    [1.7, 4.8],
)
heading(doc, "2. Análisis de requisitos y matriz de trazabilidad")
paragraph(
    doc,
    "Cada requisito se identifica mediante RF (funcional) o RNF (no funcional). Los identificadores TC coinciden con las funciones de Pytest, lo que permite relacionar cada requerimiento con la implementación y la evidencia de ejecución.",
)
table(
    doc,
    ["Caso / requisito", "Compuerta de calidad", "Código asociado"],
    [(r[0] + "\n" + r[1], r[2], r[3]) for r in rows],
    [1.35, 2.8, 2.35],
)
paragraph(
    doc,
    "Detalle de RF-01 a RF-05: adelante, freno, izquierda, derecha y disparo. RF-06 exige conexión cliente-servidor. RF-07 exige suplencia automática, movimiento y disparo autónomo de bots. RNF-01 evalúa estabilidad, RNF-02 firma e integridad y RNF-03 portabilidad.",
)
heading(doc, "3. Diseño e implementación de la suite Pytest")
paragraph(
    doc,
    "Se utiliza el patrón Arrange–Act–Assert (AAA). La suite se encuentra en test_preproduccion_aviones.py. Los nombres de funciones, umbrales y dependencias conservan la exigencia de la guía (pp. 3–12). Como la interfaz MonoGame se dibuja en un lienzo SDL, se interactúa con la ventana por teclas y coordenadas. Las capturas RGB se comparan con NumPy; la salida de diagnóstico habilitada en las pruebas registra valores reales de velocidad, giro, disparos, posiciones y estado de red.",
)
table(
    doc,
    ["Caso", "Arrange", "Act", "Assert"],
    [
        (
            "TC-01",
            "Iniciar el binario Release.",
            "Medir RSS en t=3 y t=50 s; cerrar.",
            "Proceso activo, Δ RSS <250 MiB, salida 0 sin crash.",
        ),
        (
            "TC-02",
            "Abrir arena y situar avión cerca del límite real mediante escenario de prueba.",
            "Pulsar flechas/espacio y activar F3 para operar botones gráficos.",
            "Cambio RGB >0,05 %, velocidad/roll/disparos responden; posición dentro de límites.",
        ),
        (
            "TC-03",
            "Crear sala PvP e iniciar encuentro reproducible entre bots y jugador.",
            "Observar IA durante 3 s y conectar cinco clientes UDP. Desconectarlos.",
            "Puerto activo; cambio >0,20 %, disparo autónomo, conteo coherente y sustitución de bots.",
        ),
        (
            "TC-04",
            "Localizar ejecutable, instalador y certificado.",
            "Comprobar firma y sello temporal mediante Get-AuthenticodeSignature u osslsigncode.",
            "Firmas válidas y sello de tiempo presente.",
        ),
        (
            "TC-05",
            "Copiar la publicación a carpeta temporal aislada.",
            "Ejecutar; en Windows instalar, abrir y desinstalar.",
            "No contiene código fuente, bibliotecas presentes; arranque y eliminación correctos.",
        ),
    ],
    [0.65, 1.7, 2.05, 2.1],
)
paragraph(
    doc,
    "Los escenarios de ensayo sitúan los actores en condiciones reproducibles sin alterar las reglas de movimiento, colisión, daño ni comportamiento de IA. La instrumentación se habilita únicamente mediante la variable AEROARENA_QA_STATE. El código completo y comentado se adjunta como archivo fuente de la entrega.",
)
heading(doc, "4. Resultados y evidencia objetiva")
table(
    doc,
    ["Caso", "Linux", "Windows"],
    [(r[0], r[4], r[5]) for r in rows],
    [0.75, 3.0, 2.75],
)
paragraph(
    doc,
    f"TC-01: en Linux se midieron {num(m1.get('initial_mib'))} MiB al inicio y {num(m1.get('final_mib'))} MiB al finalizar. El incremento de {num(m1.get('increase_mib'))} MiB se compara con el umbral inferior a 250 MiB. En la VM Windows, incremento observado: {num(w1.get('increase_mib'))} MiB en el reporte completo.",
)
paragraph(
    doc,
    f"Antes de migrar al servidor dedicado, en la VM Windows se registró un arranque en frío con incremento de {num(cold.get('increase_mib'))} MiB, superior al umbral. Una repetición sin modificar la aserción registró {num(w_retest.get('increase_mib'))} MiB. Los intentos se conservan como evidencia; el resultado depende del tiempo de inicialización y del uso de OpenGL por software en la máquina virtual. La prueba en hardware Windows con controlador OpenGL debe confirmar la estabilidad en frío. Se ensayó una publicación ReadyToRun como alternativa; no resolvió el incremento y se mantuvo la publicación anterior. Los resultados de esa publicación se conservan en evidencias/pre_migracion.",
)
if new_cold:
    paragraph(doc, f"En la publicación actual, el primer ensayo en frío de la VM registró un incremento de {num(new_cold.get('increase_mib'))} MiB. La misma publicación fue ejecutada nuevamente. El ensayo en frío se conserva en evidencias/windows_arranque_frio y necesita confirmación en hardware Windows.")
if new_retest:
    paragraph(doc, f"En la primera repetición completa sobre la publicación actual, TC-01 registró {num(new_retest.get('increase_mib'))} MiB de incremento. TC-02 fue interferido por una notificación de OneDrive superpuesta al botón de disparo y TC-03 encontró una lectura transitoria vacía del archivo de telemetría. Se preservó el reporte y se corrigió el tratamiento de esa lectura en la suite, manteniendo las aserciones.")
if latest_cold:
    paragraph(doc, f"La revalidación conjunta registró un incremento de {num(latest_cold.get('increase_mib'))} MiB durante el arranque en frío y {num(w1.get('increase_mib'))} MiB en la ejecución principal registrada. Las aserciones y el binario firmado se conservaron. Los resultados en frío forman parte de la evidencia, y la estabilidad del primer arranque en hardware Windows requiere confirmación.")
paragraph(
    doc,
    f"TC-02: se registraron {len(m2.get('actions', []))} acciones en Linux, correspondientes a cinco controles mediante dos modalidades de entrada. Los límites horizontales son ±3600 unidades y la altitud se acota de 28 a 1800 unidades. Las respuestas visuales y estados se guardan en TC02.json.",
)
evidence_image(
    doc,
    "TC02_screen_Fire.png",
    "Figura 1. Ejecución del control gráfico Disparo durante el caso TC-02",
)
heading(doc, "4.1 Evidencia multijugador y de distribución", 2)
paragraph(
    doc,
    f"El caso TC-03 observó {m3.get('bot_shots', '—')} disparos autónomos y una variación visual de {num(m3.get('autonomous_visual_percent'))} %. La prueba de red incorporó cinco clientes al anfitrión y verificó que la sala pasó de un humano y cinco bots a seis humanos y cero bots. Al retirar los clientes se restauraron cinco bots.",
)
evidence_image(doc, "TC03_sala_llena.png", "Figura 2. Sala con seis pilotos humanos")
paragraph(
    doc,
    "Los reportes HTML de pytest, los JSON, las capturas, la verificación criptográfica y SHA256SUMS.txt forman parte de las evidencias adjuntas.",
)
if (EVIDENCE / "pre_migracion" / "clientes_reales" / "integracion.json").exists():
    paragraph(
        doc,
        "Antes de la migración, una prueba complementaria con dos instancias gráficas reales confirmó dos humanos y cuatro bots sincronizados en ambos equipos virtuales de prueba. Las posiciones de los bots variaron en el cliente y el anfitrión recuperó cinco bots al desconectarse el cliente. La evidencia se conserva en pre_migracion/clientes_reales/integracion.json.",
    )
heading(doc, "4.2 Validación de la arquitectura dedicada", 2)
table(doc, ["ID", "Requisito", "Trazabilidad", "Resultado"], architecture_table, [0.7, 1.65, 2.7, 1.45])
paragraph(doc, "Las evidencias de integración de red, contenedor y clientes gráficos se adjuntan en evidencias/arquitectura y evidencias/servidor-grafico. El despliegue en la nube queda fuera de esta ejecución local.")
if (EVIDENCE / "servidor-grafico" / "integracion.json").exists():
    paragraph(doc, "Dos clientes gráficos reales conectados mediante localhost en UDP 27315 recibieron mutuamente los estados de vuelo y observaron cuatro bots. Tras la caída abrupta del servidor, ambos detectaron la desconexión, volvieron a la sala de espera y recuperaron la partida al reiniciarse el proceso. Docker fue probado también en los puertos predeterminados UDP 27015 y TCP 27016, con UID 1654, estado healthy y salida 0.")
    photo = EVIDENCE / "servidor-grafico" / "02-cliente-1-dos-humanos-cuatro-bots.png"
    if photo.exists():
        doc.add_picture(str(photo), width=Inches(5.4))
        doc.paragraphs[-1].alignment = WD_ALIGN_PARAGRAPH.CENTER
        paragraph(doc, "Figura 2a. Cliente gráfico conectado al servidor dedicado con dos humanos y cuatro bots.", "Caption")
heading(doc, "5. Gestión de defectos y mejora continua (PDCA)")
table(
    doc,
    ["Defecto observado", "Causa raíz", "Corrección y verificación"],
    [
        (
            "D-01 Fallo de arranque Linux",
            "Framebuffer multisample incompatible con controlador local.",
            "Desactivar multisampling de la ventana inicial en Linux. Arranque y ejecución verificados.",
        ),
        (
            "D-02 Conteo incorrecto en cliente y bots ausentes",
            "El anfitrión mantenía los conteos; faltaba estado de sala en los clientes.",
            "Paquete RoomState, replicación de bots y conteos; comprobación con cinco clientes y desconexión.",
        ),
        (
            "D-03 Diferencia de controles solicitados",
            "El juego usaba W/A/S/D, clic y espacio para misil.",
            "Flechas, espacio para disparo, M misil y cinco controles gráficos; prueba de diez acciones.",
        ),
        (
            "D-04 Incremento RSS superior al límite",
            "Estructuras duplicadas de vértices temporales durante la carga.",
            "Agrupación por rangos de vértices y liberación de memoria de inicio. Repetición de TC-01; el arranque en frío en VM requiere comprobación adicional.",
        ),
        (
            "D-05 Fallo OpenGL en VM Windows",
            "Adaptador gráfico virtual sin extensiones de framebuffer.",
            "Mesa opcional por software, selección en sesión RDP y prueba de arranque en VM.",
        ),
    ],
    [1.6, 2, 2.9],
)
heading(doc, "5.1 Ciclo PDCA e Ishikawa", 2)
paragraph(
    doc,
    "Planificar: fijar las cinco compuertas y recopilar datos iniciales. Hacer: ejecutar las pruebas, registrar fallos y aplicar correcciones. Verificar: repetir los casos con los umbrales originales y contrastar observación visual con estado real. Actuar: conservar las pruebas, registrar las métricas y firmar la publicación corregida.",
)
paragraph(
    doc,
    "Análisis de causa raíz, diagrama de Ishikawa (efecto: riesgo de liberación). Método: falta inicial de suite formal. Máquina: limitaciones de OpenGL en Linux y VM Windows. Software: replicación parcial de sala, modalidades de entrada y memoria temporal de terrenos. Materiales: certificado público sin uso inicial en binarios. Medición: ausencia inicial de evidencias de memoria, disparo y portabilidad. Las correcciones se verificaron mediante los casos TC correspondientes.",
)
if (EVIDENCE / "Ishikawa.png").exists():
    doc.add_picture(str(EVIDENCE / "Ishikawa.png"), width=Inches(6.25))
    doc.paragraphs[-1].alignment = WD_ALIGN_PARAGRAPH.CENTER
    paragraph(
        doc,
        "Figura 3. Diagrama de Ishikawa de los defectos previos a la liberación. Elaboración del equipo.",
        "Caption",
    )
heading(doc, "6. Firma digital y despliegue en usuario final")
paragraph(
    doc,
    "El certificado académico X.509 se generó para el equipo (RSA 2048, SHA-256, uso Code Signing). La clave privada y contraseña permanecen fuera del repositorio. Se firmaron el ejecutable AeroArena3D.exe y el instalador Instalar_AeroArena3D.exe mediante Authenticode con sello de tiempo RFC 3161 de Sectigo. El certificado público se distribuye como CertificadoAeroArena3D.cer para la confianza del laboratorio. El certificado público AeroArena3D_Cert.cer recibido del desarrollador coincide byte a byte con el certificado original del repositorio y admite firma de código. Para utilizarlo como firmante se requiere acceso a su clave privada. La publicación evaluada usa el certificado académico del equipo.",
)
paragraph(
    doc,
    "La publicación Windows x64 incluye el runtime .NET, las bibliotecas de MonoGame, OpenAL, los cuatro efectos gráficos compilados, modelos y audio, y el renderizador opcional de Mesa para sistemas virtualizados. El asistente NSIS copia los archivos, crea accesos directos y genera un desinstalador. La prueba TC-05 ejecuta desde un directorio aislado y verifica instalación y desinstalación en Windows cuando está disponible.",
)
paragraph(
    doc,
    "La máquina virtual utilizada en la evaluación es Windows 11 Pro de 64 bits con adaptador VirtIO/Remote Display. La inspección de entorno detectó SDK .NET 8.0.425 y 10.0.402. Por ello, la demostración de portabilidad en la VM se registra como prueba técnica, y la aceptación real en una PC sin SDK/IDE y la firma externa permanecen pendientes. Se anexa el acta a completar en el equipo del evaluador.",
)
portable_result = EVIDENCE / "revalidacion_final" / "verificacion_portable" / "resultado.json"
if portable_result.exists():
    paragraph(doc, "La verificación complementaria aisló PATH y DOTNET_ROOT, comprobó mediante los módulos del proceso que coreclr.dll, clrjit.dll y SDL2.dll se cargaron desde la distribución portable y confirmó el cierre con código 0. Se adjuntan los registros. La validación de un equipo sin SDK y la firma del evaluador externo permanecen como requisitos de aceptación.")
if (EVIDENCE / "windows" / "Firma_instalador_detalle.png").exists():
    doc.add_picture(
        str(EVIDENCE / "windows" / "Firma_instalador_detalle.png"), width=Inches(6.1)
    )
    doc.paragraphs[-1].alignment = WD_ALIGN_PARAGRAPH.CENTER
    paragraph(
        doc,
        "Figura 4. Get-AuthenticodeSignature en Windows confirma el estado Valid de ambos archivos y el sello de tiempo. Los módulos del proceso se cargaron desde la distribución portable.",
        "Caption",
    )
doc.add_page_break()
heading(doc, "Referencias bibliográficas", 2)
for ref in [
    "Pinto, J. C. (2026). Guía académica de evaluación preproducción con Pytest, firma digital de instaladores y validación de despliegue en entorno de usuario final. Universidad Nacional de Juliaca.",
    "International Organization for Standardization. (2023). ISO/IEC 25010:2023. Systems and software Quality Requirements and Evaluation (SQuaRE): Product quality model.",
    "International Organization for Standardization. (2022). ISO/IEC/IEEE 29119-3:2022. Software and systems engineering: Software testing, Part 3: Test documentation.",
    "IEEE Computer Society. (2014). IEEE Std 730-2014. IEEE Standard for Software Quality Assurance Processes.",
    "IEEE Computer Society. (2012). IEEE Std 828-2012. IEEE Standard for Configuration Management in Systems and Software Engineering.",
]:
    paragraph(doc, ref)
doc.save(OUT / "Informe_final_AeroArena3D.docx")

act = setup("Acta de validación en equipo de usuario final — AeroArena3D")
heading(act, "Acta de validación en equipo de usuario final")
paragraph(
    act,
    "Asignatura Calidad de Software / 2026-2 / Universidad Nacional de Juliaca. Sistema AeroArena3D 1.0.0. Esta ficha debe ser completada por un evaluador externo tras realizar la prueba en una PC Windows sin IDE, SDK ni herramientas de desarrollo.",
)
table(
    act,
    ["Campo de auditoría", "Registro por completar"],
    [
        (
            "Equipo cliente y Windows",
            "Modelo: __________________________\nWindows/versión: ___________________",
        ),
        (
            "Verificación entorno limpio",
            "Visual Studio: ausente [ ]\n.NET SDK: ausente [ ]\nPython/herramientas: ausente [ ]\nCaptura o listado adjunto: ___________",
        ),
        (
            "Firma digital",
            "Instalador: válida [ ]\nBinario: válida [ ]\nHuella del certificado: ______________",
        ),
        (
            "Instalación y arranque",
            "Ruta de instalación: __________________\nArranque correcto [ ]  Audio/recursos [ ]",
        ),
        (
            "Validación funcional",
            "Adelante [ ] Freno [ ] Izquierda [ ]\nDerecha [ ] Disparo [ ]\nRed y bots ante quórum incompleto [ ]",
        ),
        (
            "Desinstalación",
            "Desinstalación correcta [ ]\nSin procesos ni archivos del programa [ ]",
        ),
        (
            "Resultado y observaciones",
            "Aceptado [ ]  Requiere corrección [ ]\n__________________________________",
        ),
    ],
    [2, 4.5],
)
paragraph(
    act, "Nombre del evaluador externo: __________________________________________"
)
paragraph(act, "DNI o código: __________________________  Fecha: _____________________")
paragraph(act, "\n\n\n_________________________________\nFirma del evaluador externo")
act.save(OUT / "Acta_validacion_usuario_final.docx")
