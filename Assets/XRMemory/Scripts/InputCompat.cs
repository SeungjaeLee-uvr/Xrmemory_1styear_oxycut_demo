// 입력 호환 계층: 구 Input Manager 와 새 Input System 중 프로젝트에서 켜진 쪽을 자동으로 쓴다.
// (Unity 6 새 프로젝트 기본값은 새 Input System — OnMouseDown 이 동작하지 않으므로 직접 레이캐스트한다)
using UnityEngine;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

namespace XRMemory
{
    public static class InputCompat
    {
        public static Vector2 MousePos
        {
            get
            {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                return Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
#else
                return Input.mousePosition;
#endif
            }
        }

        public static bool LeftDown
        {
            get
            {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#else
                return Input.GetMouseButtonDown(0);
#endif
            }
        }

        public static bool LeftUp
        {
            get
            {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                return Mouse.current != null && Mouse.current.leftButton.wasReleasedThisFrame;
#else
                return Input.GetMouseButtonUp(0);
#endif
            }
        }

        public static bool RightHeld
        {
            get
            {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                return Mouse.current != null && Mouse.current.rightButton.isPressed;
#else
                return Input.GetMouseButton(1);
#endif
            }
        }

        public static bool MiddleHeld
        {
            get
            {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                return Mouse.current != null && Mouse.current.middleButton.isPressed;
#else
                return Input.GetMouseButton(2);
#endif
            }
        }

        public static Vector2 MouseDelta
        {
            get
            {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                return Mouse.current != null ? Mouse.current.delta.ReadValue() * 0.1f : Vector2.zero;
#else
                return new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
#endif
            }
        }

        public static float Scroll
        {
            get
            {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                return Mouse.current != null ? Mouse.current.scroll.ReadValue().y / 120f : 0f;
#else
                return Input.mouseScrollDelta.y;
#endif
            }
        }

        /// <summary>키 이름("1"~"0", "A"~"Z", "F1"~"F12", "Space", "Left", "Right", "Up", "Down", "Tab")이 이번 프레임에 눌렸는지</summary>
        public static bool KeyDown(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            var kb = Keyboard.current;
            if (kb == null) return false;
            if (name.Length == 1 && char.IsDigit(name[0]))
            {
                Key dk = (Key)System.Enum.Parse(typeof(Key), "Digit" + name);
                Key nk = (Key)System.Enum.Parse(typeof(Key), "Numpad" + name);
                return kb[dk].wasPressedThisFrame || kb[nk].wasPressedThisFrame;
            }
            Key k;
            string n = name == "Left" ? "LeftArrow" : name == "Right" ? "RightArrow" : name == "Up" ? "UpArrow" : name == "Down" ? "DownArrow" : name;
            if (!System.Enum.TryParse(n, true, out k)) return false;
            return kb[k].wasPressedThisFrame;
#else
            if (name.Length == 1 && char.IsDigit(name[0]))
                return Input.GetKeyDown((KeyCode)System.Enum.Parse(typeof(KeyCode), "Alpha" + name)) || Input.GetKeyDown((KeyCode)System.Enum.Parse(typeof(KeyCode), "Keypad" + name));
            string n = name == "Left" ? "LeftArrow" : name == "Right" ? "RightArrow" : name == "Up" ? "UpArrow" : name == "Down" ? "DownArrow" : name;
            KeyCode kc;
            if (!System.Enum.TryParse(n, true, out kc)) return false;
            return Input.GetKeyDown(kc);
#endif
        }

        /// <summary>Shift 가 눌려 있는지</summary>
        public static bool Shift
        {
            get
            {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                return Keyboard.current != null && Keyboard.current.shiftKey.isPressed;
#else
                return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#endif
            }
        }
    }
}
