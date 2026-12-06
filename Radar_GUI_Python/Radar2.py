"""
Radar2.py - Visor de telemetria de los radares LD2410C (nodos ENTRADA y SALIDA)

Solo VISUALIZA los datos que envian los ESP32 por USB/serial. No cuenta personas:
la logica de aforo (suma/resta) se hace en el flujo de Node-RED.

Formato esperado por serial (cada ~100 ms):
    DATA,dist_estatico,energia_estatico,dist_movimiento,energia_movimiento

Uso:
    python Radar2.py                 -> usa COM3 (entrada) y COM4 (salida)
    python Radar2.py COM5 COM6       -> usa otros puertos (entrada salida)

Dependencias:  pip install pyserial pyqtgraph PyQt5 numpy
"""
import sys
import time
import serial
import numpy as np
from collections import deque
from PyQt5 import QtWidgets, QtCore, QtGui
import pyqtgraph as pg

# =============================================================
# PARAMETROS
# =============================================================
PORT_ENTRADA = 'COM3'      # Nodo ENTRADA
PORT_SALIDA = 'COM4'       # Nodo SALIDA
if len(sys.argv) >= 3:
    PORT_ENTRADA, PORT_SALIDA = sys.argv[1], sys.argv[2]

BAUD_RATE = 115200
MAX_RANGE_CM = 250         # Alcance dibujado en el radar y en las graficas
SAMPLE_PERIOD_S = 0.1      # Los ESP32 envian una trama DATA cada 100 ms
WINDOW_S = 10              # Segundos visibles en las graficas
POINTS_COUNT = int(WINDOW_S / SAMPLE_PERIOD_S)
TRAIL_LEN = 6              # Longitud de la estela en el radar
RETRY_S = 2.0              # Reintento de apertura/reconexion del puerto
NO_DATA_TIMEOUT_S = 2.0    # Sin tramas durante este tiempo -> "SIN DATOS"

COLOR_ENTRADA = "#10B981"
COLOR_SALIDA = "#F59E0B"

STYLE_BASE = "border-radius: 4px; padding: 6px; font-weight: bold;"
STYLE_MOV = "background-color: #7F1D1D; color: #FCA5A5; " + STYLE_BASE
STYLE_STAT = "background-color: #0C4A6E; color: #7DD3FC; " + STYLE_BASE
STYLE_CLEAR = "background-color: #111827; color: #94A3B8; " + STYLE_BASE
STYLE_WAIT = "background-color: #1E293B; color: #FBBF24; " + STYLE_BASE
STYLE_ERROR = "background-color: #3F3F46; color: #FCA5A5; " + STYLE_BASE


# =============================================================
# HILO SERIAL (uno por nodo, con reconexion automatica)
# =============================================================
class SerialWorker(QtCore.QThread):
    packet_received = QtCore.pyqtSignal(str, int, int, int, int)  # nodo, s_dist, s_ener, m_dist, m_ener
    link_changed = QtCore.pyqtSignal(str, str)  # nodo, mensaje de error ("" = puerto abierto)

    def __init__(self, port, baud, node_id):
        super().__init__()
        self.port = port
        self.baud = baud
        self.node_id = node_id
        self.running = True

    def _sleep(self, seconds):
        end = time.time() + seconds
        while self.running and time.time() < end:
            time.sleep(0.05)

    def _parse(self, raw):
        line = raw.decode('utf-8', errors='ignore').strip()
        if "DATA," not in line:
            return
        parts = line[line.find("DATA,"):].split(",")
        if len(parts) < 5:
            return
        try:
            s_dist, s_ener, m_dist, m_ener = (int(parts[i]) for i in range(1, 5))
        except ValueError:
            return
        self.packet_received.emit(self.node_id, s_dist, s_ener, m_dist, m_ener)

    def run(self):
        while self.running:
            try:
                ser = serial.Serial(self.port, self.baud, timeout=0.05)
                ser.reset_input_buffer()
            except (serial.SerialException, OSError):
                self.link_changed.emit(self.node_id, f"Puerto {self.port} no disponible")
                self._sleep(RETRY_S)
                continue

            self.link_changed.emit(self.node_id, "")
            try:
                while self.running:
                    raw = ser.readline()
                    if raw:
                        self._parse(raw)
            except (serial.SerialException, OSError):
                self.link_changed.emit(self.node_id, f"Conexion perdida en {self.port}")
            finally:
                try:
                    ser.close()
                except Exception:
                    pass
            self._sleep(RETRY_S)

    def stop(self):
        self.running = False
        self.wait()


# =============================================================
# VENTANA 2: GRAFICAS DE DISTANCIA Y ENERGIA
# =============================================================
class WindowGraphs(QtWidgets.QWidget):
    def __init__(self, time_axis):
        super().__init__()
        self.setWindowTitle("Telemetria de Senal y Osciloscopio - Nodos Duales")
        self.resize(1100, 600)
        self.setStyleSheet("background-color: #0A0E17; color: #E2E8F0;")
        self.time_axis = time_axis
        self.ui_graphs = {}
        self.setup_ui()

    def setup_ui(self):
        layout = QtWidgets.QHBoxLayout(self)
        for node_id, title, color_theme in [
            ("ENTRADA", f"NODO ENTRADA ({PORT_ENTRADA})", COLOR_ENTRADA),
            ("SALIDA", f"NODO SALIDA ({PORT_SALIDA})", COLOR_SALIDA),
        ]:
            col_layout = QtWidgets.QVBoxLayout()
            lbl_title = QtWidgets.QLabel(title)
            lbl_title.setFont(QtGui.QFont("Segoe UI", 11, QtGui.QFont.Bold))
            lbl_title.setStyleSheet(f"color: {color_theme}; margin-bottom: 4px;")
            col_layout.addWidget(lbl_title)

            # Grafica de distancia
            plot_dist = pg.PlotWidget(title="Trayectoria y Distancia (cm)")
            plot_dist.setBackground('#020617')
            plot_dist.showGrid(x=True, y=True, alpha=0.2)
            plot_dist.setYRange(0, MAX_RANGE_CM)
            plot_dist.setXRange(-WINDOW_S, 0)
            plot_dist.setLabel('left', 'Distancia (cm)', color='#94A3B8')
            plot_dist.setLabel('bottom', 'Tiempo relativo (s)', color='#64748B')
            plot_dist.addLegend(offset=(10, 10))
            curve_dist_stat = plot_dist.plot(pen=pg.mkPen('#38BDF8', width=2), name="Estatico")
            curve_dist_mov = plot_dist.plot(pen=pg.mkPen('#F87171', width=2), name="Movimiento")
            col_layout.addWidget(plot_dist)

            # Grafica de energia
            plot_ener = pg.PlotWidget(title="Energia de Retorno RF (%)")
            plot_ener.setBackground('#020617')
            plot_ener.showGrid(x=True, y=True, alpha=0.2)
            plot_ener.setYRange(0, 105)
            plot_ener.setXRange(-WINDOW_S, 0)
            plot_ener.setLabel('left', 'Energia (%)', color='#94A3B8')
            plot_ener.setLabel('bottom', 'Tiempo relativo (s)', color='#64748B')
            plot_ener.addLegend(offset=(10, 10))
            curve_ener_stat = plot_ener.plot(
                pen=pg.mkPen('#38BDF8', width=1.5, style=QtCore.Qt.DotLine), name="Estatico")
            curve_ener_mov = plot_ener.plot(pen=pg.mkPen('#F59E0B', width=2), name="Movimiento")
            col_layout.addWidget(plot_ener)

            layout.addLayout(col_layout)
            self.ui_graphs[node_id] = {
                "curve_dist_stat": curve_dist_stat,
                "curve_dist_mov": curve_dist_mov,
                "curve_ener_stat": curve_ener_stat,
                "curve_ener_mov": curve_ener_mov,
            }

    def update_curves(self, node_id, data):
        ui = self.ui_graphs[node_id]
        ui["curve_dist_stat"].setData(self.time_axis, list(data["dist_stat"]))
        ui["curve_dist_mov"].setData(self.time_axis, list(data["dist_mov"]))
        ui["curve_ener_stat"].setData(self.time_axis, list(data["ener_stat"]))
        ui["curve_ener_mov"].setData(self.time_axis, list(data["ener_mov"]))


# =============================================================
# VENTANA 1 (PRINCIPAL): CONOS RADAR PPI
# =============================================================
class DashboardDualRadar(QtWidgets.QMainWindow):
    def __init__(self):
        super().__init__()
        self.setWindowTitle("Visor Radar Polar (PPI) - Radares LD2410C UNSA")
        self.resize(1200, 750)
        self.setStyleSheet("background-color: #0A0E17; color: #E2E8F0;")

        self.nodes_config = {
            "ENTRADA": {"port": PORT_ENTRADA, "title": f"NODO ENTRADA ({PORT_ENTRADA})"},
            "SALIDA": {"port": PORT_SALIDA, "title": f"NODO SALIDA ({PORT_SALIDA})"},
        }
        self.node_data = {}
        self.ui_refs = {}
        self.time_axis = np.linspace(-WINDOW_S, 0, POINTS_COUNT)

        for node in self.nodes_config:
            self.node_data[node] = {
                "dist_stat": deque([0.0] * POINTS_COUNT, maxlen=POINTS_COUNT),
                "dist_mov": deque([0.0] * POINTS_COUNT, maxlen=POINTS_COUNT),
                "ener_stat": deque([0.0] * POINTS_COUNT, maxlen=POINTS_COUNT),
                "ener_mov": deque([0.0] * POINTS_COUNT, maxlen=POINTS_COUNT),
                "trail_stat": deque(maxlen=TRAIL_LEN),
                "trail_mov": deque(maxlen=TRAIL_LEN),
                "sweep_angle": 60.0 if node == "ENTRADA" else 120.0,
                "sweep_dir": 2.0 if node == "ENTRADA" else -2.0,
                "port_open": False,
                "last_rx": 0.0,
                "status_key": None,
            }
            self.ui_refs[node] = {}

        self.setup_ui()

        self.graphs_window = WindowGraphs(self.time_axis)
        self.graphs_window.show()

        for node in self.nodes_config:
            self.set_status(node, "wait", "ESTADO: Conectando...")

        self.workers = {}
        for node, config in self.nodes_config.items():
            worker = SerialWorker(config["port"], BAUD_RATE, node)
            worker.packet_received.connect(self.on_data_received)
            worker.link_changed.connect(self.on_link_changed)
            worker.start()
            self.workers[node] = worker

        self.timer = QtCore.QTimer()
        self.timer.timeout.connect(self.render_frame)
        self.timer.start(33)  # ~30 FPS

    # ---------------- Interfaz ----------------
    def setup_ui(self):
        main_widget = QtWidgets.QWidget()
        self.setCentralWidget(main_widget)
        master_layout = QtWidgets.QVBoxLayout(main_widget)

        header_layout = QtWidgets.QHBoxLayout()
        lbl_title = QtWidgets.QLabel("MONITOR DE RADARES LD2410C")
        lbl_title.setFont(QtGui.QFont("Segoe UI", 16, QtGui.QFont.Bold))
        lbl_title.setStyleSheet("color: #38BDF8;")

        btn_open_graphs = QtWidgets.QPushButton("Abrir Graficas")
        btn_open_graphs.setStyleSheet(
            "background-color: #1E293B; color: #94A3B8; padding: 10px; "
            "font-weight: bold; border-radius: 4px;")
        btn_open_graphs.clicked.connect(self.show_graphs_window)

        header_layout.addWidget(lbl_title)
        header_layout.addStretch()
        header_layout.addWidget(btn_open_graphs)
        master_layout.addLayout(header_layout)

        split_layout = QtWidgets.QHBoxLayout()
        for node, config in self.nodes_config.items():
            split_layout.addLayout(self.create_radar_panel(node, config["title"]))
        master_layout.addLayout(split_layout)

    def show_graphs_window(self):
        if self.graphs_window.isHidden():
            self.graphs_window.show()
        self.graphs_window.raise_()
        self.graphs_window.activateWindow()

    def create_radar_panel(self, node_id, title_text):
        color = COLOR_ENTRADA if node_id == "ENTRADA" else COLOR_SALIDA
        panel_layout = QtWidgets.QVBoxLayout()

        lbl_node = QtWidgets.QLabel(title_text)
        lbl_node.setFont(QtGui.QFont("Segoe UI", 12, QtGui.QFont.Bold))
        lbl_node.setStyleSheet(f"color: {color};")
        panel_layout.addWidget(lbl_node)

        radar_view = pg.PlotWidget()
        radar_view.setAspectLocked(True)
        radar_view.setBackground('#020617')
        radar_view.setXRange(-140, 140)
        radar_view.setYRange(0, MAX_RANGE_CM + 5)
        radar_view.getPlotItem().hideAxis('bottom')
        radar_view.getPlotItem().hideAxis('left')
        self.draw_radar_reticle(radar_view)

        sweep_line = radar_view.plot([], [], pen=pg.mkPen(color, width=2))
        scatter_stat = pg.ScatterPlotItem()
        scatter_mov = pg.ScatterPlotItem()
        radar_view.addItem(scatter_stat)
        radar_view.addItem(scatter_mov)
        panel_layout.addWidget(radar_view)

        status_bar = QtWidgets.QLabel("ESTADO: Conectando...")
        panel_layout.addWidget(status_bar)

        self.ui_refs[node_id] = {
            "sweep_line": sweep_line,
            "scatter_stat": scatter_stat,
            "scatter_mov": scatter_mov,
            "status_bar": status_bar,
        }
        return panel_layout

    def draw_radar_reticle(self, radar_view):
        angles = np.radians(np.linspace(60, 120, 60))
        for r in [50, 100, 150, 200, MAX_RANGE_CM]:
            radar_view.plot(r * np.cos(angles), r * np.sin(angles),
                            pen=pg.mkPen('#064E3B', width=1, style=QtCore.Qt.DashLine))
            txt = pg.TextItem(f"{r} cm", color="#059669", anchor=(0.5, 1.2))
            txt.setPos(0, r)
            radar_view.addItem(txt)
        for ang in [60, 90, 120]:
            rad = np.radians(ang)
            radar_view.plot([0, MAX_RANGE_CM * np.cos(rad)], [0, MAX_RANGE_CM * np.sin(rad)],
                            pen=pg.mkPen('#064E3B', width=1.2))

    # ---------------- Estado ----------------
    def set_status(self, node_id, key, text):
        """Actualiza la barra de estado solo cuando cambia (evita repintar a 10 Hz)."""
        data = self.node_data[node_id]
        state = (key, text)
        if data["status_key"] == state:
            return
        data["status_key"] = state
        styles = {"mov": STYLE_MOV, "stat": STYLE_STAT, "clear": STYLE_CLEAR,
                  "wait": STYLE_WAIT, "error": STYLE_ERROR}
        label = self.ui_refs[node_id]["status_bar"]
        label.setText(text)
        label.setStyleSheet(styles[key])

    def on_link_changed(self, node_id, message):
        data = self.node_data[node_id]
        if message:
            data["port_open"] = False
            self.set_status(node_id, "error", f"SIN CONEXION: {message}")
        else:
            data["port_open"] = True
            data["last_rx"] = 0.0
            self.set_status(node_id, "wait", "ESTADO: Puerto abierto, esperando datos...")

    # ---------------- Datos ----------------
    def on_data_received(self, node_id, s_dist, s_ener, m_dist, m_ener):
        data = self.node_data[node_id]
        data["last_rx"] = time.time()
        data["dist_stat"].append(s_dist if s_ener > 0 else 0)
        data["dist_mov"].append(m_dist if m_ener > 0 else 0)
        data["ener_stat"].append(s_ener)
        data["ener_mov"].append(m_ener)

        if m_dist > 0 and m_ener > 0:
            rad_m = np.radians(88)
            data["trail_mov"].append((m_dist * np.cos(rad_m), m_dist * np.sin(rad_m)))
        if s_dist > 0 and s_ener > 0:
            rad_s = np.radians(92)
            data["trail_stat"].append((s_dist * np.cos(rad_s), s_dist * np.sin(rad_s)))

        if m_ener > 0:
            self.set_status(node_id, "mov", f"ESTADO: Movimiento a {m_dist} cm ({m_ener}%)")
        elif s_ener > 0:
            self.set_status(node_id, "stat", f"ESTADO: Estatico a {s_dist} cm ({s_ener}%)")
        else:
            self.set_status(node_id, "clear", "ESTADO: Despejado")

    def check_stale(self, node_id, data):
        """Si el puerto esta abierto pero dejaron de llegar tramas, avisarlo."""
        if data["port_open"] and data["last_rx"] > 0 and \
                time.time() - data["last_rx"] > NO_DATA_TIMEOUT_S:
            data["trail_mov"].clear()
            data["trail_stat"].clear()
            self.set_status(node_id, "wait", "SIN DATOS: el ESP32 no envia tramas DATA")

    # ---------------- Render ----------------
    def render_frame(self):
        for node_id, data in self.node_data.items():
            ui = self.ui_refs[node_id]
            self.check_stale(node_id, data)

            # Animacion del haz
            data["sweep_angle"] += data["sweep_dir"]
            if data["sweep_angle"] >= 120.0 or data["sweep_angle"] <= 60.0:
                data["sweep_dir"] *= -1
            rad_sw = np.radians(data["sweep_angle"])
            ui["sweep_line"].setData([0, MAX_RANGE_CM * np.cos(rad_sw)],
                                     [0, MAX_RANGE_CM * np.sin(rad_sw)])

            # Estelas de movimiento (rojo)
            pts_mov = []
            n_mov = len(data["trail_mov"])
            for i, pos in enumerate(data["trail_mov"]):
                alpha = int(60 + (195 * (i + 1) / max(n_mov, 1)))
                size = 8 + int(8 * (i + 1) / max(n_mov, 1))
                pts_mov.append({'pos': pos, 'size': size,
                                'brush': pg.mkBrush(248, 113, 113, alpha),
                                'pen': pg.mkPen(None)})
            ui["scatter_mov"].setData(pts_mov)

            # Estelas estaticas (azul)
            pts_stat = []
            n_stat = len(data["trail_stat"])
            for i, pos in enumerate(data["trail_stat"]):
                alpha = int(50 + (180 * (i + 1) / max(n_stat, 1)))
                size = 6 + int(8 * (i + 1) / max(n_stat, 1))
                pts_stat.append({'pos': pos, 'size': size,
                                 'brush': pg.mkBrush(56, 189, 248, alpha),
                                 'pen': pg.mkPen(None)})
            ui["scatter_stat"].setData(pts_stat)

            if self.graphs_window.isVisible():
                self.graphs_window.update_curves(node_id, data)

    def closeEvent(self, event):
        self.timer.stop()
        for worker in self.workers.values():
            worker.stop()
        self.graphs_window.close()
        event.accept()


if __name__ == '__main__':
    app = QtWidgets.QApplication(sys.argv)
    window = DashboardDualRadar()
    window.show()
    sys.exit(app.exec_())