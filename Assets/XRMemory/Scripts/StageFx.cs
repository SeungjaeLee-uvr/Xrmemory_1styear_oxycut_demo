// v0.3 장면 연출 요소 — 절단 이전 공정(S1~S5)을 장비 동작으로 보이게 한다 (KAIST XR 스튜디오 대형화면 촬영용)
//  · WorldScreen : CNC 조작반 화면(Screen_ProgramCheck)에 실제 화면처럼 부팅·프로그램·조건·타이머·진행률을 3D 글자로 표시
//  · SparkPool   : 점화 불티, 천공 중 위로 튀는 불티·슬래그, 관통 후·자동절단 중 강판 아래로 떨어지는 불티
using System.Collections.Generic;
using UnityEngine;

namespace XRMemory
{
    /// <summary>효과용 무광(Unlit) 셰이더. 빌드에 포함되도록 씬 구성 시 만든 재질(FX_Unlit.mat)의 셰이더를 우선 사용</summary>
    public static class FxShader
    {
        public static Shader Override;
        public static Shader Get()
        {
            if (Override != null) return Override;
            return Shader.Find("Unlit/Color") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
        }
    }

    public class SparkPool
    {
        readonly Transform[] objs; readonly Material[] mats;
        readonly Vector3[] pos, vel; readonly float[] life, maxLife;
        readonly System.Random rnd = new System.Random(29);
        int next; float acc;

        public SparkPool(Transform parent, int n)
        {
            objs = new Transform[n]; mats = new Material[n];
            pos = new Vector3[n]; vel = new Vector3[n]; life = new float[n]; maxLife = new float[n];
            var root = new GameObject("FX_Sparks").transform; root.SetParent(parent, false);
            var sh = Resources.Load<Shader>("TorchRadiance");
            for (int i = 0; i < n; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad); go.name = "spark";
                Object.Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(root, false);
                var r = go.GetComponent<Renderer>(); mats[i] = new Material(sh); r.material = mats[i];
                mats[i].SetFloat("_Round", 1f); mats[i].SetFloat("_Gain", 1.5f);
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                go.SetActive(false); objs[i] = go.transform;
            }
        }

        float R01() => (float)rnd.NextDouble();
        Vector3 RandUnit() { var v = new Vector3(R01() * 2f - 1f, R01() * 2f - 1f, R01() * 2f - 1f); return v.sqrMagnitude < 1e-4f ? Vector3.up : v.normalized; }

        public void Burst(Vector3 p, int count, Vector3 dir, float spread, float speed, float lifeS)
        {
            for (int c = 0; c < count; c++)
            {
                int i = next; next = (next + 1) % objs.Length;
                var d = (dir.normalized + RandUnit() * spread).normalized;
                pos[i] = p; vel[i] = d * speed * (0.45f + 0.55f * R01());
                maxLife[i] = life[i] = lifeS * (0.5f + 0.5f * R01());
                objs[i].gameObject.SetActive(true);
            }
        }

        public void Emit(Vector3 p, float rate, float dt, Vector3 dir, float spread, float speed, float lifeS)
        {
            acc += rate * dt; int n = (int)acc; acc -= n;
            if (n > 0) Burst(p, n, dir, spread, speed, lifeS);
        }

        public void Tick(float dt, float floorY)
        {
            for (int i = 0; i < objs.Length; i++)
            {
                if (life[i] <= 0f) continue;
                life[i] -= dt;
                vel[i] += Vector3.down * (6.5f * dt);
                pos[i] += vel[i] * dt;
                if (life[i] <= 0f || pos[i].y < floorY) { life[i] = 0f; objs[i].gameObject.SetActive(false); continue; }
                float k = life[i] / maxLife[i];
                var c = k > 0.6f ? Color.Lerp(new Color(1f, 0.6f, 0.15f), new Color(1f, 0.97f, 0.7f), (k - 0.6f) / 0.4f) : Color.Lerp(new Color(0.55f, 0.08f, 0.02f), new Color(1f, 0.6f, 0.15f), k / 0.6f);
                mats[i].color = c;
                var t = objs[i]; t.position = pos[i];
                float sp = vel[i].magnitude;
                var view = Camera.main ? Camera.main.transform.forward : Vector3.forward;
                var streak = Vector3.ProjectOnPlane(vel[i], view);
                t.rotation = Quaternion.LookRotation(view, streak.sqrMagnitude > 0.0001f ? streak.normalized : Vector3.up);
                float width = Mathf.Lerp(0.0015f, 0.0045f, k);
                t.localScale = new Vector3(width * 2f, Mathf.Clamp(sp * 0.022f, 0.008f, 0.065f), 1f);
            }
        }

        public void Clear() { for (int i = 0; i < objs.Length; i++) { life[i] = 0f; objs[i].gameObject.SetActive(false); } }
        public void Dispose() { foreach (var mat in mats) if (mat) Object.Destroy(mat); }
    }

    /// <summary>조작반 화면에 붙이는 3D 글자 화면. 화면 앞·뒤 양면에 만들고 카메라가 있는 쪽만 켠다</summary>
    public class WorldScreen
    {
        public Vector3 Center, Normal, Up; public float Width, Height, Thick;
        readonly TextMesh[] tm = new TextMesh[2]; readonly Renderer[] rr = new Renderer[2];
        int frames; bool fitted; string cur = "";
        Transform host; Vector3 centerLocal;    // 조작반은 갠트리에 달려 함께 움직이므로 화면 기준 좌표로 따라간다
        const int Cols = 32, Rows = 10;

        public static WorldScreen Create(Renderer screen, Vector3 modelCenter, Transform parent)
        {
            if (screen == null) return null;
            var mf = screen.GetComponent<MeshFilter>();
            var ws = new WorldScreen { Center = screen.bounds.center };
            Vector3[] ax = new Vector3[3]; float[] len = new float[3];
            if (mf != null && mf.sharedMesh != null)
            {
                var s = mf.sharedMesh.bounds.size; var t = mf.transform; var ls = t.lossyScale;
                ax[0] = t.right; len[0] = Mathf.Abs(s.x * ls.x);
                ax[1] = t.up; len[1] = Mathf.Abs(s.y * ls.y);
                ax[2] = t.forward; len[2] = Mathf.Abs(s.z * ls.z);
            }
            else
            {
                var s = screen.bounds.size;
                ax[0] = Vector3.right; len[0] = s.x; ax[1] = Vector3.up; len[1] = s.y; ax[2] = Vector3.forward; len[2] = s.z;
            }
            int n = len[0] <= len[1] && len[0] <= len[2] ? 0 : len[1] <= len[2] ? 1 : 2;
            int a = (n + 1) % 3, b = (n + 2) % 3;
            int u = Mathf.Abs(Vector3.Dot(ax[a], Vector3.up)) >= Mathf.Abs(Vector3.Dot(ax[b], Vector3.up)) ? a : b;
            int w = u == a ? b : a;
            ws.Normal = ax[n].normalized; ws.Thick = len[n];
            ws.Up = ax[u].normalized; if (Vector3.Dot(ws.Up, Vector3.up) < 0) ws.Up = -ws.Up;
            ws.Height = len[u]; ws.Width = len[w];
            var outDir = ws.Center - modelCenter; outDir.y = 0;
            if (Vector3.Dot(ws.Normal, outDir) < 0) ws.Normal = -ws.Normal;   // 장비 바깥(작업자 쪽)을 앞면으로 본다
            ws.host = screen.transform.parent != null ? screen.transform.parent : screen.transform;
            ws.centerLocal = ws.host.InverseTransformPoint(ws.Center);

            Font font = null;
            try { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
            for (int i = 0; i < 2; i++)
            {
                var go = new GameObject(i == 0 ? "CNC_Screen_Text_Front" : "CNC_Screen_Text_Back");
                go.transform.SetParent(parent, true);
                go.transform.position = ws.Center; go.transform.rotation = Quaternion.identity; go.transform.localScale = Vector3.one;
                var t = go.AddComponent<TextMesh>();
                if (font != null) { t.font = font; go.GetComponent<Renderer>().sharedMaterial = font.material; }
                t.fontSize = 64; t.characterSize = 0.01f; t.anchor = TextAnchor.UpperLeft; t.alignment = TextAlignment.Left;
                t.richText = true; t.color = new Color(0.75f, 1f, 0.8f);
                t.text = Ref();
                ws.tm[i] = t; ws.rr[i] = go.GetComponent<Renderer>();
            }
            return ws;
        }

        static string Ref()
        {
            var line = new string('0', Cols); var s = line;
            for (int i = 1; i < Rows; i++) s += "\n" + line;
            return s;
        }

        /// <summary>처음 몇 프레임 동안 기준 글자 크기를 재서 화면 크기에 맞춘 뒤 화면 면에 붙인다</summary>
        public void Tick(Vector3 camPos)
        {
            if (!fitted)
            {
                if (++frames < 3) return;
                var b = rr[0].bounds.size;
                if (b.x < 1e-5f || b.y < 1e-5f) b = new Vector3(Cols * 0.035f, Rows * 0.075f, 0f);
                float k = Mathf.Min(Width * 0.92f / b.x, Height * 0.9f / b.y);
                Center = host.TransformPoint(centerLocal);
                for (int i = 0; i < 2; i++)
                {
                    float s = i == 0 ? 1f : -1f;
                    var f = -s * Normal; var right = Vector3.Cross(Up, f);
                    var tr = tm[i].transform;
                    tr.rotation = Quaternion.LookRotation(f, Up);
                    tr.localScale = Vector3.one * k;
                    tr.position = Center + s * Normal * (Thick * 0.5f + 0.0015f) + Up * (Height * 0.45f) - right * (Width * 0.46f);
                    tm[i].text = cur;
                    tr.SetParent(host, true);
                }
                fitted = true;
            }
            bool front = Vector3.Dot(camPos - Center, Normal) >= 0f;
            rr[0].enabled = front; rr[1].enabled = !front;
        }

        public void Set(string text)
        {
            if (text == cur) return;
            cur = text;
            if (fitted) { tm[0].text = text; tm[1].text = text; }
        }

        /// <summary>화면 정면에서 보는 카메라 (OrbitCam yaw·pitch)</summary>
        public (Vector3 t, float d, float yaw, float pitch) View(float dist)
        {
            if (host != null) Center = host.TransformPoint(centerLocal);
            var n = Normal; n.y = 0; if (n.sqrMagnitude < 1e-6f) n = Vector3.back; n.Normalize();
            return (Center, dist, Mathf.Atan2(-n.x, -n.z) * Mathf.Rad2Deg, 8f);
        }

        public static string Bar(float k, int w)
        {
            k = Mathf.Clamp01(k); int f = Mathf.RoundToInt(k * w);
            return "[" + new string('#', f) + new string('.', w - f) + "]";
        }
    }

    /// <summary>토치 불꽃: 점화(작은 노란 불꽃) · 예열(푸른 속불꽃+겉불꽃, 강판에 닿는 불꽃) · 절단산소 제트(천공 중 강판 위 / 관통 후 강판 관통)</summary>
    public class TorchFlame
    {
        readonly Transform pilot, inner, outer, splash, jet; readonly Material mPilot, mInner, mOuter, mSplash, mJet;
        float t;
        public TorchFlame(Transform parent)
        {
            var root = new GameObject("FX_TorchFlame").transform; root.SetParent(parent, false);
            pilot = Make(root, "Flame_Pilot", new Color(1f, 0.72f, 0.2f), out mPilot);
            outer = Make(root, "Flame_Outer", new Color(0.25f, 0.45f, 1f), out mOuter);
            inner = Make(root, "Flame_Inner", new Color(0.75f, 0.9f, 1f), out mInner);
            splash = Make(root, "Flame_Splash", new Color(1f, 0.55f, 0.2f), out mSplash);
            jet = Make(root, "Jet_CuttingO2", new Color(1f, 0.95f, 0.75f), out mJet);
        }
        static Transform Make(Transform root, string n, Color c, out Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder); go.name = n;
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(root, false);
            m = new Material(FxShader.Get()) { color = c }; go.GetComponent<Renderer>().material = m;
            go.SetActive(false); return go.transform;
        }
        // 원기둥(높이 2) 을 top 에서 아래로 len 만큼, 지름 d
        static void Seg(Transform x, Vector3 top, float len, float d)
        {
            x.gameObject.SetActive(len > 0.0005f);
            x.position = top - Vector3.up * (len * 0.5f);
            x.rotation = Quaternion.identity;
            x.localScale = new Vector3(d, len * 0.5f, d);
        }
        public void Tick(Vector3 tip, float plateTop, bool pilotOn, bool preheatOn, bool jetOn, bool jetThrough)
        {
            t += Time.deltaTime;
            float fl = 1f + 0.12f * Mathf.Sin(t * 37f) + 0.08f * Mathf.Sin(t * 91f + 1.3f);
            float gap = Mathf.Max(0f, tip.y - plateTop);
            if (pilotOn) Seg(pilot, tip, 0.03f * fl, 0.012f); else pilot.gameObject.SetActive(false);
            if (preheatOn)
            {
                Seg(outer, tip, Mathf.Min(gap, 0.035f) * fl, 0.02f);
                Seg(inner, tip - Vector3.up * 0.0005f, Mathf.Min(gap * 0.8f, 0.012f), 0.01f);
                bool hits = gap < 0.035f;
                splash.gameObject.SetActive(hits);
                if (hits) { splash.position = new Vector3(tip.x, plateTop + 0.0008f, tip.z); splash.rotation = Quaternion.identity; splash.localScale = new Vector3(0.045f * fl, 0.0005f, 0.045f * fl); }
            }
            else { outer.gameObject.SetActive(false); inner.gameObject.SetActive(false); splash.gameObject.SetActive(false); }
            if (jetOn) Seg(jet, tip, gap + (jetThrough ? 0.06f : 0.001f), 0.004f * fl); else jet.gameObject.SetActive(false);
        }
    }
}
