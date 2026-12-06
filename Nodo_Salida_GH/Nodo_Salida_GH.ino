/*
  Nodo SALIDA: ESP32 + LD2410C + Filtro de Kalman + Wi-Fi + MQTT + Serial HUD
*/

#include <WiFi.h>
#include <PubSubClient.h>
#include <ld2410.h>
#include <time.h>

const char* WIFI_SSID     = "TU_WIFI";
const char* WIFI_PASSWORD = "TU_CONTRASEÑA";

const char* MQTT_SERVER   = "broker.hivemq.com";  
const int   MQTT_PORT     = 1883;
const char* TOPIC_EXIT    = "lab/aforo/salida";

const char* NTP_SERVER          = "pool.ntp.org";
const long  GMT_OFFSET_SEC      = -18000;
const int   DAYLIGHT_OFFSET_SEC = 0;

WiFiClient espClient;
PubSubClient mqttClient(espClient);

// ============================================================
// FILTRO DE KALMAN 1D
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

ld2410 radar;
#define RADAR_RX_PIN 16
#define RADAR_TX_PIN 17

const char* NODE_ID = "ESP32_salida";
uint32_t sequenceNumber = 0;
bool presenciaAnterior = false;

unsigned long lastSendTime = 0;

void setupWiFi() {
  WiFi.mode(WIFI_STA);
  WiFi.begin(WIFI_SSID, WIFI_PASSWORD);
  uint8_t retries = 0;
  while (WiFi.status() != WL_CONNECTED && retries < 25) {
    delay(500);
    retries++;
  }
  if (WiFi.status() == WL_CONNECTED) {
    configTime(GMT_OFFSET_SEC, DAYLIGHT_OFFSET_SEC, NTP_SERVER);
  }
}

void reconnectMQTT() {
  if (WiFi.status() != WL_CONNECTED) return;
  if (!mqttClient.connected()) {
    String clientId = "ESP32_Salida_" + String(random(0xffff), HEX);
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

void setup() {
  Serial.begin(115200);
  delay(500);
  setupWiFi();
  mqttClient.setServer(MQTT_SERVER, MQTT_PORT);

  Serial2.begin(256000, SERIAL_8N1, RADAR_RX_PIN, RADAR_TX_PIN);
  if (radar.begin(Serial2)) {
    Serial.println("Sensor LD2410C Salida iniciado.");
  }
}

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

    bool presenciaActual = hayObjetivoFisico && (distFiltrada >= 25.0f && distFiltrada <= 200.0f) && (enerDominante >= 35);

    // 1. Enviar evento MQTT único por flanco de subida
    if (presenciaActual && !presenciaAnterior) {
      sequenceNumber++;
      unsigned long currentTimestamp = getEpochTime();

      char jsonPayload[256];
      snprintf(jsonPayload, sizeof(jsonPayload),
        "{\"node_id\":\"%s\",\"seq\":%u,\"timestamp\":%lu,\"presence\":true,\"distance\":%d,\"energy\":%d,\"event_type\":\"salida\"}",
        NODE_ID, sequenceNumber, currentTimestamp, (int)distFiltrada, enerDominante
      );

      if (mqttClient.connected()) {
        mqttClient.publish(TOPIC_EXIT, jsonPayload);
      }
      delay(300); // Antirrebote
    }
    presenciaAnterior = presenciaActual;

    // 2. Enviar telemetría continua por Serial para el Visor Python (HUD)
    if (ahora - lastSendTime >= 100) {
      lastSendTime = ahora;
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