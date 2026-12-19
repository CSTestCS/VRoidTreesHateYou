using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace VRoidTreesHateYou.Util
{
    /// <summary>
    /// Key presses that work whether the game uses Unity's legacy Input Manager or only the new
    /// Input System package (where UnityEngine.Input throws). The Input System is reached by
    /// reflection so the mod has no hard dependency on it.
    /// </summary>
    public static class KeyInput
    {
        private static bool _legacyFailed;
        private static bool _newResolved;
        private static PropertyInfo _keyboardCurrent;
        private static PropertyInfo _keyboardIndexer;
        private static Type _keyEnum;
        private static PropertyInfo _wasPressed;
        private static readonly Dictionary<KeyCode, object> KeyCache = new Dictionary<KeyCode, object>();

        public static bool GetKeyDown(KeyCode key)
        {
            if (key == KeyCode.None) return false;
            if (!_legacyFailed)
            {
                try { return Input.GetKeyDown(key); }
                catch (InvalidOperationException) { _legacyFailed = true; }
            }
            return NewInputSystemKeyDown(key);
        }

        private static bool NewInputSystemKeyDown(KeyCode key)
        {
            try
            {
                if (!_newResolved)
                {
                    _newResolved = true;
                    var kbType = FindType("UnityEngine.InputSystem.Keyboard");
                    _keyEnum = FindType("UnityEngine.InputSystem.Key");
                    if (kbType == null || _keyEnum == null) return false;
                    _keyboardCurrent = kbType.GetProperty("current", BindingFlags.Public | BindingFlags.Static);
                    _keyboardIndexer = kbType.GetProperty("Item", new[] { _keyEnum });
                    var buttonType = FindType("UnityEngine.InputSystem.Controls.ButtonControl");
                    _wasPressed = buttonType?.GetProperty("wasPressedThisFrame");
                }
                if (_keyboardCurrent == null || _keyboardIndexer == null || _wasPressed == null) return false;
                var keyboard = _keyboardCurrent.GetValue(null, null);
                if (keyboard == null) return false;
                if (!KeyCache.TryGetValue(key, out var k))
                {
                    k = ToKey(key);
                    KeyCache[key] = k;
                }
                if (k == null) return false;
                var control = _keyboardIndexer.GetValue(keyboard, new[] { k });
                return control != null && (bool)_wasPressed.GetValue(control, null);
            }
            catch
            {
                return false;
            }
        }

        private static object ToKey(KeyCode code)
        {
            string name = code.ToString();
            if (name.StartsWith("Alpha")) name = "Digit" + name.Substring(5);
            else if (name.StartsWith("Keypad")) name = "Numpad" + name.Substring(6);
            else if (name == "Return") name = "Enter";
            try { return Enum.Parse(_keyEnum, name, true); }
            catch { return null; }
        }

        private static Type FindType(string fullName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(fullName, false);
                if (t != null) return t;
            }
            return null;
        }
    }
}
