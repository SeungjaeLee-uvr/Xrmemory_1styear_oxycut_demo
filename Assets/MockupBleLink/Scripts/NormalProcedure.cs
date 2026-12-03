using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MockupBleLink
{
    // Ten keys cover the normal procedure and shutdown. Other keys remain raw input.
    public sealed class NormalProcedure : MonoBehaviour
    {
        public static readonly int[] Keys = { 45, 40, 13, 8, 14, 38, 9, 25, 5, 4 };
        public static readonly string[] ButtonIds = { "BTN_SYSTEM_ACTIVATE", "BTN_LOAD_ALIGN", "BTN_IGNITION", "BTN_PREHEAT_OXYGEN", "BTN_PIERCE_START", "BTN_AUTO_RUN", "BTN_CUTTING_OXYGEN_OFF", "BTN_PREHEAT_GAS_OFF", "BTN_STOP", "BTN_SYSTEM_DEACTIVATE" };
        public static readonly string[] Nodes = { "Key_F1", "Key_F2", "Btn_Aux1", "Btn_Cut_Preheat", "Btn_Cut_Pierce", "Btn_Cycle_Start", "Btn_Cut_Stop", "Btn_Gas_OFF", "Btn_Jog_Stop", "Btn_Power_OFF" };
        public static readonly string[] Labels = { "F1 활성화", "F2 조건 적용", "IGNITING 점화", "PRCTRL 예열", "PREHEA 천공", "CUTTING 자동절단", "CLOSE 절단산소 차단", "F3 예열가스 차단", "ESC 정지 확인", "원형 0 시스템 종료" };
        public readonly FirstDemoMachine Machine = new FirstDemoMachine();
        public MatchResult LastResult { get; private set; }
        public int MatchedNodeCount => nodes.Count(x => x != null);
        Transform[] nodes = new Transform[Nodes.Length];
        readonly List<Renderer> highlighted = new List<Renderer>();
        readonly List<MaterialPropertyBlock> originalBlocks = new List<MaterialPropertyBlock>();
        float highlightUntil;

        [Serializable]
        public sealed class MatchResult
        {
            public bool matched, accepted;
            public string button_id, model_node, before_state, after_state, result;
        }

        void Awake()
        {
            var transforms = FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < Nodes.Length; i++) nodes[i] = transforms.FirstOrDefault(t => t.name == Nodes[i]);
        }

        public MatchResult HandleKey(int key)
        {
            int i = Array.IndexOf(Keys, key);
            var r = new MatchResult { before_state = Machine.State, after_state = Machine.State, result = "UNMAPPED_KEY" };
            if (i >= 0)
            {
                r.matched = true; r.button_id = ButtonIds[i]; r.model_node = Nodes[i];
                var applied = Machine.Press(r.button_id);
                r.accepted = applied.ok; r.result = applied.post; r.after_state = Machine.State;
                Highlight(nodes[i], r.accepted);
            }
            LastResult = r;
            return r;
        }

        void Update()
        {
            // Timers represent the demo, not temperature or penetration sensors.
            Machine.Advance(Time.deltaTime, 2f * Mathf.PI * .22f * 60000f / Machine.CuttingSpeed);
            if (highlighted.Count > 0 && Time.unscaledTime >= highlightUntil) ClearHighlight();
        }

        void Highlight(Transform node, bool accepted)
        {
            ClearHighlight();
            if (!node) return;
            foreach (var r in node.GetComponentsInChildren<Renderer>())
            {
                var original = new MaterialPropertyBlock(); r.GetPropertyBlock(original);
                originalBlocks.Add(original); highlighted.Add(r);
                var flash = new MaterialPropertyBlock(); r.GetPropertyBlock(flash);
                flash.SetColor("_Color", accepted ? Color.green : new Color(1f, .2f, .15f));
                r.SetPropertyBlock(flash);
            }
            highlightUntil = Time.unscaledTime + .8f;
        }

        void ClearHighlight()
        {
            for (int i = 0; i < highlighted.Count; i++) if (highlighted[i]) highlighted[i].SetPropertyBlock(originalBlocks[i]);
            highlighted.Clear(); originalBlocks.Clear();
        }

        void OnDisable() { ClearHighlight(); }

        public void DrawStatus()
        {
            GUILayout.Label("정상절차 · 모의 공정 상태");
            GUILayout.Label(Machine.State + "  " + (Machine.Completed ? "절단 완료" : Machine.StageName));
            GUILayout.Label("연료가스 " + Open(Machine.FuelGas) + " / 예열산소 " + Open(Machine.PreheatOxygen) + " / 절단산소 " + Open(Machine.CuttingOxygen));
            GUILayout.Label("화염 " + (Machine.FlamePresent ? "있음" : "없음") + " / 이송 " + (Machine.Motion == "RUN" ? "진행" : "정지"));
            if (Machine.State == "S4") GUILayout.Label(Machine.PreheatReady ? "예열 완료 · 천공 가능" : "예열 진행 중 (5초)");
            if (Machine.State == "S5") GUILayout.Label(Machine.PierceComplete ? "천공 완료 · 절단 가능" : "천공 진행 중 (3.25초)");
            if (Machine.State == "S6") GUILayout.Label("절단 진행률 " + Mathf.FloorToInt(Machine.PathProgress) + "%");
            string next = Machine.Expected();
            int index = Array.IndexOf(ButtonIds, next);
            if (index >= 0) GUILayout.Label("다음 입력: " + Labels[index] + "  KEY:" + Keys[index]);
            if (Machine.Completed) GUILayout.Label("종료: CLOSE → F3 → ESC → 원형 0 (S0 복귀)");
            if (Machine.Completed && Machine.FuelGas) GUILayout.Label("절단산소 자동 차단됨 · CLOSE로 차단 확인 가능");
            if (LastResult != null) GUILayout.Label((LastResult.matched ? LastResult.button_id : "미배정 키") + " : " + (LastResult.accepted ? "적용" : LastResult.matched ? "조건 미충족 · 준비 후 재입력" : "원시 기록만"));
            GUILayout.Label("정상절차·종료 " + Keys.Length + "개 키 매칭 / 모델 노드 " + MatchedNodeCount + "/" + Nodes.Length);
        }

        static string Open(bool value) => value ? "열림" : "닫힘";
    }
}
