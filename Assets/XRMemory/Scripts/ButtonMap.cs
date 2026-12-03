// 버튼 정의: StreamingAssets/xrmemory_button_map.json 을 읽는다(없으면 내장 기본값).
// v0.2: 「XRMemory 1차 촬영 대본(2026-10-29)」의 논리 버튼(BTN_*)·물리 버튼 표기(点火/IGNITING 등)·전이(TR_T*) 기준
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace XRMemory
{
    [Serializable]
    public class ButtonDef
    {
        public string button_id;   // BTN_SYSTEM_ACTIVATE …
        public string node;        // 3D 모델 노드 이름
        public string logic_b;     // STARFIRE 논리 버튼 B1~B8
        public string panel_zone;
        public string ko;          // 한국어 이름
        public string physical;    // 실제 장비 버튼 표기 (F1, 点火 / IGNITING …)
        public string key;         // 키보드 단축키
        public string group;       // NORMAL / PREHEAT / END / ALARM
        public string transition;  // TR_T1 …
    }

    [Serializable]
    public class SignalDef
    {
        public string signal_id;
        public string @class;
        public string sound;
        public string ko;
        public string key;
    }

    [Serializable]
    public class ButtonMapFile
    {
        public string source;
        public string mapping_status;
        public ButtonDef[] buttons;
        public SignalDef[] signals;
    }

    public static class ButtonMap
    {
        public const string FileName = "xrmemory_button_map.json";

        public static ButtonMapFile Load()
        {
            var path = Path.Combine(Application.streamingAssetsPath, FileName);
            try
            {
                if (File.Exists(path))
                {
                    var f = JsonUtility.FromJson<ButtonMapFile>(File.ReadAllText(path));
                    if (f != null && f.buttons != null && f.buttons.Length > 0) return f;
                }
            }
            catch (Exception e) { Debug.LogWarning($"[XRMemory] 버튼 매핑 파일을 읽지 못해 기본값을 씁니다: {e.Message}"); }
            return Default();
        }

        public static ButtonMapFile Default()
        {
            return new ButtonMapFile
            {
                source = "built-in (촬영 대본 v1)",
                mapping_status = "proposed",
                buttons = new[]
                {
                    B("BTN_SYSTEM_ACTIVATE", "Key_F1", "B1", "시스템 활성화", "F1", "1", "NORMAL", "TR_T1"),
                    B("BTN_LOAD_ALIGN", "Key_F2", "B2", "조건 로드·정렬", "F2", "2", "NORMAL", "TR_T2"),
                    B("BTN_IGNITION", "Btn_Gas_ON", "B3", "점화", "点火 / IGNITING", "3", "NORMAL", "TR_T3"),
                    B("BTN_PREHEAT_OXYGEN", "Btn_Cut_Preheat", "B3", "예열 개시(예열산소)", "预热氧 / PRCTRL", "4", "NORMAL", "TR_T4"),
                    B("BTN_PREHEAT_FINISH", "Btn_Cycle_Start", "B8", "예열 조기 종료('시작' 키)", "시작 키", "Q", "PREHEAT", "T5"),
                    B("BTN_PREHEAT_EXTEND", "Btn_Cycle_Hold", "B8", "예열 연장('일시정지' 키)", "일시정지 키", "W", "PREHEAT", "T5"),
                    B("BTN_PIERCE_START", "Btn_Cut_Pierce", "B4", "천공 시작", "穿孔 / PREHEA", "5", "NORMAL", "TR_T6"),
                    B("BTN_AUTO_RUN", "Btn_Cut_Start", "B4", "자동절단", "切割氧起弧 / CUTTING", "6", "NORMAL", "TR_T8"),
                    B("BTN_CUTTING_OXYGEN_OFF", "Btn_Cut_Stop", "B5", "E1 절단산소 차단", "절단산소 차단", "7", "END", "E1"),
                    B("BTN_PREHEAT_GAS_OFF", "Btn_Gas_OFF", "B5", "E2 예열가스 차단", "예열가스 차단", "8", "END", "E2"),
                    B("BTN_STOP", "Btn_Jog_Stop", "B5", "E3 정지/리셋", "정지", "9", "END", "E3"),
                    B("BTN_SYSTEM_DEACTIVATE", "Btn_Power_OFF", "B7", "E4 시스템 비활성화", "시스템 비활성화", "0", "END", "E4"),
                    B("BTN_ACK", "Key_CAN", "B6", "알람 확인", "CAN", "A", "ALARM", "ACK"),
                    B("BTN_ALWAYS_SHUT", "Btn_EmergencyStop", "B5", "비상 전체 차단(Always Shut)", "Always Shut", "F8", "ALARM", "ESD"),
                },
                signals = new[]
                {
                    new SignalDef { signal_id = "SIG_A_BACKFIRE", @class = "A_BACKFIRE", sound = "펑·툭", ko = "역화음 (펑·툭)", key = "F5" },
                    new SignalDef { signal_id = "SIG_B_FLAME_UNSTABLE", @class = "B_FLAME_UNSTABLE", sound = "쉭·타닥타닥", ko = "화염 불안정음", key = "F6" },
                    new SignalDef { signal_id = "SIG_C_KERF_DEFECT", @class = "C_KERF_DEFECT", sound = "", ko = "커프 훼손·드로스", key = "F7" },
                }
            };
        }

        static ButtonDef B(string id, string node, string lb, string ko, string phys, string key, string grp, string tr)
            => new ButtonDef { button_id = id, node = node, logic_b = lb, ko = ko, physical = phys, key = key, group = grp, transition = tr };

        public static Dictionary<string, ButtonDef> ById(ButtonMapFile f)
        {
            var d = new Dictionary<string, ButtonDef>();
            foreach (var b in f.buttons) d[b.button_id] = b;
            return d;
        }
    }

    // ---------------- 대본 가이드 ----------------
    [Serializable] public class ScriptLine { public string tag; public string text; }
    [Serializable] public class ScriptStep { public string key; public string transition; public string title; public string button; public ScriptLine[] lines; }
    [Serializable] public class ScriptFile { public string source; public string version; public ScriptStep[] steps; }

    public static class ScriptGuide
    {
        public static ScriptFile Load()
        {
            var path = Path.Combine(Application.streamingAssetsPath, "xrmemory_script_v1.json");
            try { if (File.Exists(path)) return JsonUtility.FromJson<ScriptFile>(File.ReadAllText(path)); }
            catch (Exception e) { Debug.LogWarning("[XRMemory] 대본 파일을 읽지 못했습니다: " + e.Message); }
            return new ScriptFile { steps = new ScriptStep[0] };
        }
    }
}
