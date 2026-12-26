using System;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace WheelTuning
{
    internal sealed class WheelPanel
    {
        private const int HeightRow = 3;
        private static readonly string[] Names = { "Tire diameter", "Tire width", "Wheelbase", "Ride height", "Track width" };
        private static readonly int[] Minimum = { 100, 100, 100, 0, 100 };
        private static readonly int[] Maximum = { 140, 160, 115, 30, 200 };
        private static readonly int[] Defaults = { 100, 100, 100, 0, 100 };
        // The public slider values always describe the paid setup. Only the
        // render preview and an explicit purchase may read the draft.
        private readonly int[] values = (int[])Defaults.Clone();
        private readonly int[] draft = (int[])Defaults.Clone();

        internal float Diameter  { get => values[0] / 100f; set => SetValue(0, value); }
        internal float Width     { get => values[1] / 100f; set => SetValue(1, value); }
        internal float Wheelbase { get => values[2] / 100f; set => SetValue(2, value); }
        internal float Lift      { get => values[HeightRow] / 100f; set => SetValue(HeightRow, value); }
        internal float Track     { get => values[4] / 100f; set => SetValue(4, value); }
        internal bool IsOpen { get; private set; }
        // Set by the controller only while the local truck is eligible on the blue tarp.
        internal bool HasVehicle { get; set; }
        internal string NetworkStatus { get; set; } = "";
        internal int Pebbles { get; set; }
        internal int Price { get; set; } = 50;
        internal Func<float, float, float, float, float, bool> TryPurchase { get; set; }
        internal Action Closed { get; set; }
        internal bool PreviewVisible { get; set; }
        internal bool TryPreview(out WheelSettings draftFit)
        {
            draftFit = default;
            if (!IsOpen || !HasVehicle || purchasing || !Changed || !Application.isFocused) return false;
            draftFit = new WheelSettings(draft[0] / 100f, draft[1] / 100f, draft[2] / 100f,
                draft[HeightRow] / 100f, draft[4] / 100f);
            return draftFit.IsValid;
        }
        private bool Changed => !values.AsSpan().SequenceEqual(draft);
        private bool CanApply => IsOpen && HasVehicle && !purchasing && Changed &&
            TryPurchase != null && Price > 0 && Pebbles >= Price;

        private const float PanelWidth = 414, Margin = 20;
        private const float TrackWidth = PanelWidth - Margin * 2, RowHeight = 68, RowTop = 90;
        private static readonly float Footer = RowTop + RowHeight * Names.Length + 2;
        private static readonly float PanelHeight = Footer + 132;
        // Use one coordinate system for the collapsed and expanded controls.
        // Both right edges sit 20 points inside the right of the viewport.
        private static readonly Rect Launcher = new Rect(PanelWidth - 155, 0, 155, 36);
        private static readonly Rect CloseButton = new Rect(PanelWidth - Margin - 110, 14, 110, 30);
        private static readonly Rect ResetButton = new Rect(Margin, Footer + 40, 133, 46);
        private static readonly Rect ApplyButton = new Rect(165, Footer + 40, TrackWidth - 145, 46);
        private CursorLockMode oldLock;
        private bool oldVisible, purchasing, applyPressed, closePressed;
        private bool LauncherVisible => HasVehicle && Application.isFocused;
        private static bool PointerVisible => Cursor.visible && Cursor.lockState == CursorLockMode.None;
        private int selected, dragging = -1, direction;
        private float nextStep, scale, originX, originY;
        private Vector2 pointer;
        private GUIStyle title, label, fine, button;

        // Each slider ticks in hundredths, either percent or centimetres.
        private void SetValue(int row, float value)
        {
            values[row] = float.IsFinite(value)
                ? (int)MathF.Round(Math.Clamp(value * 100f, Minimum[row], Maximum[row]))
                : Defaults[row];
        }

        private void Open()
        {
            if (IsOpen || !HasVehicle) return;
            values.CopyTo(draft, 0);
            oldLock = Cursor.lockState;
            oldVisible = Cursor.visible;
            selected = 0;
            IsOpen = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void Apply()
        {
            if (!CanApply) return;
            // Preserve the accepted values if the callback refreshes eligibility.
            var offer = (int[])draft.Clone();
            purchasing = true;
            try
            {
                if (!TryPurchase(offer[0] / 100f, offer[1] / 100f, offer[2] / 100f,
                    offer[3] / 100f, offer[4] / 100f)) return;
                offer.CopyTo(values, 0);
                Close();
            }
            finally { purchasing = false; }
        }

        private static bool EditingText()
        {
            var system = EventSystem.current;
            var target = system ? system.currentSelectedGameObject : null;
            if (!target) return false;
            var tmp = target.GetComponentInParent<TMP_InputField>();
            if (tmp && tmp.isFocused) return true;
            var field = target.GetComponentInParent<InputField>();
            return field && field.isFocused;
        }

        internal void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            dragging = -1;
            direction = 0;
            applyPressed = closePressed = false;
            scale = 0;
            PreviewVisible = false;
            values.CopyTo(draft, 0);
            try
            {
                Closed?.Invoke();
                Cursor.lockState = oldLock;
            }
            finally { Cursor.visible = oldVisible; }
        }

        internal void Update()
        {
            if (!HasVehicle || !Application.isFocused)
            {
                Close();
                return;
            }
            try { HandleInput(); }
            catch { Close(); throw; }
        }

        private void HandleInput()
        {
            var keys = Keyboard.current;
            if (keys != null && keys.digit1Key.wasPressedThisFrame)
            {
                if (IsOpen) { Close(); return; }
                if (EditingText()) return;
                Open();
                return;
            }
            if (!IsOpen && !LauncherVisible) return;
            if (IsOpen)
            {
                if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
                if (!Cursor.visible) Cursor.visible = true;
            }

            // Read the game's active Input System directly. IMGUI can receive only
            // repaint events when Unity's legacy input manager is disabled.
            int w = Screen.width, h = Screen.height;
            if (w <= 0 || h <= 0) return;
            scale = MathF.Min(Math.Clamp(h / 1080f, 0.95f, 2f),
                MathF.Min(w / (PanelWidth + 40), h / (PanelHeight + 40)));
            originX = w - MathF.Round((PanelWidth + 20) * scale);
            originY = MathF.Round(20 * scale);
            var mouse = Mouse.current;
            if (mouse != null)
            {
                Vector2 p = mouse.position.ReadValue();
                pointer = new Vector2((p.x - originX) / scale, (h - p.y - originY) / scale);
                bool pressed = mouse.leftButton.wasPressedThisFrame;
                if (!IsOpen)
                {
                    if (pressed && PointerVisible && Launcher.Contains(pointer) && !EditingText()) Open();
                    return;
                }
                if (pressed)
                {
                    applyPressed = ApplyButton.Contains(pointer) && CanApply;
                    closePressed = CloseButton.Contains(pointer);
                    if (ResetButton.Contains(pointer)) { Reset(); return; }
                    for (int i = 0; i < draft.Length; i++)
                    {
                        float top = RowTop + i * RowHeight;
                        if (pointer.x < Margin - 7 || pointer.x > Margin + TrackWidth + 7 ||
                            pointer.y < top || pointer.y >= top + RowHeight) continue;
                        selected = i;
                        if (MathF.Abs(pointer.y - top - 34) <= 13) dragging = i;
                    }
                }
                if (dragging >= 0)
                {
                    int i = dragging;
                    float t = Math.Clamp((pointer.x - Margin) / TrackWidth, 0f, 1f);
                    draft[i] = Minimum[i] + (int)MathF.Round(t * (Maximum[i] - Minimum[i]));
                }
                if (!mouse.leftButton.isPressed)
                {
                    dragging = -1;
                    bool confirm = applyPressed && ApplyButton.Contains(pointer);
                    bool cancel = closePressed && CloseButton.Contains(pointer);
                    applyPressed = closePressed = false;
                    if (cancel) { Close(); return; }
                    if (confirm) { Apply(); return; }
                }
            }
            else { dragging = -1; applyPressed = closePressed = false; }
            if (!IsOpen) return;
            if (keys == null || dragging >= 0 || applyPressed || closePressed) { direction = 0; return; }
            if (keys.ctrlKey.isPressed && keys.f10Key.wasPressedThisFrame) { Apply(); return; }
            if (keys.homeKey.wasPressedThisFrame) { Reset(); return; }
            if (keys.upArrowKey.wasPressedThisFrame) selected = (selected + values.Length - 1) % values.Length;
            if (keys.downArrowKey.wasPressedThisFrame) selected = (selected + 1) % values.Length;
            int step = (keys.rightArrowKey.isPressed ? 1 : 0) - (keys.leftArrowKey.isPressed ? 1 : 0);
            float now = Time.unscaledTime;
            if (step != 0 && (step != direction || now >= nextStep))
            {
                draft[selected] = Math.Clamp(draft[selected] + step, Minimum[selected], Maximum[selected]);
                nextStep = now + (direction == step ? 0.055f : 0.36f);
            }
            direction = step;
        }

        private void Reset()
        {
            Defaults.CopyTo(draft, 0);
            direction = 0;
            dragging = -1;
        }

        private static readonly Color Back = new Color(0.058f, 0.095f, 0.106f, 0.97f);
        private static readonly Color Line = new Color(0.245f, 0.306f, 0.318f);
        private static readonly Color Chip = new Color(0.16f, 0.225f, 0.237f);
        private static readonly Color Text = new Color(0.967f, 0.965f, 0.922f);
        private static readonly Color Dim = new Color(0.70f, 0.772f, 0.775f);
        private static readonly Color Accent = new Color(1f, 0.747f, 0.353f);
        private static readonly Color Active = new Color(0.486f, 0.842f, 0.756f);

        private Rect Box(float x, float y, float width, float height) => new Rect(
            originX + MathF.Round(scale * x), originY + MathF.Round(scale * y),
            MathF.Max(1, MathF.Round(scale * width)), MathF.Max(1, MathF.Round(scale * height)));

        private void Fill(float x, float y, float width, float height, Color color)
        {
            if (width <= 0) return;
            GUI.color = color;
            GUI.DrawTexture(Box(x, y, width, height), Texture2D.whiteTexture);
        }

        private static GUIStyle MakeStyle(bool bold, bool wrap = false)
        {
            var style = new GUIStyle(GUI.skin.label);
            style.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            style.wordWrap = wrap;
            style.richText = false;
            style.normal.textColor = Color.white;
            style.hover.textColor = Color.white;
            return style;
        }

        private void Print(GUIStyle style, string text, Color ink, float x, float y, float w, float h,
            TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            GUI.color = ink;
            style.alignment = anchor;
            GUI.Label(Box(x, y, w, h), text, style);
        }

        private void DrawButton(Rect r, string text, bool enabled, bool primary = false)
        {
            bool hover = enabled && PointerVisible && r.Contains(pointer);
            bool bright = enabled && (hover || primary);
            Fill(r.x, r.y, r.width, r.height, hover ? Accent : bright ? Active : Chip);
            Print(button, text, bright ? Back : enabled ? Text : Dim,
                r.x, r.y, r.width, r.height, TextAnchor.MiddleCenter);
        }

        private static string Amount(int i, int value) =>
            i == HeightRow ? value == 0 ? "0 cm" : $"+{value} cm" : value + "%";

        private void DrawRow(int i)
        {
            float top = RowTop + RowHeight * i;
            float perUnit = TrackWidth / (Maximum[i] - Minimum[i]);
            float progress = (draft[i] - Minimum[i]) * perUnit;
            float marker = Margin + (values[i] - Minimum[i]) * perUnit;
            bool focused = HasVehicle && selected == i;
            Color tint = !HasVehicle ? Line : focused ? Accent : Active;
            Print(label, Names[i], focused ? Accent : Text, Margin - 2, top, 190, 24);
            bool changed = draft[i] != values[i];
            string amount = changed ? Amount(i, values[i]) + "  to  " + Amount(i, draft[i]) : Amount(i, values[i]);
            Print(label, amount, focused ? Accent : changed ? Active : Text,
                PanelWidth - Margin - 180, top, 182, 24, TextAnchor.MiddleRight);
            Fill(Margin, top + 32, TrackWidth, 5, Line);
            Fill(Margin, top + 32, progress, 5, tint);
            Fill(marker - 1, top + 29, 2, 11, Dim);
            Fill(Margin + progress - 6, top + 26, 12, 17, Back);
            Fill(Margin + progress - 4, top + 27, 8, 15, focused ? Accent : HasVehicle ? Text : Dim);
            Print(fine, Amount(i, Minimum[i]), Dim, Margin - 2, top + 43, 72, 22);
            Print(fine, Amount(i, Maximum[i]), Dim, PanelWidth - Margin - 70, top + 43, 72, 22, TextAnchor.MiddleRight);
        }

        private void DrawPurchase()
        {
            Fill(Margin, Footer, TrackWidth, 1, Line);
            string funds = Pebbles >= 0 ? $"{Pebbles:N0} Pebbles available" : "Checking balance";
            Print(fine, funds, Text, Margin - 2, Footer + 6, 196, 26);
            string state = !Changed ? "No changes" : Pebbles < 0 ? "Waiting for balance" :
                Pebbles < Price ? $"Need {Price - Pebbles} more" : PreviewVisible ? "Live preview" : "Changes pending";
            Print(fine, state, Changed ? CanApply ? Active : Accent : Dim,
                PanelWidth - Margin - 175, Footer + 6, 177, 26, TextAnchor.MiddleRight);
            DrawButton(ResetButton, "Stock   [Home]", true);
            DrawButton(ApplyButton, $"Apply  {Price} Pebbles   [Ctrl+F10]", CanApply, true);
            Print(fine, "Up / Down   Select", Dim, Margin - 2, Footer + 93, 160, 24);
            Print(fine, selected == HeightRow ? "Left / Right   Adjust by 1 cm" : "Left / Right   Adjust by 1%",
                Dim, PanelWidth - Margin - 220, Footer + 93, 222, 24, TextAnchor.MiddleRight);
        }

        internal void OnGUI()
        {
            if (scale <= 0 || Event.current.type != EventType.Repaint || (!IsOpen && !LauncherVisible)) return;
            Color color = GUI.color, content = GUI.contentColor;
            int depth = GUI.depth;
            try
            {
                GUI.depth = -900;
                GUI.contentColor = Color.white;
                button ??= MakeStyle(true);
                button.fontSize = (int)MathF.Round(13 * scale);
                if (!IsOpen)
                {
                    DrawButton(Launcher, "Wheel tuning   [1]", true);
                    Fill(Launcher.x, Launcher.y, 3, Launcher.height, Accent);
                    return;
                }
                title ??= MakeStyle(true);
                label ??= MakeStyle(true);
                fine ??= MakeStyle(false, true);
                title.fontSize = (int)MathF.Round(21 * scale);
                label.fontSize = (int)MathF.Round(16 * scale);
                fine.fontSize = (int)MathF.Round(13 * scale);
                Fill(3, 4, PanelWidth, PanelHeight, new Color(0, 0, 0, 0.26f));
                Fill(0, 0, PanelWidth, PanelHeight, Back);
                Fill(0, 0, PanelWidth, 3, Accent);
                Print(title, "Wheel tuning", Text, Margin - 2, 12, 235, 32);
                DrawButton(CloseButton, Changed ? "Discard   [1]" : "Close   [1]", true);
                string status = !string.IsNullOrWhiteSpace(NetworkStatus) ? NetworkStatus :
                    "Stay on the blue tarp while you tune your wheels.";
                Print(fine, status, HasVehicle ? Active : Dim, Margin - 2, 44, TrackWidth + 4, 36);
                Fill(Margin, 82, TrackWidth, 1, Line);
                for (int i = 0; i < values.Length; i++) DrawRow(i);
                DrawPurchase();
            }
            catch
            {
                Close();
                throw;
            }
            finally
            {
                GUI.color = color;
                GUI.contentColor = content;
                GUI.depth = depth;
            }
        }
    }
}
