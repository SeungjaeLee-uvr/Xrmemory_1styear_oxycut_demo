using System;
using System.Collections.Generic;

namespace MockupBleLink
{
    // S numbers follow the overview on page 1; readiness updates do not change the stage.
    public class FirstDemoMachine : OxyMachine
    {
        public bool ConditionsApplied, IgnitionRequested, FlamePresent, PreheatReady, PierceComplete, Completed;
        public float PreheatTime = 5f, PierceTime = 3f, CuttingSpeed = 5000f, PathProgress;
        public bool PreheatOxygen;
        public bool FuelGas { get => PreheatGas; set => PreheatGas = value; }
        public const float MaxPreheatTime = 150f;
        public const float PierceLiftTime = 0.25f;
        bool pierceSupplyStarted;
        float elapsed;
        public float PreparationProgress => Math.Max(0f, Math.Min(1f, Process == "PREHEATING" ? elapsed / Math.Max(.01f, PreheatTime) : Process == "PIERCING" ? elapsed / Math.Max(.01f, PierceLiftTime + PierceTime) : PathProgress / 100f));
        bool stopConfirmed;
        public string StageName => new[] { "작업 시작 전", "시스템 활성", "조건 적용", "점화 입력", "예열", "천공", "자동절단" }[int.Parse(State.Substring(1))];

        public override void Reset()
        {
            base.Reset();
            ConditionsApplied = IgnitionRequested = FlamePresent = PreheatReady = PierceComplete = Completed = false;
            elapsed = PathProgress = 0; stopConfirmed = pierceSupplyStarted = PreheatOxygen = false;
        }

        public Dictionary<string, object> ScreenValues()
        {
            var values = new Dictionary<string, object>
            {
            { "control_enabled", State != "S0" }, { "conditions_applied", ConditionsApplied },
            { "preheat_ready", PreheatReady }, { "pierce_complete", PierceComplete },
            { "fuel_gas_opened", FuelGas }, { "preheat_oxygen_opened", PreheatOxygen }, { "cutting_oxygen_opened", CuttingOxygen },
            { "motion_running", Motion == "RUN" }, { "flame_present", FlamePresent },
            { "process_idle", Process == "IDLE" }, { "preheating_active", Process == "PREHEATING" },
            { "piercing_active", Process == "PIERCING" }, { "cutting_active", Process == "CUTTING" },
            { "cutting_speed", ConditionsApplied ? (object)CuttingSpeed : null },
            { "preheat_time", ConditionsApplied ? (object)PreheatTime : null }, { "path_progress", PathProgress }
            };
            if (State == "S0") foreach (var key in new List<string>(values.Keys)) if (key != "control_enabled") values[key] = null;
            return values;
        }

        public override (bool ok, string post) Press(string b)
        {
            if (b == "BTN_PREHEAT_START") b = "BTN_PREHEAT_OXYGEN";
            if (b == "BTN_SYSTEM_ACTIVATE" && State == "S0") { State = "S1"; return (true, "EV_SYSTEM_ENABLED"); }
            if (b == "BTN_LOAD_ALIGN" && State == "S1") { State = "S2"; ConditionsApplied = true; return (true, "EV_CONDITIONS_APPLIED"); }
            if (!Interlock && b == "BTN_IGNITION" && State == "S2" && ConditionsApplied && !FuelGas && !PreheatOxygen && !CuttingOxygen && Motion == "STOP" && Process == "IDLE" && !FlamePresent)
            { State = "S3"; IgnitionRequested = FuelGas = FlamePresent = true; elapsed = 0; return (true, "EV_IGNITION_REQUESTED"); }
            if (!Interlock && b == "BTN_PREHEAT_OXYGEN" && State == "S3" && FuelGas && FlamePresent && !PreheatOxygen && !CuttingOxygen && Motion == "STOP")
            { State = "S4"; PreheatOxygen = true; Process = "PREHEATING"; elapsed = 0; return (true, "EV_PREHEAT_STARTED"); }
            if (!Interlock && b == "BTN_PIERCE_START" && State == "S4" && PreheatReady && FuelGas && PreheatOxygen && FlamePresent && !CuttingOxygen)
            { State = "S5"; Process = "PIERCING"; elapsed = 0; pierceSupplyStarted = false; return (true, "EV_PIERCE_STARTED"); }
            if (!Interlock && b == "BTN_AUTO_RUN" && State == "S5" && PierceComplete && FuelGas && PreheatOxygen && CuttingOxygen && FlamePresent)
            { State = "S6"; Process = "CUTTING"; Motion = "RUN"; return (true, "EV_CUTTING_STARTED"); }
            if (b == "BTN_CUTTING_OXYGEN_OFF" && (CuttingOxygen || Completed || Process == "PIERCING"))
            { CuttingOxygen = false; pierceSupplyStarted = true; return (true, "EV_CUTTING_OXYGEN_CLOSED"); }
            if (b == "BTN_PREHEAT_GAS_OFF" && !CuttingOxygen && (FuelGas || PreheatOxygen || FlamePresent || IgnitionRequested))
            { FuelGas = PreheatOxygen = FlamePresent = IgnitionRequested = PreheatReady = false; return (true, "EV_PREHEAT_GAS_CLOSED"); }
            if (b == "BTN_STOP" && State != "S0")
            { Motion = "STOP"; Process = "IDLE"; PreheatReady = PierceComplete = false; stopConfirmed = true; return (true, "EV_STOPPED"); }
            if (b == "BTN_ACK" && Alarm == "ACTIVE") { Alarm = "ACKNOWLEDGED"; return (true, "EV_ALARM_ACKNOWLEDGED"); }
            if (b == "BTN_RESET" && State != "S0" && Alarm != "ACTIVE" && !FuelGas && !PreheatOxygen && !CuttingOxygen && !FlamePresent && Motion == "STOP" && Process == "IDLE")
            { Reset(); State = "S2"; ConditionsApplied = true; return (true, "EV_RESET"); }
            if (b == "BTN_SYSTEM_DEACTIVATE" && State != "S0" && !FuelGas && !PreheatOxygen && !CuttingOxygen && !FlamePresent && Motion == "STOP" && Process == "IDLE" && Alarm != "ACTIVE" && (!Completed || stopConfirmed))
            { Reset(); return (true, "EV_SYSTEM_DISABLED"); }
            if (!Interlock && State == "S4" && Process == "PREHEATING" && FuelGas && PreheatOxygen && FlamePresent)
            {
                if (b == "BTN_PREHEAT_CONFIRM" && !PreheatReady) { PreheatReady = true; return (true, "EV_PREHEAT_READY"); }
                if (b == "BTN_PREHEAT_EXTEND" && PreheatTime < MaxPreheatTime) { PreheatTime = Math.Min(MaxPreheatTime, PreheatTime + 5f); PreheatReady = false; return (true, "EV_PREHEAT_EXTENDED"); }
            }
            return (false, "PRECONDITION_NOT_MET");
        }

        public List<string> Advance(float dt, float cutPeriod)
        {
            var events = new List<string>();
            if (dt < 0 || float.IsNaN(dt) || float.IsInfinity(dt)) throw new ArgumentOutOfRangeException(nameof(dt));
            if (Interlock) return events;
            elapsed += dt;
            if (Process == "PREHEATING" && FuelGas && PreheatOxygen && FlamePresent && !PreheatReady && elapsed >= PreheatTime)
            { PreheatReady = true; events.Add("EV_PREHEAT_READY"); }
            // shortcut: lift and penetration are simulated timers until actual torch sensors are available.
            if (Process == "PIERCING" && FuelGas && PreheatOxygen && FlamePresent)
            {
                if (!pierceSupplyStarted && elapsed >= PierceLiftTime)
                { pierceSupplyStarted = CuttingOxygen = true; events.Add("EV_TORCH_RAISED"); events.Add("EV_CUTTING_OXYGEN_OPEN"); }
                if (CuttingOxygen && !PierceComplete && elapsed >= PierceLiftTime + PierceTime)
                { PierceComplete = true; events.Add("EV_TORCH_LOWERED"); events.Add("EV_PIERCE_COMPLETE"); }
            }
            if (Process == "CUTTING" && Motion == "RUN" && CuttingOxygen && FuelGas && PreheatOxygen && FlamePresent)
            {
                PathProgress = Math.Min(100f, PathProgress + dt / Math.Max(0.01f, cutPeriod) * 100f);
                if (PathProgress >= 100)
                {
                    Completed = true; Motion = "STOP"; Process = "IDLE"; CuttingOxygen = false;
                    events.Add("EV_CUTTING_COMPLETE");
                }
            }
            return events;
        }

        public override bool RaiseSignal()
        {
            if (Process == "IDLE" || (State != "S4" && State != "S5" && State != "S6")) return false;
            Alarm = "ACTIVE"; Interlock = true; return true;
        }

        public override string Expected()
        {
            if (Alarm != "NONE" || Interlock) return base.Expected();
            if (Completed)
                return FuelGas || PreheatOxygen || FlamePresent ? "BTN_PREHEAT_GAS_OFF" : !stopConfirmed ? "BTN_STOP" : "BTN_SYSTEM_DEACTIVATE";
            switch (State)
            {
                case "S0": return "BTN_SYSTEM_ACTIVATE";
                case "S1": return "BTN_LOAD_ALIGN";
                case "S2": return "BTN_IGNITION";
                case "S3": return FlamePresent ? "BTN_PREHEAT_OXYGEN" : null;
                case "S4": return PreheatReady ? "BTN_PIERCE_START" : null;
                case "S5": return PierceComplete ? "BTN_AUTO_RUN" : null;
                default: return null;
            }
        }
    }
}
