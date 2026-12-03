using System;
using System.Linq;
using UnityEngine;
using XRMemory;

namespace MockupBleLink
{
    // BLE keys use the ZIP controller's state, model animation and History together.
    public sealed class NormalProcedure : MonoBehaviour
    {
        public static readonly int[] Keys = { 45, 40, 13, 8, 14, 38, 9, 25, 5, 4 };
        public static readonly string[] ButtonIds = { "BTN_SYSTEM_ACTIVATE", "BTN_LOAD_ALIGN", "BTN_IGNITION", "BTN_PREHEAT_OXYGEN", "BTN_PIERCE_START", "BTN_AUTO_RUN", "BTN_CUTTING_OXYGEN_OFF", "BTN_PREHEAT_GAS_OFF", "BTN_STOP", "BTN_SYSTEM_DEACTIVATE" };
        public static readonly string[] Labels = { "F1", "F2", "IGNITING", "PRCTRL", "PREHEA", "CUTTING", "CLOSE", "F3", "ESC", "원형 0" };
        public OxyCutController Controller { get; private set; }
        public MatchResult LastResult { get; private set; }
        public int MatchedNodeCount => Controller ? ButtonIds.Count(Controller.HasButtonNode) : 0;

        [Serializable]
        public sealed class MatchResult
        {
            public bool matched, accepted;
            public string button_id, model_node, before_state, after_state, result;
        }

        void Awake() { Controller = GetComponent<OxyCutController>(); }

        public MatchResult HandleKey(int key)
        {
            int i = Array.IndexOf(Keys, key);
            string state = Controller ? Controller.Machine.State : "";
            var r = new MatchResult { before_state = state, after_state = state, result = "UNMAPPED_KEY" };
            if (i >= 0)
            {
                r.matched = true;
                r.button_id = ButtonIds[i];
                r.model_node = Controller ? Controller.ButtonDefinition(r.button_id)?.node : "";
                if (Controller && Controller.IsReady)
                {
                    var applied = Controller.Press(r.button_id, "BLE");
                    r.accepted = applied.ok;
                    r.result = applied.ok ? applied.id : applied.reason;
                    r.after_state = applied.stateTo;
                }
                else r.result = "CONTROLLER_NOT_READY";
            }
            LastResult = r;
            return r;
        }

        public void DrawStatus()
        {
            if (!Controller || !Controller.IsReady) { GUILayout.Label("원본 공정 컨트롤러 준비 중"); return; }
            int next = Array.IndexOf(ButtonIds, Controller.Machine.Expected());
            if (next >= 0) GUILayout.Label("다음 실물 버튼: " + Labels[next] + " (KEY:" + Keys[next] + ")");
            if (LastResult != null && LastResult.matched && !LastResult.accepted)
                GUILayout.Label("입력 거부: " + LastResult.result);
        }
    }
}
