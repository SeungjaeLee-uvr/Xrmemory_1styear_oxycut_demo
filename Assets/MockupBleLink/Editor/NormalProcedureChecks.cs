using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MockupBleLink.Editor
{
    public static class NormalProcedureChecks
    {
        [MenuItem("Mockup BLE/Check Normal Procedure")]
        public static void Check()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before checking.");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/MockupBleLink/Scenes/MockupBleLink.unity");
            var go = new GameObject("Normal procedure validation");
            try
            {
                var p = go.AddComponent<NormalProcedure>();
                p.SendMessage("Awake");
                var m = p.Machine;
                Require(p.MatchedNodeCount == 10, "All ten model nodes must exist");
                Require(!p.HandleKey(43).matched && m.State == "S0", "Unmapped keys must not control the machine");
                Require(!p.HandleKey(13).accepted && m.State == "S0", "Ignition before setup must be rejected");
                Require(p.HandleKey(45).accepted && m.State == "S1", "F1 activation");
                Require(!p.HandleKey(45).accepted && m.State == "S1", "Repeated activation must not advance");
                Require(p.HandleKey(40).accepted && m.ConditionsApplied, "F2 conditions");
                Require(p.HandleKey(13).accepted && m.FuelGas && m.FlamePresent && !m.PreheatOxygen, "Ignition is separate from preheat oxygen");
                Require(p.HandleKey(8).accepted && m.State == "S4" && m.PreheatOxygen, "PRCTRL preheat");
                Require(!p.HandleKey(14).accepted && m.State == "S4", "Early pierce must be rejected");
                m.Advance(4.9f, 16.6f);
                Require(!m.PreheatReady, "Preheat cannot finish early");
                m.Advance(.11f, 16.6f);
                Require(m.PreheatReady && p.HandleKey(14).accepted && m.State == "S5", "Pierce after readiness");
                Require(!p.HandleKey(38).accepted && !m.CuttingOxygen, "Early cutting must be rejected");
                m.Advance(.25f, 16.6f);
                Require(m.CuttingOxygen && !m.PierceComplete, "Oxygen after simulated lift");
                m.Advance(3f, 16.6f);
                Require(m.PierceComplete && p.HandleKey(38).accepted && m.State == "S6" && m.Motion == "RUN", "CUTTING after pierce");
                Require(!p.HandleKey(25).accepted && m.FuelGas, "F3 must not close gas before cutting oxygen");
                Require(!p.HandleKey(4).accepted && m.State == "S6", "System off must reject an active process");
                m.Advance(16.6f, 16.6f);
                Require(m.Completed && m.PathProgress == 100 && !m.CuttingOxygen && m.Motion == "STOP" && m.FuelGas, "Completion preserves the documented gas policy");
                Require(p.HandleKey(9).accepted && !m.CuttingOxygen, "CLOSE confirms cutting oxygen off after completion");
                Require(!p.HandleKey(4).accepted, "System off must reject remaining gas");
                Require(p.HandleKey(25).accepted && !m.FuelGas && !m.PreheatOxygen && !m.FlamePresent, "F3 closes all preheat gas and flame");
                Require(!p.HandleKey(4).accepted, "Completion requires explicit stop confirmation before system off");
                Require(p.HandleKey(5).accepted && m.Motion == "STOP" && m.Process == "IDLE", "ESC confirms stop");
                Require(p.HandleKey(4).accepted && m.State == "S0" && !m.Completed && !m.ConditionsApplied && m.PathProgress == 0, "Circular 0 resets for the next cycle");
                Require(p.HandleKey(45).accepted && p.HandleKey(40).accepted && p.HandleKey(13).accepted && p.HandleKey(8).accepted, "Next cycle starts without restarting Play Mode");
                m.Advance(5f, 16.6f);
                Require(p.HandleKey(14).accepted && p.HandleKey(9).accepted, "CLOSE can cancel pending pierce oxygen");
                m.Advance(4f, 16.6f);
                Require(!m.CuttingOxygen && !m.PierceComplete && !p.HandleKey(38).accepted, "Cancelled oxygen must not reopen or allow cutting");
                Require(p.HandleKey(25).accepted && p.HandleKey(5).accepted && p.HandleKey(4).accepted && m.State == "S0", "Interrupted procedure can shut down to S0");
                Debug.Log("NORMAL_PROCEDURE_CHECK=PASS (ten mappings, model nodes, guards, timers, completion, shutdown, restart, pierce cancellation)");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        public static void CheckBatch()
        {
            try { Check(); EditorApplication.Exit(0); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
