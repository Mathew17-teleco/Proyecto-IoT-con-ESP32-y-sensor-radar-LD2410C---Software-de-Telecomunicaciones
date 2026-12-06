#!/usr/bin/env python3
"""
calcular_metricas.py  -  Metricas del sistema de aforo (Tabla 4 del documento de requisitos)

No necesita instalar nada: usa solo la libreria estandar de Python.

1) Metricas a partir del CSV descargado del dashboard (boton "Descargar Registros (CSV)"):
     python calcular_metricas.py historial_aforo_unsa.csv
     python calcular_metricas.py historial_aforo_unsa.csv --desde "2026-11-30 18:00" --hasta "2026-11-30 19:00"
     python calcular_metricas.py historial_aforo_unsa.csv --tp 85 --fp 3 --fn 5        # RNF-01 con conteo manual
     python calcular_metricas.py historial_aforo_unsa.csv --latencias latencias.csv    # guarda cada latencia

2) Calculadoras para los experimentos (no necesitan CSV):
     python calcular_metricas.py --tconv 310 295 402 288 ...                 # Exp. D: T_conv en ms (uno por comando)
     python calcular_metricas.py --exp-a B_CRUDO E_CRUDO B_AGR E_AGR         # Exp. A: bytes y eventos de cada modo
     python calcular_metricas.py --exp-b 850 920 780 ...                     # Exp. B: delta_t (nube - Edge) en ms
     python calcular_metricas.py --exp-c GENERADOS EN_ATLAS                  # Exp. C: eventos generados / presentes en Atlas
     python calcular_metricas.py --exp-e PUBLICACIONES RECHAZADOS            # Exp. E: veces publicado / contador de rechazados
     python calcular_metricas.py --disp TOTAL_MIN CAIDA_MIN                  # RNF-05: disponibilidad
     python calcular_metricas.py --rnf10 REINICIOS_OK REINICIOS_TOTAL        # RNF-10: estado restaurado tras reinicio

Se pueden combinar. Al final imprime las filas listas para la Tabla 4 y las guarda con --salida tabla4.csv

Notas:
- --desde / --hasta siempre se escriben en hora de Lima (UTC-5).
- hora_servidor: si trae "Z" o desfase se respeta; si no trae nada se asume hora de Lima.
- Latencia L = hora_servidor - timestamp del ESP32 (sale de event_id). El timestamp del ESP32 tiene
    resolucion de 1 s y los relojes no estan sincronizados: es una COTA SUPERIOR aproximada.
- No abras y guardes el CSV con Excel antes de analizarlo (cambia el formato de las fechas).
"""
import argparse
import csv
import math
import sys
from collections import defaultdict
from datetime import datetime, timedelta, timezone

LIMA = timezone(timedelta(hours=-5))
TS_MIN_VALIDO = 1_600_000_000     # un timestamp menor significa que el ESP32 aun no tenia hora NTP
LAT_MAX_VALIDA = 600              # una "latencia" de mas de 10 min es desfase de reloj, no latencia

RESUMEN = []                      # filas de la Tabla 4


def agregar(prueba, metrica, muestras, resultado, meta, cumple):
    RESUMEN.append((prueba, metrica, str(muestras), resultado, meta, cumple))


def si_no(cond):
    return "SI" if cond else "NO"


def parse_hora(txt):
    """hora_servidor -> datetime en UTC (None si no se puede interpretar)."""
    if not txt:
        return None
    try:
        d = datetime.fromisoformat(txt.strip().replace("Z", "+00:00"))
    except ValueError:
        return None
    if d.tzinfo is None:
        d = d.replace(tzinfo=LIMA)
    return d.astimezone(timezone.utc)


def ts_esp_de_event_id(event_id):
    """event_id = node_id-seq-timestamp -> timestamp (epoch s) del ESP32."""
    if not event_id:
        return None
    partes = event_id.rsplit("-", 2)
    if len(partes) == 3 and partes[2].isdigit():
        return int(partes[2])
    return None


def percentil(valores, p):
    if not valores:
        return float("nan")
    v = sorted(valores)
    k = (len(v) - 1) * p / 100.0
    f, c = math.floor(k), math.ceil(k)
    return v[int(k)] if f == c else v[f] + (v[c] - v[f]) * (k - f)


def a_int(x):
    try:
        return int(float(x))
    except (TypeError, ValueError):
        return None


def leer(ruta):
    with open(ruta, encoding="utf-8-sig", newline="") as f:
        muestra = f.read(4096)
        f.seek(0)
        try:
            dialecto = csv.Sniffer().sniff(muestra, delimiters=",;\t")
        except csv.Error:
            dialecto = csv.excel
        return list(csv.DictReader(f, dialect=dialecto))


def titulo(t):
    print("\n" + "=" * 66 + "\n" + t + "\n" + "=" * 66)


# ----------------------------------------------------------------------------------------------
def analizar_csv(a):
    filas = leer(a.csv)
    if not filas:
        sys.exit("El CSV no tiene filas.")
    if a.sesion:
        filas = [r for r in filas if str(r.get("sesion", "")).strip() == str(a.sesion)]
    if "event_id" not in filas[0] and "hora_servidor" not in filas[0]:
        sys.exit("Este CSV no parece el del dashboard (faltan las columnas event_id / hora_servidor).")

    def lima_txt(r):
        h = parse_hora(r.get("hora_servidor"))
        return h.astimezone(LIMA).strftime("%Y-%m-%d %H:%M:%S") if h else ""

    if a.desde or a.hasta:
        sel = []
        for r in filas:
            t = lima_txt(r)
            if (a.desde and t < a.desde) or (a.hasta and t > a.hasta):
                continue
            sel.append(r)
        filas = sel

    resets = [r for r in filas if (r.get("tipo_evento") or "") == "reset"]
    eventos = [r for r in filas if (r.get("tipo_evento") or "") in ("entrada", "salida")]
    if not eventos:
        sys.exit("No hay eventos de entrada/salida en el rango indicado.")

    malas = sum(1 for r in eventos if parse_hora(r.get("hora_servidor")) is None)
    if malas:
        print("\n" + "!" * 66)
        print(f"AVISO: en {malas} de {len(eventos)} eventos la columna hora_servidor NO tiene fecha completa")
        print("(ejemplo: '17:10.3'). Pasa cuando el CSV se abre y se guarda con Excel.")
        print("Con este archivo NO se pueden calcular la latencia, el filtro --desde/--hasta ni las rafagas por 30 s.")
        print("Solucion: vuelve a descargar el CSV desde el dashboard y analizalo SIN abrirlo con Excel")
        print("(si quieres verlo, abrelo con VS Code). La perdida de mensajes y los duplicados si se calculan.")
        print("!" * 66)

    titulo("RESUMEN GENERAL")
    horas = sorted(h for h in (parse_hora(r.get("hora_servidor")) for r in eventos) if h)
    ent = sum(1 for r in eventos if r["tipo_evento"] == "entrada")
    print(f"Eventos: {len(eventos)}  (entradas: {ent}, salidas: {len(eventos) - ent})   Resets: {len(resets)}")
    if horas:
        print(f"Rango: {horas[0].astimezone(LIMA):%Y-%m-%d %H:%M:%S}  ->  {horas[-1].astimezone(LIMA):%Y-%m-%d %H:%M:%S}  (hora de Lima)")

    ids = [r.get("event_id") for r in eventos if r.get("event_id")]
    dup = len(ids) - len(set(ids))
    print(f"Duplicados de event_id en el historial: {dup}  (meta: 0)")

    # ---------------- Perdida (RF-03) ----------------
    titulo("PERDIDA DE MENSAJES (RF-03)   perdida = 1 - recibidos / (seq_max - seq_min + 1)")
    por_nodo = defaultdict(list)
    for idx, r in enumerate(eventos):
        s = a_int(r.get("secuencia"))
        if s is not None:
            h = parse_hora(r.get("hora_servidor")) if not malas else None      # sin hora fiable: orden del archivo
            por_nodo[r["node_id"]].append((h or datetime.min.replace(tzinfo=timezone.utc), idx, s))
    for nodo, lista in sorted(por_nodo.items()):
        lista.sort()
        tramos, actual = [], [lista[0][2]]
        for (_, _, s_prev), (_, _, s) in zip(lista, lista[1:]):
            if s < s_prev:                       # el seq volvio atras: se reinicio el ESP32
                tramos.append(actual)
                actual = []
            actual.append(s)
        tramos.append(actual)
        esperados = recibidos = 0
        for t in tramos:
            u = set(t)
            esperados += max(u) - min(u) + 1
            recibidos += len(u)
        perdida = 1 - recibidos / esperados if esperados else float("nan")
        print(f"{nodo:16s} recibidos={recibidos:6d}  esperados={esperados:6d}  tramos={len(tramos)}  perdida={perdida * 100:.2f} %")
        agregar("RF-03", f"Perdida de mensajes ({nodo})", recibidos, f"{perdida * 100:.2f} %", "<= 1 %", si_no(perdida <= 0.01))

    # ---------------- Latencia (RNF-02) ----------------
    titulo("LATENCIA (RNF-02)   L = hora_servidor - timestamp_ESP32   (cota superior, resolucion 1 s)")
    lat, filas_lat, sin_ntp, desfase = [], [], 0, 0
    for r in eventos:
        h = parse_hora(r.get("hora_servidor"))
        t = ts_esp_de_event_id(r.get("event_id"))
        if h is None or t is None:
            continue
        if t < TS_MIN_VALIDO:
            sin_ntp += 1
            continue
        L = h.timestamp() - t
        if abs(L) > LAT_MAX_VALIDA:
            desfase += 1
            continue
        lat.append(L)
        filas_lat.append((r.get("event_id"), r.get("node_id"), round(L, 3)))
    if sin_ntp or desfase:
        print(f"Descartadas: {sin_ntp} sin hora NTP en el ESP32, {desfase} con desfase de reloj > {LAT_MAX_VALIDA} s")
    if lat:
        neg = sum(1 for x in lat if x < 0)
        med, p95 = percentil(lat, 50), percentil(lat, 95)
        print(f"Muestras: {len(lat)}  (recomendado >= 200)   negativas: {neg}")
        print(f"media={sum(lat) / len(lat):.2f} s  mediana={med:.2f} s  p95={p95:.2f} s  p99={percentil(lat, 99):.2f} s  "
              f"max={max(lat):.2f} s  min={min(lat):.2f} s")
        if len(lat) < 200:
            print("AVISO: hay menos de 200 muestras; el resultado es preliminar.")
        agregar("RNF-02", "Latencia mediana / p95 (cota sup.)", len(lat), f"{med:.2f} s / {p95:.2f} s", "<= 2 s / <= 3 s",
                si_no(med <= 2 and p95 <= 3) + ("" if len(lat) >= 200 else " (n<200)"))
        if a.latencias:
            with open(a.latencias, "w", newline="", encoding="utf-8") as f:
                w = csv.writer(f)
                w.writerow(["event_id", "node_id", "latencia_s"])
                w.writerows(filas_lat)
            print(f"Latencias guardadas en {a.latencias}")
    elif malas:
        print("No se puede calcular: falta la fecha completa en hora_servidor (ver el AVISO de arriba).")
    else:
        print("No hay event_id con timestamp valido (usa el CSV del Edge: historial_aforo_unsa.csv).")

    # ---------------- Rafagas (RF-10) ----------------
    titulo("RAFAGAS Y ANOMALIAS (RF-10)")
    verdad = lambda x: str(x or "").strip().lower() in ("true", "1", "si", "sí")
    sosp = sum(1 for r in eventos if verdad(r.get("sospechoso")))
    desc = sum(1 for r in eventos if str(r.get("contado") or "").strip().lower() in ("false", "0", "no"))
    anom = sum(1 for r in eventos if (r.get("anomalia") or "").strip() not in ("", "0", "false", "False"))
    print(f"Sospechosos (rafaga): {sosp}   Descartados (no contados): {desc}   Con anomalia (p. ej. salida con aforo 0): {anom}")
    for nodo in sorted(por_nodo):
        if malas:
            print(f"{nodo:16s} maximo de eventos en 30 s: no calculable (hora_servidor danada)")
            continue
        hs = sorted(h for h in (parse_hora(r.get("hora_servidor")) for r in eventos if r["node_id"] == nodo) if h)
        mejor, j = 0, 0
        for i in range(len(hs)):
            while (hs[i] - hs[j]).total_seconds() > 30:
                j += 1
            mejor = max(mejor, i - j + 1)
        print(f"{nodo:16s} maximo de eventos en 30 s: {mejor}   (umbral de sospecha: > 15)")

    aforos = [a_int(r.get("aforo_resultante")) for r in eventos if a_int(r.get("aforo_resultante")) is not None]
    if aforos:
        print(f"\nAforo resultante: maximo={max(aforos)}  final={aforos[-1]}")

    # ---------------- Precision (RNF-01) ----------------
    if a.tp is not None and a.fp is not None and a.fn is not None:
        titulo("PRECISION DEL CONTEO (RNF-01)   TP, FP, FN del conteo manual")
        tp, fp, fn = a.tp, a.fp, a.fn
        p = tp / (tp + fp) if tp + fp else float("nan")
        rc = tp / (tp + fn) if tp + fn else float("nan")
        f1 = 2 * p * rc / (p + rc) if p + rc else float("nan")
        reales = tp + fn
        print(f"Precision={p * 100:.1f} %   Recall={rc * 100:.1f} %   F1={f1 * 100:.1f} %   cruces reales={reales}   registrados={tp + fp}")
        if reales:
            print(f"Error de conteo = |registrados - reales| / reales = {abs((tp + fp) - reales) / reales * 100:.1f} %")
        agregar("RNF-01", "Precision / recall / F1", reales, f"{p * 100:.1f} / {rc * 100:.1f} / {f1 * 100:.1f} %", ">= 90 %",
                si_no(min(p, rc, f1) >= 0.9))


# ----------------------------------------------------------------------------------------------
def calculadoras(a):
    if a.tconv:
        v = [x / 1000.0 for x in a.tconv]
        med, p95 = percentil(v, 50), percentil(v, 95)
        titulo("CONVERGENCIA DEL TWIN (Exp. D / RNF-08)")
        print(f"Comandos: {len(v)} (recomendado >= 20)   mediana={med:.2f} s   p95={p95:.2f} s   max={max(v):.2f} s")
        agregar("Exp. D", "Tconv mediana / p95", len(v), f"{med:.2f} s / {p95:.2f} s", "<= 3 s / <= 5 s",
                si_no(med <= 3 and p95 <= 5) + ("" if len(v) >= 20 else " (n<20)"))
    if a.exp_a:
        bc, ec, ba, ea = a.exp_a
        r = 1 - (ba / ea) / (bc / ec)
        titulo("REDUCCION DE TRAFICO (Exp. A / RNF-07)   R = 1 - (B_agr/E_agr) / (B_crudo/E_crudo)")
        print(f"Crudo: {bc:.0f} B en {ec:.0f} eventos = {bc / ec:.1f} B/evento   |   Agregado: {ba:.0f} B en {ea:.0f} eventos = {ba / ea:.1f} B/evento")
        print(f"R = {r * 100:.1f} %")
        agregar("Exp. A", "Reduccion de trafico R", f"{ec:.0f}/{ea:.0f} ev", f"{r * 100:.1f} %", ">= 50 %", si_no(r >= 0.5))
    if a.exp_b:
        v = [x / 1000.0 for x in a.exp_b]
        med, p95 = percentil(v, 50), percentil(v, 95)
        titulo("DECISION EDGE VS. NUBE (Exp. B)   delta_t = t_decision_nube - t_decision_Edge")
        print(f"Muestras: {len(v)} (recomendado >= 30)   media={sum(v)/len(v):.3f} s   mediana={med:.3f} s   p95={p95:.3f} s")
        agregar("Exp. B", "Decision Edge vs. nube", len(v), f"{med:.2f} s (p95: {p95:.2f} s)", "Edge < Nube",
                si_no(med > 0) + ("" if len(v) >= 30 else " (n<30)"))
    if a.exp_c:
        gen, atlas = a.exp_c
        rec = atlas / gen if gen else float("nan")
        titulo("RECUPERACION TRAS CAIDA (Exp. C / RNF-03)")
        print(f"Generados={gen:.0f}  en Atlas={atlas:.0f}  recuperacion={rec * 100:.1f} %")
        agregar("Exp. C", "Eventos recuperados", f"{gen:.0f}", f"{rec * 100:.1f} %", "100 %", si_no(rec >= 1.0))
    if a.exp_e:
        pub, rech = a.exp_e
        aceptados = pub - rech
        dup = max(0, aceptados - 1)
        titulo("IDEMPOTENCIA (Exp. E / RNF-09)")
        print(f"Publicado {pub:.0f} veces, rechazados={rech:.0f}  ->  aceptados={aceptados:.0f}  (1 es el valido)  duplicados aceptados={dup:.0f}")
        agregar("Exp. E", "Duplicados aceptados", f"{pub:.0f} pub.", f"{dup:.0f}", "0", si_no(dup == 0))
    if a.disp:
        total, caida = a.disp
        disp = (total - caida) / total if total else float("nan")
        titulo("DISPONIBILIDAD (RNF-05)   A = (T_total - T_caida) / T_total")
        print(f"T_total={total:.1f} min  T_caida={caida:.1f} min  A = {disp * 100:.2f} %")
        agregar("RNF-05", "Disponibilidad", f"{total:.0f} min", f"{disp * 100:.2f} %", ">= 99 %", si_no(disp >= 0.99))
    if a.rnf10:
        ok, tot = a.rnf10
        pct = (ok / tot) * 100 if tot else float("nan")
        titulo("DURABILIDAD TRAS REINICIO DEL EDGE (RNF-10)")
        print(f"Reinicios exitosos={ok:.0f} de {tot:.0f}  ({pct:.1f} %)")
        agregar("RNF-10", "Estado restaurado tras reinicio", f"{tot:.0f} rein.", f"{pct:.0f} %", "100 %", si_no(pct >= 100.0))


def tabla_final(ruta):
    if not RESUMEN:
        return
    titulo("TABLA 4  -  filas listas para pegar en el informe")
    enc = ("Prueba", "Metrica", "Muestras", "Resultado", "Meta", "Cumple")
    ancho = [max(len(enc[i]), *(len(f[i]) for f in RESUMEN)) for i in range(6)]
    print("  ".join(enc[i].ljust(ancho[i]) for i in range(6)))
    for f in RESUMEN:
        print("  ".join(f[i].ljust(ancho[i]) for i in range(6)))
    if ruta:
        with open(ruta, "w", newline="", encoding="utf-8-sig") as fh:
            w = csv.writer(fh)
            w.writerow(enc)
            w.writerows(RESUMEN)
        print(f"\nGuardado en {ruta}")


def main():
    ap = argparse.ArgumentParser(description="Metricas del sistema de aforo", formatter_class=argparse.RawDescriptionHelpFormatter, epilog=__doc__)
    ap.add_argument("csv", nargs="?", help="CSV descargado del dashboard")
    ap.add_argument("--desde", help='filtra desde (hora de Lima) ej. "2026-11-30 18:00"')
    ap.add_argument("--hasta", help='filtra hasta (hora de Lima) ej. "2026-11-30 19:00"')
    ap.add_argument("--tp", type=int, help="cruces reales detectados (conteo manual)")
    ap.add_argument("--fp", type=int, help="eventos registrados sin cruce real")
    ap.add_argument("--fn", type=int, help="cruces reales no detectados")
    ap.add_argument("--latencias", help="guarda cada latencia en un CSV")
    ap.add_argument("--tconv", type=float, nargs="+", help="T_conv en ms de cada comando (Exp. D)")
    ap.add_argument("--exp-a", type=float, nargs=4, metavar=("B_CRUDO", "E_CRUDO", "B_AGR", "E_AGR"))
    ap.add_argument("--exp-b", type=float, nargs="+", help="delta_t en ms (nube - Edge) de cada muestra (Exp. B)")
    ap.add_argument("--exp-c", type=float, nargs=2, metavar=("GENERADOS", "EN_ATLAS"))
    ap.add_argument("--exp-e", type=float, nargs=2, metavar=("PUBLICACIONES", "RECHAZADOS"))
    ap.add_argument("--disp", type=float, nargs=2, metavar=("TOTAL_MIN", "CAIDA_MIN"))
    ap.add_argument("--rnf10", type=float, nargs=2, metavar=("EXITOSOS", "TOTAL_REINICIOS"))
    ap.add_argument("--salida", help="guarda la Tabla 4 en un CSV")
    ap.add_argument("--sesion", help="analiza solo esta sesión")
    a = ap.parse_args()

    if not (a.csv or a.tconv or a.exp_a or a.exp_b or a.exp_c or a.exp_e or a.disp or a.rnf10):
        ap.print_help()
        sys.exit(0)
    if a.csv:
        analizar_csv(a)
    calculadoras(a)
    tabla_final(a.salida)


if __name__ == "__main__":
    main()