/*
  Nodo ENTRADA: ESP32 + LD2410C + Wi-Fi + MQTT (HiveMQ)
*/

#include <WiFi.h>
#include <PubSubClient.h>
#include <ld2410.h>
#include <time.h>

// ============================================================
// 1. CONFIGURACIÓN DE RED Y MQTT
// ============================================================
const char* WIFI_SSID     = "TU_WIFI";
const char* WIFI_PASSWORD = "TU_CONTRASEÑA";

const char* MQTT_SERVER   = "broker.hivemq.com";
const int   MQTT_PORT     = 1883;
const char* TOPIC_ENTRY   = "lab/aforo/entrada";

const char* NTP_SERVER          = "pool.ntp.org";
const long  GMT_OFFSET_SEC      = -18000; // UTC-5 Perú
const int   DAYLIGHT_OFFSET_SEC = 0;

WiFiClient espClient;
PubSubClient mqttClient(espClient);

// ============================================================
// 2. FILTRO DE KALMAN 1D
// ============================================================
class KalmanTargetTracker {
  private:
    float d = 0.0f;
    float v = 0.0f;
    float p11 = 10.0f, p12 = 0.0f;
    float p21 = 0.0f,  p22 = 10.0f;
    float q_pos = 4.0f;
    float q_vel = 15.0f;
    float r_meas = 25.0f;

  public:
    void init(float initial_dist) {
      d = initial_dist;
      v = 0.0f;
      p11 = 10.0f; p12 = 0.0f;
      p21 = 0.0f;  p22 = 10.0f;
    }

    void update(float z_meas, float dt) {
      d = d + v * dt;
      p11 = p11 + dt * (p21 + p12 + dt * p22) + q_pos;
      p12 = p12 + dt * p22;
      p21 = p21 + dt * p22;
      p22 = p22 + q_vel;

      float S = p11 + r_meas;
      float k1 = p11 / S;
      float k2 = p21 / S;

      float y = z_meas - d;
      d = d + k1 * y;
      v = v + k2 * y;

      p21 = p21 - k2 * p11;
      p22 = p22 - k2 * p12;
      p11 = p11 * (1.0f - k1);
      p12 = p12 * (1.0f - k1);
    }

    float getDistance() const { return d; }
    float getVelocity() const { return v; }
};

KalmanTargetTracker kf;
bool kalmanInitialized = false;
unsigned long lastKalmanTime = 0;

// ============================================================
// 3. PARÁMETROS DEL SENSOR LD2410C Y CONTROL DE ESTADOS
// ============================================================
ld2410 radar;

#define RADAR_RX_PIN 16
#define RADAR_TX_PIN 17

const uint8_t MAX_MOVING_GATE     = 3; // Cobertura hasta Gate 3 (~2.25 m)
const uint8_t MAX_STATIONARY_GATE = 3; 
const uint16_t NO_ONE_DURATION_S  = 1;

// Gate 0 ajustada a 40% para captar a corta distancia (30-40 cm)
const uint8_t movSense[9]  = {40, 45, 50, 60, 100, 100, 100, 100, 100};
const uint8_t statSense[9] = {40, 45, 50, 60, 100, 100, 100, 100, 100};

const char* NODE_ID = "ESP32_entrada";
uint32_t sequenceNumber = 0;

enum EstadoAforo {
  ESPERA_PASO,
  BLOQUEO_OCUPADO
};

EstadoAforo estadoSistema = ESPERA_PASO;
uint8_t tramasValidas = 0;
uint8_t tramasVacias   = 0;

const uint8_t TRAMAS_PARA_CONTAR = 3;   // ~300 ms de persistencia
const uint8_t TRAMAS_PARA_REARME = 10;  // ~1.0 s de zona libre para rearmar

unsigned long lastSendTime = 0;
const unsigned long SEND_INTERVAL_MS = 100;

// ============================================================
// 4. FUNCIONES DE RED Y MQTT
// ============================================================
void setupWiFi() {
  Serial.print("\n[Wi-Fi Entrada] Conectando a: ");
  Serial.println(WIFI_SSID);
  WiFi.mode(WIFI_STA);
  WiFi.begin(WIFI_SSID, WIFI_PASSWORD);

  uint8_t retries = 0;
  while (WiFi.status() != WL_CONNECTED && retries < 25) {
    delay(500);
    Serial.print(".");
    retries++;
  }

  if (WiFi.status() == WL_CONNECTED) {
    Serial.println("\n[Wi-Fi Entrada] Conectado exitosamente.");
    configTime(GMT_OFFSET_SEC, DAYLIGHT_OFFSET_SEC, NTP_SERVER);
  }
}

void reconnectMQTT() {
  if (WiFi.status() != WL_CONNECTED) return;
  if (!mqttClient.connected()) {
    String clientId = "ESP32_Entrada_" + String(random(0xffff), HEX);
    mqttClient.connect(clientId.c_str());
  }
}

unsigned long getEpochTime() {
  time_t now;
  struct tm timeinfo;
  if (!getLocalTime(&timeinfo)) {
    return (unsigned long)time(nullptr);
  }
  time(&now);
  return now;
}

void publishFormalEntryEvent(int distance, int energy) {
  sequenceNumber++;
  unsigned long currentTimestamp = getEpochTime();

  char jsonPayload[256];
  snprintf(jsonPayload, sizeof(jsonPayload),
    "{\"node_id\":\"%s\",\"seq\":%u,\"timestamp\":%lu,\"presence\":true,\"distance\":%d,\"energy\":%d,\"event_type\":\"entrada\"}",
    NODE_ID, sequenceNumber, currentTimestamp, distance, energy
  );

  if (mqttClient.connected()) {
    mqttClient.publish(TOPIC_ENTRY, jsonPayload);
    Serial.print("[MQTT PUB ENTRADA] ");
    Serial.println(jsonPayload);
  }
}

void configureRadar() {
  radar.setMaxValues(MAX_MOVING_GATE, MAX_STATIONARY_GATE, NO_ONE_DURATION_S);
  delay(150);

  for (uint8_t gate = 0; gate <= 8; gate++) {
    radar.setGateSensitivityThreshold(gate, movSense[gate], statSense[gate]);
    delay(50);
  }
  delay(150);
  radar.requestRestart();
  delay(1000);
}

// ============================================================
// 5. SETUP
// ============================================================
void setup() {
  Serial.begin(115200);
  delay(500);

  setupWiFi();
  mqttClient.setServer(MQTT_SERVER, MQTT_PORT);

  Serial2.begin(256000, SERIAL_8N1, RADAR_RX_PIN, RADAR_TX_PIN);
  if (radar.begin(Serial2)) {
    Serial.println("Sensor LD2410C (Nodo Entrada) detectado.");
    configureRadar();
  }
}

// ============================================================
// 6. LOOP PRINCIPAL
// ============================================================
void loop() {
  if (WiFi.status() == WL_CONNECTED) {
    if (!mqttClient.connected()) {
      static unsigned long lastMqttRetry = 0;
      if (millis() - lastMqttRetry > 5000) {
        lastMqttRetry = millis();
        reconnectMQTT();
      }
    } else {
      mqttClient.loop();
    }
  }

  radar.read();

  if (radar.isConnected()) {
    unsigned long ahora = millis();
    
    bool movDetected  = radar.movingTargetDetected();
    int mDist         = movDetected ? radar.movingTargetDistance() : 0;
    int mEner         = movDetected ? radar.movingTargetEnergy() : 0;

    bool statDetected = radar.stationaryTargetDetected();
    int sDist         = statDetected ? radar.stationaryTargetDistance() : 0;
    int sEner         = statDetected ? radar.stationaryTargetEnergy() : 0;

    float distMedida = 0.0f;
    int enerDominante = 0;
    bool hayObjetivoFisico = false;

    if (movDetected && mDist > 0) {
      distMedida = (float)mDist;
      enerDominante = mEner;
      hayObjetivoFisico = true;
    } else if (statDetected && sDist > 0) {
      distMedida = (float)sDist;
      enerDominante = sEner;
      hayObjetivoFisico = true;
    }

    float dt = (ahora - lastKalmanTime) / 1000.0f;
    if (dt <= 0.0f || dt > 0.5f) dt = 0.1f;
    lastKalmanTime = ahora;

    float distFiltrada = 0.0f;

    if (hayObjetivoFisico) {
      if (!kalmanInitialized) {
        kf.init(distMedida);
        kalmanInitialized = true;
      } else {
        kf.update(distMedida, dt);
      }
      distFiltrada = kf.getDistance();
    } else {
      kalmanInitialized = false;
      distFiltrada = 0.0f;
    }

    // UMBRAL AJUSTADO PARA CORTO ALCANCE (25 cm a 200 cm)
    bool pasoValido = movDetected && (distFiltrada >= 25.0f && distFiltrada <= 200.0f) && (mEner >= 40);
    bool campoOcupado = (movDetected && mDist >= 25) || (statDetected && sDist >= 25);

    switch (estadoSistema) {
      case ESPERA_PASO:
        if (pasoValido) {
          tramasValidas++;
          if (tramasValidas >= TRAMAS_PARA_CONTAR) {
            estadoSistema = BLOQUEO_OCUPADO;
            tramasValidas = 0;
            tramasVacias = 0;

            Serial.println("EVENT:ENTRY");
            publishFormalEntryEvent((int)distFiltrada, enerDominante);
          }
        } else {
          tramasValidas = 0;
        }
        break;

      case BLOQUEO_OCUPADO:
        if (!campoOcupado) {
          tramasVacias++;
          if (tramasVacias >= TRAMAS_PARA_REARME) {
            estadoSistema = ESPERA_PASO;
            tramasVacias = 0;
            Serial.println("EVENT:CLEARED");
          }
        } else {
          tramasVacias = 0;
        }
        break;
    }

    if (ahora - lastSendTime >= SEND_INTERVAL_MS) {
      lastSendTime = ahora;
            // Imprimir telemetría para el HUD en Python (Radar2.py)
      Serial.print("DATA,");
      Serial.print(radar.stationaryTargetDistance());
      Serial.print(",");
      Serial.print(radar.stationaryTargetEnergy());
      Serial.print(",");
      Serial.print(radar.movingTargetDistance());
      Serial.print(",");
      Serial.println(radar.movingTargetEnergy());
    }
  }
}