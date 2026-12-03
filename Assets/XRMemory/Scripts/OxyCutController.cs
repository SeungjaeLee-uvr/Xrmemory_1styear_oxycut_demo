// XRMemory 산소절단 시스템 v0.3 — 「XRMemory 1차 촬영 대본(2026-10-29)」 S0~S6 + 종료 E1~E4 를 3D 산소 절삭 스테이션에서 재현
//  · v0.3 (2026-11-17, KAIST 11/10 요청 반영): 절단 이전 공정 S1~S5 를 장비 동작으로 표현
//      S1 조작반 화면 부팅 / S2 프로그램·조건 표시 + 갠트리·토치 원점→시작점 이동·정렬(레이저 표시) + 점화 높이 하강
//      S3 점화 불티·작은 불꽃 / S4 예열 불꽃·강판 적열·예열 진행 링 / S5 토치 상승·절단산소·위로 튀는 불티 → 관통·하강·천공 구멍
//      스튜디오 모드(M, 실행 인자 -studio): 전체화면·대형 단계 배너·단계별 카메라 자동 전환·10/29 현장 영상 PiP(단계 연동)
//  · 상태: ProcedureMachine (SCREEN_1 16속성, TR_T1~TR_T8 사전 조건, 내부 갱신 T5·T7·T9)
//  · 기록: HistoryLog (Before → Interaction → Property change → After → State), UDP 9751 실시간 송신
//  · 화면: 왼쪽 SCREEN_1·조작 버튼 / 오른쪽 대본 가이드 / 아래 이벤트 History / D 현장 데이터(10/29 영상·IMU·북마크)
//  · 입력: 3D 버튼 클릭 · 화면 버튼 · 키보드 · UDP("BTN_…", "SIG_…")
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace XRMemory
{
    public class OxyCutController : MonoBehaviour
    {
        [Header("모델 (씬에 배치된 FBX 인스턴스)")]
        public Transform modelRoot;
        public Material unlitMat;        // 씬 구성 시 지정 (Unlit/Color — 빌드 포함용)

        [Header("연동")]
        public int udpListenPort = 9750;
        public string udpSendHost = "127.0.0.1";
        public int udpSendPort = 9751;
        public string env = "unity-oxycut-v0.3";

        [Header("동작 파라미터")]
        public float torchLiftM = 0.16f;        // (v0.2 호환, 미사용)
        public float cutRadiusM = 0.22f;
        public float pressDepthM = 0.006f;
        public float ignitionGapM = 0.040f;     // 노즐–강판 간격: 점화
        public float preheatGapM = 0.008f;      //               예열
        public float pierceGapM = 0.030f;       //               천공(관통 전 상승)
        public float cutGapM = 0.012f;          //               절단
        public float parkOffsetZ = 0.55f;       // 원점(대기) 위치 — 레일 방향
        public float parkOffsetX = 0.30f;       // 원점(대기) 위치 — 갠트리 횡행 방향
        public float travelSpeed = 0.22f;       // 갠트리·캐리지 이동 속도 m/s (시작점 이동·정렬)
        public float torchSpeed = 0.09f;        // 토치 승강 속도 m/s

        [Header("촬영용 불꽃 · 작업음")]
        [Range(0.5f, 4f)] public float flameVisualScale = 1.8f;
        [Range(0.2f, 4f)] public float flameBrightness = 1.4f;
        [Range(0f, 1f)] public float workSoundVolume = 0.65f;
        [Tooltip("산소 흐름을 보여주는 시각화 강도 (0: 숨김)")]
        [Range(0f, 2f)] public float oxygenFlowVisibility = 1f;
        TorchWorkAudio workAudio;

        [Header("표시")]
        public bool expertGuide = true;
        public bool showHud = true;
        public bool showField = false;
        public bool autoMark = true;
        public bool studio = false;      // 스튜디오(대형화면) 모드
        public bool autoCam = false;     // 단계별 카메라 자동 전환
        public bool pip = false;         // 스튜디오 화면의 현장 영상 PiP
        public bool fieldLink = true;    // 단계가 바뀌면 10/29 현장 영상을 해당 단계 북마크로 이동

        // ---- 내부 ----
        readonly ProcedureMachine M = new ProcedureMachine();
        public ProcedureMachine Machine => M;
        public bool IsReady { get; private set; }
        public ButtonDef ButtonDefinition(string id) => btnById != null && btnById.TryGetValue(id, out var b) ? b : null;
        public bool HasButtonNode(string id) => btnNode.ContainsKey(id);
        ButtonMapFile map; Dictionary<string, ButtonDef> btnById; ScriptFile script; Dictionary<string, ScriptStep> stepByKey;
        HistoryLog log; UdpBridge udp; FieldData field;
        readonly Dictionary<string, Transform> nodes = new Dictionary<string, Transform>();
        readonly Dictionary<string, Transform> btnNode = new Dictionary<string, Transform>();
        readonly Dictionary<Transform, string> colliderToBtn = new Dictionary<Transform, string>();
        readonly Dictionary<Transform, Vector3> baseLocal = new Dictionary<Transform, Vector3>();
        readonly Dictionary<Transform, Vector3> baseScale = new Dictionary<Transform, Vector3>();
        readonly List<Transform> fxFlame = new List<Transform>(), fxCore = new List<Transform>(), fxGlow = new List<Transform>();
        readonly List<Renderer> lampAlarm = new List<Renderer>(), lampGas = new List<Renderer>(), lampRun = new List<Renderer>();
        Renderer screen, heatDisk;
        Transform torch1, torch2, assy1, assy2, gantry;
        Vector3 axX, axZ, cutCenter, gantryBaseW, assy1BaseW, assy2BaseW; float plateTop; bool hasCutPath;
        float aStart, blink, curLift, curFlame, curCore, curGlow, curHeat;
        LineRenderer kerfLine, hotLine;
        OrbitCam cam; readonly Dictionary<string, (Vector3 t, float d, float yaw, float pitch)> views = new Dictionary<string, (Vector3, float, float, float)>();
        readonly string[] viewOrder = { "all", "panel", "torch" }; int viewIdx;
        class PressAnim { public Transform o; public Vector3 dir; public float t; public bool ok; }
        readonly List<PressAnim> presses = new List<PressAnim>();
        string whyText = "", flashMsg = "", modelWarning = ""; float flashT;
        Vector2 downPos; string hoverBtn;
        AudioSource audioSrc; AudioClip clipOk, clipBad, clipBang, clipIgnite;
        bool autoDemo; float autoT;
        Vector2 histScroll, guideScroll, controlScroll;
        // v0.3 장면 연출
        Vector3 startTorchW, parkTorchW; bool aligned, alignFlashed;
        WorldScreen wscreen; SparkPool sparks;
        LineRenderer alignRing, laserLine, preheatRing; Transform pierceHole;
        readonly List<Renderer> torchRs = new List<Renderer>();
        string stage = "", prevStage = ""; float stageT, enableT;

        void Start()
        {
            if (unlitMat != null) FxShader.Override = unlitMat.shader;
            map = ButtonMap.Load(); btnById = ButtonMap.ById(map);
            script = ScriptGuide.Load(); stepByKey = (script.steps ?? new ScriptStep[0]).Where(s => s != null && s.key != null).ToDictionary(s => s.key, s => s);
            log = new HistoryLog(env);
            udp = new UdpBridge(); udp.Start(udpListenPort, udpSendHost, udpSendPort);
            field = gameObject.AddComponent<FieldData>(); field.Init();
            cam = Camera.main ? Camera.main.GetComponent<OrbitCam>() : null;
            if (Camera.main && cam == null) cam = Camera.main.gameObject.AddComponent<OrbitCam>();
            audioSrc = gameObject.AddComponent<AudioSource>(); audioSrc.playOnAwake = false;
            clipOk = Tone(880, 0.12f); clipBad = Tone(220, 0.18f); clipBang = Noise(0.4f); clipIgnite = Whoosh(0.5f);
            workAudio = new TorchWorkAudio(transform);
            foreach (var a in System.Environment.GetCommandLineArgs())
                if (a.ToLowerInvariant() == "-studio") studio = true;
            if (studio) { autoCam = true; pip = true; SetFullscreen(true); }
            BindModel();
            IsReady = true;
            Flash("S0 작업 시작 전 — 화면을 확인하고 '시스템 활성화'(F1)부터 시작합니다.");
        }

        void SetFullscreen(bool on)
        {
            if (on) Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
            else Screen.SetResolution(1920, 1080, FullScreenMode.Windowed);
        }

        // ---------------- 모델 연결 ----------------
        void BindModel()
        {
            if (modelRoot == null) { modelWarning = "modelRoot 가 지정되지 않았습니다."; return; }
            foreach (var t in modelRoot.GetComponentsInChildren<Transform>(true))
                if (!nodes.ContainsKey(t.name)) nodes[t.name] = t;

            foreach (var b in map.buttons)
            {
                if (string.IsNullOrEmpty(b.node) || !nodes.TryGetValue(b.node, out var n)) continue;
                btnNode[b.button_id] = n; if (!baseLocal.ContainsKey(n)) baseLocal[n] = n.localPosition;
                foreach (var r in n.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.GetComponent<Collider>() == null)
                    {
                        var mf = r.GetComponent<MeshFilter>();
                        if (mf != null && mf.sharedMesh != null) r.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                        else r.gameObject.AddComponent<BoxCollider>();
                    }
                    colliderToBtn[r.transform] = b.button_id;
                }
            }

            string[] need = { "Torch_01", "Torch_02", "Torch_01_Assy", "Torch_02_Assy", "Gantry" };
            var miss = need.Where(x => !nodes.ContainsKey(x)).ToArray();
            if (miss.Length > 0) modelWarning = "인터랙션용 3D 모델(v0.3)이 아닙니다. 없는 노드: " + string.Join(", ", miss);
            nodes.TryGetValue("Torch_01", out torch1); nodes.TryGetValue("Torch_02", out torch2);
            nodes.TryGetValue("Torch_01_Assy", out assy1); nodes.TryGetValue("Torch_02_Assy", out assy2);
            nodes.TryGetValue("Gantry", out gantry);
            foreach (var t in new[] { torch1, torch2 }) if (t) baseLocal[t] = t.localPosition;

            foreach (var t in nodes.Values)
            {
                if (t.name.EndsWith("_FX_Flame")) fxFlame.Add(t);
                else if (t.name.EndsWith("_FX_Core")) fxCore.Add(t);
                else if (t.name.EndsWith("_FX_SparkGlow")) fxGlow.Add(t);
            }
            foreach (var t in fxFlame.Concat(fxCore).Concat(fxGlow)) baseScale[t] = t.localScale;
            foreach (var n in new[] { "Kerf_Outer_Hot", "Kerf_Outer_Done" }) if (nodes.TryGetValue(n, out var k)) k.gameObject.SetActive(false);

            screen = R("Screen_ProgramCheck");
            lampAlarm.AddRange(new[] { R("Lamp_CNC_ALARM"), R("Lamp_Tower_Red") }.Where(x => x));
            lampGas.AddRange(new[] { R("Lamp_Tower_Yellow") }.Where(x => x));
            lampRun.AddRange(new[] { R("Lamp_Tower_Green") }.Where(x => x));

            axZ = Vector3.forward; axX = Vector3.right;
            Bounds rb;
            if (TryBounds("Rail_L", out rb) || TryBounds("Rail_R", out rb)) { if (rb.size.x > rb.size.z) { axZ = Vector3.right; axX = Vector3.forward; } }
            if (gantry) gantryBaseW = gantry.position;
            if (assy1) assy1BaseW = assy1.position;
            if (assy2) assy2BaseW = assy2.position;
            Bounds kb;
            if (TryBounds("Kerf_Inner", out kb) || TryBounds("Cut_InProgress", out kb)) { cutCenter = kb.center; plateTop = kb.max.y + 0.0008f; hasCutPath = torch1 && assy1 && gantry; }
            else if (TryBounds("SteelPlate_Workpiece", out kb) && torch1) { cutCenter = torch1.position; plateTop = kb.max.y + 0.0008f; hasCutPath = assy1 && gantry; }
            if (hasCutPath)
            {
                var d = torch1.position - cutCenter;
                aStart = Mathf.Atan2(-Vector3.Dot(d, axZ), Vector3.Dot(d, axX));
                kerfLine = MakeLine("Kerf_Progress", new Color(0.05f, 0.05f, 0.05f), 0.004f);
                hotLine = MakeLine("Kerf_Hot", new Color(1f, 0.35f, 0.1f), 0.005f);
                // 예열 중 강판 표면 적열(밝은 체리색) 표시용 원판
                var disk = GameObject.CreatePrimitive(PrimitiveType.Cylinder); disk.name = "Preheat_Spot";
                Destroy(disk.GetComponent<Collider>());
                disk.transform.SetParent(transform, false);
                disk.transform.localScale = new Vector3(0.06f, 0.0004f, 0.06f);
                heatDisk = disk.GetComponent<Renderer>();
                var sh = FxShader.Get();
                heatDisk.material = new Material(sh);
                heatDisk.gameObject.SetActive(false);
            }

            var all = GetBounds(modelRoot);
            DumpModel();
            SetupStage(all);
            views["all"] = (all.center, all.extents.magnitude * 1.6f, -130f, 22f);
            Bounds pb;
            if (TryBounds("CNC_ControlPanel", out pb) || TryBounds("ControlStation", out pb) || TryBounds("Panel", out pb)) views["panel"] = (pb.center, Mathf.Max(1.4f, pb.extents.magnitude * 3.6f), -90f, 14f);
            else views["panel"] = views["all"];
            Bounds tb;
            if (hasCutPath) views["torch"] = (CirclePt(aStart) + Vector3.up * 0.06f, 0.95f, Mathf.Atan2(-axX.x, -axX.z) * Mathf.Rad2Deg + 20f, 18f);
            else if (TryBounds("Torch_01", out tb)) views["torch"] = (tb.center, 2.4f, -140f, 25f);
            else views["torch"] = views["all"];
            views["cut"] = (hasCutPath ? cutCenter + Vector3.up * 0.05f : views["torch"].t, 1.35f, views["torch"].yaw, 30f);
            views["screen"] = wscreen != null ? wscreen.View(0.85f) : views["panel"];
            if (cam) { var v = views["all"]; cam.Set(v.t, v.d, v.yaw, v.pitch, false); }
            ApplyPose(true);
        }

        /// <summary>v0.3: 원점(대기) 위치·정렬 표시·예열 링·천공 구멍·불티·조작반 화면 글자</summary>
        void SetupStage(Bounds all)
        {
            wscreen = WorldScreen.Create(screen, all.center, transform);
            sparks = new SparkPool(transform, 180);
            if (torch1)
                foreach (var r in torch1.GetComponentsInChildren<Renderer>(true))
                    if (!r.name.Contains("_FX_") && !r.transform.parent.name.Contains("_FX_")) torchRs.Add(r);
            if (torch1) foreach (var t in torch1.GetComponentsInChildren<Transform>(true)) if (t.name == "Tip_Nozzle" || (tipNozzle == null && t.name.StartsWith("Tip_Nozzle"))) tipNozzle = t;
            if (!hasCutPath) { aligned = true; return; }
            baseGap = Mathf.Max(0.02f, TorchTip().y - plateTop);      // 모델 기본 자세의 노즐–강판 간격 (v0.3 모델 약 0.18 m)
            flameFx = new TorchPresentation(transform);

            // 원점(대기) 위치: 시작점에서 레일 방향·횡행 방향으로 여유가 많은 쪽으로 물러난 위치
            startTorchW = torch1.position;
            float dz = -1f, distZ = parkOffsetZ, dx = -1f, distX = parkOffsetX;
            Bounds rb;
            if (TryBounds("Rail_L", out rb) || TryBounds("Rail_R", out rb))
            {
                float tz = Vector3.Dot(startTorchW, axZ), lo = Vector3.Dot(rb.min, axZ), hi = Vector3.Dot(rb.max, axZ);
                if (lo > hi) { var x = lo; lo = hi; hi = x; }
                dz = tz - lo >= hi - tz ? -1f : 1f; distZ = Mathf.Clamp(Mathf.Max(tz - lo, hi - tz) - 0.3f, 0f, parkOffsetZ);
            }
            Bounds gb;
            if (TryBounds("Gantry", out gb))
            {
                float tx = Vector3.Dot(startTorchW, axX), lo = Vector3.Dot(gb.min, axX), hi = Vector3.Dot(gb.max, axX);
                if (lo > hi) { var x = lo; lo = hi; hi = x; }
                dx = tx - lo >= hi - tx ? -1f : 1f; distX = Mathf.Clamp(Mathf.Max(tx - lo, hi - tx) - 0.15f, 0f, parkOffsetX);
            }
            parkTorchW = startTorchW + axZ * (dz * distZ) + axX * (dx * distX);

            var start = CirclePt(aStart);
            alignRing = MakeLine("Align_Target", new Color(0.2f, 1f, 0.35f), 0.0025f); alignRing.loop = true;
            alignRing.positionCount = 40;
            for (int i = 0; i < 40; i++) { float a = i * Mathf.PI * 2f / 40f; alignRing.SetPosition(i, start + axX * (0.022f * Mathf.Cos(a)) + axZ * (0.022f * Mathf.Sin(a)) + Vector3.up * 0.0006f); }
            laserLine = MakeLine("Align_Laser", new Color(1f, 0.15f, 0.1f), 0.0018f); laserLine.positionCount = 2;
            preheatRing = MakeLine("Preheat_Progress", new Color(1f, 0.55f, 0.1f), 0.004f);

            var hole = GameObject.CreatePrimitive(PrimitiveType.Cylinder); hole.name = "Pierce_Hole";
            Destroy(hole.GetComponent<Collider>());
            hole.transform.SetParent(transform, false);
            hole.transform.position = start + Vector3.up * 0.0007f;
            hole.transform.localScale = new Vector3(0.016f, 0.0005f, 0.016f);
            var hr = hole.GetComponent<Renderer>();
            hr.material = new Material(FxShader.Get()) { color = new Color(0.03f, 0.03f, 0.03f) };
            pierceHole = hole.transform; hole.SetActive(false);
        }

        // 진단: 모델 노드·렌더러 위치를 Logs/xrmemory_model_dump.txt 로 남긴다 (모델 교체 시 노드 확인용)
        void DumpModel()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                foreach (var t in modelRoot.GetComponentsInChildren<Transform>(true))
                {
                    int depth = 0; for (var q = t; q != modelRoot && q != null; q = q.parent) depth++;
                    var r = t.GetComponent<Renderer>();
                    sb.Append(new string(' ', depth * 2)).Append(t.name).Append("  pos=").Append(t.position.ToString("F3"));
                    if (r) sb.Append("  rb.c=").Append(r.bounds.center.ToString("F3")).Append(" rb.s=").Append(r.bounds.size.ToString("F3"));
                    sb.Append('\n');
                }
                var dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "xrmemory_model_dump.txt"), sb.ToString());
            }
            catch (System.Exception e) { Debug.LogWarning("dump " + e.Message); }
        }

        Transform tipNozzle; float baseGap = 0.18f; TorchPresentation flameFx;
        Vector3 TorchTip()
        {
            if (tipNozzle) { var r = tipNozzle.GetComponent<Renderer>(); if (r) { var b0 = r.bounds; return new Vector3(b0.center.x, b0.min.y, b0.center.z); } }
            if (torchRs.Count == 0) return torch1 ? torch1.position : cutCenter;
            var b = torchRs[0].bounds; foreach (var r in torchRs) b.Encapsulate(r.bounds);
            return new Vector3(b.center.x, b.min.y, b.center.z);
        }

        Renderer R(string n) { Transform t; return nodes.TryGetValue(n, out t) ? t.GetComponentInChildren<Renderer>(true) : null; }
        bool TryBounds(string node, out Bounds b) { b = default; return nodes.TryGetValue(node, out var t) && (b = GetBounds(t)).size.sqrMagnitude > 0f; }
        static Bounds GetBounds(Transform t)
        {
            var rs = t.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(t.position, Vector3.zero);
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b;
        }

        LineRenderer MakeLine(string name, Color c, float width)
        {
            var go = new GameObject(name); go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true; lr.widthMultiplier = width; lr.positionCount = 0; lr.numCornerVertices = 2;
            var sh = FxShader.Get();
            var mat = new Material(sh); mat.color = c;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
            lr.material = mat; lr.startColor = lr.endColor = c;
            return lr;
        }

        Vector3 CirclePt(float a) { var p = cutCenter + axX * (cutRadiusM * Mathf.Cos(a)) - axZ * (cutRadiusM * Mathf.Sin(a)); p.y = plateTop; return p; }

        void Arc(LineRenderer lr, float a0, float len)
        {
            if (lr == null) return;
            if (len <= 0.0001f) { lr.positionCount = 0; return; }
            len = Mathf.Min(len, Mathf.PI * 2f);
            int n = Mathf.Max(2, Mathf.CeilToInt(96 * len / (Mathf.PI * 2f)) + 1);
            lr.positionCount = n;
            for (int i = 0; i < n; i++) lr.SetPosition(i, CirclePt(a0 + len * i / (n - 1)));
        }

        // ---------------- 매 프레임 ----------------
        // Play 중 스크립트를 리로드해 이전 E 매핑이 메모리에 남아 있어도 녹화 종료와 겹치지 않는다.
        static string ButtonKey(ButtonDef button) => button.button_id == "BTN_ALWAYS_SHUT" && button.key == "E" ? "F8" : button.key;

        void Update()
        {
            while (udp != null && udp.Inbox.TryDequeue(out var msg))
            {
                if (msg.StartsWith("SHOT "))
                {   // 시험·기록용: UDP "SHOT 이름" → 실행 폴더/Logs/이름.png 화면 저장
                    var dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs");
                    ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(dir, msg.Substring(5).Trim() + ".png"));
                    continue;
                }
                if (btnById.ContainsKey(msg)) Press(msg, "UDP");
                else { var s = map.signals?.FirstOrDefault(x => x.signal_id == msg); if (s != null) Signal(s, "UDP"); }
            }
            if (GUIUtility.keyboardControl == 0)
            {
#if UNITY_EDITOR
                MockupBleLink.SceneRecordingControls.HandleKeys();
#endif
                foreach (var b in map.buttons) if (InputCompat.KeyDown(ButtonKey(b))) Press(b.button_id, "KEY");
                if (map.signals != null) foreach (var s in map.signals) if (InputCompat.KeyDown(s.key)) Signal(s, "KEY");
                if (InputCompat.KeyDown("G")) expertGuide = !expertGuide;
                if (InputCompat.KeyDown("H")) showHud = !showHud;
                if (InputCompat.KeyDown("V")) { viewIdx = (viewIdx + 1) % viewOrder.Length; FlyTo(viewOrder[viewIdx]); }
                if (InputCompat.Shift && InputCompat.KeyDown("R")) ResetSession();
                if (InputCompat.KeyDown("T")) { autoDemo = !autoDemo; autoT = 0; Flash(autoDemo ? "자동 시연: 숙련자 기준 정상 절차를 자동으로 진행합니다." : "자동 시연 종료"); }
                if (InputCompat.KeyDown("M")) { studio = !studio; if (studio) { autoCam = true; pip = true; } Flash(studio ? "스튜디오(대형화면) 모드 — M 운영 화면으로" : "운영 화면 — M 스튜디오 모드"); }
                if (InputCompat.KeyDown("F11")) SetFullscreen(Screen.fullScreenMode == FullScreenMode.Windowed);
                if (InputCompat.KeyDown("C")) { autoCam = !autoCam; Flash(autoCam ? "카메라 자동 전환 켬 (단계별 시점)" : "카메라 자동 전환 끔"); if (autoCam) StageCamera(); }
                if (InputCompat.KeyDown("P")) { pip = !pip; if (pip) LinkField(true); }
                if (InputCompat.KeyDown("L")) { fieldLink = !fieldLink; Flash(fieldLink ? "현장 영상 단계 연동 켬" : "현장 영상 단계 연동 끔"); }
                if (InputCompat.KeyDown("D")) { showField = !showField; if (showField && field.vp != null && string.IsNullOrEmpty(field.vp.url)) field.Open(0); }
                if (showField)
                {
                    if (InputCompat.KeyDown("Space")) field.TogglePlay();
                    if (InputCompat.KeyDown("Left")) field.Seek(field.VideoTime - (InputCompat.Shift ? 60 : 10));
                    if (InputCompat.KeyDown("Right")) field.Seek(field.VideoTime + (InputCompat.Shift ? 60 : 10));
                }
            }

            hoverBtn = PickButton();
            if (InputCompat.LeftDown) downPos = InputCompat.MousePos;
            if (InputCompat.LeftUp && (InputCompat.MousePos - downPos).magnitude < 6f && !OverHud(InputCompat.MousePos))
            { var b = PickButton(); if (b != null) Press(b, "3D"); }

            float dt = Time.deltaTime;
            foreach (var r in M.Tick(dt)) Commit(r, null, null);
            if (autoDemo) AutoStep(dt);
            stage = M.Alarm == "ACTIVE" ? "ALARM" : (M.Phase.StartsWith("E") ? M.Phase : M.State);
            stageT += dt; enableT = M.B("control_enabled") ? enableT + dt : 0f;
            if (stage != prevStage) { prevStage = stage; stageT = 0f; if (autoCam) StageCamera(); LinkField(false); }
            Visual(dt);
        }

        // 단계별 카메라 (스튜디오 촬영용)
        void StageCamera()
        {
            string v;
            switch (stage)
            {
                case "S1": case "E3": v = "screen"; break;
                case "S3": case "S4": case "S5": case "E1": case "E2": case "ESD": case "ALARM": v = "torch"; break;
                case "S6": v = "cut"; break;
                default: v = "all"; break;   // S0 대기 · S2 원점→시작점 이동 · E4 원점 복귀
            }
            FlyTo(v);
        }

        // 10/29 현장 영상(Arc 3 1인칭)을 현재 단계의 북마크 시각으로 이동
        static readonly Dictionary<string, string> StageMark = new Dictionary<string, string>
        { { "S0", "S0" }, { "S1", "TR_T1" }, { "S2", "TR_T2" }, { "S3", "TR_T3" }, { "S4", "TR_T4" }, { "S5", "TR_T6" }, { "S6", "TR_T8" }, { "E1", "E1" }, { "E2", "E1" } };
        void LinkField(bool force)
        {
            if (field == null || !(force || fieldLink) || !((studio && pip) || showField)) return;
            if (!StageMark.TryGetValue(stage, out var step)) return;
            int idx = field.IndexOf("arc3_ego"); if (idx < 0) idx = 0;
            var mk = field.marks.marks.FirstOrDefault(m => m.source == "arc3_ego" && m.step == step);
            if (mk == null) return;
            field.SeekPlay(idx, mk.t);
            if (studio) field.Mute(true);
        }

        string PickButton()
        {
            var c = Camera.main; if (c == null) return null;
            var ray = c.ScreenPointToRay(InputCompat.MousePos);
            if (!Physics.Raycast(ray, out var hit, 100f)) return null;
            for (var t = hit.transform; t != null; t = t.parent) if (colliderToBtn.TryGetValue(t, out var id)) return id;
            return null;
        }

        void AutoStep(float dt)
        {
            autoT += dt;
            if (autoT < 3.0f) return;
            var e = M.Expected();
            if (e == null) return;                       // T5·T7·T9 대기 (시간 경과로 진행)
            autoT = 0; Press(e, "AUTO");
            if (e == "BTN_SYSTEM_DEACTIVATE") { autoDemo = false; Flash("자동 시연 완료 — S0 복귀"); }
        }

        // ---------------- 조작 ----------------
        public StepResult Press(string b, string via)
        {
            var exp = M.Expected();
            var r = M.Press(b);
            if (btnNode.TryGetValue(b, out var o)) presses.Add(new PressAnim { o = o, dir = PressDir(o), ok = r.ok });
            string fref = null;
            if (showField && field.Ready)
            {
                fref = field.FieldRefJson();
                if (autoMark && r.ok) field.AddMark(r.id, b, btnById.TryGetValue(b, out var bd) ? bd.ko : b);
            }
            Commit(r, via, fref, exp);
            if (!r.ok) Flash(r.reason);
            if (r.ok && b == "BTN_IGNITION" && sparks != null) sparks.Burst(TorchTip(), 28, Vector3.up, 1.1f, 1.3f, 0.5f);
            audioSrc.PlayOneShot(r.ok ? (b == "BTN_IGNITION" ? clipIgnite : clipOk) : clipBad);
            return r;
        }

        void Commit(StepResult r, string via, string fieldRef, string expected = null)
        {
            var phys = r.button != null && btnById.TryGetValue(r.button, out var d) ? d.physical : null;
            foreach (var line in log.Record(r, via, phys, fieldRef, expected)) udp?.Send(line);
            if (r.ok && r.kind == "INTERNAL")
            {
                if (r.id == "T5") Flash(r.reason == "operator_early_finish" ? "예열 조기 종료 — 예열 완료 표시가 켜졌습니다." : r.button == null ? "예열 완료 표시가 켜졌습니다(T5). 천공 시작 가능." : "");
                if (r.id == "T7")
                {
                    Flash("관통 완료 — 토치가 절단 높이로 내려갑니다(T7). 자동절단 가능.");
                    if (sparks != null) { var tp = TorchTip(); tp.y = plateTop; sparks.Burst(tp - Vector3.up * 0.012f, 45, Vector3.down, 0.5f, 2.4f, 0.6f); }
                }
                if (r.id == "T9" && M.CuttingComplete) Flash("자동 절단 완료 — 종료 절차(E1~E4)를 진행합니다.");
            }
        }

        public void Signal(SignalDef s, string via)
        {
            var r = M.Signal(s.signal_id, s.@class);
            foreach (var line in log.Record(r, via, s.ko, showField && field.Ready ? field.FieldRefJson() : null, null)) udp?.Send(line);
            if (!r.ok) { Flash(r.reason); return; }
            Flash($"⚠ {s.ko} — {(M.B("cutting_oxygen_opened") ? "절단산소부터 즉시 차단!" : "예열가스부터 즉시 차단!")}");
            if (s.@class == "A_BACKFIRE") audioSrc.PlayOneShot(clipBang);
        }

        Vector3 PressDir(Transform o)
        {
            var mf = o.GetComponentInChildren<MeshFilter>();
            Vector3 dir = -o.forward;
            if (mf != null && mf.sharedMesh != null)
            {
                var s = Vector3.Scale(mf.sharedMesh.bounds.size, mf.transform.lossyScale);
                dir = s.x <= s.y && s.x <= s.z ? mf.transform.right : s.y <= s.z ? mf.transform.up : mf.transform.forward;
            }
            var c = Camera.main;
            if (c && Vector3.Dot(dir, c.transform.position - o.position) > 0) dir = -dir;
            return dir.normalized;
        }

        void ResetSession()
        {
            log.Close(); log = new HistoryLog(env);
            M.Reset(); autoDemo = false; sparks?.Clear(); aligned = false; alignFlashed = false;
            if (gantry) gantry.position = gantryBaseW;
            if (assy1) assy1.position = assy1BaseW;
            if (assy2) assy2.position = assy2BaseW;
            ApplyPose(true);
            Flash($"새 세션 {log.SessionId}");
        }

        // ---------------- 장면 표현 ----------------
        void Visual(float dt)
        {
            ApplyPose(false);
            float prog = M.F("path_progress") / 100f * Mathf.PI * 2f;
            Arc(kerfLine, aStart, prog);
            Arc(hotLine, aStart + Mathf.Max(0f, prog - 0.25f), M.B("cutting_oxygen_opened") && prog > 0 && M.B("motion_running") ? Mathf.Min(0.25f, prog) : 0f);
            StageFxTick(dt);

            blink += dt;
            SetLamp(lampAlarm, M.Alarm == "ACTIVE" && blink % 0.6f < 0.3f, new Color(1f, 0.13f, 0.13f));
            SetLamp(lampGas, M.B("fuel_gas_opened"), new Color(1f, 0.75f, 0.13f));
            SetLamp(lampRun, M.B("motion_running"), new Color(0.19f, 1f, 0.25f));
            if (screen)
            {   // 조작반 화면: 꺼짐(검정) → 부팅(남색) → 운전 화면(어두운 청록 바탕 + 글자)
                var on = M.B("control_enabled");
                var bg = !on ? new Color(0.05f, 0.05f, 0.05f) : enableT < 2.5f ? new Color(0.05f, 0.08f, 0.22f) : new Color(0.03f, 0.13f, 0.16f);
                screen.material.color = bg; Emit(screen.material, on ? bg * 1.4f : Color.black);
            }

            for (int i = presses.Count - 1; i >= 0; i--)
            {
                var pa = presses[i]; pa.t += dt;
                float k = pa.t < 0.12f ? pa.t / 0.12f : Mathf.Max(0f, 1f - (pa.t - 0.12f) / 0.2f);
                if (pa.o.parent) pa.o.localPosition = baseLocal[pa.o] + pa.o.parent.InverseTransformVector(pa.dir * pressDepthM * k);
                foreach (var r in pa.o.GetComponentsInChildren<Renderer>()) Emit(r.material, (pa.ok ? new Color(0.25f, 1f, 0.5f) : new Color(1f, 0.19f, 0.19f)) * (k * 1.2f));
                if (pa.t > 0.32f) { pa.o.localPosition = baseLocal[pa.o]; foreach (var r in pa.o.GetComponentsInChildren<Renderer>()) Emit(r.material, Color.black); presses.RemoveAt(i); }
            }
            var exp = expertGuide ? M.Expected() : null;
            foreach (var kv in btnNode)
            {
                if (presses.Any(p => p.o == kv.Value)) continue;
                bool hi = kv.Key == exp && (blink % 1f < 0.6f);
                bool hov = kv.Key == hoverBtn;
                var col = hi ? new Color(0.2f, 0.8f, 1f) * 0.9f : hov ? Color.white * 0.35f : Color.black;
                foreach (var r in kv.Value.GetComponentsInChildren<Renderer>()) Emit(r.material, col);
            }
            if (flashT > 0) flashT -= dt;
        }

        void ApplyPose(bool snap)
        {
            float dt = Time.deltaTime;
            bool flame = M.B("flame_present");
            bool piercing = M.B("piercing_active") && !M.B("pierce_complete");
            bool wantPark = !M.B("conditions_applied");
            bool cutting = M.F("path_progress") > 0f || M.B("cutting_active");
            bool shutting = M.CuttingComplete || M.Phase != "";

            // ---- 토치 높이: 원점·이동 중 상승 → (S2 정렬 후) 점화 높이 → (S4) 예열 높이 → (S5 천공 중) 상승 → (T7 관통) 절단 높이
            float gap;
            if (wantPark || !aligned) gap = baseGap;
            else if (!flame) gap = shutting ? baseGap : ignitionGapM;
            else if (!M.B("preheat_oxygen_opened")) gap = ignitionGapM;
            else if (piercing) gap = pierceGapM;
            else if (M.B("pierce_complete") || M.B("cutting_active") || M.CuttingComplete) gap = cutGapM;
            else gap = preheatGapM;
            float tLift = gap - baseGap;      // 모델 기본 자세 대비 상하 이동량 (음수 = 하강)
            curLift = snap ? tLift : Mathf.MoveTowards(curLift, tLift, torchSpeed * dt);

            float tFlame = M.B("preheat_oxygen_opened") ? 1f : (M.B("fuel_gas_opened") && flame ? 0.45f : 0f);
            float tCore = M.B("cutting_oxygen_opened") ? 1f : 0f;
            float tGlow = M.B("cutting_oxygen_opened") ? (piercing ? 1.8f : 1f) : 0f;
            float tHeat = M.B("preheating_active") ? Mathf.Clamp01(M.PreheatElapsed / Mathf.Max(1f, M.F("preheat_time"))) : (M.B("preheat_ready") && flame ? 1f : 0f);
            float a = snap ? 1f : Mathf.Clamp01(dt * 7f);
            curFlame += (tFlame - curFlame) * a; curCore += (tCore - curCore) * a; curGlow += (tGlow - curGlow) * a; curHeat += (tHeat - curHeat) * a;

            foreach (var t in new[] { torch1, torch2 })
                if (t && t.parent) t.localPosition = baseLocal[t] + t.parent.InverseTransformVector(Vector3.up * curLift);
            // The old solid FBX flame meshes otherwise overlap the soft radiance layers.
            Scale(fxFlame, flameFx == null ? curFlame : 0f);
            Scale(fxCore, flameFx == null ? curCore : 0f);
            Scale(fxGlow, flameFx == null ? curGlow : 0f);

            if (!hasCutPath) { aligned = !wantPark; return; }

            if (cutting)
            {   // 원형 경로: 진행률만큼 갠트리(주행)·캐리지(횡행)를 합성해 토치를 원 위에 둔다
                float k = snap ? 1f : Mathf.Clamp01(dt * 10f);
                var goal = CirclePt(aStart + M.F("path_progress") / 100f * Mathf.PI * 2f);
                MoveTorchXZ(goal, k, float.MaxValue);
            }
            else
            {   // S0·S1 원점(대기) ↔ S2 가공 시작점: 토치를 올린 상태에서 일정 속도로 이동 → 도착 후 정렬 완료
                var goal = wantPark ? parkTorchW : startTorchW;
                var e = goal - torch1.position; e.y = 0;
                bool at = e.magnitude < 0.002f;
                if (snap) MoveTorchXZ(goal, 1f, float.MaxValue);
                else if (!at && curLift > -0.005f) MoveTorchXZ(goal, 1f, travelSpeed * dt);
                aligned = !wantPark && (at || snap);
                if (aligned && !alignFlashed && !snap) { alignFlashed = true; Flash("시작점 정렬 완료 — 토치를 점화 높이로 내립니다. 다음: 점화(点火)"); }
                if (wantPark) alignFlashed = false;
            }

            if (heatDisk)
            {
                heatDisk.gameObject.SetActive(flameFx == null && curHeat > 0.02f);
                var tp = torch1.position; tp.y = plateTop + 0.0004f; heatDisk.transform.position = tp;
                var col = Color.Lerp(new Color(0.35f, 0.05f, 0.02f), new Color(1f, 0.25f, 0.2f), curHeat);
                heatDisk.material.color = col; if (heatDisk.material.HasProperty("_BaseColor")) heatDisk.material.SetColor("_BaseColor", col);
            }
        }

        /// <summary>토치(노즐) 수평 위치를 goal 로: 레일 방향은 갠트리, 횡행 방향은 캐리지(토치 2개 함께)로 움직인다</summary>
        void MoveTorchXZ(Vector3 goal, float k, float maxStep)
        {
            var e = goal - torch1.position; e.y = 0;
            float ez = Mathf.Clamp(Vector3.Dot(e, axZ) * k, -maxStep, maxStep);
            float ex = Mathf.Clamp(Vector3.Dot(e, axX) * k, -maxStep, maxStep);
            gantry.position += axZ * ez;
            var dx = axX * ex;
            assy1.position += dx; if (assy2) assy2.position += dx;
        }

        void StageFxTick(float dt)
        {
            workAudio?.Tick(M.B("flame_present"), M.B("preheat_oxygen_opened"), M.B("cutting_oxygen_opened"),
                M.B("piercing_active") && !M.B("pierce_complete"), M.B("cutting_active") && M.B("motion_running"), workSoundVolume);
            if (wscreen != null) { wscreen.Set(ScreenText()); if (Camera.main) wscreen.Tick(Camera.main.transform.position); }
            if (!hasCutPath) return;
            var tip = TorchTip(); var onPlate = new Vector3(tip.x, plateTop, tip.z);
            if (flameFx != null)
                flameFx.Tick(tip, plateTop, M.B("flame_present") && !M.B("preheat_oxygen_opened"), M.B("flame_present") && M.B("preheat_oxygen_opened"),
                             M.B("cutting_oxygen_opened"), M.B("cutting_oxygen_opened") && (M.B("pierce_complete") || M.B("cutting_active")), flameVisualScale, flameBrightness, oxygenFlowVisibility);
            bool s2 = M.B("conditions_applied") && !M.B("flame_present") && !M.CuttingComplete && M.Phase == "";
            if (alignRing) alignRing.gameObject.SetActive(s2);
            if (laserLine)
            {   // 정렬용 레이저 포인터: 토치에서 강판으로
                laserLine.gameObject.SetActive(s2);
                if (s2) { laserLine.SetPosition(0, tip); laserLine.SetPosition(1, onPlate + Vector3.up * 0.0008f); }
            }
            if (preheatRing)
            {
                bool ph = M.B("preheating_active") && M.B("flame_present");
                float k = M.B("preheat_ready") ? 1f : Mathf.Clamp01(M.PreheatElapsed / Mathf.Max(1f, M.F("preheat_time")));
                preheatRing.gameObject.SetActive(ph);
                if (ph)
                {
                    var c = M.B("preheat_ready") ? new Color(0.3f, 1f, 0.4f) : new Color(1f, 0.55f, 0.1f);
                    preheatRing.material.color = c; preheatRing.startColor = preheatRing.endColor = c;
                    int n = Mathf.Max(2, Mathf.CeilToInt(48 * k) + 1); preheatRing.positionCount = n;
                    for (int i = 0; i < n; i++) { float a = Mathf.PI * 0.5f - k * Mathf.PI * 2f * i / (n - 1); preheatRing.SetPosition(i, onPlate + axX * (0.045f * Mathf.Cos(a)) + axZ * (0.045f * Mathf.Sin(a)) + Vector3.up * 0.001f); }
                }
            }
            if (pierceHole) pierceHole.gameObject.SetActive(M.B("pierce_complete") || M.F("path_progress") > 0f);
            if (sparks != null)
            {
                // Presentation only: retain the piercing spray until the operator closes cutting oxygen.
                bool cuttingSpray = M.B("cutting_oxygen_opened") && M.B("flame_present");
                bool preheatSpray = M.B("preheat_oxygen_opened") && M.B("flame_present") && !cuttingSpray;
                bool ignitionEmbers = M.B("flame_present") && !M.B("preheat_oxygen_opened") && !cuttingSpray;
                bool cuttingNow = M.B("cutting_active") && M.B("motion_running") && M.B("cutting_oxygen_opened");
                if (cuttingSpray) sparks.Emit(onPlate + Vector3.up * 0.002f, 110f, dt, Vector3.up, 0.9f, 2.2f, 0.7f);
                if (preheatSpray) sparks.Emit(onPlate + Vector3.up * 0.002f, 48f, dt, Vector3.up, 1.1f, 0.85f, 0.45f);
                if (ignitionEmbers) sparks.Emit(tip, 18f, dt, Vector3.up, 0.8f, 0.45f, 0.3f);
                if (cuttingNow) sparks.Emit(onPlate - Vector3.up * 0.015f, 80f, dt, Vector3.down, 0.35f, 2.3f, 0.5f);   // 절단 중: 강판 아래로
                sparks.Tick(dt, plateTop - 0.7f);
            }
        }

        /// <summary>조작반(SF-2100C) 화면 내용 — 현장 화면처럼 영문 표기</summary>
        string ScreenText()
        {
            if (!M.B("control_enabled")) return "";
            if (enableT < 2.5f)
                return "<color=#7fd8ff>STARFIRE  SF-2100C</color>\nCNC CUTTING CONTROL\n\nSYSTEM BOOT ...\n" + WorldScreen.Bar(enableT / 2.5f, 24)
                    + "\nSERVO CHECK     " + (enableT > 1.2f ? "OK" : "..") + "\nGAS LINE CHECK  " + (enableT > 1.8f ? "OK" : "..") + "\nTORCH HEIGHT    " + (enableT > 2.2f ? "OK" : "..");
            var sb = new System.Text.StringBuilder();
            sb.Append("<color=#7fd8ff>SF-2100C  AUTO  ").Append(stage).Append("</color>\n");
            if (M.Alarm == "ACTIVE")
                return sb.Append("\n<color=#ff5050>!! ALARM : BACKFIRE !!</color>\n\n1 CUT O2  OFF\n2 GAS     OFF\n3 STOP\n4 CAN (ACK)").ToString();
            if (!M.B("conditions_applied"))
                return sb.Append("PROGRAM : ----\nSTATUS  : READY\nPOSITION: HOME\n\n> F2  LOAD PROGRAM").ToString();
            sb.Append("PROGRAM : O1029_RING.NC\n");
            sb.Append("SPEED   : ").Append(M.F("cutting_speed").ToString("0")).Append(" mm/min\n");
            sb.Append("PREHEAT : ").Append(M.F("preheat_time").ToString("0")).Append(" s  PIERCE : ").Append(M.PierceDelay.ToString("0")).Append(" s\n");
            string ok = "<color=#66ff88>", end = "</color>", wait = "<color=#ffb347>";
            if (M.Phase != "")
            {
                sb.Append("SHUTDOWN: ").Append(M.Phase).Append("\n");
                sb.Append("CUT O2  : ").Append(M.B("cutting_oxygen_opened") ? wait + "OPEN" + end : ok + "CLOSED" + end).Append("\n");
                sb.Append("GAS     : ").Append(M.B("fuel_gas_opened") || M.B("preheat_oxygen_opened") ? wait + "OPEN" + end : ok + "CLOSED" + end).Append("\n");
                sb.Append("MOTION  : ").Append(M.B("motion_running") ? "RUN" : "STOP");
                return sb.ToString();
            }
            if (M.B("cutting_active") || M.CuttingComplete)
            {
                float pr = M.F("path_progress");
                sb.Append(M.CuttingComplete ? ok + "CUT COMPLETE  100 %" + end : "AUTO CUT : " + pr.ToString("0") + " %").Append("\n").Append(WorldScreen.Bar(pr / 100f, 24)).Append("\n");
                sb.Append("CUT O2  : ").Append(M.B("cutting_oxygen_opened") ? "OPEN" : "CLOSED").Append("   X/Y ").Append(M.B("motion_running") ? "RUN" : "STOP");
                if (M.CuttingComplete) sb.Append("\n> CUT O2 OFF");
                return sb.ToString();
            }
            if (M.B("piercing_active"))
            {
                if (!M.B("pierce_complete"))
                    return sb.Append(wait).Append("PIERCE  : ").Append(M.PierceElapsed.ToString("0.0")).Append(" / ").Append(M.PierceDelay.ToString("0")).Append(" s").Append(end)
                        .Append("\n").Append(WorldScreen.Bar(M.PierceElapsed / M.PierceDelay, 24)).Append("\nCUT O2  : OPEN   TORCH UP").ToString();
                return sb.Append(ok).Append("PIERCED - TORCH DOWN").Append(end).Append("\n\n> AUTO RUN (CUTTING)").ToString();
            }
            if (M.B("preheating_active"))
            {
                bool rd = M.B("preheat_ready");
                sb.Append(rd ? ok : wait).Append("PREHEAT : ").Append(M.PreheatElapsed.ToString("0.0")).Append(" / ").Append(M.F("preheat_time").ToString("0")).Append(" s").Append(end).Append("\n");
                sb.Append(WorldScreen.Bar(M.PreheatElapsed / Mathf.Max(1f, M.F("preheat_time")), 24)).Append("\n");
                return sb.Append(rd ? ok + "PREHEAT READY" + end + "\n> PIERCE" : "HEATING ...   (START/HOLD)").ToString();
            }
            if (M.B("flame_present"))
                return sb.Append("GAS     : ").Append(ok).Append("OPEN").Append(end).Append("   FLAME : ").Append(ok).Append("ON").Append(end).Append("\nTORCH   : IGNITION HEIGHT\n\n> PREHEAT O2").ToString();
            return sb.Append("ALIGN   : ").Append(aligned ? ok + "START POINT OK" + end : wait + "MOVING ..." + end)
                .Append("\nTORCH   : ").Append(aligned ? "IGNITION HEIGHT" : "UP").Append("\n\n> IGNITION").ToString();
        }

        void Scale(List<Transform> arr, float k) { foreach (var t in arr) { t.gameObject.SetActive(k > 0.02f); t.localScale = baseScale[t] * Mathf.Max(k, 0.001f); } }
        static void Emit(Material m, Color c)
        {
            if (m == null) return;
            if (c.maxColorComponent > 0.001f) m.EnableKeyword("_EMISSION");
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", c);
        }
        void SetLamp(List<Renderer> rs, bool on, Color col) { foreach (var r in rs) Emit(r.material, on ? col * 1.6f : Color.black); }
        void FlyTo(string v)
        {
            if (v == "screen" && wscreen != null) views["screen"] = wscreen.View(0.85f);   // 조작반은 갠트리와 함께 움직이므로 현재 위치로
            if (cam && views.TryGetValue(v, out var x)) cam.Set(x.t, x.d, x.yaw, x.pitch, true);
        }
        string Ko(string id) => id != null && btnById.TryGetValue(id, out var d) ? d.ko : id;
        void Flash(string s) { if (string.IsNullOrEmpty(s)) return; flashMsg = s; flashT = 4f; Debug.Log("[XRMemory] " + s); }
        void OnDisable() { workAudio?.Silence(); }
        void OnDestroy()
        {
            udp?.Dispose(); log?.Close(); workAudio?.Dispose(); flameFx?.Dispose(); sparks?.Dispose();
            foreach (var clip in new[] { clipOk, clipBad, clipBang, clipIgnite }) if (clip) Destroy(clip);
        }

        // ---------------- 화면(HUD) ----------------
        float S => Mathf.Clamp(Screen.height / 1080f, 0.6f, 2f);
        Rect leftR, rightR, bottomR, fieldR;
        bool OverHud(Vector2 mouse)
        {
            if (!showHud) return false;
#if UNITY_EDITOR
            if (MockupBleLink.SceneRecordingControls.Contains(mouse)) return true;
#endif
            var p = new Vector2(mouse.x, Screen.height - mouse.y) / S;
            return leftR.Contains(p) || rightR.Contains(p) || bottomR.Contains(p) || (showField && fieldR.Contains(p));
        }

        GUIStyle st(GUIStyle b, int size, FontStyle fs = FontStyle.Normal, Color? c = null)
        {
            var g = new GUIStyle(b) { fontSize = size, fontStyle = fs, wordWrap = true, richText = true };
            if (c.HasValue) g.normal.textColor = c.Value;
            return g;
        }

        static readonly Color Cyan = new Color(0.45f, 0.85f, 1f), Ok = new Color(0.45f, 1f, 0.55f), Warn = new Color(1f, 0.75f, 0.3f), Bad = new Color(1f, 0.45f, 0.45f);

        void OnGUI()
        {
            GUI.matrix = Matrix4x4.Scale(new Vector3(S, S, 1f));
            try { DrawHud(); }
            finally
            {
#if UNITY_EDITOR
                if (showHud) MockupBleLink.SceneRecordingControls.Draw();
#endif
            }
        }

        void DrawHud()
        {
            float W = Screen.width / S, H = Screen.height / S;
            if (!showHud) { if (!studio) GUI.Label(new Rect(10, 10, 400, 24), "H: 화면 표시"); return; }
            if (studio) { StudioGUI(W, H); return; }
            var lab = st(GUI.skin.label, 13); var small = st(GUI.skin.label, 12); var big = st(GUI.skin.label, 19, FontStyle.Bold, Color.white);
            var head = st(GUI.skin.label, 14, FontStyle.Bold, Cyan); var btn = st(GUI.skin.button, 13); btn.alignment = TextAnchor.MiddleLeft;
            var exp = M.Expected();

            // ===== 왼쪽: 상태·SCREEN_1·조작 =====
            leftR = new Rect(8, 8, 410, H - 230);
            GUI.Box(leftR, "");
            GUILayout.BeginArea(new Rect(18, 14, 390, H - 240));
            GUILayout.Label("XRMemory 산소절단 시스템 v0.3  ·  STARFIRE SF-2100C  ·  10/29 신원스틸", small);
            controlScroll = GUILayout.BeginScrollView(controlScroll);
            GetComponent<MockupBleLink.BleRawReceiver>()?.DrawStatus();
            var stKo = ProcedureMachine.StateKo.TryGetValue(M.State, out var sk) ? sk : "";
            GUILayout.Label($"{M.State}  {stKo}{(M.Phase.StartsWith("E") || M.Phase == "ESD" ? "  ·  종료 " + M.Phase : "")}{(M.Alarm == "ACTIVE" ? "  ·  <color=#ff6666>알람</color>" : "")}", big);
            GUILayout.Label("SCREEN_1 화면 속성", head);
            GUILayout.BeginHorizontal();
            for (int col = 0; col < 2; col++)
            {
                GUILayout.BeginVertical(GUILayout.Width(190));
                for (int i = col * 8; i < col * 8 + 8; i++)
                {
                    var k = ProcedureMachine.Props[i]; var v = M.Get(k);
                    string vs = v == null ? "<color=#888888>null</color>" : v is bool bb ? (bb ? "<color=#66ff88>●  켜짐</color>" : "<color=#aaaaaa>○  꺼짐</color>") : $"<color=#ffd166>{ProcedureMachine.Fmt(v)}{(k == "cutting_speed" ? " mm/min" : k == "preheat_time" ? " s" : k == "path_progress" ? " %" : "")}</color>";
                    GUILayout.Label($"{ProcedureMachine.PropKo[k]}  {vs}", small);
                }
                GUILayout.EndVertical();
            }
            GUILayout.EndHorizontal();
            if (M.B("preheating_active") && !M.B("preheat_ready"))
                GUILayout.Label($"<color=#ffb347>예열 진행 {M.PreheatElapsed:0.0} / {M.F("preheat_time"):0} s</color>  (Q 조기 종료 · W 연장, 최대 {M.PreheatMax:0}s)", lab);
            if (M.B("piercing_active") && !M.B("pierce_complete"))
                GUILayout.Label($"<color=#ffb347>천공 진행 {M.PierceElapsed:0.0} / {M.PierceDelay:0} s — 관통 대기</color>", lab);
            GUILayout.Space(4);
            GUILayout.Label(expertGuide ? (exp != null ? $"다음 조작(숙련자 기준): <b>{Ko(exp)}</b>" : "다음 조작: 화면 표시 확인 대기") : " ", lab);
            string lastGroup = "";
            foreach (var b in map.buttons)
            {
                if (b.group != lastGroup)
                {
                    lastGroup = b.group;
                    GUILayout.Label(b.group == "NORMAL" ? "정상 절차 (TR_T1~T8)" : b.group == "PREHEAT" ? "예열 판단 (T5)" : b.group == "END" ? "종료 절차 (E1~E4)" : "알람·비상", head);
                }
                var c = GUI.backgroundColor;
                if (expertGuide && b.button_id == exp) GUI.backgroundColor = new Color(0.4f, 0.85f, 1f);
                if (GUILayout.Button($"[{ButtonKey(b)}] {b.ko}   <size=11><color=#bbbbbb>{b.physical}</color></size>", btn, GUILayout.Height(24))) Press(b.button_id, "GUI");
                GUI.backgroundColor = c;
            }
            if (map.signals != null)
            {
                GUILayout.BeginHorizontal();
                foreach (var s in map.signals) if (GUILayout.Button($"[{s.key}] {s.ko}", st(GUI.skin.button, 11), GUILayout.Height(22))) Signal(s, "GUI");
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            // ===== 오른쪽: 대본 가이드 =====
            rightR = new Rect(W - 478, 8, 470, H - 230);
            GUI.Box(rightR, "");
            GUILayout.BeginArea(new Rect(W - 468, 14, 450, H - 240));
            var gk = M.GuideKey();
            GUILayout.Label("촬영 대본 가이드 (2026-10-29 공유본)", small);
            if (stepByKey.TryGetValue(gk, out var step))
            {
                GUILayout.Label($"{step.title}", big);
                guideScroll = GUILayout.BeginScrollView(guideScroll);
                if (stepByKey.TryGetValue("S0", out var s0) && gk == "S1")
                    foreach (var l in s0.lines) GuideLine(l, small);
                foreach (var l in step.lines) GuideLine(l, lab);
                GUILayout.EndScrollView();
            }
            GUILayout.Space(4);
            GUILayout.Label("판단 이유(Why) 기록 — 숙련자 판단 근거를 History 에 남깁니다", small);
            GUILayout.BeginHorizontal();
            whyText = GUILayout.TextField(whyText, GUILayout.Width(360));
            if (GUILayout.Button("기록", GUILayout.Width(70)) && whyText.Trim().Length > 0) { udp?.Send(log.Why(whyText.Trim())); whyText = ""; GUIUtility.keyboardControl = 0; }
            GUILayout.EndHorizontal();
            GUILayout.Label("T 자동 시연 · D 현장 데이터 · M 스튜디오 · C 카메라 자동 · L 영상 단계 연동 · G 안내 · V 시점 · Shift+R 새 세션 · H 숨김 · F11 전체화면\n우클릭 드래그 회전 · 휠 확대 · 가운데 드래그 이동", small);
            GUILayout.EndArea();

            // ===== 아래: 이벤트 History =====
            bottomR = new Rect(8, H - 214, W - 16, 206);
            GUI.Box(bottomR, "");
            GUILayout.BeginArea(new Rect(18, H - 208, W - 36, 196));
            GUILayout.Label($"이벤트 History (Before → Event → After → State) · 세션 {log.SessionId} · {log.FilePath} · UDP 수신 {udpListenPort} / 송신 {udpSendHost}:{udpSendPort}", small);
            histScroll = GUILayout.BeginScrollView(histScroll);
            for (int i = log.Recent.Count - 1; i >= 0; i--)
            {
                var l = log.Recent[i];
                GUILayout.Label(l.Contains("거부") ? $"<color=#ff7777>{l}</color>" : l.Contains("EV_ALARM") ? $"<color=#ffb347>{l}</color>" : l, small);
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            if (showField) FieldWindow(W, H, lab, small, head);

            if (!string.IsNullOrEmpty(hoverBtn) && btnById.TryGetValue(hoverBtn, out var hb))
                GUI.Label(new Rect(InputCompat.MousePos.x / S + 14, (Screen.height - InputCompat.MousePos.y) / S - 10, 360, 24), $"{hb.ko} · {hb.physical} ({hoverBtn})", st(GUI.skin.box, 13));
            if (flashT > 0) GUI.Box(new Rect(W / 2 - 330, showField ? H - 270 : 14, 660, 40), flashMsg, st(GUI.skin.box, 15, FontStyle.Bold));
            if (!string.IsNullOrEmpty(modelWarning)) GUI.Box(new Rect(W / 2 - 300, 60, 600, 40), modelWarning, st(GUI.skin.box, 13));
            if (autoDemo) GUI.Label(new Rect(W / 2 - 80, 56, 200, 26), "<color=#66ccff>● 자동 시연 중 (T 종료)</color>", st(GUI.skin.label, 15, FontStyle.Bold));
        }

        // ===== 스튜디오(대형화면) 화면: 장면 중심, 단계 배너·진행 막대·장비 상태·현장 영상 PiP =====
        void StudioGUI(float W, float H)
        {
            leftR = rightR = bottomR = fieldR = new Rect(0, 0, 0, 0);
            var gk = M.GuideKey(); var exp = M.Expected();
            stepByKey.TryGetValue(gk, out var step);
            float bw = Mathf.Min(1180, W - 40), bx = (W - bw) / 2;
            Fill(new Rect(bx, 14, bw, 150), new Color(0.04f, 0.06f, 0.1f, 0.78f));
            Fill(new Rect(bx, 14, 8, 150), M.Alarm == "ACTIVE" ? Bad : Cyan);
            var stKo = ProcedureMachine.StateKo.TryGetValue(M.State, out var sk) ? sk : "";
            GUI.Label(new Rect(bx + 26, 20, bw - 40, 30), $"<color=#9fdcff>현재 {M.State} {stKo}{(M.Phase != "" ? " · 종료 " + M.Phase : "")}</color>   <size=15><color=#aaaaaa>STARFIRE SF-2100C 산소절단 · 2026-10-29 신원스틸 촬영 대본</color></size>", st(GUI.skin.label, 19));
            GUI.Label(new Rect(bx + 26, 50, bw - 40, 48), $"<b>{(step != null ? step.title : gk)}</b>", st(GUI.skin.label, 34, FontStyle.Normal, Color.white));
            string next;
            if (exp != null && btnById.TryGetValue(exp, out var bd)) next = $"다음 조작 ▶ <b><color=#66e0ff>{bd.ko}</color></b>   <color=#cccccc>{bd.physical}</color>   <size=16><color=#888888>[{ButtonKey(bd)}]</color></size>";
            else if (M.B("preheating_active") && !M.B("preheat_ready")) next = "<color=#ffb347>예열 중 — 강판이 밝은 체리색이 될 때까지 대기</color>";
            else if (M.B("piercing_active") && !M.B("pierce_complete")) next = "<color=#ffb347>천공 중 — 관통(토치 하강 신호) 대기</color>";
            else if (M.B("cutting_active")) next = "<color=#ffb347>자동 절단 진행 — 경로·불꽃 상태 관찰</color>";
            else next = "";
            GUI.Label(new Rect(bx + 26, 100, bw - 40, 30), next, st(GUI.skin.label, 22));
            // 진행 막대 (예열·천공·절단)
            float k = -1; string lab = "";
            if (M.B("preheating_active") && !M.B("piercing_active")) { k = M.PreheatElapsed / Mathf.Max(1f, M.F("preheat_time")); lab = $"예열 {M.PreheatElapsed:0.0}/{M.F("preheat_time"):0}s"; }
            else if (M.B("piercing_active") && !M.B("pierce_complete")) { k = M.PierceElapsed / M.PierceDelay; lab = $"천공 {M.PierceElapsed:0.0}/{M.PierceDelay:0}s"; }
            else if (M.B("cutting_active") || M.CuttingComplete) { k = M.F("path_progress") / 100f; lab = $"절단 {M.F("path_progress"):0}%"; }
            if (k >= 0)
            {
                var r = new Rect(bx + 26, 136, bw - 200, 16);
                Fill(r, new Color(1, 1, 1, 0.15f)); Fill(new Rect(r.x, r.y, r.width * Mathf.Clamp01(k), r.height), k >= 1f ? Ok : Warn);
                GUI.Label(new Rect(r.xMax + 12, 130, 160, 26), lab, st(GUI.skin.label, 17, FontStyle.Bold, Color.white));
            }

            // 장비 상태 표시등 (왼쪽 아래)
            var lamps = new (string ko, bool on, Color c)[] {
                ("제어", M.B("control_enabled"), Ok), ("조건", M.B("conditions_applied"), Ok), ("연료가스", M.B("fuel_gas_opened"), Warn), ("불꽃", M.B("flame_present"), Warn),
                ("예열산소", M.B("preheat_oxygen_opened"), Warn), ("예열완료", M.B("preheat_ready"), Ok), ("절단산소", M.B("cutting_oxygen_opened"), Bad), ("관통", M.B("pierce_complete"), Ok), ("주행", M.B("motion_running"), Ok) };
            float ly = H - 70, lx = 20;
            Fill(new Rect(10, ly - 8, lamps.Length * 98 + 20, 56), new Color(0.04f, 0.06f, 0.1f, 0.7f));
            foreach (var l in lamps)
            {
                Fill(new Rect(lx, ly + 2, 16, 16), l.on ? l.c : new Color(0.3f, 0.3f, 0.3f));
                GUI.Label(new Rect(lx + 20, ly - 2, 80, 24), l.ko, st(GUI.skin.label, 15, FontStyle.Normal, l.on ? Color.white : new Color(0.6f, 0.6f, 0.6f)));
                lx += 98;
            }
            GUI.Label(new Rect(20, ly + 22, 1100, 22), "<color=#888888>M 운영 화면 · F11 전체화면 · C 카메라 자동 " + (autoCam ? "켬" : "끔") + " · P 현장 영상 · T 자동 시연 · Shift+R 새 세션 · H 숨김</color>", st(GUI.skin.label, 13));

            // 10/29 현장 영상 PiP (오른쪽 아래)
            if (pip && field != null)
            {
                float pw = Mathf.Min(560, W * 0.3f), ph = pw * 9f / 16f, px = W - pw - 16, py = H - ph - 46;
                Fill(new Rect(px - 6, py - 30, pw + 12, ph + 40), new Color(0.04f, 0.06f, 0.1f, 0.8f));
                var src = field.Src;
                GUI.Label(new Rect(px, py - 28, pw, 24), $"<color=#9fdcff>10/29 신원스틸 현장</color> · {src?.ko} · {FieldData.FmtTime(field.VideoTime)}", st(GUI.skin.label, 14));
                GUI.DrawTexture(new Rect(px, py, pw, ph), field.rt != null ? (Texture)field.rt : Texture2D.blackTexture, ScaleMode.ScaleToFit);
                if (!field.Ready) GUI.Label(new Rect(px + 10, py + ph / 2 - 20, pw - 20, 50), string.IsNullOrEmpty(field.status) ? "P: 현장 영상" : field.status, st(GUI.skin.label, 13, FontStyle.Bold, Warn));
            }
            if (flashT > 0) GUI.Box(new Rect(W / 2 - 420, 176, 840, 44), flashMsg, st(GUI.skin.box, 18, FontStyle.Bold));
            if (autoDemo) GUI.Label(new Rect(bx + bw - 230, 20, 220, 26), "<color=#66ccff>● 자동 시연 중</color>", st(GUI.skin.label, 16, FontStyle.Bold));
            if (!string.IsNullOrEmpty(hoverBtn) && btnById.TryGetValue(hoverBtn, out var hb))
                GUI.Label(new Rect(InputCompat.MousePos.x / S + 14, (Screen.height - InputCompat.MousePos.y) / S - 10, 380, 26), $"{hb.ko} · {hb.physical}", st(GUI.skin.box, 15));
        }

        void GuideLine(ScriptLine l, GUIStyle s)
        {
            string c = l.tag.Contains("판단") ? "#ffd166" : l.tag.Contains("조작") ? "#66ccff" : l.tag.Contains("동작") && !l.tag.Contains("결과") ? "#ff9f66" : l.tag.Contains("결과") ? "#7dff9a" : "#dddddd";
            GUILayout.Label($"<color={c}><b>[{l.tag}]</b></color> {l.text}", s);
            GUILayout.Space(2);
        }

        // ===== 현장 데이터 창 (10/29 영상 + IMU + 북마크) =====
        void FieldWindow(float W, float H, GUIStyle lab, GUIStyle small, GUIStyle head)
        {
            float fw = Mathf.Min(760, W - 920), x = (W - fw) / 2; if (fw < 420) { fw = 420; x = W - 478 - fw - 6; }
            float vh = fw * 9f / 16f;
            fieldR = new Rect(x, 8, fw, vh + 250);
            GUI.Box(fieldR, "");
            var src = field.Src;
            GUI.Label(new Rect(x + 10, 12, fw - 20, 22), $"<b>현장 데이터</b> · {field.cfg?.visit}", st(GUI.skin.label, 13, FontStyle.Normal, Cyan));
            var vr = new Rect(x + 10, 36, fw - 20, vh - 10);
            GUI.DrawTexture(vr, field.rt != null ? (Texture)field.rt : Texture2D.blackTexture, ScaleMode.ScaleToFit);
            if (!field.Ready) GUI.Label(new Rect(vr.x + 10, vr.y + vr.height / 2 - 20, vr.width - 20, 60), field.status, st(GUI.skin.label, 13, FontStyle.Bold, Warn));

            float y = 36 + vh - 4;
            GUILayout.BeginArea(new Rect(x + 10, y, fw - 20, 250));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("◀", GUILayout.Width(30))) field.Open(field.sourceIdx - 1);
            GUILayout.Label($"{field.sourceIdx + 1}/{field.cfg?.sources?.Length ?? 0}  {src?.ko}", lab, GUILayout.Width(fw - 120));
            if (GUILayout.Button("▶", GUILayout.Width(30))) field.Open(field.sourceIdx + 1);
            GUILayout.EndHorizontal();

            double len = field.Length;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(field.Playing ? "❚❚ 일시정지" : "▶ 재생", GUILayout.Width(90))) field.TogglePlay();
            if (GUILayout.Button("-10s", GUILayout.Width(50))) field.Seek(field.VideoTime - 10);
            if (GUILayout.Button("+10s", GUILayout.Width(50))) field.Seek(field.VideoTime + 10);
            foreach (var sp in new[] { 1f, 2f, 4f }) if (GUILayout.Button($"x{sp:0}", GUILayout.Width(40))) field.Speed(sp);
            GUILayout.Label($"{FieldData.FmtTime(field.VideoTime)} / {FieldData.FmtTime(len)}", lab, GUILayout.Width(130));
            autoMark = GUILayout.Toggle(autoMark, "조작 시 북마크", GUILayout.Width(110));
            fieldLink = GUILayout.Toggle(fieldLink, "단계 연동", GUILayout.Width(80));
            GUILayout.EndHorizontal();
            GUILayout.EndArea();

            // 타임라인: IMU 움직임 세기 띠 + 북마크 눈금 + 재생 위치
            var tl = new Rect(x + 10, y + 56, fw - 20, 26);
            GUI.Box(tl, "");
            if (len > 0)
            {
                if (src != null && src.imu && field.imu != null && field.imu.Count > 0)
                {
                    int cols = (int)tl.width;
                    for (int c = 0; c < cols; c += 2)
                    {
                        int i = field.imu.Index((float)(len * c / cols) + src.imu_offset_s);
                        float m = Mathf.Clamp01(field.imu.motion[i] / (field.imu.maxMotion * 0.5f));
                        var h = tl.height * m;
                        Fill(new Rect(tl.x + c, tl.yMax - h, 2, h), new Color(0.3f, 0.75f, 1f, 0.7f));
                    }
                }
                foreach (var mk in field.marks.marks.Where(m => src != null && m.source == src.id))
                    Fill(new Rect(tl.x + (float)(mk.t / len) * tl.width - 1, tl.y, 2, tl.height), Warn);
                Fill(new Rect(tl.x + (float)(field.VideoTime / len) * tl.width - 1, tl.y - 3, 3, tl.height + 6), Color.white);
                var ev = Event.current;
                if ((ev.type == EventType.MouseDown || ev.type == EventType.MouseDrag) && tl.Contains(ev.mousePosition))
                { field.Seek(len * (ev.mousePosition.x - tl.x) / tl.width); ev.Use(); }
            }

            // IMU 값 + 북마크 목록
            GUILayout.BeginArea(new Rect(x + 10, y + 86, fw - 20, 160));
            int ii = field.ImuIndexNow();
            if (ii >= 0)
                GUILayout.Label($"Arc 3 머리 IMU · 숙임(pitch) {field.imu.pitch[ii]:0}°  돌림(yaw) {field.imu.yaw[ii]:0}°  기울임(roll) {field.imu.roll[ii]:0}°  · 움직임 {field.imu.motion[ii]:0.00}  · 각속도 {field.imu.gyro[ii]:0.00} rad/s", small);
            else GUILayout.Label(src != null && !src.imu ? "이 영상에는 IMU 가 없습니다 (Arc 3 영상만 머리 IMU 동기화)" : "", small);
            GUILayout.BeginHorizontal();
            GUILayout.Label("현재 시각에 단계 표시:", small, GUILayout.Width(120));
            foreach (var k in new[] { "S0", "TR_T1", "TR_T2", "TR_T3", "TR_T4", "T5", "TR_T6", "T7", "TR_T8", "T9", "E1" })
                if (GUILayout.Button(k, st(GUI.skin.button, 10), GUILayout.Width(44))) field.AddMark(k, null, "수동 표시");
            GUILayout.EndHorizontal();
            var mine = field.marks.marks.Where(m => src != null && m.source == src.id).ToList();
            GUILayout.Label($"북마크 {mine.Count}개 (클릭: 이동 · ×: 삭제) — {System.IO.Path.GetFileName("xrmemory_field_bookmarks.json")}", small);
            GUILayout.BeginHorizontal();
            int shown = 0;
            foreach (var m in mine)
            {
                if (shown++ >= 8) break;
                if (GUILayout.Button($"{FieldData.FmtTime(m.t)} {m.step}", st(GUI.skin.button, 10), GUILayout.Width(88))) field.Seek(m.t);
                if (GUILayout.Button("×", st(GUI.skin.button, 10), GUILayout.Width(18))) { field.RemoveMark(m); break; }
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("Space 재생/정지 · ←/→ 10초(Shift 60초) · 영상을 보면서 같은 버튼을 누르면 그 시각이 단계 북마크와 History(field_ref)에 함께 남습니다.", small);
            GUILayout.EndArea();
        }

        static Texture2D white;
        static void Fill(Rect r, Color c)
        {
            if (white == null) { white = new Texture2D(1, 1); white.SetPixel(0, 0, Color.white); white.Apply(); }
            var old = GUI.color; GUI.color = c; GUI.DrawTexture(r, white); GUI.color = old;
        }

        // ---------------- 소리 ----------------
        static AudioClip Tone(float freq, float sec)
        {
            int sr = 44100, n = (int)(sr * sec); var d = new float[n];
            for (int i = 0; i < n; i++) d[i] = Mathf.Sin(2 * Mathf.PI * freq * i / sr) * 0.15f * (1f - (float)i / n);
            var c = AudioClip.Create("tone" + freq, n, 1, sr, false); c.SetData(d, 0); return c;
        }

        static AudioClip Noise(float sec)
        {
            int sr = 44100, n = (int)(sr * sec); var d = new float[n]; var rnd = new System.Random(7);
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / sr, env = Mathf.Exp(-t / 0.03f) * 0.9f + (t > 0.18f ? Mathf.Exp(-(t - 0.18f) / 0.03f) * 0.5f : 0f);
                d[i] = ((float)rnd.NextDouble() * 2f - 1f) * env;
            }
            var c = AudioClip.Create("bang", n, 1, sr, false); c.SetData(d, 0); return c;
        }

        static AudioClip Whoosh(float sec)
        {
            int sr = 44100, n = (int)(sr * sec); var d = new float[n]; var rnd = new System.Random(3); float lp = 0;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / sr, env = Mathf.Min(1f, t / 0.05f) * Mathf.Exp(-t / 0.25f) * 0.5f;
                lp += (((float)rnd.NextDouble() * 2f - 1f) - lp) * 0.15f; d[i] = lp * env * 2f;
            }
            var c = AudioClip.Create("ignite", n, 1, sr, false); c.SetData(d, 0); return c;
        }
    }
}
