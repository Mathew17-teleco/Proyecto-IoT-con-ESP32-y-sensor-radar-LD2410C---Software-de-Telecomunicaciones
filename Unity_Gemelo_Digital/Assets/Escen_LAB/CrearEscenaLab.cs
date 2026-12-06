#if UNITY_EDITOR
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Construye con un clic el gemelo 3D del laboratorio de telecomunicaciones (UNSA):
/// dos puertas en extremos opuestos (izquierda de madera = ENTRADA, derecha con barrotes = SALIDA), casilleros y papelera junto a la puerta izquierda,
/// mesas con computadoras, escritorios del docente y del encargado, estantes con componentes,
/// banco con osciloscopios, pizarras, pantalla y proyector. Deja conectado el TwinManager (LabTwin).
/// Menu: Lab Twin > Crear escena del laboratorio.
/// </summary>
public static class CrearEscenaLab
{
    const string Carpeta = "Assets/LabTwin";
    const string CarpetaMat = "Assets/LabTwin/Materials";

    static Material baseMat;
    static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();

    static readonly Dictionary<string, Color> Paleta = new Dictionary<string, Color>
    {
        { "piso",        new Color(0.86f, 0.85f, 0.80f) },
        { "corredor",    new Color(0.60f, 0.61f, 0.60f) },
        { "pared",       new Color(0.93f, 0.91f, 0.82f) },
        { "ladrillo",    new Color(0.36f, 0.17f, 0.13f) },
        { "puerta",      new Color(0.62f, 0.29f, 0.10f) },
        { "dorado",      new Color(0.85f, 0.68f, 0.15f) },
        { "mesa",        new Color(0.95f, 0.95f, 0.95f) },
        { "metal",       new Color(0.55f, 0.57f, 0.60f) },
        { "reja",        new Color(0.18f, 0.20f, 0.23f) },
        { "silla",       new Color(0.45f, 0.12f, 0.18f) },
        { "silla_neg",   new Color(0.12f, 0.12f, 0.14f) },
        { "negro",       new Color(0.08f, 0.08f, 0.09f) },
        { "pantalla",    new Color(0.10f, 0.20f, 0.32f) },
        { "tecl",        new Color(0.18f, 0.18f, 0.20f) },
        { "madera",      new Color(0.55f, 0.30f, 0.14f) },
        { "estante",     new Color(0.93f, 0.93f, 0.95f) },
        { "rojo",        new Color(0.80f, 0.15f, 0.15f) },
        { "azul",        new Color(0.15f, 0.35f, 0.80f) },
        { "verde",       new Color(0.15f, 0.65f, 0.30f) },
        { "amarillo",    new Color(0.95f, 0.80f, 0.10f) },
        { "carton",      new Color(0.76f, 0.58f, 0.36f) },
        { "locker",      new Color(0.45f, 0.48f, 0.52f) },
        { "locker_linea",new Color(0.20f, 0.22f, 0.25f) },
        { "papelera",    new Color(0.10f, 0.35f, 0.80f) },
        { "pizarra",     new Color(0.97f, 0.97f, 0.97f) },
        { "marco",       new Color(0.60f, 0.60f, 0.62f) },
        { "proyector",   new Color(0.88f, 0.88f, 0.90f) },
        { "cortina",     new Color(0.95f, 0.92f, 0.80f) },
        { "vidrio",      new Color(0.70f, 0.80f, 0.88f) },
        { "osc",         new Color(0.10f, 0.10f, 0.12f) },
        { "pant_osc",    new Color(0.20f, 0.90f, 0.40f) },
        { "extintor",    new Color(0.80f, 0.10f, 0.10f) },
        { "indicador",   new Color(0.18f, 0.49f, 0.20f) },
        { "umbral_v",    new Color(0.20f, 0.70f, 0.30f) },
        { "umbral_r",    new Color(0.80f, 0.20f, 0.20f) },
        { "cartel_azul", new Color(0.10f, 0.30f, 0.70f) },
        { "cartel_fondo",new Color(0.12f, 0.16f, 0.20f) },
        { "alerta",      new Color(1.00f, 0.10f, 0.10f) },
        { "alerta_fondo",new Color(0.65f, 0.05f, 0.05f) },
        { "nube",        new Color(0.92f, 0.97f, 1.00f) },
        { "cable",       new Color(0.50f, 0.55f, 0.60f) },
        { "paquete",     new Color(0.20f, 0.90f, 0.40f) },
    };

    static readonly string[] CajasComp = { "rojo", "azul", "verde", "amarillo", "carton" };
    static readonly List<Transform> billboards = new List<Transform>();

    [MenuItem("Lab Twin/Crear escena del laboratorio")]
    public static void Crear()
    {
        if (TMP_Settings.instance == null)
        {
            EditorUtility.DisplayDialog("TextMeshPro",
                "Falta importar los recursos de TextMeshPro.\n\nVe a: Window > TextMeshPro > Import TMP Essential Resources, " +
                "pulsa Import y vuelve a ejecutar Lab Twin > Crear escena del laboratorio.", "OK");
            return;
        }
        var previo = GameObject.Find("LabTwin_Escena");
        if (previo != null) Object.DestroyImmediate(previo);

        AsegurarCarpetas();
        cache.Clear();
        billboards.Clear();
        Random.InitState(7);

        // Material base del pipeline actual (Built-in o URP) para que no salga rosado
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        baseMat = tmp.GetComponent<Renderer>().sharedMaterial;
        Object.DestroyImmediate(tmp);

        var root = new GameObject("LabTwin_Escena");
        Undo.RegisterCreatedObjectUndo(root, "Crear escena del laboratorio");
        Transform r = root.transform;

        Transform gSala = Grupo(r, "Sala");
        Transform gPuertas = Grupo(r, "Puertas");
        Transform gCorredor = Grupo(r, "Corredor");
        Transform gMesas = Grupo(r, "Mesas_Computadoras");
        Transform gDocente = Grupo(r, "Docente_y_Encargado");
        Transform gMuebles = Grupo(r, "Muebles_Componentes");
        Transform gBanco = Grupo(r, "Banco_Osciloscopios");
        Transform gAula = Grupo(r, "Pizarras_Proyector");
        Transform gTwin = Grupo(r, "Gemelo");
        Transform gEtq = Grupo(r, "Etiquetas");   // se puede ocultar con el boton "Mostrar etiquetas"

        const float AH = 2.4f;   // altura de paredes

        // ---------- Sala 10 x 7 m ----------
        Caja("Piso", gSala, Vector3.zero, new Vector3(1.0f, 1f, 0.7f), "piso", PrimitiveType.Plane);
        Caja("Pared_Fondo", gSala, new Vector3(0, AH / 2f, 3.6f), new Vector3(10.4f, AH, 0.2f), "pared");
        Caja("Pared_Oeste", gSala, new Vector3(-5.1f, AH / 2f, 0), new Vector3(0.2f, AH, 7f), "pared");
        Caja("Pared_Este", gSala, new Vector3(5.1f, AH / 2f, 0), new Vector3(0.2f, AH, 7f), "pared");
        // Pared frontal baja (para ver el interior) con las puertas en los extremos (x = -3.6 y x = +3.6)
        Caja("Frente_Izq", gSala, new Vector3(-4.65f, 0.5f, -3.6f), new Vector3(1.1f, 1.0f, 0.2f), "ladrillo");
        Caja("Frente_Centro", gSala, new Vector3(0, 0.5f, -3.6f), new Vector3(6.2f, 1.0f, 0.2f), "ladrillo");
        Caja("Frente_Der", gSala, new Vector3(4.65f, 0.5f, -3.6f), new Vector3(1.1f, 1.0f, 0.2f), "ladrillo");

        // ---------- Puertas: izquierda (madera) = ENTRADA, derecha (barrotes de metal) = SALIDA ----------
        Puerta(gPuertas, "Puerta_Entrada_Madera", -4.1f, 1f, -70f);
        PuertaReja(gPuertas, "Puerta_Salida_Reja", 4.1f, -1f, 70f);
        var umbralE = Caja("Umbral_Entrada", gPuertas, new Vector3(-3.6f, 0.012f, -3.6f), new Vector3(1.0f, 0.02f, 0.5f), "umbral_v");
        Caja("Umbral_Salida", gPuertas, new Vector3(3.6f, 0.012f, -3.6f), new Vector3(1.0f, 0.02f, 0.5f), "umbral_r");
        TextoPlano("Letrero_Entrada", gEtq, new Vector3(-3.6f, 0.02f, -4.7f), "ENTRADA\n(nodo 1)", 0.05f, 80, new Color(0.10f, 0.50f, 0.20f));
        TextoPlano("Letrero_Salida", gEtq, new Vector3(3.6f, 0.02f, -4.7f), "SALIDA\n(nodo 2)", 0.05f, 80, new Color(0.70f, 0.15f, 0.15f));

        // ---------- Corredor exterior ----------
        Caja("Piso_Corredor", gCorredor, new Vector3(0, 0, -4.75f), new Vector3(1.0f, 1f, 0.25f), "corredor", PrimitiveType.Plane);
        Caja("Escalon_Amarillo", gCorredor, new Vector3(0, 0.01f, -5.8f), new Vector3(10f, 0.02f, 0.3f), "amarillo");
        Caja("Cartel_Aforo", gCorredor, new Vector3(-4.65f, 0.7f, -3.72f), new Vector3(0.4f, 0.28f, 0.03f), "cartel_azul");
        Texto("Texto_Cartel_Aforo", gCorredor, new Vector3(-4.65f, 0.7f, -3.76f), "AFORO MAX.", 0.022f, 80, Color.white);
        // Casilleros 5 x 5 (a la derecha de la puerta de madera, por fuera)
        Caja("Casilleros", gCorredor, new Vector3(-1.4f, 0.9f, -3.95f), new Vector3(1.8f, 1.8f, 0.45f), "locker");
        for (int i = 1; i < 5; i++)
        {
            Caja("Linea_H", gCorredor, new Vector3(-1.4f, i * 0.36f, -4.18f), new Vector3(1.8f, 0.02f, 0.01f), "locker_linea");
            Caja("Linea_V", gCorredor, new Vector3(-2.3f + i * 0.36f, 0.9f, -4.18f), new Vector3(0.02f, 1.8f, 0.01f), "locker_linea");
        }
        // Papelera azul con bolsa negra
        Caja("Papelera", gCorredor, new Vector3(-2.7f, 0.4f, -4.0f), new Vector3(0.45f, 0.4f, 0.45f), "papelera", PrimitiveType.Cylinder);
        Caja("Papelera_Bolsa", gCorredor, new Vector3(-2.7f, 0.55f, -4.0f), new Vector3(0.47f, 0.12f, 0.47f), "negro", PrimitiveType.Cylinder);

        // ---------- Mesas con computadoras (2 filas x 4 mesas) ----------
        float[] xMesas = { -3.6f, -2.2f, 2.2f, 3.6f };
        float[] zFilas = { -1.0f, 0.8f };
        int n = 1;
        foreach (float z in zFilas)
            foreach (float x in xMesas)
                Mesa(gMesas, "Mesa_" + (n++), x, z);

        // ---------- Docente y encargado ----------
        Escritorio(gDocente, "Escritorio_Docente", -3.0f, 2.55f);
        Silla(gDocente, "Silla_Docente", new Vector3(-3.0f, 0, 3.2f), 180f, "silla_neg");
        TextoPlano("Etiqueta_Docente", gEtq, new Vector3(-3.0f, 0.02f, 1.7f), "DOCENTE", 0.04f, 80, new Color(0.25f, 0.30f, 0.33f));
        Escritorio(gDocente, "Escritorio_Encargado", 3.0f, 2.55f);
        Silla(gDocente, "Silla_Encargado", new Vector3(3.0f, 0, 3.2f), 180f, "silla_neg");
        TextoPlano("Etiqueta_Encargado", gEtq, new Vector3(3.0f, 0.02f, 1.7f), "ENCARGADO", 0.04f, 80, new Color(0.25f, 0.30f, 0.33f));

        // ---------- Muebles con componentes (pared oeste y este) ----------
        Estante(gMuebles, "Vitrina_Oeste", new Vector3(-4.8f, 0, -2.8f), 0f, 1.0f, 1.9f, "madera");
        Gabinete(gMuebles, "Gabinete_Cajones", new Vector3(-4.75f, 0, -1.5f), 0f, 1.2f, 1.2f);
        Estante(gMuebles, "Estante_Componentes_Oeste", new Vector3(-4.8f, 0, 1.6f), 0f, 2.0f, 1.9f, "estante");
        Estante(gMuebles, "Estante_Componentes_Este", new Vector3(4.8f, 0, 2.1f), 180f, 1.6f, 1.9f, "estante");
        Transform tmpG;
        Cartel(gEtq, "Etiqueta_Componentes", new Vector3(-4.3f, 2.15f, 1.6f), "COMPONENTES", 0.025f, 80, "cartel_fondo", out tmpG);
        Caja("Extintor", gMuebles, new Vector3(-4.7f, 0.3f, 3.2f), new Vector3(0.16f, 0.3f, 0.16f), "extintor", PrimitiveType.Cylinder);

        // ---------- Banco con osciloscopios (pared este) ----------
        Caja("Banco_Tablero", gBanco, new Vector3(4.72f, 0.8f, -1.0f), new Vector3(0.55f, 0.05f, 3.2f), "madera");
        foreach (float sz in new[] { -2.5f, 0.5f })
            foreach (float sx in new[] { 4.5f, 4.94f })
                Caja("Banco_Pata", gBanco, new Vector3(sx, 0.4f, sz), new Vector3(0.05f, 0.8f, 0.05f), "metal");
        float[] zOsc = { -2.1f, -1.4f, -0.7f, 0.0f };
        foreach (float zo in zOsc) Osciloscopio(gBanco, new Vector3(4.72f, 0.95f, zo));
        Caja("Fuente_Poder", gBanco, new Vector3(4.72f, 0.88f, 0.55f), new Vector3(0.3f, 0.1f, 0.25f), "rojo");
        Caja("Multimetro", gBanco, new Vector3(4.65f, 0.85f, -2.45f), new Vector3(0.12f, 0.04f, 0.2f), "amarillo");
        Cartel(gEtq, "Etiqueta_Osciloscopios", new Vector3(4.3f, 1.55f, -1.0f), "OSCILOSCOPIOS", 0.025f, 80, "cartel_fondo", out tmpG);

        // ---------- Pizarras, pantalla, cortinas y proyector ----------
        Caja("Pizarra_Izq_Marco", gAula, new Vector3(-3.3f, 1.55f, 3.47f), new Vector3(2.1f, 1.1f, 0.03f), "marco");
        Caja("Pizarra_Izq", gAula, new Vector3(-3.3f, 1.55f, 3.455f), new Vector3(2.0f, 1.0f, 0.03f), "pizarra");
        Caja("Pizarra_Der_Marco", gAula, new Vector3(3.3f, 1.55f, 3.47f), new Vector3(2.1f, 1.1f, 0.03f), "marco");
        Caja("Pizarra_Der", gAula, new Vector3(3.3f, 1.55f, 3.455f), new Vector3(2.0f, 1.0f, 0.03f), "pizarra");
        Caja("Pantalla_Proyeccion", gAula, new Vector3(0, 1.6f, 3.46f), new Vector3(2.4f, 1.5f, 0.03f), "pizarra");
        Caja("Pantalla_Estuche", gAula, new Vector3(0, 2.36f, 3.42f), new Vector3(2.5f, 0.08f, 0.1f), "negro");
        foreach (float cz in new[] { -2.2f, 0.0f, 2.2f })
        {
            Caja("Ventana_Este", gAula, new Vector3(4.99f, 1.35f, cz), new Vector3(0.02f, 1.0f, 1.5f), "vidrio");
            Caja("Cortina_Este", gAula, new Vector3(4.96f, 1.4f, cz), new Vector3(0.04f, 1.4f, 1.1f), "cortina");
        }
        foreach (float cx in new[] { -4.2f, 4.2f })
            Caja("Cortina_Fondo", gAula, new Vector3(cx, 1.4f, 3.45f), new Vector3(1.2f, 1.4f, 0.04f), "cortina");
        Caja("Viga_Techo", gAula, new Vector3(0, 2.62f, 1.4f), new Vector3(0.25f, 0.2f, 2.2f), "metal");
        Caja("Soporte_Proyector", gAula, new Vector3(0, 2.38f, 1.4f), new Vector3(0.04f, 0.4f, 0.04f), "metal");
        Caja("Proyector", gAula, new Vector3(0, 2.1f, 1.4f), new Vector3(0.5f, 0.16f, 0.4f), "proyector");
        Caja("Proyector_Lente", gAula, new Vector3(0, 2.1f, 1.63f), new Vector3(0.12f, 0.03f, 0.12f), "negro", PrimitiveType.Cylinder, new Vector3(90, 0, 0));
        TextoPlano("Etiqueta_Proyector", gEtq, new Vector3(0, 0.02f, 1.5f), "PROYECTOR", 0.04f, 80, new Color(0.25f, 0.30f, 0.33f));

        // ---------- Radares (cajas de carton junto a cada puerta) ----------
        var radarEntrada = Radar(gTwin, "Radar_Entrada", new Vector3(-4.3f, 0, -3.1f), "E");
        var radarSalida = Radar(gTwin, "Radar_Salida", new Vector3(4.3f, 0, -3.1f), "S");
        Cartel(gEtq, "Etiqueta_Radar_Entrada", new Vector3(-4.3f, 1.75f, -3.1f), "RADAR\nENTRADA", 0.025f, 80, "cartel_fondo", out tmpG);
        Cartel(gEtq, "Etiqueta_Radar_Salida", new Vector3(4.3f, 1.75f, -3.1f), "RADAR\nSALIDA", 0.025f, 80, "cartel_fondo", out tmpG);

        // ---------- Indicador y marcador de ocupacion en el pasillo central ----------
        var indicador = Caja("Indicador_Ocupacion", gTwin, new Vector3(0, 0.04f, -0.1f), new Vector3(1.5f, 0.03f, 1.5f), "indicador", PrimitiveType.Cylinder);
        Transform gMarc;
        var textoAforo = Cartel(gTwin, "Marcador_Aforo", new Vector3(0, 1.7f, -0.1f), "0 / 0", 0.08f, 100, "cartel_fondo", out gMarc, "000 / 000");
        var panelAforo = gMarc.Find("Panel").GetComponent<Renderer>();

        // ---------- Alerta de aforo lleno (sobre la puerta de entrada; solo se ve cuando esta lleno) ----------
        Transform gAlerta = Grupo(r, "Alerta_Aforo_Lleno");
        var baliza = Caja("Baliza", gAlerta, new Vector3(-3.6f, 1.9f, -4.0f), new Vector3(0.4f, 0.4f, 0.4f), "alerta", PrimitiveType.Sphere);
        Transform gCartelAlerta;
        var textoAlerta = Cartel(gAlerta, "Cartel_Alerta", new Vector3(-3.6f, 2.6f, -4.0f), "AFORO LLENO\nNO INGRESAR", 0.04f, 80, "alerta_fondo", out gCartelAlerta);
        textoAlerta.color = Color.white;
        gAlerta.gameObject.SetActive(false);

        // ---------- Nube 3D (estado de sincronizacion con Atlas), fuera de la pared este ----------
        Transform gNube = Grupo(r, "Nube_Atlas");
        Transform nubeRoot = Grupo(gNube, "Nube");
        nubeRoot.localPosition = new Vector3(7.2f, 2.8f, 1.0f);
        Vector3[] posN = { new Vector3(0, 0, 0), new Vector3(-0.9f, -0.15f, 0.1f), new Vector3(0.9f, -0.1f, 0f), new Vector3(0.25f, 0.4f, 0.1f), new Vector3(-0.35f, 0.3f, 0f) };
        float[] tamN = { 1.5f, 1.1f, 1.2f, 1.0f, 0.9f };
        var nubeRenderers = new List<Renderer>();
        for (int i = 0; i < posN.Length; i++)
        {
            var esf = Caja("Esfera_Nube", nubeRoot, posN[i], new Vector3(tamN[i], tamN[i], tamN[i]), "nube", PrimitiveType.Sphere);
            nubeRenderers.Add(esf.GetComponent<Renderer>());
        }
        Vector3 cabIni = new Vector3(5.1f, 1.3f, 1.0f);
        Vector3 cabFin = new Vector3(6.6f, 2.5f, 1.0f);
        Vector3 cabDir = cabFin - cabIni;
        var cable = Caja("Cable_Nube", gNube, (cabIni + cabFin) * 0.5f, new Vector3(0.05f, cabDir.magnitude * 0.5f, 0.05f), "cable", PrimitiveType.Cylinder);
        cable.transform.localRotation = Quaternion.FromToRotation(Vector3.up, cabDir.normalized);
        var paq = Caja("Paquete_Datos", gNube, cabIni, new Vector3(0.2f, 0.2f, 0.2f), "paquete", PrimitiveType.Sphere);
        paq.SetActive(false);
        Transform gNubeTxt;
        var textoNube = Cartel(gNube, "Texto_Nube", new Vector3(7.2f, 0.9f, 1.0f), "NUBE (Atlas)\nIN_SYNC\nbuffer: 0", 0.03f, 80, "cartel_fondo", out gNubeTxt, "NUBE (Atlas)\nBUFFERING - CAIDA\nbuffer: 000");

        // ---------- Camara y luz ----------
        var cam = Camera.main;
        if (cam == null)
        {
            var cg = new GameObject("Main Camera");
            cg.tag = "MainCamera";
            cam = cg.AddComponent<Camera>();
            cg.AddComponent<AudioListener>();
        }
        cam.fieldOfView = 55f;
        cam.transform.position = new Vector3(0, 11f, -6.5f);
        cam.transform.LookAt(new Vector3(0, 0, -0.4f));

        if (GameObject.Find("Directional Light") == null)
        {
            var lg = new GameObject("Directional Light");
            var luz = lg.AddComponent<Light>();
            luz.type = LightType.Directional;
            lg.transform.rotation = Quaternion.Euler(50, -30, 0);
        }

        // ---------- TwinManager con las referencias conectadas ----------
        var mgr = new GameObject("TwinManager");
        mgr.transform.SetParent(r, false);
        var twin = mgr.AddComponent<LabTwin>();
        twin.indicador = indicador.GetComponent<Renderer>();
        twin.textoAforo = textoAforo;
        twin.radarEntrada = radarEntrada.GetComponent<Renderer>();
        twin.radarSalida = radarSalida.GetComponent<Renderer>();
        twin.radarReposo = Paleta["carton"];
        twin.radarActivo = new Color(0.2f, 1f, 0.3f);
        textoAforo.color = Color.white;
        twin.marcadorAforo = gMarc;
        twin.panelAforo = panelAforo;
        twin.umbralEntrada = umbralE.GetComponent<Renderer>();
        twin.alertaLleno = gAlerta.gameObject;
        twin.balizaAlerta = baliza.GetComponent<Renderer>();
        twin.nubeRoot = nubeRoot;
        twin.nubeRenderers = nubeRenderers.ToArray();
        twin.cableNube = cable.GetComponent<Renderer>();
        twin.textoNube = textoNube;
        twin.paquete = paq.transform;
        twin.paqueteInicio = cabIni;
        twin.paqueteFin = cabFin;
        twin.grupoEtiquetas = gEtq.gameObject;
        twin.mirarCamara = billboards.ToArray();
        twin.camara = cam;
        EditorUtility.SetDirty(twin);

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Selection.activeGameObject = mgr;
        Debug.Log("Laboratorio creado. Guarda con Ctrl+S, revisa baseUrl en TwinManager y pulsa Play.");
    }

    // =====================================================================
    // Piezas del laboratorio
    // =====================================================================
    static void Puerta(Transform p, string nombre, float xBisagra, float lado, float giroY)
    {
        var piv = Grupo(p, nombre);
        piv.localPosition = new Vector3(xBisagra, 0, -3.55f);
        piv.localRotation = Quaternion.Euler(0, giroY, 0);
        Caja("Hoja", piv, new Vector3(lado * 0.5f, 1.0f, 0), new Vector3(1.0f, 2.0f, 0.05f), "puerta");
        Caja("Manija", piv, new Vector3(lado * 0.88f, 1.0f, 0.05f), new Vector3(0.06f, 0.06f, 0.06f), "dorado");
    }

    // Puerta metalica de barrotes (la de la SALIDA)
    static void PuertaReja(Transform p, string nombre, float xBisagra, float lado, float giroY)
    {
        var piv = Grupo(p, nombre);
        piv.localPosition = new Vector3(xBisagra, 0, -3.55f);
        piv.localRotation = Quaternion.Euler(0, giroY, 0);
        Caja("Marco_Sup", piv, new Vector3(lado * 0.5f, 1.95f, 0), new Vector3(1.0f, 0.06f, 0.05f), "reja");
        Caja("Marco_Med", piv, new Vector3(lado * 0.5f, 1.0f, 0), new Vector3(1.0f, 0.05f, 0.05f), "reja");
        Caja("Marco_Inf", piv, new Vector3(lado * 0.5f, 0.1f, 0), new Vector3(1.0f, 0.06f, 0.05f), "reja");
        for (int i = 0; i <= 9; i++)
            Caja("Barrote", piv, new Vector3(lado * (0.03f + i * 0.104f), 1.0f, 0), new Vector3(0.03f, 2.0f, 0.03f), "reja");
        Caja("Candado", piv, new Vector3(lado * 0.9f, 1.0f, 0.04f), new Vector3(0.07f, 0.09f, 0.04f), "dorado");
    }

    static void Mesa(Transform p, string nombre, float x, float z)
    {
        var g = Grupo(p, nombre);
        g.localPosition = new Vector3(x, 0, z);
        Caja("Tablero", g, new Vector3(0, 0.75f, 0), new Vector3(1.4f, 0.04f, 0.75f), "mesa");
        foreach (float sx in new[] { -0.65f, 0.65f })
            foreach (float sz in new[] { -0.33f, 0.33f })
                Caja("Pata", g, new Vector3(sx, 0.37f, sz), new Vector3(0.04f, 0.74f, 0.04f), "metal");
        foreach (float mx in new[] { -0.35f, 0.35f })
        {
            Caja("Monitor", g, new Vector3(mx, 0.99f, 0.22f), new Vector3(0.46f, 0.28f, 0.03f), "negro");
            Caja("Monitor_Pantalla", g, new Vector3(mx, 0.99f, 0.203f), new Vector3(0.42f, 0.24f, 0.005f), "pantalla");
            Caja("Monitor_Base", g, new Vector3(mx, 0.82f, 0.22f), new Vector3(0.06f, 0.1f, 0.06f), "negro");
            Caja("Teclado", g, new Vector3(mx, 0.775f, -0.05f), new Vector3(0.38f, 0.015f, 0.13f), "tecl");
            Silla(g, "Silla", new Vector3(mx, 0, -0.65f), 0f, "silla");
        }
    }

    static void Silla(Transform p, string nombre, Vector3 pos, float giroY, string mat)
    {
        var g = Grupo(p, nombre);
        g.localPosition = pos;
        g.localRotation = Quaternion.Euler(0, giroY, 0);
        Caja("Asiento", g, new Vector3(0, 0.45f, 0), new Vector3(0.4f, 0.04f, 0.4f), mat);
        Caja("Respaldo", g, new Vector3(0, 0.68f, -0.18f), new Vector3(0.4f, 0.4f, 0.04f), mat);
        foreach (float sx in new[] { -0.17f, 0.17f })
            foreach (float sz in new[] { -0.17f, 0.17f })
                Caja("Pata", g, new Vector3(sx, 0.22f, sz), new Vector3(0.03f, 0.43f, 0.03f), "metal");
    }

    static void Escritorio(Transform p, string nombre, float x, float z)
    {
        var g = Grupo(p, nombre);
        g.localPosition = new Vector3(x, 0, z);
        Caja("Tablero", g, new Vector3(0, 0.75f, 0), new Vector3(1.6f, 0.05f, 0.75f), "madera");
        Caja("Panel_Izq", g, new Vector3(-0.76f, 0.37f, 0), new Vector3(0.04f, 0.74f, 0.7f), "madera");
        Caja("Panel_Der", g, new Vector3(0.76f, 0.37f, 0), new Vector3(0.04f, 0.74f, 0.7f), "madera");
        // El monitor mira hacia el docente/encargado (sentado al norte)
        Caja("Monitor", g, new Vector3(0, 1.0f, -0.15f), new Vector3(0.5f, 0.3f, 0.03f), "negro");
        Caja("Monitor_Pantalla", g, new Vector3(0, 1.0f, -0.133f), new Vector3(0.46f, 0.26f, 0.005f), "pantalla");
        Caja("Monitor_Base", g, new Vector3(0, 0.83f, -0.15f), new Vector3(0.06f, 0.1f, 0.06f), "negro");
        Caja("Teclado", g, new Vector3(0, 0.775f, 0.1f), new Vector3(0.4f, 0.015f, 0.14f), "tecl");
        Caja("CPU", g, new Vector3(0.6f, 0.9f, -0.1f), new Vector3(0.18f, 0.32f, 0.38f), "negro");
    }

    static void Estante(Transform p, string nombre, Vector3 pos, float giroY, float largo, float alto, string mat)
    {
        var g = Grupo(p, nombre);
        g.localPosition = pos;
        g.localRotation = Quaternion.Euler(0, giroY, 0);
        Caja("Fondo", g, new Vector3(-0.19f, alto / 2f, 0), new Vector3(0.02f, alto, largo), mat);
        Caja("Lado_A", g, new Vector3(0, alto / 2f, -largo / 2f), new Vector3(0.4f, alto, 0.03f), mat);
        Caja("Lado_B", g, new Vector3(0, alto / 2f, largo / 2f), new Vector3(0.4f, alto, 0.03f), mat);
        const int niveles = 5;
        for (int i = 0; i <= niveles; i++)
        {
            float y = 0.05f + i * (alto - 0.1f) / niveles;
            Caja("Repisa", g, new Vector3(0, y, 0), new Vector3(0.4f, 0.03f, largo), mat);
            if (i == niveles) continue;
            int k = Mathf.FloorToInt(largo / 0.25f);
            for (int j = 0; j < k; j++)
            {
                if (Random.value < 0.25f) continue;
                float h = Random.Range(0.10f, 0.22f);
                float zc = -largo / 2f + 0.15f + j * (largo - 0.3f) / Mathf.Max(1, k - 1);
                Caja("Componente", g, new Vector3(0.02f, y + 0.015f + h / 2f, zc), new Vector3(0.28f, h, 0.18f), CajasComp[Random.Range(0, CajasComp.Length)]);
            }
        }
    }

    static void Gabinete(Transform p, string nombre, Vector3 pos, float giroY, float largo, float alto)
    {
        var g = Grupo(p, nombre);
        g.localPosition = pos;
        g.localRotation = Quaternion.Euler(0, giroY, 0);
        Caja("Cuerpo", g, new Vector3(0, alto / 2f, 0), new Vector3(0.5f, alto, largo), "madera");
        for (int i = 1; i < 4; i++)
        {
            Caja("Cajon_Linea", g, new Vector3(0.255f, i * alto / 4f, 0), new Vector3(0.01f, 0.02f, largo - 0.04f), "locker_linea");
            Caja("Cajon_Tirador", g, new Vector3(0.265f, (i - 0.5f) * alto / 4f, 0), new Vector3(0.02f, 0.03f, 0.18f), "dorado");
        }
        Caja("Cajon_Tirador", g, new Vector3(0.265f, 3.5f * alto / 4f, 0), new Vector3(0.02f, 0.03f, 0.18f), "dorado");
    }

    static void Osciloscopio(Transform p, Vector3 pos)
    {
        var g = Grupo(p, "Osciloscopio");
        g.localPosition = pos;
        Caja("Cuerpo", g, new Vector3(0, 0, 0), new Vector3(0.32f, 0.24f, 0.4f), "osc");
        Caja("Pantalla", g, new Vector3(-0.165f, 0.02f, 0.02f), new Vector3(0.01f, 0.14f, 0.26f), "pant_osc");
        Caja("Perilla_A", g, new Vector3(-0.165f, -0.08f, -0.12f), new Vector3(0.02f, 0.04f, 0.04f), "metal");
        Caja("Perilla_B", g, new Vector3(-0.165f, -0.08f, 0.0f), new Vector3(0.02f, 0.04f, 0.04f), "metal");
        Caja("Perilla_C", g, new Vector3(-0.165f, -0.08f, 0.12f), new Vector3(0.02f, 0.04f, 0.04f), "metal");
    }

    static GameObject Radar(Transform p, string nombre, Vector3 pos, string letra)
    {
        Caja(nombre + "_Soporte", p, new Vector3(pos.x, 0.5f, pos.z), new Vector3(0.06f, 1.0f, 0.06f), "metal");
        var caja = Caja(nombre, p, new Vector3(pos.x, 1.2f, pos.z), new Vector3(0.55f, 0.42f, 0.42f), "carton");
        Texto(nombre + "_Letra", p, new Vector3(pos.x, 1.2f, pos.z - 0.22f), letra, 0.08f, 80, new Color(0.1f, 0.1f, 0.1f));
        return caja;
    }

    // =====================================================================
    // Utilidades
    // =====================================================================
    static void AsegurarCarpetas()
    {
        if (!AssetDatabase.IsValidFolder(Carpeta)) AssetDatabase.CreateFolder("Assets", "LabTwin");
        if (!AssetDatabase.IsValidFolder(CarpetaMat)) AssetDatabase.CreateFolder(Carpeta, "Materials");
    }

    static Material Mat(string clave)
    {
        Material m;
        if (cache.TryGetValue(clave, out m)) return m;
        string ruta = CarpetaMat + "/m_" + clave + ".mat";
        m = AssetDatabase.LoadAssetAtPath<Material>(ruta);
        if (m == null)
        {
            m = new Material(baseMat);
            AssetDatabase.CreateAsset(m, ruta);
        }
        m.color = Paleta.ContainsKey(clave) ? Paleta[clave] : Color.magenta;
        EditorUtility.SetDirty(m);
        cache[clave] = m;
        return m;
    }

    static Transform Grupo(Transform padre, string nombre)
    {
        var g = new GameObject(nombre);
        g.transform.SetParent(padre, false);
        return g.transform;
    }

    static GameObject Caja(string nombre, Transform padre, Vector3 pos, Vector3 escala, string mat,
                           PrimitiveType tipo = PrimitiveType.Cube, Vector3 rot = default(Vector3))
    {
        var g = GameObject.CreatePrimitive(tipo);
        g.name = nombre;
        g.transform.SetParent(padre, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = Quaternion.Euler(rot);
        g.transform.localScale = escala;
        g.GetComponent<Renderer>().sharedMaterial = Mat(mat);
        var col = g.GetComponent<Collider>();
        if (col != null) Object.DestroyImmediate(col);
        return g;
    }

    // Texto tendido sobre el piso (se lee desde la camara cenital); no tapa objetos
    static TMP_Text TextoPlano(string nombre, Transform padre, Vector3 pos, string texto, float tamano, int fuente, Color color)
    {
        return Texto(nombre, padre, pos, texto, tamano, fuente, color, new Vector3(90, 0, 0));
    }

    // Cartel con fondo oscuro y texto blanco, que mira a la camara (legible desde cualquier vista)
    static TMP_Text Cartel(Transform padre, string nombre, Vector3 pos, string texto, float tam, int fuente, string matFondo, out Transform grupo, string refTexto = null)
    {
        var g = Grupo(padre, nombre);
        g.localPosition = pos;
        string medir = refTexto ?? texto;
        string[] lineas = medir.Split('\n');
        int maxCh = 0;
        foreach (var l in lineas) if (l.Length > maxCh) maxCh = l.Length;
        float w = maxCh * tam * fuente * 0.021f + 0.08f;
        float h = lineas.Length * tam * fuente * 0.032f + 0.05f;
        Caja("Panel", g, Vector3.zero, new Vector3(w, h, 0.02f), matFondo);
        var tm = Texto("Texto", g, new Vector3(0, 0, -0.02f), texto, tam, fuente, Color.white, default(Vector3), refTexto);
        grupo = g;
        billboards.Add(g);
        return tm;
    }

    // Texto 3D con TextMeshPro (SDF): nitido a cualquier distancia. El tamano de letra se ajusta una vez
    // al rectangulo calculado y queda fijo (asi no cambia cuando el texto se actualiza en Play).
    static TMP_Text Texto(string nombre, Transform padre, Vector3 pos, string texto, float tamano, int fuente, Color color,
                          Vector3 rot = default(Vector3), string refTexto = null)
    {
        var g = new GameObject(nombre);
        g.transform.SetParent(padre, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = Quaternion.Euler(rot);

        var t = g.AddComponent<TextMeshPro>();
        string medir = refTexto ?? texto;
        string[] lineas = medir.Split('\n');
        int maxCh = 0;
        foreach (var l in lineas) if (l.Length > maxCh) maxCh = l.Length;
        float ancho = maxCh * tamano * fuente * 0.021f + 0.02f;
        float alto = lineas.Length * tamano * fuente * 0.032f;

        t.rectTransform.sizeDelta = new Vector2(ancho, alto);
        t.alignment = TextAlignmentOptions.Center;
        t.color = color;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.enableAutoSizing = true;
        t.fontSizeMin = 0.05f;
        t.fontSizeMax = 200f;
        t.text = medir;
        t.ForceMeshUpdate();
        float fs = t.fontSize;
        if (!(fs > 0.01f && fs < 100f)) fs = tamano * fuente * 0.36f;   // respaldo si el autoajuste no se calculo
        t.enableAutoSizing = false;
        t.fontSize = fs;
        t.text = texto;
        return t;
    }
}
#endif
