// 10/29 신원스틸 현장 데이터 연동: 촬영 영상 재생(VideoPlayer) + Arc 3 머리 IMU 트랙 + 단계 북마크
//  · 설정: StreamingAssets/xrmemory_field_data.json (영상 폴더 base_dir, 영상 4종, IMU 트랙)
//  · IMU 트랙: imu_video_time.csv(100Hz 원본)를 20Hz 로 줄이고 Madgwick 필터로 머리 자세를 계산한 파일
//  · 북마크: 영상의 특정 시각 = 대본 단계(TR_T1 …). 실행 폴더/Logs/xrmemory_field_bookmarks.json 에 저장
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Video;

namespace XRMemory
{
    [Serializable] public class FieldSource { public string id; public string ko; public string file; public bool imu; public float imu_offset_s; }
    [Serializable] public class FieldConfig { public string visit; public string base_dir; public string imu_track; public FieldSource[] sources; public string note; }
    [Serializable] public class FieldMark { public string source; public float t; public string step; public string button; public string label; }
    [Serializable] public class FieldMarkFile { public List<FieldMark> marks = new List<FieldMark>(); }

    public class ImuTrack
    {
        public float[] t, pitch, yaw, roll, acc, gyro, motion;
        public float maxMotion = 1f;
        public int Count => t == null ? 0 : t.Length;
        public float Duration => Count > 0 ? t[Count - 1] : 0f;

        public static ImuTrack Load(string path)
        {
            if (!File.Exists(path)) return null;
            var lines = File.ReadAllLines(path);
            var head = lines[0].Split(',');
            int it = Array.IndexOf(head, "t"), ip = Array.IndexOf(head, "pitch"), iy = Array.IndexOf(head, "yaw"), ir = Array.IndexOf(head, "roll"),
                ia = Array.IndexOf(head, "acc"), ig = Array.IndexOf(head, "gyro"), im = Array.IndexOf(head, "motion");
            int n = lines.Length - 1;
            var tr = new ImuTrack { t = new float[n], pitch = new float[n], yaw = new float[n], roll = new float[n], acc = new float[n], gyro = new float[n], motion = new float[n] };
            var ci = CultureInfo.InvariantCulture;
            for (int i = 0; i < n; i++)
            {
                var c = lines[i + 1].Split(',');
                tr.t[i] = float.Parse(c[it], ci); tr.pitch[i] = float.Parse(c[ip], ci); tr.yaw[i] = float.Parse(c[iy], ci);
                tr.roll[i] = float.Parse(c[ir], ci); tr.acc[i] = float.Parse(c[ia], ci); tr.gyro[i] = float.Parse(c[ig], ci);
                tr.motion[i] = float.Parse(c[im], ci);
                if (tr.motion[i] > tr.maxMotion) tr.maxMotion = tr.motion[i];
            }
            return tr;
        }

        public int Index(float time)
        {
            if (Count == 0) return -1;
            int lo = 0, hi = Count - 1;
            while (lo < hi) { int mid = (lo + hi) / 2; if (t[mid] < time) lo = mid + 1; else hi = mid; }
            return lo;
        }
    }

    public class FieldData : MonoBehaviour
    {
        public FieldConfig cfg;
        public ImuTrack imu;
        public VideoPlayer vp;
        public RenderTexture rt;
        public int sourceIdx;
        public string status = "";
        public FieldMarkFile marks = new FieldMarkFile();
        string marksPath;
        bool prepared;

        public FieldSource Src => cfg != null && cfg.sources != null && cfg.sources.Length > 0 ? cfg.sources[Mathf.Clamp(sourceIdx, 0, cfg.sources.Length - 1)] : null;
        public bool Ready => prepared && vp != null && vp.isPrepared;
        public bool Playing => vp != null && vp.isPlaying;
        public double VideoTime => vp != null ? vp.time : 0;
        public double Length => vp != null && vp.length > 0 ? vp.length : (Src != null && Src.imu && imu != null ? imu.Duration : 0);

        public void Init()
        {
            var cfgPath = Path.Combine(Application.streamingAssetsPath, "xrmemory_field_data.json");
            try { if (File.Exists(cfgPath)) cfg = JsonUtility.FromJson<FieldConfig>(File.ReadAllText(cfgPath)); }
            catch (Exception e) { status = "현장 데이터 설정을 읽지 못했습니다: " + e.Message; }
            if (cfg == null) { status = "xrmemory_field_data.json 이 없습니다."; return; }
            try { imu = ImuTrack.Load(Path.Combine(Application.streamingAssetsPath, cfg.imu_track ?? "")); }
            catch (Exception e) { status = "IMU 트랙을 읽지 못했습니다: " + e.Message; }

            var dir = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs");
            try { Directory.CreateDirectory(dir); } catch { dir = Application.persistentDataPath; }
            marksPath = Path.Combine(dir, "xrmemory_field_bookmarks.json");
            LoadMarks();

            vp = gameObject.AddComponent<VideoPlayer>();
            vp.playOnAwake = false; vp.isLooping = false; vp.skipOnDrop = true;
            vp.renderMode = VideoRenderMode.RenderTexture;
            rt = new RenderTexture(1280, 720, 0); vp.targetTexture = rt;
            vp.audioOutputMode = VideoAudioOutputMode.Direct;
            vp.errorReceived += (p, msg) => { status = "영상 재생 오류: " + msg + "  (코덱이 H.265면 'HEVC 비디오 확장' 설치 또는 H.264 변환 필요)"; };
            vp.prepareCompleted += p =>
            {
                prepared = true; status = $"{Src?.ko} · {FmtTime(p.length)}";
                if (pendingSeek >= 0) { p.time = pendingSeek; pendingSeek = -1; p.Play(); }
            };
        }

        public string PathOf(FieldSource s) => s == null ? "" : Path.Combine(cfg.base_dir ?? "", s.file ?? "");

        public void Open(int idx)
        {
            if (cfg == null || cfg.sources == null || cfg.sources.Length == 0) return;
            sourceIdx = (idx + cfg.sources.Length) % cfg.sources.Length;
            var path = PathOf(Src);
            prepared = false;
            if (!File.Exists(path)) { status = "영상 파일이 없습니다: " + path; vp.Stop(); return; }
            status = "영상 여는 중… " + Src.ko;
            vp.url = path;
            vp.Prepare();
        }

        double pendingSeek = -1;

        /// <summary>영상 idx 를 열고(필요 시) 시각 t 부터 재생 — 단계 연동·스튜디오 PiP 용</summary>
        public void SeekPlay(int idx, double t)
        {
            if (vp == null || cfg == null || cfg.sources == null || cfg.sources.Length == 0) return;
            if (sourceIdx != idx || string.IsNullOrEmpty(vp.url)) { pendingSeek = t; Open(idx); return; }
            if (!prepared) { pendingSeek = t; return; }
            vp.time = Math.Max(0, t); vp.Play();
        }

        public int IndexOf(string id)
        {
            if (cfg == null || cfg.sources == null) return -1;
            for (int i = 0; i < cfg.sources.Length; i++) if (cfg.sources[i].id == id) return i;
            return -1;
        }

        public void Mute(bool m) { if (vp != null) vp.SetDirectAudioMute(0, m); }

        public void TogglePlay() { if (vp == null || !prepared) return; if (vp.isPlaying) vp.Pause(); else vp.Play(); }
        public void Seek(double t) { if (vp == null || !prepared) return; vp.time = Math.Max(0, Math.Min(t, Length - 0.1)); }
        public void Speed(float s) { if (vp != null) vp.playbackSpeed = s; }

        /// <summary>현재 영상 시각의 IMU 인덱스 (IMU가 있는 영상만)</summary>
        public int ImuIndexNow()
        {
            if (imu == null || Src == null || !Src.imu) return -1;
            return imu.Index((float)VideoTime + Src.imu_offset_s);
        }

        public string FieldRefJson()
        {
            if (Src == null || !prepared) return null;
            var sb = new StringBuilder();
            sb.Append("{\"source\":\"").Append(HistoryLog.Esc(Src.id)).Append("\",\"video_t\":").Append(VideoTime.ToString("0.000", CultureInfo.InvariantCulture));
            int i = ImuIndexNow();
            if (i >= 0)
                sb.Append(",\"imu\":{\"pitch\":").Append(imu.pitch[i].ToString("0.0", CultureInfo.InvariantCulture))
                  .Append(",\"yaw\":").Append(imu.yaw[i].ToString("0.0", CultureInfo.InvariantCulture))
                  .Append(",\"roll\":").Append(imu.roll[i].ToString("0.0", CultureInfo.InvariantCulture))
                  .Append(",\"motion\":").Append(imu.motion[i].ToString("0.000", CultureInfo.InvariantCulture)).Append('}');
            return sb.Append('}').ToString();
        }

        public void AddMark(string step, string button, string label)
        {
            if (Src == null || !prepared) return;
            marks.marks.Add(new FieldMark { source = Src.id, t = (float)VideoTime, step = step, button = button, label = label });
            marks.marks.Sort((a, b) => a.source == b.source ? a.t.CompareTo(b.t) : string.CompareOrdinal(a.source, b.source));
            SaveMarks();
        }

        public void RemoveMark(FieldMark m) { marks.marks.Remove(m); SaveMarks(); }

        void LoadMarks()
        {
            try
            {
                var p = File.Exists(marksPath) ? marksPath : Path.Combine(Application.streamingAssetsPath, "xrmemory_field_bookmarks.json");
                if (File.Exists(p)) marks = JsonUtility.FromJson<FieldMarkFile>(File.ReadAllText(p)) ?? new FieldMarkFile();
            }
            catch { marks = new FieldMarkFile(); }
        }

        void SaveMarks()
        {
            try { File.WriteAllText(marksPath, JsonUtility.ToJson(marks, true), new UTF8Encoding(false)); }
            catch (Exception e) { status = "북마크 저장 실패: " + e.Message; }
        }

        public static string FmtTime(double s)
        {
            if (s < 0) s = 0;
            int m = (int)(s / 60); double r = s - m * 60;
            return $"{m:00}:{r:00.0}";
        }
    }
}
