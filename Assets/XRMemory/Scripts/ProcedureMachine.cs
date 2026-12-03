// XRMemory 정상절차 상태 모델 (S0~S6) — 「XRMemory 1차 촬영 대본(공유용)」 2. 단계별 정상 작업 표준 절차 / 4. 부록 전이표 그대로 구현
//  · 화면 속성 SCREEN_1 16종을 속성 단위로 관리한다 (bool 13 + float 3, 초기값 null)
//  · 전이(TR_T1~TR_T8)는 대본의 사전 조건(Before)을 그대로 검사하고, 통과하면 속성 변경 이벤트(EV_*)를 순서대로 낸다
//  · 내부 갱신 T5(예열 완료), T7(천공 완료), T9(경로 진행)는 시간 경과로 발생한다
//  · 종료 절차 E1~E4(3. 정상 종료 절차), 역화 등 이상 신호 대응(절단산소 → 예열가스 우선 차단)도 같은 방식으로 처리
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XRMemory
{
    /// <summary>속성 변경 1건 (History의 PROPERTY_CHANGE)</summary>
    public class PropChange
    {
        public string prop; public object from; public object to; public string ev;
    }

    /// <summary>사전 조건 검사 1건</summary>
    public class Check
    {
        public string prop; public object expect; public object actual; public bool ok;
    }

    /// <summary>버튼 누름·내부 갱신의 결과 (History 한 묶음)</summary>
    public class StepResult
    {
        public string id;                  // TR_T1 … / T5 / T7 / T9 / E1 … / REJECTED
        public string kind;                // TRANSITION / INTERNAL / SHUTDOWN / ALARM / REJECTED
        public string button;              // 누른 버튼 (내부 갱신은 null)
        public bool ok;
        public string stateFrom, stateTo;
        public List<Check> before = new List<Check>();
        public List<PropChange> changes = new List<PropChange>();
        public string reason;              // 거부 사유
        public Dictionary<string, object> screenBefore, screenAfter;
    }

    public class ProcedureMachine
    {
        // ---------- SCREEN_1 속성 (대본 1장 표 순서) ----------
        public static readonly string[] Props =
        {
            "control_enabled", "conditions_applied", "preheat_ready", "pierce_complete",
            "fuel_gas_opened", "preheat_oxygen_opened", "cutting_oxygen_opened", "motion_running", "flame_present",
            "process_idle", "preheating_active", "piercing_active", "cutting_active",
            "cutting_speed", "preheat_time", "path_progress"
        };

        public static readonly Dictionary<string, string> PropKo = new Dictionary<string, string>
        {
            { "control_enabled", "제어 활성" }, { "conditions_applied", "작업 조건 적용" }, { "preheat_ready", "예열 완료" },
            { "pierce_complete", "천공 완료" }, { "fuel_gas_opened", "연료가스 공급" }, { "preheat_oxygen_opened", "예열산소 공급" },
            { "cutting_oxygen_opened", "절단산소 공급" }, { "motion_running", "이송 진행" }, { "flame_present", "화염 있음" },
            { "process_idle", "공정 대기" }, { "preheating_active", "예열 진행" }, { "piercing_active", "천공 진행" },
            { "cutting_active", "자동절단 진행" }, { "cutting_speed", "절단 속도" }, { "preheat_time", "예열 시간" },
            { "path_progress", "경로 진행값" }
        };

        public static readonly Dictionary<string, string> StateKo = new Dictionary<string, string>
        {
            { "S0", "작업 시작 전" }, { "S1", "시스템 활성화" }, { "S2", "작업 조건 적용 완료" }, { "S3", "점화" },
            { "S4", "예열 진행" }, { "S5", "천공 진행" }, { "S6", "자동절단 진행" }
        };

        // ---------- 설정값 (조건 로드 시 반영) ----------
        public float CfgCuttingSpeed = 450f;     // mm/min
        public float CfgPreheatTime = 20f;       // 초 (예열 지연 Preheat Delay)
        public float PreheatMax = 150f;          // 예열 연장 상한(대본: 최대 150초)
        public float PreheatExtendStep = 15f;    // '일시정지' 1회 연장 폭
        public float PierceDelay = 5f;           // 천공 지연(관통·토치 하강까지)
        public float CutDuration = 40f;          // 경로 100% 까지 걸리는 시간(시연용)

        // ---------- 현재 값 ----------
        readonly Dictionary<string, object> p = new Dictionary<string, object>();
        public string State { get; private set; } = "S0";
        public string Phase { get; private set; } = "";        // 종료 절차 진행 표시 (E1~E4)
        public string Alarm { get; private set; } = "NONE";    // NONE / ACTIVE
        public string AlarmClass { get; private set; } = "";
        public float PreheatElapsed { get; private set; }
        public float PierceElapsed { get; private set; }
        public bool CuttingComplete { get; private set; }
        int lastProgressDecile;

        public ProcedureMachine() { Reset(); }

        public void Reset()
        {
            foreach (var k in Props) p[k] = null;      // S0: 초기 미설정(null)
            p["control_enabled"] = false;
            State = "S0"; Phase = ""; Alarm = "NONE"; AlarmClass = "";
            PreheatElapsed = 0; PierceElapsed = 0; CuttingComplete = false; lastProgressDecile = 0;
        }

        public object Get(string k) => p.TryGetValue(k, out var v) ? v : null;
        public bool B(string k) => Get(k) is bool b && b;
        public float F(string k) => Get(k) is float f ? f : 0f;
        public Dictionary<string, object> Snapshot() => Props.ToDictionary(k => k, k => p[k]);

        // ---------- 공통 도우미 ----------
        static bool Eq(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (a is float fa && b is float fb) return Math.Abs(fa - fb) < 1e-4f;
            return a.Equals(b);
        }

        void Set(StepResult r, string k, object v, string ev)
        {
            var old = p[k];
            if (Eq(old, v)) return;
            p[k] = v;
            r.changes.Add(new PropChange { prop = k, from = old, to = v, ev = ev });
        }

        /// <summary>사전 조건 검사. null 은 false 로 보지 않는다(대본: 미설정 상태는 별도)</summary>
        static Check C(Dictionary<string, object> s, string k, object expect)
        {
            var a = s[k];
            bool ok = Eq(a, expect) || (expect is bool eb && !eb && a == null && (k != "control_enabled"));
            return new Check { prop = k, expect = expect, actual = a, ok = ok };
        }

        StepResult Begin(string id, string kind, string button)
        {
            return new StepResult { id = id, kind = kind, button = button, stateFrom = State, screenBefore = Snapshot() };
        }

        StepResult Finish(StepResult r, string toState)
        {
            if (toState != null) State = toState;
            r.stateTo = State; r.screenAfter = Snapshot();
            return r;
        }

        StepResult Reject(StepResult r, string reason)
        {
            r.ok = false; r.kind = "REJECTED"; r.reason = reason; r.stateTo = State; r.screenAfter = Snapshot();
            return r;
        }

        // ---------- 전이 정의 (대본 4장 부록) ----------
        public static readonly Dictionary<string, string> ButtonTransition = new Dictionary<string, string>
        {
            { "BTN_SYSTEM_ACTIVATE", "TR_T1" }, { "BTN_LOAD_ALIGN", "TR_T2" }, { "BTN_IGNITION", "TR_T3" },
            { "BTN_PREHEAT_OXYGEN", "TR_T4" }, { "BTN_PIERCE_START", "TR_T6" }, { "BTN_AUTO_RUN", "TR_T8" },
            { "BTN_PREHEAT_FINISH", "T5" }, { "BTN_PREHEAT_EXTEND", "T5+" },
            { "BTN_CUTTING_OXYGEN_OFF", "E1" }, { "BTN_PREHEAT_GAS_OFF", "E2" }, { "BTN_STOP", "E3" },
            { "BTN_SYSTEM_DEACTIVATE", "E4" }, { "BTN_ALWAYS_SHUT", "ESD" }, { "BTN_ACK", "ACK" }
        };

        public StepResult Press(string button)
        {
            ButtonTransition.TryGetValue(button, out var id);
            var s = Snapshot();
            var r = Begin(id ?? "UNKNOWN", "TRANSITION", button);
            switch (button)
            {
                case "BTN_SYSTEM_ACTIVATE":
                    r.before.Add(C(s, "control_enabled", false));
                    if (State != "S0") r.before.Add(new Check { prop = "state", expect = "S0", actual = State, ok = false });
                    if (!r.before.All(c => c.ok)) return Reject(r, "제어가 이미 활성 상태입니다.");
                    Set(r, "control_enabled", true, "EV_SYSTEM_ENABLED");
                    // 사후 조건(After): 공정 대기·밸브·화염 초기화
                    foreach (var k in new[] { "conditions_applied", "preheat_ready", "pierce_complete", "fuel_gas_opened", "preheat_oxygen_opened",
                                               "cutting_oxygen_opened", "motion_running", "flame_present", "preheating_active", "piercing_active", "cutting_active" })
                        Set(r, k, false, "EV_SYSTEM_ENABLED");
                    Set(r, "process_idle", true, "EV_SYSTEM_ENABLED");
                    Set(r, "path_progress", 0f, "EV_SYSTEM_ENABLED");
                    r.ok = true; Phase = ""; CuttingComplete = false; lastProgressDecile = 0;
                    return Finish(r, "S1");

                case "BTN_LOAD_ALIGN":
                    r.before.Add(C(s, "control_enabled", true));
                    r.before.Add(C(s, "process_idle", true));
                    r.before.Add(C(s, "flame_present", false));
                    if (!r.before.All(c => c.ok)) return Reject(r, B("control_enabled") ? "공정 진행 중에는 조건을 다시 불러올 수 없습니다." : "제어가 비활성 상태입니다. 먼저 시스템을 활성화하십시오.");
                    Set(r, "conditions_applied", true, "EV_CONDITIONS_APPLIED");
                    Set(r, "cutting_speed", CfgCuttingSpeed, "EV_CONDITIONS_APPLIED");
                    Set(r, "preheat_time", CfgPreheatTime, "EV_CONDITIONS_APPLIED");
                    Set(r, "path_progress", 0f, "EV_CONDITIONS_APPLIED");
                    Set(r, "preheat_ready", false, "EV_CONDITIONS_APPLIED");
                    Set(r, "pierce_complete", false, "EV_CONDITIONS_APPLIED");
                    r.ok = true; CuttingComplete = false; lastProgressDecile = 0; Phase = "";
                    return Finish(r, "S2");

                case "BTN_IGNITION":
                    foreach (var c in new (string, object)[] { ("control_enabled", true), ("conditions_applied", true), ("fuel_gas_opened", false),
                        ("preheat_oxygen_opened", false), ("cutting_oxygen_opened", false), ("motion_running", false), ("flame_present", false),
                        ("process_idle", true), ("preheating_active", false), ("preheat_ready", false) })
                        r.before.Add(C(s, c.Item1, c.Item2));
                    if (Alarm == "ACTIVE") r.before.Add(new Check { prop = "alarm", expect = "NONE", actual = Alarm, ok = false });
                    if (!r.before.All(c => c.ok)) return Reject(r, FirstFail(r, "점화 조건이 갖춰지지 않았습니다."));
                    Set(r, "fuel_gas_opened", true, "EV_FUEL_GAS_OPEN");
                    Set(r, "flame_present", true, "EV_FLAME_IGNITED");
                    r.ok = true; Phase = "";
                    return Finish(r, "S3");

                case "BTN_PREHEAT_OXYGEN":
                    foreach (var c in new (string, object)[] { ("control_enabled", true), ("conditions_applied", true), ("fuel_gas_opened", true),
                        ("preheat_oxygen_opened", false), ("flame_present", true), ("cutting_oxygen_opened", false), ("motion_running", false),
                        ("process_idle", true), ("preheating_active", false), ("preheat_ready", false) })
                        r.before.Add(C(s, c.Item1, c.Item2));
                    if (!r.before.All(c => c.ok)) return Reject(r, FirstFail(r, "예열을 시작할 조건이 아닙니다."));
                    Set(r, "preheat_oxygen_opened", true, "EV_PREHEAT_OXYGEN_OPEN");
                    Set(r, "process_idle", false, "EV_PREHEAT_STARTED");
                    Set(r, "preheating_active", true, "EV_PREHEAT_STARTED");
                    PreheatElapsed = 0; r.ok = true;
                    return Finish(r, "S4");

                case "BTN_PREHEAT_FINISH":   // '시작' 키: 실제 가열 상태를 보고 예열 조기 종료
                    r.kind = "INTERNAL"; r.id = "T5";
                    r.before.Add(C(s, "preheating_active", true));
                    r.before.Add(C(s, "preheat_ready", false));
                    if (!r.before.All(c => c.ok)) return Reject(r, "예열 진행 중에만 조기 종료할 수 있습니다.");
                    Set(r, "preheat_ready", true, "EV_PREHEAT_READY");
                    r.reason = "operator_early_finish"; r.ok = true;
                    return Finish(r, null);

                case "BTN_PREHEAT_EXTEND":   // '일시정지' 키: 열량 부족 시 예열 시간 연장(최대 150초)
                    r.kind = "INTERNAL"; r.id = "T5+";
                    r.before.Add(C(s, "preheating_active", true));
                    r.before.Add(C(s, "preheat_ready", false));
                    if (!r.before.All(c => c.ok)) return Reject(r, "예열 진행 중에만 연장할 수 있습니다.");
                    var cur = F("preheat_time");
                    if (cur >= PreheatMax - 0.01f) return Reject(r, $"예열 시간은 최대 {PreheatMax:0}초까지 연장할 수 있습니다.");
                    Set(r, "preheat_time", Math.Min(PreheatMax, cur + PreheatExtendStep), "EV_PREHEAT_EXTENDED");
                    r.ok = true;
                    return Finish(r, null);

                case "BTN_PIERCE_START":
                    r.before.Add(C(s, "preheat_ready", true));
                    r.before.Add(C(s, "preheating_active", true));
                    r.before.Add(C(s, "cutting_oxygen_opened", false));
                    if (!r.before.All(c => c.ok))
                        return Reject(r, B("preheating_active") && !B("preheat_ready")
                            ? "예열 완료 전입니다. 인터록이 작동해 천공 명령이 거부되었습니다."
                            : FirstFail(r, "천공을 시작할 조건이 아닙니다."));
                    Set(r, "cutting_oxygen_opened", true, "EV_CUTTING_OXYGEN_OPEN");
                    Set(r, "preheating_active", false, "EV_PIERCE_STARTED");
                    Set(r, "piercing_active", true, "EV_PIERCE_STARTED");
                    PierceElapsed = 0; r.ok = true;
                    return Finish(r, "S5");

                case "BTN_AUTO_RUN":
                    r.before.Add(C(s, "pierce_complete", true));
                    r.before.Add(C(s, "piercing_active", true));
                    if (!r.before.All(c => c.ok))
                        return Reject(r, B("piercing_active") ? "천공 완료(관통) 전입니다. 이송을 시작하면 노즐 손상·절단 불량이 생깁니다." : FirstFail(r, "자동절단을 시작할 조건이 아닙니다."));
                    Set(r, "piercing_active", false, "EV_CUTTING_STARTED");
                    Set(r, "cutting_active", true, "EV_CUTTING_STARTED");
                    Set(r, "motion_running", true, "EV_CUTTING_STARTED");
                    lastProgressDecile = 0; r.ok = true;
                    return Finish(r, "S6");

                // ---------- 3. 정상 종료 절차 ----------
                case "BTN_CUTTING_OXYGEN_OFF":   // E1
                    r.kind = "SHUTDOWN";
                    r.before.Add(C(s, "cutting_oxygen_opened", true));
                    if (!r.before.All(c => c.ok)) return Reject(r, "절단산소가 이미 닫혀 있습니다.");
                    Set(r, "cutting_oxygen_opened", false, "EV_CUTTING_OXYGEN_CLOSED");
                    if (B("motion_running") || B("cutting_active") || B("piercing_active"))
                    {   // 절단 도중 긴급 차단: 이송 정지
                        Set(r, "motion_running", false, "EV_CUTTING_INTERRUPTED");
                        Set(r, "cutting_active", false, "EV_CUTTING_INTERRUPTED");
                        Set(r, "piercing_active", false, "EV_CUTTING_INTERRUPTED");
                        Set(r, "process_idle", true, "EV_CUTTING_INTERRUPTED");
                    }
                    Phase = "E1"; r.ok = true;
                    return Finish(r, null);

                case "BTN_PREHEAT_GAS_OFF":      // E2
                    r.kind = "SHUTDOWN";
                    r.before.Add(C(s, "cutting_oxygen_opened", false));
                    r.before.Add(new Check { prop = "fuel_gas_opened|preheat_oxygen_opened", expect = true, actual = B("fuel_gas_opened") || B("preheat_oxygen_opened"), ok = B("fuel_gas_opened") || B("preheat_oxygen_opened") });
                    if (!r.before.All(c => c.ok))
                        return Reject(r, B("cutting_oxygen_opened") ? "절단산소가 열려 있습니다. 절단산소를 먼저 차단해야 합니다(잔압·역류 방지)." : "예열가스가 이미 닫혀 있습니다.");
                    Set(r, "preheat_oxygen_opened", false, "EV_PREHEAT_GAS_CLOSED");
                    Set(r, "fuel_gas_opened", false, "EV_PREHEAT_GAS_CLOSED");
                    Set(r, "flame_present", false, "EV_FLAME_OUT");
                    if (B("preheating_active")) { Set(r, "preheating_active", false, "EV_FLAME_OUT"); Set(r, "process_idle", true, "EV_FLAME_OUT"); }
                    Phase = "E2"; r.ok = true;
                    return Finish(r, null);

                case "BTN_STOP":                 // E3
                    r.kind = "SHUTDOWN";
                    foreach (var c in new (string, object)[] { ("cutting_oxygen_opened", false), ("fuel_gas_opened", false), ("preheat_oxygen_opened", false), ("flame_present", false) })
                        r.before.Add(C(s, c.Item1, c.Item2));
                    r.before.Add(C(s, "control_enabled", true));
                    if (!r.before.All(c => c.ok)) return Reject(r, FirstFail(r, "밸브와 화염이 모두 차단된 뒤 정지합니다."));
                    foreach (var k in new[] { "motion_running", "preheating_active", "piercing_active", "cutting_active" }) Set(r, k, false, "EV_PROCESS_STOPPED");
                    Set(r, "process_idle", true, "EV_PROCESS_STOPPED");
                    Set(r, "preheat_ready", false, "EV_PROCESS_STOPPED");
                    Set(r, "pierce_complete", false, "EV_PROCESS_STOPPED");
                    Phase = "E3"; r.ok = true;
                    // 정지 후에는 작업 조건이 적용된 대기 상태(S2)로 돌아가 재점화·재작업이 가능하다
                    return Finish(r, B("conditions_applied") ? "S2" : "S1");

                case "BTN_SYSTEM_DEACTIVATE":    // E4
                    r.kind = "SHUTDOWN";
                    foreach (var c in new (string, object)[] { ("control_enabled", true), ("motion_running", false), ("cutting_oxygen_opened", false),
                        ("fuel_gas_opened", false), ("preheat_oxygen_opened", false), ("flame_present", false), ("process_idle", true) })
                        r.before.Add(C(s, c.Item1, c.Item2));
                    if (Alarm == "ACTIVE") r.before.Add(new Check { prop = "alarm", expect = "NONE", actual = Alarm, ok = false });
                    if (!r.before.All(c => c.ok)) return Reject(r, FirstFail(r, "완전 정지·밸브 폐쇄를 확인한 뒤 비활성화합니다."));
                    Set(r, "control_enabled", false, "EV_SYSTEM_DISABLED");
                    Phase = "E4"; CuttingComplete = false; r.ok = true;
                    return Finish(r, "S0");

                // ---------- 비상·알람 ----------
                case "BTN_ALWAYS_SHUT":          // 패널 [Always Shut]: 모든 밸브·이송 동시 차단
                    r.kind = "SHUTDOWN"; r.id = "ESD";
                    foreach (var k in new[] { "cutting_oxygen_opened", "preheat_oxygen_opened", "fuel_gas_opened", "flame_present", "motion_running",
                                               "preheating_active", "piercing_active", "cutting_active" })
                        if (p[k] != null) Set(r, k, false, "EV_ALWAYS_SHUT");
                    if (p["process_idle"] != null) Set(r, "process_idle", true, "EV_ALWAYS_SHUT");
                    r.ok = true; Phase = "ESD";
                    return Finish(r, null);

                case "BTN_ACK":
                    r.kind = "ALARM"; r.id = "ACK";
                    r.before.Add(new Check { prop = "alarm", expect = "ACTIVE", actual = Alarm, ok = Alarm == "ACTIVE" });
                    if (!r.before.All(c => c.ok)) return Reject(r, "확인할 알람이 없습니다.");
                    Alarm = "NONE"; AlarmClass = "";
                    r.changes.Add(new PropChange { prop = "alarm", from = "ACTIVE", to = "NONE", ev = "EV_ALARM_ACKNOWLEDGED" });
                    if (!CuttingComplete) Phase = "";      // 안정 상태 회복 → 알람 확인 후 재점화부터 작업 재개
                    r.ok = true;
                    return Finish(r, null);
            }
            return Reject(r, "정의되지 않은 버튼입니다.");
        }

        static string FirstFail(StepResult r, string fallback)
        {
            var f = r.before.FirstOrDefault(c => !c.ok);
            if (f == null) return fallback;
            var ko = PropKo.TryGetValue(f.prop, out var k) ? k : f.prop;
            return $"{fallback} ({ko}: 필요 {Fmt(f.expect)} / 현재 {Fmt(f.actual)})";
        }

        public static string Fmt(object v)
        {
            if (v == null) return "null";
            if (v is bool b) return b ? "true" : "false";
            if (v is float f) return f.ToString("0.##", CultureInfo.InvariantCulture);
            return v.ToString();
        }

        /// <summary>이상 신호(역화·화염 불안정·절단면 불량). 화염이 있을 때만 발생</summary>
        public StepResult Signal(string signalId, string cls)
        {
            var r = Begin(signalId, "ALARM", null);
            r.before.Add(C(Snapshot(), "flame_present", true));
            if (!r.before.All(c => c.ok)) return Reject(r, "화염이 없을 때는 역화·화염 이상이 발생하지 않습니다(이 구간 이상음은 제어기 경고음뿐).");
            Alarm = "ACTIVE"; AlarmClass = cls;
            r.changes.Add(new PropChange { prop = "alarm", from = "NONE", to = "ACTIVE", ev = "EV_ALARM_" + cls });
            r.ok = true;
            return Finish(r, null);
        }

        /// <summary>시간 경과에 따른 내부 갱신 T5·T7·T9. 발생한 갱신을 반환</summary>
        public List<StepResult> Tick(float dt)
        {
            var outList = new List<StepResult>();
            if (B("preheating_active") && !B("preheat_ready") && Alarm != "ACTIVE")
            {
                PreheatElapsed += dt;
                if (PreheatElapsed >= F("preheat_time"))
                {
                    var r = Begin("T5", "INTERNAL", null);
                    r.before.Add(C(Snapshot(), "preheating_active", true));
                    Set(r, "preheat_ready", true, "EV_PREHEAT_READY");
                    r.reason = "preheat_delay_elapsed"; r.ok = true;
                    outList.Add(Finish(r, null));
                }
            }
            if (B("piercing_active") && !B("pierce_complete") && B("cutting_oxygen_opened") && Alarm != "ACTIVE")
            {
                PierceElapsed += dt;
                if (PierceElapsed >= PierceDelay)
                {
                    var r = Begin("T7", "INTERNAL", null);
                    r.before.Add(C(Snapshot(), "piercing_active", true));
                    Set(r, "pierce_complete", true, "EV_PIERCE_COMPLETE");
                    r.reason = "torch_lowered_signal"; r.ok = true;
                    outList.Add(Finish(r, null));
                }
            }
            if (B("cutting_active") && B("motion_running") && B("cutting_oxygen_opened") && Alarm != "ACTIVE")
            {
                var prog = Math.Min(100f, F("path_progress") + 100f * dt / CutDuration);
                p["path_progress"] = prog;    // 연속 값은 매 프레임 기록하지 않고 10% 단위로 관측 이벤트를 남긴다
                int dec = (int)(prog / 10f);
                if (dec > lastProgressDecile && prog < 100f)
                {
                    lastProgressDecile = dec;
                    var r = Begin("T9", "INTERNAL", null);
                    r.changes.Add(new PropChange { prop = "path_progress", from = (dec - 1) * 10f, to = dec * 10f, ev = "EV_PROGRESS_VISIBLE" });
                    r.ok = true; outList.Add(Finish(r, null));
                }
                if (prog >= 100f)
                {
                    var r = Begin("T9", "INTERNAL", null);
                    p["path_progress"] = 100f;
                    r.changes.Add(new PropChange { prop = "path_progress", from = (lastProgressDecile) * 10f, to = 100f, ev = "EV_CUTTING_COMPLETE" });
                    Set(r, "cutting_active", false, "EV_CUTTING_COMPLETE");
                    Set(r, "motion_running", false, "EV_CUTTING_COMPLETE");
                    Set(r, "process_idle", true, "EV_CUTTING_COMPLETE");
                    CuttingComplete = true; r.reason = "path_100"; r.ok = true;
                    outList.Add(Finish(r, null));
                }
            }
            return outList;
        }

        /// <summary>숙련자 기준 다음 조작 (정상절차 + 종료 + 이상 대응)</summary>
        public string Expected()
        {
            if (Alarm == "ACTIVE")
            {   // 역화: 절단산소 최우선 → 예열가스 → 정지 → 알람 확인
                if (B("cutting_oxygen_opened")) return "BTN_CUTTING_OXYGEN_OFF";
                if (B("fuel_gas_opened") || B("preheat_oxygen_opened")) return "BTN_PREHEAT_GAS_OFF";
                if (B("motion_running") || !B("process_idle")) return "BTN_STOP";
                return "BTN_ACK";
            }
            if (!B("control_enabled")) return "BTN_SYSTEM_ACTIVATE";
            if (!B("conditions_applied")) return "BTN_LOAD_ALIGN";
            if (CuttingComplete || Phase == "E1" || Phase == "E2" || Phase == "E3" || Phase == "ESD")
            {
                if (B("cutting_oxygen_opened")) return "BTN_CUTTING_OXYGEN_OFF";
                if (B("fuel_gas_opened") || B("preheat_oxygen_opened")) return "BTN_PREHEAT_GAS_OFF";
                if (Phase != "E3") return "BTN_STOP";
                return "BTN_SYSTEM_DEACTIVATE";
            }
            if (!B("flame_present")) return "BTN_IGNITION";
            if (!B("preheat_oxygen_opened")) return "BTN_PREHEAT_OXYGEN";
            if (B("preheating_active") && !B("preheat_ready")) return null;      // T5 대기 (화면 예열 완료 확인)
            if (B("preheating_active") && B("preheat_ready")) return "BTN_PIERCE_START";
            if (B("piercing_active") && !B("pierce_complete")) return null;      // T7 대기
            if (B("piercing_active") && B("pierce_complete")) return "BTN_AUTO_RUN";
            if (B("cutting_active")) return null;                                // T9 진행 관측
            return null;
        }

        /// <summary>대본 가이드 표시용 "지금 해야 할" 단계 키. 현재 상태에서 다음으로 진행할 대본 단락을 고른다</summary>
        public string GuideKey()
        {
            if (Alarm == "ACTIVE") return "ALARM";
            if (Phase == "E1" || Phase == "E2" || Phase == "E3" || Phase == "ESD" || CuttingComplete) return "END";
            switch (State)
            {
                case "S0": return "S1";                       // S0 확인 후 시스템 활성화
                case "S1": return "S2";
                case "S2": return "S3";
                case "S3": return "S4";
                case "S4": return B("preheat_ready") ? "S5" : "T5";
                case "S5": return B("pierce_complete") ? "S6" : "T7";
                case "S6": return "T9";
            }
            return State;
        }
    }
}
