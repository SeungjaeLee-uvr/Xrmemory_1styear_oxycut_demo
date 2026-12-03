// 산소 절삭 장비 상태 모델 (S0~S4)
// xrmemory-pipeline 의 xrmemory/msg/schema.py MachineState.press() 및 static/sim.js 와 같은 규칙이다.
// 근거: KAIST 「절단기 제어판 MSG 분기 시나리오 설계(STARFIRE)」 2026-09-16. 버튼↔노드 연결은 버넥트 제안(KAIST 확인 전).
using System.Collections.Generic;

namespace MockupBleLink
{
    public class OxyMachine
    {
        public static readonly Dictionary<string, string> StateKo = new Dictionary<string, string>
        {
            { "S0", "비활성" }, { "S1", "활성" }, { "S2", "조건로드" }, { "S3", "예열" }, { "S4", "절단" }
        };

        public string State = "S0";          // S0~S4
        public string Process = "IDLE";      // IDLE / PREHEATING / PIERCING / CUTTING
        public bool PreheatGas;              // 예열가스 밸브
        public bool CuttingOxygen;           // 절단산소 밸브
        public string Motion = "STOP";       // STOP / RUN
        public string Alarm = "NONE";        // NONE / ACTIVE / ACKNOWLEDGED
        public bool Interlock;

        public virtual void Reset()
        {
            State = "S0"; Process = "IDLE"; PreheatGas = false; CuttingOxygen = false;
            Motion = "STOP"; Alarm = "NONE"; Interlock = false;
        }

        public List<string> OpenValves()
        {
            var v = new List<string>();
            if (PreheatGas) v.Add("PREHEAT_GAS");
            if (CuttingOxygen) v.Add("CUTTING_OXYGEN");
            return v;
        }

        /// <summary>이상 신호(역화·화염 불안정·절단면 불량): 예열(S3)·절단(S4) 중에만 발생.</summary>
        public virtual bool RaiseSignal()
        {
            if (State != "S3" && State != "S4") return false;
            Alarm = "ACTIVE"; Interlock = true;
            return true;
        }

        /// <summary>버튼 누름. 반환: (적용 여부, 결과 코드)</summary>
        public virtual (bool ok, string post) Press(string b)
        {
            if (b == "BTN_SYSTEM_ACTIVATE" && State == "S0") { State = "S1"; return (true, "SYSTEM=ACTIVE"); }
            if (b == "BTN_LOAD_ALIGN" && State == "S1") { State = "S2"; return (true, "CONDITION=LOADED"); }
            if (b == "BTN_PREHEAT_START" && State == "S2" && !Interlock)
            { State = "S3"; Process = "PREHEATING"; PreheatGas = true; return (true, "PROCESS=PREHEATING"); }
            if (b == "BTN_PIERCE_START" && State == "S3" && !Interlock)
            { State = "S4"; Process = "PIERCING"; CuttingOxygen = true; return (true, "PROCESS=PIERCING"); }
            if (b == "BTN_AUTO_RUN" && State == "S4" && Process == "PIERCING" && !Interlock)
            { Process = "CUTTING"; Motion = "RUN"; return (true, "PROCESS=CUTTING"); }
            if (b == "BTN_CUTTING_OXYGEN_OFF" && CuttingOxygen) { CuttingOxygen = false; return (true, "CUTTING_OXYGEN=CLOSED"); }
            if (b == "BTN_PREHEAT_GAS_OFF" && PreheatGas) { PreheatGas = false; return (true, "PREHEAT_GAS=CLOSED"); }
            if (b == "BTN_STOP" && (State == "S3" || State == "S4")) { Motion = "STOP"; Process = "IDLE"; return (true, "MOTION=STOP"); }
            if (b == "BTN_ACK" && Alarm == "ACTIVE") { Alarm = "ACKNOWLEDGED"; return (true, "ALARM=ACKNOWLEDGED"); }
            if (b == "BTN_RESET" && Alarm != "ACTIVE" && OpenValves().Count == 0 && Motion == "STOP")
            { Alarm = "NONE"; Interlock = false; State = "S2"; Process = "IDLE"; return (true, "INTERLOCK=CLEARED"); }
            return (false, "NO_EFFECT");
        }

        /// <summary>숙련자 기준 다음 조작 (STARFIRE P4 역화 대응: 절단산소 → 예열가스 → 정지 → 알람확인 → 초기화 → 재기동)</summary>
        public virtual string Expected()
        {
            if (Alarm != "NONE" || Interlock)
            {
                if (CuttingOxygen) return "BTN_CUTTING_OXYGEN_OFF";
                if (PreheatGas) return "BTN_PREHEAT_GAS_OFF";
                if (Motion == "RUN" || Process != "IDLE") return "BTN_STOP";
                if (Alarm == "ACTIVE") return "BTN_ACK";
                return "BTN_RESET";
            }
            switch (State)
            {
                case "S0": return "BTN_SYSTEM_ACTIVATE";
                case "S1": return "BTN_LOAD_ALIGN";
                case "S2": return "BTN_PREHEAT_START";
                case "S3": return "BTN_PIERCE_START";
            }
            return Process == "PIERCING" ? "BTN_AUTO_RUN" : null;
        }
    }
}
