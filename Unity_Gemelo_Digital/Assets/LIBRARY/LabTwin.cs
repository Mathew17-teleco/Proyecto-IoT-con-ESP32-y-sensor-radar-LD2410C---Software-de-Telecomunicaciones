using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using Random = UnityEngine.Random;

// ---------- Datos que devuelve GET /api/twin (Node-RED) ----------
[Serializable]
public class NodoRadar
{
    public long ultimo_evento_ts;
    public int seq;
    public float distancia_cm;
    public float energia;
}

[Serializable]
public class TwinData
{
    public string twin_id;
    public long server_ts;
    public int aforo;
    public int capacidad_max;
    public int porcentaje;
    public string sync_status;
    public int sesion;
    public int total_entradas;
    public int total_salidas;
    public string alerta;
    public bool nube_caida;
    public int buffer_nube;
    public NodoRadar nodo_entrada;
    public NodoRadar nodo_salida;
    public string ultimo_tipo;
    public long ultimo_ts;
}

[Serializable]
class CmdBody
{
    public string cmd;
    public int value;
}

// Persona simulada (objeto simple, lo mueve LabTwin)
class Persona
{
    public GameObject go;
    public Transform tr;
    public readonly List<Vector3> ruta = new List<Vector3>();
    public float retardo;
    public bool saliendo;
    public bool sentado;
    public int asiento = -1;
    public Vector3 spot;
}

/// <summary>
/// Gemelo digital 3D del laboratorio. Lee el twin de Node-RED (REST) y refleja:
/// aforo (indicador y marcador), radares que se activan, personas que entran por la puerta de madera
/// y salen por la reja, alerta visual de aforo lleno, estado de sincronizacion con la nube y vistas de camara.
/// Tambien envia comandos (desired_state): reset y capacidad maxima.
/// </summary>
public class LabTwin : MonoBehaviour
{
    [Header("Node-RED")]
    public string baseUrl = "http://127.0.0.1:1880";
    public float pollSeconds = 1f;

    [Header("Indicadores")]
    public Renderer indicador;
    public TMP_Text textoAforo;
    public Transform marcadorAforo;
    public Renderer panelAforo;
    public Renderer radarEntrada;
    public Renderer radarSalida;
    public Renderer umbralEntrada;

    [Header("Alerta de aforo lleno")]
    public GameObject alertaLleno;
    public Renderer balizaAlerta;

    [Header("Nube (estado de sincronizacion)")]
    public Transform nubeRoot;
    public Renderer[] nubeRenderers;
    public Renderer cableNube;
    public TMP_Text textoNube;
    public Transform paquete;
    public Vector3 paqueteInicio;
    public Vector3 paqueteFin;

    [Header("Etiquetas y camara")]
    public GameObject grupoEtiquetas;
    public Transform[] mirarCamara;
    public Camera camara;

    [Header("Personas")]
    public int maxPersonas = 60;
    public float velocidadPersona = 1.3f;
    public Vector3 entradaFuera = new Vector3(-3.4f, 0, -4.8f);
    public Vector3 entradaDentro = new Vector3(-3.4f, 0, -3.0f);
    public Vector3 salidaDentro = new Vector3(3.4f, 0, -3.0f);
    public Vector3 salidaFuera = new Vector3(3.4f, 0, -4.8f);
    public float carrilFrontalZ = -2.6f;
    public float carrilMedioZ = -0.35f;
    public float pasilloX = 1.0f;

    [Header("Colores")]
    public Color colorOk = new Color(0.18f, 0.49f, 0.20f);
    public Color colorAlto = new Color(0.98f, 0.66f, 0.15f);
    public Color colorLleno = new Color(0.83f, 0.18f, 0.18f);
    public Color radarReposo = new Color(0.76f, 0.58f, 0.36f);
    public Color radarActivo = new Color(0.2f, 1f, 0.3f);
    public float duracionDestello = 1.5f;

    // ---------- estado interno ----------
    TwinData actual;
    bool conectado;
    long ultimoTsVisto = -1;
    float destelloEntrada, destelloSalida;
    string capTexto = "35";
    string mensajeCmd = "";
    bool etiquetasVisibles = true;

    // camaras
    int vistaActual;
    readonly string[] vistaNombre = { "General", "Entrada", "Salida", "Interior", "Cenital" };
    readonly Vector3[] vistaPos =
    {
        new Vector3(0, 11f, -6.5f), new Vector3(-3.6f, 1.7f, -7.0f), new Vector3(3.6f, 1.7f, -7.0f),
        new Vector3(0, 2.5f, 3.2f), new Vector3(0, 16f, -2.0f)
    };
    readonly Vector3[] vistaMira =
    {
        new Vector3(0, 0, -0.4f), new Vector3(-1.5f, 0.9f, 0f), new Vector3(1.5f, 0.9f, 0f),
        new Vector3(0, 0.7f, -3.0f), new Vector3(0, 0, -0.4f)
    };

    // nube
    Vector3 nubeBase;
    float paqueteT = -1f;

    // personas
    readonly List<Persona> personas = new List<Persona>();
    Transform raizPersonas;
    Material[] matCamisas;
    Material matPiel;
    Vector3[] asientos;
    int[] asientoFila;
    bool[] asientoOcupado;
    long prevEnt = -1, prevSal = -1;
    bool primeraLectura = true;

    void Start()
    {
        if (camara == null) camara = Camera.main;
        if (nubeRoot != null) nubeBase = nubeRoot.localPosition;
        if (paquete != null) paquete.gameObject.SetActive(false);
        ConstruirAsientos();
        PrepararPersonas();
        StartCoroutine(Consultar());
    }

    // ---------- Lectura periodica del twin ----------
    IEnumerator Consultar()
    {
        while (true)
        {
            using (var req = UnityWebRequest.Get(baseUrl + "/api/twin"))
            {
                req.timeout = 3;
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success)
                {
                    try
                    {
                        actual = JsonUtility.FromJson<TwinData>(req.downloadHandler.text);
                        conectado = true;
                        Aplicar(actual);
                    }
                    catch (Exception e)
                    {
                        conectado = false;
                        Debug.LogWarning("JSON invalido del twin: " + e.Message);
                    }
                }
                else
                {
                    conectado = false;
                    Debug.LogWarning("No se pudo leer el twin: " + req.error);
                }
            }
            yield return new WaitForSeconds(pollSeconds);
        }
    }

    void Aplicar(TwinData d)
    {
        if (textoAforo != null) textoAforo.text = d.aforo + " / " + d.capacidad_max;

        if (textoNube != null)
            textoNube.text = "NUBE (Atlas)\n" + d.sync_status + (d.nube_caida ? " - CAIDA" : "") + "\nbuffer: " + d.buffer_nube;

        // Destello del radar y paquete de datos hacia la nube (no en la primera lectura)
        if (ultimoTsVisto == -1)
        {
            ultimoTsVisto = d.ultimo_ts;
        }
        else if (d.ultimo_ts != ultimoTsVisto)
        {
            ultimoTsVisto = d.ultimo_ts;
            if (d.ultimo_tipo == "entrada") destelloEntrada = duracionDestello;
            else if (d.ultimo_tipo == "salida") destelloSalida = duracionDestello;
            paqueteT = 0f;
        }

        SincronizarPersonas(d);
    }

    // =====================================================================
    // Actualizacion visual por cuadro
    // =====================================================================
    void Update()
    {
        float dt = Time.deltaTime;

        // Radares
        if (destelloEntrada > 0) destelloEntrada -= dt;
        if (destelloSalida > 0) destelloSalida -= dt;
        if (radarEntrada != null) radarEntrada.material.color = destelloEntrada > 0 ? radarActivo : radarReposo;
        if (radarSalida != null) radarSalida.material.color = destelloSalida > 0 ? radarActivo : radarReposo;

        // Ocupacion y alerta de aforo lleno
        bool lleno = conectado && actual != null && actual.alerta == "AFORO_LLENO";
        float pulso = Mathf.PingPong(Time.time * 1.5f, 0.4f);
        Color cOcup = (conectado && actual != null) ? ColorOcupacion(actual.porcentaje) : Color.gray;
        if (lleno) cOcup = Color.Lerp(colorLleno, Color.white, pulso);
        if (indicador != null) indicador.material.color = cOcup;
        if (panelAforo != null) panelAforo.material.color = Color.Lerp(cOcup, Color.black, 0.4f);
        if (umbralEntrada != null)
            umbralEntrada.material.color = lleno ? Color.Lerp(colorLleno, Color.white, pulso) : new Color(0.20f, 0.70f, 0.30f);

        if (alertaLleno != null && alertaLleno.activeSelf != lleno) alertaLleno.SetActive(lleno);
        if (lleno && balizaAlerta != null)
            balizaAlerta.material.color = Color.Lerp(new Color(0.35f, 0f, 0f), new Color(1f, 0.1f, 0.1f), Mathf.PingPong(Time.time * 3f, 1f));

        // Nube: color segun sincronizacion, flotando, paquete de datos
        Color cNube = ColorNube();
        if (nubeRenderers != null)
            foreach (var r in nubeRenderers) if (r != null) r.material.color = cNube;
        if (cableNube != null) cableNube.material.color = Color.Lerp(cNube, Color.gray, 0.4f);
        if (nubeRoot != null)
            nubeRoot.localPosition = nubeBase + new Vector3(0, Mathf.Sin(Time.time * 1.2f) * 0.12f, 0);
        ActualizarPaquete(dt, cNube);

        // Etiquetas
        if (grupoEtiquetas != null && grupoEtiquetas.activeSelf != etiquetasVisibles) grupoEtiquetas.SetActive(etiquetasVisibles);
        if (camara != null && mirarCamara != null)
            foreach (var t in mirarCamara)
                if (t != null && t.gameObject.activeInHierarchy) t.rotation = camara.transform.rotation;

        // Camara
        if (camara != null)
        {
            Vector3 pObj = vistaPos[vistaActual];
            Quaternion rObj = Quaternion.LookRotation(vistaMira[vistaActual] - pObj);
            float k = 1f - Mathf.Exp(-4f * dt);
            camara.transform.position = Vector3.Lerp(camara.transform.position, pObj, k);
            camara.transform.rotation = Quaternion.Slerp(camara.transform.rotation, rObj, k);
        }

        ActualizarPersonas(dt);
    }

    Color ColorOcupacion(int pct)
    {
        if (pct >= 100) return colorLleno;
        if (pct >= 70) return colorAlto;
        return colorOk;
    }

    Color ColorNube()
    {
        if (!conectado || actual == null) return new Color(0.6f, 0.6f, 0.6f);
        if (actual.nube_caida) return new Color(0.85f, 0.25f, 0.25f);
        if (actual.sync_status == "PENDING") return new Color(0.98f, 0.75f, 0.20f);
        if (actual.sync_status == "BUFFERING") return new Color(0.95f, 0.50f, 0.10f);
        return new Color(0.92f, 0.97f, 1f);
    }

    void ActualizarPaquete(float dt, Color cNube)
    {
        if (paquete == null) return;
        if (paqueteT < 0f)
        {
            if (paquete.gameObject.activeSelf) paquete.gameObject.SetActive(false);
            return;
        }
        float tope = (actual != null && actual.nube_caida) ? 0.4f : 1f;   // si la nube esta caida, el paquete no llega
        paqueteT += dt / 0.9f;
        if (paqueteT >= tope) { paqueteT = -1f; return; }
        if (!paquete.gameObject.activeSelf) paquete.gameObject.SetActive(true);
        paquete.position = Vector3.Lerp(paqueteInicio, paqueteFin, paqueteT);
        var rr = paquete.GetComponent<Renderer>();
        if (rr != null) rr.material.color = (actual != null && actual.nube_caida) ? new Color(0.9f, 0.2f, 0.2f) : new Color(0.2f, 0.9f, 0.4f);
    }

    // =====================================================================
    // Personas
    // =====================================================================
    void ConstruirAsientos()
    {
        var lista = new List<Vector3>();
        var filas = new List<int>();
        float[] zs = { -1.0f, 0.8f };
        float[] xs = { -3.6f, -2.2f, 2.2f, 3.6f };
        float[] dxs = { -0.35f, 0.35f };
        for (int f = 0; f < zs.Length; f++)
            foreach (float x in xs)
                foreach (float dx in dxs)
                {
                    lista.Add(new Vector3(x + dx, 0, zs[f] - 0.65f));
                    filas.Add(f);
                }
        asientos = lista.ToArray();
        asientoFila = filas.ToArray();
        asientoOcupado = new bool[asientos.Length];
    }

    void PrepararPersonas()
    {
        raizPersonas = new GameObject("Personas").transform;
        raizPersonas.SetParent(transform.parent, false);

        Material plantilla = indicador != null ? indicador.sharedMaterial : null;
        if (plantilla == null)
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            plantilla = tmp.GetComponent<Renderer>().sharedMaterial;
            Destroy(tmp);
        }
        Color[] camisas =
        {
            new Color(0.15f, 0.35f, 0.75f), new Color(0.75f, 0.20f, 0.20f), new Color(0.20f, 0.55f, 0.30f),
            new Color(0.55f, 0.55f, 0.58f), new Color(0.10f, 0.10f, 0.12f), new Color(0.85f, 0.65f, 0.15f),
            new Color(0.45f, 0.20f, 0.55f), new Color(0.90f, 0.90f, 0.92f)
        };
        matCamisas = new Material[camisas.Length];
        for (int i = 0; i < camisas.Length; i++)
        {
            matCamisas[i] = new Material(plantilla);
            matCamisas[i].color = camisas[i];
        }
        matPiel = new Material(plantilla);
        matPiel.color = new Color(0.85f, 0.65f, 0.50f);
    }

    int ContarDentro()
    {
        int n = 0;
        foreach (var p in personas) if (!p.saliendo) n++;
        return n;
    }

    int AsientoLibre()
    {
        var libres = new List<int>();
        for (int i = 0; i < asientoOcupado.Length; i++) if (!asientoOcupado[i]) libres.Add(i);
        if (libres.Count == 0) return -1;
        return libres[Random.Range(0, libres.Count)];
    }

    Persona CrearPersona(Vector3 pos)
    {
        var go = new GameObject("Persona");
        go.transform.SetParent(raizPersonas, false);
        go.transform.position = pos;

        var cuerpo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        cuerpo.transform.SetParent(go.transform, false);
        cuerpo.transform.localPosition = new Vector3(0, 0.65f, 0);
        cuerpo.transform.localScale = new Vector3(0.38f, 0.55f, 0.26f);
        cuerpo.GetComponent<Renderer>().sharedMaterial = matCamisas[Random.Range(0, matCamisas.Length)];
        var c1 = cuerpo.GetComponent<Collider>();
        if (c1 != null) Destroy(c1);

        var cabeza = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        cabeza.transform.SetParent(go.transform, false);
        cabeza.transform.localPosition = new Vector3(0, 1.35f, 0);
        cabeza.transform.localScale = new Vector3(0.24f, 0.24f, 0.24f);
        cabeza.GetComponent<Renderer>().sharedMaterial = matPiel;
        var c2 = cabeza.GetComponent<Collider>();
        if (c2 != null) Destroy(c2);

        var p = new Persona { go = go, tr = go.transform };
        personas.Add(p);
        return p;
    }

    void AsignarDestino(Persona p)
    {
        int a = AsientoLibre();
        if (a >= 0)
        {
            asientoOcupado[a] = true;
            p.asiento = a;
            p.spot = asientos[a];
        }
        else
        {
            p.asiento = -1;
            p.spot = new Vector3(Random.Range(-1.1f, 1.1f), 0, Random.Range(-2.0f, 1.6f));
        }
    }

    void Sentar(Persona p)
    {
        if (p.asiento < 0) return;
        p.sentado = true;
        p.tr.position = new Vector3(p.spot.x, -0.25f, p.spot.z);
        p.tr.rotation = Quaternion.LookRotation(Vector3.forward);
    }

    // Persona que llega caminando por la puerta de madera
    void AgregarCaminando(float retardo)
    {
        var p = CrearPersona(entradaFuera);
        AsignarDestino(p);
        p.retardo = retardo;
        if (retardo > 0) p.go.SetActive(false);

        p.ruta.Add(entradaDentro);
        p.ruta.Add(new Vector3(entradaDentro.x, 0, carrilFrontalZ));
        if (p.asiento >= 0)
        {
            Vector3 s = asientos[p.asiento];
            if (asientoFila[p.asiento] == 0)
            {
                p.ruta.Add(new Vector3(s.x, 0, carrilFrontalZ));
            }
            else
            {
                float xa = s.x < 0 ? -pasilloX : pasilloX;
                p.ruta.Add(new Vector3(xa, 0, carrilFrontalZ));
                p.ruta.Add(new Vector3(xa, 0, carrilMedioZ));
                p.ruta.Add(new Vector3(s.x, 0, carrilMedioZ));
            }
            p.ruta.Add(s);
        }
        else
        {
            p.ruta.Add(new Vector3(p.spot.x, 0, carrilFrontalZ));
            p.ruta.Add(p.spot);
        }
    }

    // Persona que ya estaba dentro (al iniciar o para igualar el aforo real)
    void AgregarInstantanea()
    {
        var p = CrearPersona(Vector3.zero);
        AsignarDestino(p);
        p.tr.position = p.spot;
        if (p.asiento >= 0) Sentar(p);
        else p.tr.rotation = Quaternion.LookRotation(Vector3.forward);
    }

    Persona ElegirParaSalir()
    {
        var llegadas = new List<Persona>();
        var todas = new List<Persona>();
        foreach (var p in personas)
        {
            if (p.saliendo) continue;
            todas.Add(p);
            if (p.ruta.Count == 0 && p.retardo <= 0) llegadas.Add(p);
        }
        var fuente = llegadas.Count > 0 ? llegadas : todas;
        if (fuente.Count == 0) return null;
        return fuente[Random.Range(0, fuente.Count)];
    }

    // La persona sale por la reja de la derecha
    void MandarASalir(Persona p, float retardo)
    {
        if (p == null) return;
        Vector3 pos = p.tr.position;
        if (p.sentado) { p.sentado = false; pos = new Vector3(pos.x, 0, pos.z); p.tr.position = pos; }
        p.go.SetActive(true);
        p.ruta.Clear();

        if (p.asiento >= 0)
        {
            Vector3 s = asientos[p.asiento];
            asientoOcupado[p.asiento] = false;
            if (asientoFila[p.asiento] == 0)
            {
                p.ruta.Add(new Vector3(s.x, 0, carrilFrontalZ));
            }
            else
            {
                float xa = s.x < 0 ? -pasilloX : pasilloX;
                p.ruta.Add(new Vector3(s.x, 0, carrilMedioZ));
                p.ruta.Add(new Vector3(xa, 0, carrilMedioZ));
                p.ruta.Add(new Vector3(xa, 0, carrilFrontalZ));
            }
            p.asiento = -1;
        }
        else
        {
            p.ruta.Add(new Vector3(pos.x, 0, carrilFrontalZ));
        }
        p.ruta.Add(new Vector3(salidaDentro.x, 0, carrilFrontalZ));
        p.ruta.Add(salidaDentro);
        p.ruta.Add(salidaFuera);
        p.saliendo = true;
        p.retardo = retardo;
    }

    void SincronizarPersonas(TwinData d)
    {
        int objetivo = Mathf.Min(d.aforo, maxPersonas);

        if (primeraLectura)
        {
            primeraLectura = false;
            prevEnt = d.total_entradas;
            prevSal = d.total_salidas;
            for (int i = 0; i < objetivo; i++) AgregarInstantanea();
            return;
        }

        long dE = Math.Max(0, d.total_entradas - prevEnt);
        long dS = Math.Max(0, d.total_salidas - prevSal);
        prevEnt = d.total_entradas;
        prevSal = d.total_salidas;

        int visS = (int)Math.Min(dS, 6);
        int visE = (int)Math.Min(dE, 6);
        for (int i = 0; i < visS; i++)
            if (ContarDentro() > 0) MandarASalir(ElegirParaSalir(), i * 0.5f);
        for (int i = 0; i < visE; i++)
            if (ContarDentro() < maxPersonas) AgregarCaminando(i * 0.5f);

        // Igualar con el aforo real (reset, eventos descartados, rafagas, etc.)
        int actualDentro = ContarDentro();
        while (actualDentro < objetivo) { AgregarInstantanea(); actualDentro++; }
        while (actualDentro > objetivo)
        {
            MandarASalir(ElegirParaSalir(), Random.Range(0f, 2.5f));
            actualDentro--;
        }
    }

    void ActualizarPersonas(float dt)
    {
        for (int i = personas.Count - 1; i >= 0; i--)
        {
            var p = personas[i];
            if (p.retardo > 0)
            {
                p.retardo -= dt;
                if (p.retardo > 0) continue;
                p.go.SetActive(true);
            }

            if (p.ruta.Count > 0)
            {
                Vector3 destino = p.ruta[0];
                Vector3 pos = p.tr.position;
                Vector3 dir = destino - pos;
                dir.y = 0;
                float paso = velocidadPersona * dt;
                if (dir.magnitude <= paso)
                {
                    p.tr.position = new Vector3(destino.x, pos.y, destino.z);
                    p.ruta.RemoveAt(0);
                }
                else
                {
                    p.tr.position = pos + dir.normalized * paso;
                    p.tr.rotation = Quaternion.LookRotation(dir.normalized);
                }
            }
            else if (p.saliendo)
            {
                Destroy(p.go);
                personas.RemoveAt(i);
            }
            else if (p.asiento >= 0 && !p.sentado)
            {
                Sentar(p);
            }
        }
    }

    // =====================================================================
    // Comandos (desired_state)
    // =====================================================================
    IEnumerator EnviarComando(string cmd, int valor)
    {
        string cuerpo = JsonUtility.ToJson(new CmdBody { cmd = cmd, value = valor });
        using (var req = new UnityWebRequest(baseUrl + "/api/twin/cmd", "POST"))
        {
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(cuerpo));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = 3;
            yield return req.SendWebRequest();
            mensajeCmd = req.result == UnityWebRequest.Result.Success ? "Comando enviado: " + cmd : "Error: " + req.error;
        }
    }

    // ---------- Panel en pantalla ----------
    void OnGUI()
    {
        GUILayout.BeginArea(new Rect(12, 12, 340, 420), GUI.skin.box);
        GUILayout.Label("GEMELO DIGITAL - LAB_TELECO");
        GUILayout.Label("Node-RED: " + (conectado ? "conectado" : "SIN CONEXION"));

        if (actual != null)
        {
            GUILayout.Label("Aforo: " + actual.aforo + " / " + actual.capacidad_max + "  (" + actual.porcentaje + " %)" + (actual.alerta == "AFORO_LLENO" ? "  AFORO LLENO" : ""));
            GUILayout.Label("Sincronizacion: " + actual.sync_status + (actual.nube_caida ? "  (nube caida)" : ""));
            GUILayout.Label("Entradas: " + actual.total_entradas + "   Salidas: " + actual.total_salidas + "   Sesion: " + actual.sesion);
            GUILayout.Label("Radar entrada: " + Hace(actual.nodo_entrada.ultimo_evento_ts, actual.server_ts));
            GUILayout.Label("Radar salida:  " + Hace(actual.nodo_salida.ultimo_evento_ts, actual.server_ts));
            GUILayout.Label("Personas en pantalla: " + ContarDentro());
        }

        GUILayout.Space(4);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Capacidad:", GUILayout.Width(80));
        capTexto = GUILayout.TextField(capTexto, 4, GUILayout.Width(50));
        if (GUILayout.Button("Aplicar") && int.TryParse(capTexto, out int cap))
            StartCoroutine(EnviarComando("capacidad", cap));
        GUILayout.EndHorizontal();

        if (GUILayout.Button("Resetear aforo (historial se conserva)"))
            StartCoroutine(EnviarComando("reset", 0));

        GUILayout.Space(4);
        GUILayout.Label("Vista de camara:");
        GUILayout.BeginHorizontal();
        for (int i = 0; i < vistaNombre.Length; i++)
            if (GUILayout.Toggle(vistaActual == i, vistaNombre[i], "Button")) vistaActual = i;
        GUILayout.EndHorizontal();
        etiquetasVisibles = GUILayout.Toggle(etiquetasVisibles, "Mostrar etiquetas");

        GUILayout.Label(mensajeCmd);
        GUILayout.EndArea();
    }

    static string Hace(long ts, long ahora)
    {
        if (ts <= 0) return "sin eventos";
        long s = Math.Max(0, (ahora - ts) / 1000);
        if (s < 60) return "hace " + s + " s";
        if (s < 3600) return "hace " + (s / 60) + " min";
        return "hace " + (s / 3600) + " h";
    }
}
