# Sistema IoT de control de aforo con ESP32 y radar LD2410C

Sistema de conteo de personas para un laboratorio de telecomunicaciones (UNSA). Dos nodos **ESP32** con radar de presencia **LD2410C** detectan entradas y salidas, publican los eventos por **MQTT**, y un flujo de **Node-RED** calcula el aforo, lo guarda en **MongoDB Atlas** y lo muestra en un tablero y en un **gemelo digital 3D en Unity**.

Proyecto desarrollado para el curso **Software de Telecomunicaciones** (Ingeniería en Telecomunicaciones, Universidad Nacional de San Agustín de Arequipa).

![Gemelo digital en Unity](docs/gemelo_unity.png)

---

## Contenido

1. [¿Qué hace el sistema?](#qué-hace-el-sistema)
2. [Arquitectura](#arquitectura)
3. [Estructura del repositorio](#estructura-del-repositorio)
4. [Nodos ESP32 + LD2410C](#1-nodos-esp32--ld2410c-device)
5. [Node-RED (Edge)](#2-node-red-edge)
6. [MongoDB Atlas (nube)](#3-mongodb-atlas-nube)
7. [Gemelo digital](#4-gemelo-digital)
8. [Gemelo 3D en Unity](#5-gemelo-3d-en-unity)
9. [Visor de telemetría en Python](#6-visor-de-telemetría-en-python)
10. [Cómo ejecutarlo](#cómo-ejecutarlo)
11. [API HTTP](#api-http)
12. [Pruebas y métricas](#pruebas-y-métricas)
13. [Limitaciones conocidas](#limitaciones-conocidas)
14. [Capturas](#capturas)
15. [Equipo](#equipo)

---

## ¿Qué hace el sistema?

- **Detecta** cada paso por las puertas del laboratorio con radares de 24 GHz (sin cámaras, por lo que no se capturan imágenes de las personas).
- **Distingue** entradas y salidas: cada puerta tiene su propio nodo (puerta de madera = **entrada**, puerta con barrotes = **salida**).
- **Calcula el aforo** en tiempo real y avisa cuando se alcanza la capacidad máxima.
- **Guarda** los eventos en la nube (MongoDB Atlas) y sigue funcionando si la nube se cae: los datos esperan en un buffer local y se reenvían solos.
- **Mantiene un gemelo digital**: un modelo del laboratorio con su estado real (`reported_state`), el estado que se desea (`desired_state`) y su estado de sincronización.
- **Se visualiza** de tres maneras: un tablero web (Node-RED), una escena 3D en Unity y un visor de telemetría de los radares en Python.
- **Permite controlar** el sistema desde el tablero o desde Unity: cambiar la capacidad máxima y reiniciar el aforo sin perder el historial.

---

## Arquitectura

El sistema sigue una arquitectura **Device – Edge – Cloud**:

```mermaid
flowchart LR
    subgraph Device["Device (hardware)"]
        R1["Radar LD2410C<br/>entrada"] --> E1["ESP32<br/>Kalman + FSM"]
        R2["Radar LD2410C<br/>salida"] --> E2["ESP32<br/>Kalman + FSM"]
    end
    E1 -- "MQTT lab/aforo/entrada" --> B[("Broker HiveMQ")]
    E2 -- "MQTT lab/aforo/salida" --> B
    subgraph Edge["Edge (Node-RED local)"]
        N["Normalizar + deduplicar"] --> G["Engine: aforo + twin"]
        G --> D["Dashboard web"]
        G --> API["API HTTP /api/twin"]
        G --> BUF["Buffer persistente"]
    end
    B --> N
    BUF --> A[("MongoDB Atlas<br/>registros, twin, agregados")]
    G --> A
    API --> U["Gemelo 3D en Unity"]
```

Los ESP32 **no cuentan personas**: solo publican un evento (`entrada` o `salida`) cuando validan un paso. La lógica de aforo (suma y resta) vive en Node-RED.

### ¿Qué hace cada capa?

| Función | Device (ESP32) | Edge (Node-RED) | Cloud (Atlas) |
|---|---|---|---|
| Adquisición | **Principal** | – | – |
| Filtrado y validación | Kalman + máquina de estados | Deduplicación y marcado de ráfagas | – |
| Agregación temporal | – | **Ventana de 1 minuto** | Histórico |
| Respuesta rápida | – | **Alerta de aforo lleno** | – |
| Persistencia | – | **Buffer y contexto en disco** | **Principal** |
| Estado del twin | Reporta eventos | Calcula y sincroniza | **Modelo persistente** |

### Recorrido de un evento

```mermaid
sequenceDiagram
    participant P as Persona
    participant R as Radar + ESP32
    participant H as HiveMQ
    participant N as Node-RED (Edge)
    participant A as MongoDB Atlas
    participant U as Unity / Dashboard
    P->>R: cruza la puerta
    R->>R: Kalman + FSM validan el paso
    R->>H: JSON con node_id, seq, timestamp...
    H->>N: tópico lab/aforo/+
    N->>N: event_id, deduplicación, aforo ±1
    N->>A: upsert por event_id (o buffer si falla)
    U->>N: GET /api/twin (cada 1 s)
    N-->>U: aforo, estado y sincronización
```

---

## Estructura del repositorio

| Carpeta | Descripción |
|---|---|
| `Nodo_Entrada_GH/` | Firmware (Arduino IDE) del nodo de entrada |
| `Nodo_Salida_GH/` | Firmware del nodo de salida |
| `NodeRED_Flujo/` | Flujo de Node-RED exportado (`flujo_aforo.json`) |
| `Radar_GUI_Python/` | Visor en tiempo real de la telemetría de los radares (PyQt5 + pyqtgraph) |
| `Unity_Gemelo_Digital/` | Proyecto de Unity con el gemelo digital del laboratorio |
| `Pruebas_y_Metricas/` | Requisitos funcionales y no funcionales, y el script que calcula las métricas |
| `docs/` | Capturas usadas en este README |

---

## 1. Nodos ESP32 + LD2410C (Device)

Cada puerta tiene un nodo independiente: un **ESP32** conectado a un radar **FMCW LD2410C de 24 GHz**. Los dos firmwares son casi idénticos; solo cambian el identificador del nodo, el tópico MQTT y el tipo de evento que publican.

### Conexión del radar

| Parámetro | Valor |
|---|---|
| Interfaz | UART (`Serial2`) |
| Velocidad | 256000 baudios, 8N1 |
| Pin RX del ESP32 | GPIO 16 |
| Pin TX del ESP32 | GPIO 17 |
| Librería | `ld2410` |

### Cómo se decide que hubo un paso

1. **Lectura:** el ESP32 lee la distancia y la energía del objetivo en movimiento (y del estacionario si no hay movimiento).
2. **Filtro de Kalman:** estima distancia y velocidad para reducir las fluctuaciones de la medición.

   | Parámetro | Valor |
   |---|---|
   | Covarianza inicial (distancia y velocidad) | 10.0 |
   | Ruido de proceso de posición | 4.0 |
   | Ruido de proceso de velocidad | 15.0 |
   | Ruido de medición | 25.0 |
   | Intervalo de tiempo de respaldo | 0.1 s |

3. **Máquina de estados finitos (FSM):** evita contar varias veces a la misma persona.

   | Estado | Qué hace |
   |---|---|
   | `ESPERA_PASO` | Evalúa las mediciones; si se cumplen las condiciones durante 3 iteraciones seguidas, publica el evento y pasa a bloqueo |
   | `BLOQUEO_OCUPADO` | No registra nada hasta ver 10 iteraciones seguidas sin ocupación |

   | Condición de paso válido | Valor |
   |---|---|
   | Distancia filtrada | entre 25 y 200 cm |
   | Energía del objetivo en movimiento | ≥ 40 |
   | Iteraciones para confirmar | 3 |
   | Iteraciones para rearmar | 10 |

4. **Sensibilidad:** se configura por compuerta (`setGateSensitivityThreshold`) con valores de 40, 45, 50 y 60 para las primeras cuatro compuertas y 100 para el resto, y límites con `setMaxValues(3,3,1)`.

### Mensaje que publica cada evento

Tópicos: `lab/aforo/entrada` y `lab/aforo/salida` (broker `broker.hivemq.com`, puerto 1883, QoS 0).

```json
{
  "node_id": "ESP32_entrada",
  "seq": 345,
  "timestamp": 1795655829,
  "presence": true,
  "distance": 30,
  "energy": 100,
  "event_type": "entrada"
}
```

| Campo | Significado |
|---|---|
| `node_id` | Identificador del nodo |
| `seq` | Número de secuencia por nodo (sirve para detectar pérdidas) |
| `timestamp` | Hora (epoch, segundos) obtenida por NTP, zona de Perú (UTC-5) |
| `distance` | Distancia filtrada por Kalman (cm) |
| `energy` | Energía de la detección |
| `event_type` | `entrada` o `salida` |

Además, cada 100 ms envían por USB/serial (115200 baudios) una línea de telemetría `DATA,dist_est,energia_est,dist_mov,energia_mov`, que consume el visor de Python.

---

## 2. Node-RED (Edge)

El flujo (`NodeRED_Flujo/flujo_aforo.json`) es el cerebro del sistema. Se suscribe a `lab/aforo/+` y hace lo siguiente:

### Procesamiento de eventos

| Bloque | Qué hace |
|---|---|
| **HiveMQ Ingesta** | Recibe los mensajes MQTT de ambos nodos |
| **Normalizar + event_id + Dedupe** | Valida el tópico y el JSON, genera `event_id = node_id-seq-timestamp` y **rechaza eventos repetidos** (conserva los últimos 500). Cuenta los duplicados rechazados |
| **Engine Aforo + Twin** | Suma o resta el aforo, lleva los totales, detecta ráfagas y anomalías, aplica comandos, arma el gemelo digital y reparte los resultados al tablero, a Atlas y a la API |
| **Agregación 1 min** | Cada minuto resume los eventos de ese minuto (entradas, salidas, aforo final y máximo, bytes) |

### Reglas que aplica el Engine

- **Aforo:** `+1` por entrada, `−1` por salida, sin valores negativos.
- **Salida con aforo 0:** se registra como anomalía (`salida_con_aforo_0`).
- **Ráfagas sospechosas:** si un mismo nodo genera más de 15 eventos en 30 s, los eventos se marcan como `sospechoso`. Un interruptor del tablero permite **descartarlos** del conteo (por defecto solo se marcan, porque un grupo entrando junto también puede parecer una ráfaga).
- **Aforo lleno:** al llegar a la capacidad máxima se emite una alerta local, sin esperar a la nube.

### Persistencia y resiliencia

- **Estado persistente:** el aforo, el historial (hasta 5000 eventos), los totales y el twin se guardan en el **contexto en archivo** de Node-RED, así que sobreviven a un reinicio.
- **Reinicio sin perder datos:** el botón *Resetear aforo* pone el contador en 0 y abre una nueva *sesión*, pero **no borra el historial**.
- **Escritura idempotente:** Atlas recibe cada evento con *upsert* usando `event_id` como `_id`, por lo que reenviar nunca crea duplicados.
- **Store-and-forward:** si Atlas no responde, las escrituras van a un **buffer persistente** y se reenvían cada 10 s. Un **monitor de la nube** detecta caídas reales combinando el estado del nodo de Mongo, los errores capturados y un ping cada 5 s. Al recuperarse, reenvía también los eventos recientes desde el historial local (reconciliación).
- **Interruptor de caída simulada:** permite probar todo esto sin desconectar nada.

### Exportación

| Endpoint | Contenido |
|---|---|
| `/descargar-csv` | Historial guardado en el Edge |
| `/descargar-excel` | Histórico completo leído desde Atlas |

Ambos archivos usan hora de Lima e incluyen `sesion`, `event_id`, `sospechoso`, `contado` y `anomalia`.

### Tablero (dashboard)

Ocupación en sala, porcentaje de capacidad, gráfica temporal, telemetría del último paquete, botones de reinicio y descarga, y el panel del **gemelo digital** (plano SVG con los dos radares, estado de sincronización y métricas del twin). Incluye controles para la capacidad máxima y los tres interruptores de prueba (caída de la nube, solo agregados, descartar ráfagas).

---

## 3. MongoDB Atlas (nube)

Base de datos `AFORO`, con tres colecciones:

| Colección | Contenido |
|---|---|
| `registros` | Un documento por evento (`_id = event_id`) y los reinicios de aforo |
| `twin` | El gemelo digital (`_id = LAB_TELECO`) con su último estado |
| `agregados` | Un documento por minuto con los totales de esa ventana y los bytes de tráfico |

---

## 4. Gemelo digital

Es un documento (`LAB_TELECO`) que mantiene el estado del laboratorio y la **intención** del usuario, y vigila que ambos coincidan. Ejemplo (valores ilustrativos):

```json
{
  "twin_id": "LAB_TELECO",
  "reported_state": { "aforo": 7, "capacidad_max": 35, "total_entradas": 421, "total_salidas": 9 },
  "desired_state":  { "capacidad_max": 35, "reset_id": 0 },
  "sync_status": "IN_SYNC",
  "t_apply_ms": 2,
  "t_conv_ms": 1180
}
```

| Parte | Significado |
|---|---|
| `reported_state` | Lo que se observa: aforo, capacidad, totales, último evento por nodo, buffer de la nube... |
| `desired_state` | Lo que se pide: capacidad máxima y reinicio de aforo |
| `sync_status` | `IN_SYNC` (todo coincide), `PENDING` (hay un comando sin confirmar) o `BUFFERING` (la nube no está disponible y hay datos en espera) |
| `t_apply_ms` | Tiempo en que el Edge aplicó el comando |
| `t_conv_ms` | Tiempo hasta que **Atlas confirmó** el cambio (convergencia) |

El twin **no controla ningún actuador físico**: los comandos (cambiar capacidad, reiniciar aforo) actúan sobre el software del Edge.

---

## 5. Gemelo 3D en Unity

Escena en **Unity 6** que reproduce el laboratorio real y consulta la API de Node-RED cada segundo:

- **Puertas en extremos opuestos:** la de **madera** (izquierda) es la entrada y la de **barrotes** (derecha) es la salida.
- **Radares:** cajas de cartón junto a cada puerta que se encienden cuando llega un evento de su nodo.
- **Personas:** cada entrada hace aparecer a una persona que camina hasta un asiento libre; cada salida hace que una se levante y salga. Si el aforo real no coincide con las figuras (por ejemplo, tras un reinicio), se ajustan solas. Se dibujan hasta 60.
- **Marcador de aforo** y **disco de ocupación** que cambia de color: verde, ámbar desde el 70 % y rojo al llegar al 100 %.
- **Alerta de aforo lleno:** baliza roja parpadeante y cartel "AFORO LLENO / NO INGRESAR" sobre la puerta de entrada.
- **Nube 3D** fuera del laboratorio, que muestra el estado de la sincronización con Atlas:

  | Color | Estado |
  |---|---|
  | Blanco | `IN_SYNC` |
  | Ámbar | `PENDING` |
  | Naranja | `BUFFERING` |
  | Rojo | Nube caída |

  Un paquete verde viaja hacia la nube con cada evento y se detiene a mitad de camino si la nube no responde.
- **Mobiliario real:** mesas con computadoras, escritorios del docente y del encargado, estantes con componentes, banco con osciloscopios, pizarras, pantalla y proyector.
- **Panel de control:** capacidad máxima, reinicio de aforo, 5 vistas de cámara (General, Entrada, Salida, Interior, Cenital) y botón para mostrar u ocultar etiquetas.
- **Textos con TextMeshPro:** se ven nítidos a cualquier distancia.

### Scripts

| Archivo | Función |
|---|---|
| `LabTwin.cs` | Lee `/api/twin`, anima radares, personas, nube y alerta, controla la cámara y envía los comandos |
| `Editor/CrearEscenaLab.cs` | Genera toda la escena con un clic: menú **Lab Twin → Crear escena del laboratorio** |

---

## 6. Visor de telemetría en Python

`Radar_GUI_Python/` contiene una aplicación (PyQt5 + pyqtgraph) que se conecta por puerto serial a los dos ESP32 y muestra en tiempo real la **distancia** y la **energía** de cada radar. Se usó durante la calibración para observar cómo responden los sensores. **Solo visualiza; no cuenta personas.**

---

## Cómo ejecutarlo

### Requisitos

- **Arduino IDE** con soporte para ESP32 y las librerías `PubSubClient` y `ld2410`.
- **Node-RED** con `node-red-dashboard` (3.6.6) y `node-red-node-mongodb` (0.2.5).
- **Python 3** y las dependencias de `Radar_GUI_Python/requirements.txt`.
- **Unity** `6000.6.11f1` (Unity 6).
- Una cuenta de **MongoDB Atlas** (opcional si solo quieres probar el flujo local).

### Pasos

1. **ESP32:** abre cada `.ino`, reemplaza `TU_WIFI` y `TU_CONTRASEÑA` por los datos de tu red y carga el firmware en cada placa. *No subas tus credenciales reales al repositorio.*
2. **Node-RED, contexto persistente:** en `settings.js` activa el contexto en archivo y reinicia Node-RED:
   ```js
   contextStorage: {
       default: { module: "memory" },
       file: { module: "localfilesystem", config: { flushInterval: 2 } }
   },
   ```
   Sin esto el sistema funciona, pero el estado se pierde al reiniciar.
3. **Node-RED, importar el flujo:** importa `NodeRED_Flujo/flujo_aforo.json`. En el nodo de configuración *MongoDB Atlas* escribe tu clúster (`TU_CLUSTER.mongodb.net`), usuario y contraseña, con la base de datos `AFORO`. Despliega.
4. **Visor de Python (opcional):**
   ```bash
   cd Radar_GUI_Python
   pip install -r requirements.txt
   python Radar2.py COM3 COM4
   ```
   Cambia `COM3` y `COM4` por los puertos de tus ESP32 (entrada y salida).
5. **Unity:**
   1. Abre la carpeta `Unity_Gemelo_Digital` con Unity 6000.6.11f1.
   2. **Window → TextMeshPro → Import TMP Essential Resources** (solo la primera vez).
   3. **Edit → Project Settings → Player → Other Settings → Allow downloads over HTTP → Always allowed** (Node-RED usa `http://`).
   4. Abre la escena `Digital_Twins_AFORO`. Si quieres regenerarla: **Lab Twin → Crear escena del laboratorio**.
   5. Pulsa **Play**. La dirección de Node-RED está en el campo *Base Url* del objeto `TwinManager` (`http://127.0.0.1:1880` por defecto).

### Probar sin hardware

Con Node-RED desplegado, abre el [cliente web de HiveMQ](https://www.hivemq.com/demos/websocket-client/), conéctate a `broker.hivemq.com` y publica en `lab/aforo/entrada`:

```json
{"node_id":"ESP32_entrada","seq":9001,"timestamp":1795822500,"presence":true,"distance":60,"energy":100,"event_type":"entrada"}
```

Cambia `seq` en cada mensaje (si repites el mismo, el sistema lo rechaza como duplicado). Para una salida, usa el tópico `lab/aforo/salida` con `node_id` `ESP32_salida` y `event_type` `salida`.

---

## API HTTP

Node-RED expone dos endpoints que usa Unity (y que puedes usar desde cualquier cliente):

**`GET /api/twin`**: estado resumido del gemelo (respuesta de ejemplo con valores ilustrativos).

```bash
curl http://127.0.0.1:1880/api/twin
```

```json
{
  "twin_id": "LAB_TELECO",
  "aforo": 7,
  "capacidad_max": 35,
  "porcentaje": 20,
  "sync_status": "IN_SYNC",
  "sesion": 3,
  "total_entradas": 9,
  "total_salidas": 2,
  "alerta": "",
  "nube_caida": false,
  "buffer_nube": 0,
  "nodo_entrada": { "ultimo_evento_ts": 1795700000000, "seq": 12, "distancia_cm": 60, "energia": 100 },
  "nodo_salida":  { "ultimo_evento_ts": 0, "seq": 0, "distancia_cm": 0, "energia": 0 },
  "ultimo_tipo": "entrada",
  "ultimo_ts": 1795700000000
}
```

**`POST /api/twin/cmd`**: envía un comando al estado deseado.

```bash
# cambiar la capacidad máxima
curl -X POST http://127.0.0.1:1880/api/twin/cmd \
     -H "Content-Type: application/json" \
     -d '{"cmd":"capacidad","value":35}'

# reiniciar el aforo (el historial se conserva)
curl -X POST http://127.0.0.1:1880/api/twin/cmd \
     -H "Content-Type: application/json" \
     -d '{"cmd":"reset"}'
```

---

## Pruebas y métricas

El sistema se evalúa con cinco experimentos, además de pruebas de conteo con cruces reales y conteo manual en paralelo:

| Experimento | Qué se prueba | Métrica |
|---|---|---|
| **A** | Tráfico a la nube enviando todos los eventos frente a solo los agregados por minuto | $R = 1 - \dfrac{B_{agr}/E_{agr}}{B_{crudo}/E_{crudo}}$ |
| **B** | Alerta de aforo lleno decidida en el Edge frente a consultando la nube | Latencia de decisión |
| **C** | Corte de la nube de 2 minutos con eventos durante el corte | % de eventos recuperados |
| **D** | Cambio de capacidad o reinicio desde el tablero y Unity | $T_{conv}$ (tiempo hasta que Atlas confirma) |
| **E** | Publicar 10 veces el mismo mensaje | Duplicados aceptados (meta: 0) |

Para calcular métricas a partir del CSV exportado hay un script (`Pruebas_y_Metricas/calcular_metricas.py`) que obtiene: pérdida de mensajes por nodo (usando `seq`), duplicados, latencia (media, mediana, p95, p99), ráfagas y, con un conteo manual, precisión, recall y F1:

```bash
python calcular_metricas.py historial_aforo_unsa.csv
python calcular_metricas.py historial_aforo_unsa.csv --tp 85 --fp 3 --fn 5
```

> La latencia se calcula como `hora_servidor − timestamp` del ESP32. Como ese `timestamp` tiene resolución de 1 s y los relojes no están sincronizados, es una **cota superior aproximada**, no una medición exacta.

Los requisitos funcionales y no funcionales del sistema, con sus metas y protocolos de prueba, están en `Pruebas_y_Metricas/requisitos_rf_rnf.tex`.

**Resultados:** *(se irán agregando aquí conforme se completen las mediciones).*

---

## Limitaciones conocidas

- **Broker público sin seguridad:** `broker.hivemq.com` no tiene autenticación ni TLS. Cualquiera que conozca los tópicos puede leerlos o publicar mensajes falsos. Es adecuado para pruebas de laboratorio; para un uso real conviene un broker con TLS y credenciales.
- **La API de Node-RED no tiene autenticación:** está pensada para uso local.
- **QoS 0 entre el ESP32 y el broker:** si la red se corta, los eventos que el ESP32 ya no puede enviar se pierden (el buffer protege el tramo Edge → nube, no el tramo ESP32 → Edge).
- **La dirección la decide el nodo, no el sentido del paso:** quien pase frente al radar de salida cuenta como salida, aunque esté entrando.
- **Sin latido:** el sistema muestra "hace X s" del último evento de cada radar, pero no puede afirmar que un nodo está desconectado.
- **El gemelo digital no tiene actuadores:** los comandos modifican el software del Edge, no hardware físico.
- **El Edge es un punto único de falla:** si cae Node-RED mientras los ESP32 publican, esos eventos se pierden. El estado persistente permite recuperarse al reiniciar.
- **Un grupo de personas entrando junto** puede contarse como un solo paso (o como ráfaga), según la separación entre ellas.

---

## Capturas

| Tablero de Node-RED | Visor de Python |
|---|---|
| ![Dashboard](docs/dashboard_nodered.png) | ![Visor](docs/visor_python.png) |

| Flujo de Node-RED | Gemelo 3D con aforo lleno |
|---|---|
| ![Flujo](docs/flujo_nodered.png) | ![Unity lleno](docs/unity_aforo_lleno.png) |

---

## Notas

- Parte del código y de los diagramas se desarrolló con apoyo de herramientas de IA (Claude y Gemini), usadas también como medio de aprendizaje.
- Proyecto en mejora continua.

## Equipo

Proyecto académico del curso **Software de Telecomunicaciones**, Escuela Profesional de Ingeniería en Telecomunicaciones, Universidad Nacional de San Agustín de Arequipa (semestre 2026-B).

- **Mathew Alejandro Polar Lechuga** (autor del repositorio)
- Luis Fernando Díaz Arapa
- Jose Fernando Arenas Salcedo
- Renzo Alonso Turpo Cutiri
