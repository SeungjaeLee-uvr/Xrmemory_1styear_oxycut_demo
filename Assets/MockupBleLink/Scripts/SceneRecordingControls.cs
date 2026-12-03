#if UNITY_EDITOR
using System;
using UnityEngine;
using XRMemory;

namespace MockupBleLink
{
    // Game UI는 런타임 어셈블리에 두고 Editor 녹화기에 요청만 전달한다.
    public static class SceneRecordingControls
    {
        public static Action StartRequested, StopRequested;
        public static Func<bool> IsRecording, IsSaving;
        public static Func<string> Status;

        static float Scale => Mathf.Clamp(Screen.height / 1080f, 0.6f, 2f);
        static Rect Panel
        {
            get
            {
                float width = Mathf.Min(380, Screen.width / Scale - 16);
                return new Rect((Screen.width / Scale - width) * 0.5f, 8, width, 104);
            }
        }

        public static bool Contains(Vector2 mouse)
        {
            return Panel.Contains(new Vector2(mouse.x, Screen.height - mouse.y) / Scale);
        }

        public static void HandleKeys()
        {
            if (InputCompat.Shift) return;
            if (InputCompat.KeyDown("E")) StopRequested?.Invoke();
            else if (InputCompat.KeyDown("R")) StartRequested?.Invoke();
        }

        public static void Draw()
        {
            var matrix = GUI.matrix;
            var color = GUI.color;
            var background = GUI.backgroundColor;
            bool enabled = GUI.enabled;
            GUI.matrix = Matrix4x4.Scale(new Vector3(Scale, Scale, 1));
            GUI.color = Color.white;
            GUI.backgroundColor = Color.white;
            var panel = Panel;
            var label = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
            var button = new GUIStyle(GUI.skin.button) { fontSize = 15 };
            bool recording = IsRecording?.Invoke() == true;
            bool saving = IsSaving?.Invoke() == true;
            GUI.color = new Color(0.04f, 0.06f, 0.09f, 0.96f);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(panel.x + 10, panel.y + 5, panel.width - 20, 22), recording ? "● 6개 뷰 메모리 수집 중" : saving ? "6개 뷰 MP4 저장 중 / 대기" : "6개 뷰 MP4 녹화", label);
            float width = (panel.width - 26) / 2;
            GUI.enabled = !recording && !saving && StartRequested != null;
            if (GUI.Button(new Rect(panel.x + 10, panel.y + 30, width, 32), "녹화 시작 [R]", button))
            {
                GUIUtility.keyboardControl = 0;
                StartRequested?.Invoke();
            }
            GUI.enabled = recording && StopRequested != null;
            if (GUI.Button(new Rect(panel.x + 16 + width, panel.y + 30, width, 32), "녹화 종료 [E]", button))
            {
                GUIUtility.keyboardControl = 0;
                StopRequested?.Invoke();
            }
            GUI.enabled = true;
            string status = Status?.Invoke() ?? "녹화 기능을 불러오는 중입니다.";
            GUI.Label(new Rect(panel.x + 10, panel.y + 67, panel.width - 20, 34), new GUIContent(status, status), label);
            GUI.enabled = enabled;
            GUI.color = color;
            GUI.backgroundColor = background;
            GUI.matrix = matrix;
        }
    }
}
#endif
