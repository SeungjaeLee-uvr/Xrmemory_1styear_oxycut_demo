// 이벤트 History 기록 — 대본 1장 "이벤트 History: Before → Event → After → State" 순서를 그대로 JSON Lines 로 남긴다.
//  한 번의 조작 = BEFORE(사전 조건 검사·화면 16속성) → INTERACTION(USER_1 PRESS 버튼) → PROPERTY_CHANGE(EV_*) …
//                 → AFTER(화면 16속성) → STATE_TRANSITION(Sx → Sy)   / 거부 시 REJECTED(EV_INTERLOCK_REJECTED)
//  내부 갱신(T5·T7·T9)은 INTERNAL_UPDATE + PROPERTY_CHANGE.  파일: 실행 폴더/Logs/xrmemory-history-<세션>.jsonl
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace XRMemory
{
    public class HistoryLog
    {
        public string SessionId { get; }
        public string FilePath { get; }
        public readonly List<string> Recent = new List<string>();     // 화면 표시용 한 줄 요약
        readonly float t0;
        int seq;
        readonly StreamWriter w;
        readonly string actor;

        public HistoryLog(string env, string actor = "USER_1")
        {
            this.actor = actor;
            SessionId = "H" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var dir = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs");
            try { Directory.CreateDirectory(dir); }
            catch { dir = Path.Combine(Application.persistentDataPath, "Logs"); Directory.CreateDirectory(dir); }
            FilePath = Path.Combine(dir, $"xrmemory-history-{SessionId}.jsonl");
            w = new StreamWriter(FilePath, false, new UTF8Encoding(false)) { AutoFlush = true };
            t0 = Time.realtimeSinceStartup;
            Line("SESSION_START", $"\"session_id\":\"{SessionId}\",\"env\":\"{Esc(env)}\",\"scenario\":\"XRMemory 정상절차 v1 (STARFIRE SF-2100C)\",\"wall\":\"{DateTime.Now:O}\"");
        }

        public float Now => Time.realtimeSinceStartup - t0;

        /// <summary>조작·내부 갱신 1건을 History 묶음으로 기록. 반환: UDP 로 보낼 줄들</summary>
        public List<string> Record(StepResult r, string via, string physical, string fieldRef, string expected)
        {
            var lines = new List<string>();
            string grp = $"\"group\":\"{Esc(r.id)}\"";
            string fr = string.IsNullOrEmpty(fieldRef) ? "" : $",\"field_ref\":{fieldRef}";
            if (r.button != null || r.kind == "REJECTED")
            {
                lines.Add(Line("BEFORE", $"{grp},\"transition\":\"{Esc(r.id)}\",\"state\":\"{r.stateFrom}\",\"checks\":{Checks(r.before)},\"screen\":{Screen(r.screenBefore)}"));
                if (r.button != null)
                    lines.Add(Line("INTERACTION", $"{grp},\"actor\":\"{actor}\",\"action\":\"PRESS\",\"button\":\"{Esc(r.button)}\",\"physical\":\"{Esc(physical)}\",\"via\":\"{Esc(via)}\"" +
                                                  $",\"expected\":{(expected == null ? "null" : "\"" + Esc(expected) + "\"")},\"off_expert_path\":{B(expected != null && expected != r.button)}{fr}"));
            }
            else
            {
                lines.Add(Line("INTERNAL_UPDATE", $"{grp},\"id\":\"{Esc(r.id)}\",\"kind\":\"{Esc(r.kind)}\",\"cause\":\"{Esc(r.reason)}\",\"state\":\"{r.stateFrom}\"{fr}"));
            }
            if (!r.ok)
            {
                lines.Add(Line("REJECTED", $"{grp},\"event\":\"EV_INTERLOCK_REJECTED\",\"reason\":\"{Esc(r.reason)}\",\"state\":\"{r.stateTo}\""));
                Summ($"✖ {r.button} 거부 — {r.reason}");
                return lines;
            }
            foreach (var c in r.changes)
                lines.Add(Line("PROPERTY_CHANGE", $"{grp},\"prop\":\"{c.prop}\",\"from\":{V(c.from)},\"to\":{V(c.to)},\"event\":\"{c.ev}\""));
            if (r.button != null || r.kind != "INTERNAL")
                lines.Add(Line("AFTER", $"{grp},\"screen\":{Screen(r.screenAfter)}"));
            if (r.stateFrom != r.stateTo)
                lines.Add(Line("STATE_TRANSITION", $"{grp},\"transition\":\"{Esc(r.id)}\",\"from\":\"{r.stateFrom}\",\"to\":\"{r.stateTo}\""));

            var evs = new List<string>();
            foreach (var c in r.changes) if (!evs.Contains(c.ev)) evs.Add(c.ev);
            Summ($"{(r.button != null ? r.button : r.id)}  {r.stateFrom}→{r.stateTo}  {string.Join(", ", evs)}");
            return lines;
        }

        public string Why(string text) { Summ("Why: " + text); return Line("WHY", $"\"text\":\"{Esc(text)}\""); }
        public string Note(string type, string body) => Line(type, body);

        void Summ(string s)
        {
            Recent.Add($"{Now,7:0.0}s  {s}");
            if (Recent.Count > 60) Recent.RemoveAt(0);
        }

        string Line(string type, string body)
        {
            var s = $"{{\"t\":{F(Now)},\"seq\":{++seq},\"type\":\"{type}\",\"session\":\"{SessionId}\"" + (body.Length > 0 ? "," + body : "") + "}";
            try { w.WriteLine(s); } catch (Exception e) { Debug.LogWarning("[XRMemory] 기록 실패: " + e.Message); }
            return s;
        }

        static string Checks(List<Check> cs)
        {
            var sb = new StringBuilder("[");
            for (int i = 0; i < cs.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append($"{{\"prop\":\"{cs[i].prop}\",\"expect\":{V(cs[i].expect)},\"actual\":{V(cs[i].actual)},\"ok\":{B(cs[i].ok)}}}");
            }
            return sb.Append(']').ToString();
        }

        static string Screen(Dictionary<string, object> s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder("{"); bool first = true;
            foreach (var k in ProcedureMachine.Props)
            {
                if (!first) sb.Append(','); first = false;
                sb.Append('"').Append(k).Append("\":").Append(V(s.TryGetValue(k, out var v) ? v : null));
            }
            return sb.Append('}').ToString();
        }

        public static string V(object v)
        {
            if (v == null) return "null";
            if (v is bool b) return B(b);
            if (v is float f) return f.ToString("0.###", CultureInfo.InvariantCulture);
            if (v is double d) return d.ToString("0.###", CultureInfo.InvariantCulture);
            return "\"" + Esc(v.ToString()) + "\"";
        }

        static string B(bool b) => b ? "true" : "false";
        public static string F(float v) => v.ToString("0.000", CultureInfo.InvariantCulture);

        public void Close() { try { w.Dispose(); } catch { } }

        public static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder();
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
    }
}
