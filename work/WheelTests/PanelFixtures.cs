using System.Collections.Generic;

// Only the engine surface used by WheelPanel. Tests send input to the production
// panel and inspect its labels and control positions without requiring Unity.
namespace UnityEngine
{
    internal class Object
    {
        public static implicit operator bool(Object value) => value != null;
    }

    internal sealed class GameObject : Object
    {
        internal Object component;
        internal T GetComponentInParent<T>() where T : class => component as T;
    }

    internal enum CursorLockMode { None, Locked, Confined }
    internal static class Application { internal static bool isFocused = true; }
    internal static class Cursor
    {
        internal static CursorLockMode lockState = CursorLockMode.Locked;
        internal static bool visible;
    }
    internal static class Time { internal static float unscaledTime; }
    internal static class Screen { internal static int width = 1920, height = 1080; }
    internal readonly record struct Vector2(float x, float y)
    {
        internal Vector2 ReadValue() => this;
    }
    internal readonly record struct Rect(float x, float y, float width, float height)
    {
        internal bool Contains(Vector2 p) => p.x >= x && p.y >= y && p.x < x + width && p.y < y + height;
    }
    internal readonly record struct Color(float r, float g, float b, float a = 1f)
    {
        internal static Color white => new(1, 1, 1);
    }
    internal enum FontStyle { Normal, Bold }
    internal enum TextAnchor { MiddleCenter, MiddleLeft, MiddleRight }
    internal enum EventType { Repaint }
    internal sealed class Event
    {
        internal static Event current = new();
        internal EventType type = EventType.Repaint;
    }
    internal sealed class GUIStyleState { internal Color textColor; }
    internal sealed class GUIStyle
    {
        internal GUIStyle(GUIStyle src = null) { }
        internal FontStyle fontStyle;
        internal TextAnchor alignment;
        internal bool wordWrap, richText;
        internal GUIStyleState normal = new(), hover = new();
        internal int fontSize;
    }
    internal sealed class GUISkin { internal GUIStyle label = new(); }
    internal static class Texture2D { internal static readonly object whiteTexture = new(); }
    internal static class GUI
    {
        internal static Color color, contentColor;
        internal static int depth;
        internal static GUISkin skin = new();
        internal static readonly Dictionary<string, Rect> labels = new();
        internal static readonly List<Rect> fills = new();
        internal static void DrawTexture(Rect box, object texture) => fills.Add(box);
        internal static void Label(Rect box, string text, GUIStyle style) => labels[text] = box;
    }
}

namespace UnityEngine.UI
{
    internal sealed class InputField : Object { internal bool isFocused; }
}
namespace Il2CppTMPro
{
    internal sealed class TMP_InputField : UnityEngine.Object { internal bool isFocused; }
}
namespace UnityEngine.EventSystems
{
    internal sealed class EventSystem : Object
    {
        internal static EventSystem current;
        internal GameObject currentSelectedGameObject;
    }
}
namespace UnityEngine.InputSystem
{
    internal sealed class Button { internal bool isPressed, wasPressedThisFrame; }
    internal sealed class Keyboard
    {
        internal static Keyboard current = new();
        internal Button digit1Key = new(), digit2Key = new(), digit3Key = new(), ctrlKey = new(), f10Key = new(), homeKey = new();
        internal Button upArrowKey = new(), downArrowKey = new(), rightArrowKey = new(), leftArrowKey = new();
    }
    internal sealed class Mouse
    {
        internal static Mouse current = new();
        internal Vector2 position;
        internal Button leftButton = new();
    }
}
