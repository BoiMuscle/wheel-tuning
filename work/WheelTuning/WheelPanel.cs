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
        private const int WheelbaseRow = 2, HeightRow = 3, TravelRow = 5, PowerRow = 6;
        private const int WheelbaseTicksPerUnit = 200; // Half a percentage point per tick.
        private static readonly string[] Names = {
            "Tire diameter", "Tire width", "Wheelbase", "Ride height", "Track width", "Suspension travel", "Engine power"
        };
        private static readonly int[] Minimum = { 100, 100, WheelbaseTicksPerUnit, 0, 100, 100, 100 };
        private static readonly int[] Maximum = {
            (int)MathF.Round(WheelSettings.MaxDiameter * 100), 160,
            (int)MathF.Round(WheelSettings.MaxWheelbase * WheelbaseTicksPerUnit), 30, 200,
            (int)MathF.Round(WheelSettings.MaxTravel * 100), (int)MathF.Round(WheelSettings.MaxPower * 100)
        };
        private readonly int[] values = (int[])Minimum.Clone();
        private readonly int[] draft = (int[])Minimum.Clone();
        private readonly float[] installed = new float[Minimum.Length];
        private bool stockRequested;

        internal WheelPanel()
        {
            for (int i = 0; i < Minimum.Length; i++) installed[i] = FromTicks(i, Minimum[i]);
        }

        internal float Diameter  { get => installed[0]; set => SetValue(0, value); }
        internal float Width     { get => installed[1]; set => SetValue(1, value); }
        internal float Wheelbase { get => installed[WheelbaseRow]; set => SetValue(WheelbaseRow, value); }
        internal float Lift      { get => installed[HeightRow]; set => SetValue(HeightRow, value); }
        internal float Track     { get => installed[4]; set => SetValue(4, value); }
        internal float Travel    { get => installed[TravelRow]; set => SetValue(TravelRow, value); }
        internal bool TravelSupported { get; set; } = true;
        internal float Power     { get => installed[PowerRow]; set => SetValue(PowerRow, value); }
        internal bool PowerSupported { get; set; } = true;
        internal bool IsOpen { get; private set; }
        // Set by the controller only while the local truck is eligible on the blue tarp.
        internal bool HasVehicle { get; set; }
        // Grip is live and independent of the mechanic's fitment draft.
        private const int MinGrip = 100, MaxGrip = 200;
        private int tractionPercent = MinGrip;
        private bool tractionAvailable;
        internal bool TractionAvailable
        {
            get => tractionAvailable;
            set
            {
                tractionAvailable = value;
                if (!value) CloseTraction();
            }
        }
        internal int TractionPercent
        {
            get => tractionPercent;
            set => tractionPercent = Math.Clamp(value, MinGrip, MaxGrip);
        }
        internal bool TractionOpen { get; private set; }
        internal Action TractionClosed { get; set; }
        internal bool RockLightsAvailable { get; set; }
        internal Action ToggleRockLights { get; set; }
        private bool AnyOpen => IsOpen || TractionOpen;
        internal string NetworkStatus { get; set; } = "";
        internal Func<WheelSettings, bool> TryApply { get; set; }
        internal Action Closed { get; set; }
        internal bool PreviewVisible { get; set; }
        internal bool TryPreview(out WheelSettings draftFit)
        {
            draftFit = default;
            if (!IsOpen || !HasVehicle || applying || !Application.isFocused) return false;
            // Travel and power take effect only after Apply.
            if (!HasChanges(TravelRow)) return false;
            draftFit = GetDraft();
            return draftFit.IsValid;
        }
        // Older presets can have finer precision than the sliders. Preserve
        // each unchanged value exactly. Home explicitly edits every field.
        private static int TicksPerUnit(int row) => row == WheelbaseRow ? WheelbaseTicksPerUnit : 100;
        private static float FromTicks(int row, int ticks) => (float)ticks / TicksPerUnit(row);
        private float DraftValue(int row) => !stockRequested && draft[row] == values[row]
            ? installed[row] : FromTicks(row, draft[row]);
        private WheelSettings GetDraft() => new(DraftValue(0), DraftValue(1), DraftValue(WheelbaseRow),
            DraftValue(HeightRow), DraftValue(4), DraftValue(TravelRow), DraftValue(PowerRow));
        private bool HasChanges(int count)
        {
            for (int i = 0; i < count; i++)
                if (DraftValue(i) != installed[i]) return true;
            return false;
        }
        private bool Changed => HasChanges(draft.Length);
        private bool CanApply => IsOpen && HasVehicle && !applying && Changed && TryApply != null;

        private const float PanelWidth = 414, Margin = 20;
        private const float TrackWidth = PanelWidth - Margin * 2, RowHeight = 68, RowTop = 90;
        // Keep the comparison bars directly under Suspension travel. Drawing
        // and pointer hit testing share the same offset below them.
        private const float RangeTop = RowTop + RowHeight * (TravelRow + 1), RangeHeight = 46;
        private static float RowY(int i) => RowTop + RowHeight * i + (i > TravelRow ? RangeHeight : 0);
        private static readonly float Footer = RowY(Names.Length);
        private static readonly float PanelHeight = Footer + 132;
        private const float GripFooter = RowTop + RowHeight + 2;
        private float Height => TractionOpen ? GripFooter + 82 : PanelHeight;
        // Use one coordinate system for the collapsed and expanded controls.
        // Both right edges sit 20 points inside the right of the viewport.
        private static readonly Rect Launcher = new Rect(PanelWidth - 155, 0, 155, 36);
        private static readonly Rect CloseButton = new Rect(PanelWidth - Margin - 110, 14, 110, 30);
        private static readonly Rect ResetButton = new Rect(Margin, Footer + 40, 133, 46);
        private static readonly Rect GripReset = new Rect(Margin, GripFooter + 16, 133, 46);
        private static readonly Rect ApplyButton = new Rect(165, Footer + 40, TrackWidth - 145, 46);
        private CursorLockMode oldLock;
        private bool oldVisible, applying, applyPressed, closePressed;
        private bool LauncherVisible => HasVehicle && Application.isFocused;
        private static bool PointerVisible => Cursor.visible && Cursor.lockState == CursorLockMode.None;
        private int selected, dragging = -1, direction;
        private float nextStep, scale, originX, originY;
        private Vector2 pointer;
        private GUIStyle title, label, fine, button;

        private void SetValue(int row, float value)
        {
            float min = FromTicks(row, Minimum[row]);
            installed[row] = float.IsFinite(value) ? Math.Clamp(value, min, FromTicks(row, Maximum[row])) : min;
            values[row] = (int)MathF.Round(installed[row] * TicksPerUnit(row));
        }

        private void Open()
        {
            if (IsOpen || !HasVehicle) return;
            CloseTraction();
            values.CopyTo(draft, 0);
            IsOpen = true;
            CaptureCursor();
        }

        private void OpenTraction()
        {
            if (TractionOpen || !TractionAvailable) return;
            Close();
            TractionOpen = true;
            CaptureCursor();
        }

        private void CaptureCursor()
        {
            oldLock = Cursor.lockState;
            oldVisible = Cursor.visible;
            selected = 0;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Layout();
        }

        private void Apply()
        {
            if (!CanApply) return;
            // Preserve the accepted values if the callback refreshes eligibility.
            var proposed = GetDraft();
            applying = true;
            try
            {
                if (!TryApply(proposed)) return;
                Diameter = proposed.Diameter;
                Width = proposed.Width;
                Wheelbase = proposed.Wheelbase;
                Lift = proposed.Lift;
                Track = proposed.Track;
                Travel = proposed.Travel;
                Power = proposed.Power;
                Close();
            }
            finally { applying = false; }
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
            PreviewVisible = false;
            stockRequested = false;
            values.CopyTo(draft, 0);
            try { Closed?.Invoke(); }
            finally { ReleaseCursor(); }
        }

        internal void CloseTraction()
        {
            if (!TractionOpen) return;
            TractionOpen = false;
            ReleaseCursor();
            TractionClosed?.Invoke();
        }

        private void ReleaseCursor()
        {
            dragging = -1;
            direction = 0;
            applyPressed = closePressed = false;
            scale = 0;
            try { Cursor.lockState = oldLock; }
            finally { Cursor.visible = oldVisible; }
        }

        private void CloseActive()
        {
            if (TractionOpen) CloseTraction();
            else Close();
        }

        internal void Update()
        {
            if (!Application.isFocused)
            {
                CloseActive();
                return;
            }
            if (!HasVehicle) Close();
            if (!HasVehicle && !TractionAvailable && !RockLightsAvailable) return;
            try { HandleInput(); }
            catch { CloseActive(); throw; }
        }

        private void Layout()
        {
            int w = Screen.width, h = Screen.height;
            if (w <= 0 || h <= 0) { scale = 0; return; }
            scale = MathF.Min(Math.Clamp(h / 1080f, 0.95f, 2f),
                MathF.Min(w / (PanelWidth + 40), h / (Height + 40)));
            originX = w - MathF.Round((PanelWidth + 20) * scale);
            originY = MathF.Round(20 * scale);
        }

        private void HandleInput()
        {
            var keys = Keyboard.current;
            if (HasVehicle && keys != null && keys.digit1Key.wasPressedThisFrame)
            {
                if (IsOpen) { Close(); return; }
                if (EditingText()) return;
                Open();
                return;
            }
            if (TractionAvailable && keys != null && keys.digit2Key.wasPressedThisFrame)
            {
                if (EditingText()) return;
                if (TractionOpen) CloseTraction();
                else OpenTraction();
                return;
            }
            if (RockLightsAvailable && !AnyOpen && keys != null && keys.digit3Key.wasPressedThisFrame && !EditingText())
            {
                ToggleRockLights?.Invoke();
                return;
            }
            if (!AnyOpen && !LauncherVisible) return;
            if (AnyOpen)
            {
                if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
                if (!Cursor.visible) Cursor.visible = true;
            }

            // Read the game's active Input System directly. IMGUI can receive only
            // repaint events when Unity's legacy input manager is disabled.
            Layout();
            if (scale <= 0) return;
            int rows = TractionOpen ? 1 : draft.Length;
            var mouse = Mouse.current;
            if (mouse != null)
            {
                Vector2 p = mouse.position.ReadValue();
                pointer = new Vector2((p.x - originX) / scale, (Screen.height - p.y - originY) / scale);
                bool pressed = mouse.leftButton.wasPressedThisFrame;
                if (!AnyOpen)
                {
                    if (pressed && PointerVisible && Launcher.Contains(pointer) && !EditingText()) Open();
                    return;
                }
                if (pressed)
                {
                    applyPressed = IsOpen && ApplyButton.Contains(pointer) && CanApply;
                    closePressed = CloseButton.Contains(pointer);
                    if ((TractionOpen ? GripReset : ResetButton).Contains(pointer)) { Reset(); return; }
                    for (int i = 0; i < rows; i++)
                    {
                        float top = RowY(i);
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
                    if (TractionOpen) TractionPercent = MinGrip + (int)MathF.Round(t * (MaxGrip - MinGrip));
                    else draft[i] = Minimum[i] + (int)MathF.Round(t * (Maximum[i] - Minimum[i]));
                }
                if (!mouse.leftButton.isPressed)
                {
                    dragging = -1;
                    bool confirm = applyPressed && ApplyButton.Contains(pointer);
                    bool cancel = closePressed && CloseButton.Contains(pointer);
                    applyPressed = closePressed = false;
                    if (cancel) { CloseActive(); return; }
                    if (confirm) { Apply(); return; }
                }
            }
            else { dragging = -1; applyPressed = closePressed = false; }
            if (!AnyOpen) return;
            if (keys == null || dragging >= 0 || applyPressed || closePressed) { direction = 0; return; }
            if (IsOpen && keys.ctrlKey.isPressed && keys.f10Key.wasPressedThisFrame) { Apply(); return; }
            if (keys.homeKey.wasPressedThisFrame) { Reset(); return; }
            if (keys.upArrowKey.wasPressedThisFrame) selected = (selected + rows - 1) % rows;
            if (keys.downArrowKey.wasPressedThisFrame) selected = (selected + 1) % rows;
            int step = (keys.rightArrowKey.isPressed ? 1 : 0) - (keys.leftArrowKey.isPressed ? 1 : 0);
            float now = Time.unscaledTime;
            if (step != 0 && (step != direction || now >= nextStep))
            {
                if (TractionOpen) TractionPercent += step;
                else draft[selected] = Math.Clamp(draft[selected] + step, Minimum[selected], Maximum[selected]);
                nextStep = now + (direction == step ? 0.055f : 0.36f);
            }
            direction = step;
        }

        private void Reset()
        {
            if (TractionOpen) TractionPercent = MinGrip;
            else
            {
                stockRequested = true;
                Minimum.CopyTo(draft, 0);
            }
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

        private static string Amount(int i, int value) => i switch
        {
            HeightRow => value == 0 ? "0 cm" : $"+{value} cm",
            WheelbaseRow => $"{value * .5f:0.#}%",
            _ => value + "%"
        };

        private void DrawRow(int i, string name, int min, int max, int current, int proposed)
        {
            float top = RowY(i);
            float perUnit = TrackWidth / (max - min);
            float progress = (proposed - min) * perUnit;
            float marker = Margin + (current - min) * perUnit;
            bool focused = selected == i;
            Color tint = focused ? Accent : Active;
            Print(label, name, focused ? Accent : Text, Margin - 2, top, 190, 24);
            bool changed = IsOpen && DraftValue(i) != installed[i];
            string amount = Amount(i, current);
            if (IsOpen && installed[i] != FromTicks(i, current))
                amount = i == HeightRow ? $"+{installed[i] * 100f:0.##} cm" : $"{installed[i] * 100f:0.##}%";
            if (changed) amount += "  to  " + Amount(i, proposed);
            Print(label, amount, focused ? Accent : changed ? Active : Text,
                PanelWidth - Margin - 180, top, 182, 24, TextAnchor.MiddleRight);
            Fill(Margin, top + 32, TrackWidth, 5, Line);
            Fill(Margin, top + 32, progress, 5, tint);
            if (changed) Fill(marker - 1, top + 29, 2, 11, Dim);
            Fill(Margin + progress - 6, top + 26, 12, 17, Back);
            Fill(Margin + progress - 4, top + 27, 8, 15, focused ? Accent : Text);
            Print(fine, Amount(i, min), Dim, Margin - 2, top + 43, 72, 22);
            if (i == TravelRow)
                Print(fine, "Illustrative range", Dim, Margin + 72, top + 43, TrackWidth - 144, 22, TextAnchor.MiddleCenter);
            if (i == PowerRow)
                Print(fine, PowerSupported ? "Relative to fitted engine" : "Host uses fitted power",
                    PowerSupported ? Dim : Accent, Margin + 72, top + 43, TrackWidth - 144, 22, TextAnchor.MiddleCenter);
            Print(fine, Amount(i, max), Dim, PanelWidth - Margin - 70, top + 43, 72, 22, TextAnchor.MiddleRight);
        }

        private void DrawTraction()
        {
            Print(title, "Traction", Text, Margin - 2, 12, 235, 32);
            DrawButton(CloseButton, "Close   [2]", true);
            Print(fine, "Changes take effect immediately.", Active, Margin - 2, 44, TrackWidth + 4, 36);
            Fill(Margin, 82, TrackWidth, 1, Line);
            DrawRow(0, "Tire grip", MinGrip, MaxGrip, TractionPercent, TractionPercent);
            Fill(Margin, GripFooter, TrackWidth, 1, Line);
            DrawButton(GripReset, "Reset   [Home]", true);
            Print(fine, "Left / Right   Adjust by 1%", Dim,
                PanelWidth - Margin - 220, GripFooter + 16, 222, 46, TextAnchor.MiddleRight);
        }

        private void DrawRange(string caption, int percent, float top, Color ink)
        {
            // A common scale compares travel limits without moving the parked
            // chassis or implying the vehicle will sit any higher.
            const float x = Margin + 72, full = TrackWidth - 126;
            Print(fine, caption, ink, Margin - 2, top, 70, 18);
            Fill(x, top + 7, full, 4, Chip);
            Fill(x, top + 7, full * percent / Maximum[TravelRow], 4, ink);
            Print(fine, percent + "%", ink, PanelWidth - Margin - 50, top, 52, 18, TextAnchor.MiddleRight);
        }

        private string FitmentStatus()
        {
            bool power = DraftValue(PowerRow) != Power;
            bool travel = DraftValue(TravelRow) != Travel;
            if (power && !PowerSupported)
                return "This host uses fitted power. Apply saves your choice.";
            if (travel && !TravelSupported)
                return "This host uses stock travel. Apply saves your choice.";
            if (power)
                return travel ? "Travel and power change after Apply." : "Engine power changes after Apply.";
            if (travel) return "Apply to test travel on uneven ground.";
            if (!TravelSupported && (selected == TravelRow || (!Changed && Travel != 1f)))
                return "This host uses stock travel.";
            return !Changed ? "No changes" : PreviewVisible ? "Live preview" : "Changes pending";
        }

        private void DrawFitmentControls()
        {
            DrawRange("Stock", Minimum[TravelRow], RangeTop, Dim);
            DrawRange("Selected", draft[TravelRow], RangeTop + 19, Active);
            Fill(Margin, Footer, TrackWidth, 1, Line);
            Print(fine, FitmentStatus(), Changed ? CanApply ? Active : Accent : Dim,
                Margin - 2, Footer + 6, TrackWidth, 26);
            DrawButton(ResetButton, "Stock   [Home]", true);
            DrawButton(ApplyButton, "Apply for free   [Ctrl+F10]", CanApply, true);
            Print(fine, "Up / Down   Select", Dim, Margin - 2, Footer + 93, 160, 24);
            string step = selected == HeightRow ? "1 cm" : selected == WheelbaseRow ? "0.5%" : "1%";
            Print(fine, "Left / Right   Adjust by " + step,
                Dim, PanelWidth - Margin - 220, Footer + 93, 222, 24, TextAnchor.MiddleRight);
        }

        internal void OnGUI()
        {
            if (scale <= 0 || Event.current.type != EventType.Repaint || (!AnyOpen && !LauncherVisible)) return;
            Color color = GUI.color, content = GUI.contentColor;
            int depth = GUI.depth;
            try
            {
                GUI.depth = -900;
                GUI.contentColor = Color.white;
                button ??= MakeStyle(true);
                button.fontSize = (int)MathF.Round(13 * scale);
                if (!AnyOpen)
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
                Fill(3, 4, PanelWidth, Height, new Color(0, 0, 0, 0.26f));
                Fill(0, 0, PanelWidth, Height, Back);
                Fill(0, 0, PanelWidth, 3, Accent);
                if (TractionOpen)
                {
                    DrawTraction();
                    return;
                }
                Print(title, "Wheel tuning", Text, Margin - 2, 12, 235, 32);
                DrawButton(CloseButton, Changed ? "Discard   [1]" : "Close   [1]", true);
                string status = !string.IsNullOrWhiteSpace(NetworkStatus) ? NetworkStatus :
                    "Stay on the blue tarp while you tune your wheels.";
                Print(fine, status, HasVehicle ? Active : Dim, Margin - 2, 44, TrackWidth + 4, 36);
                Fill(Margin, 82, TrackWidth, 1, Line);
                for (int i = 0; i < values.Length; i++)
                    DrawRow(i, Names[i], Minimum[i], Maximum[i], values[i], draft[i]);
                DrawFitmentControls();
            }
            catch
            {
                CloseActive();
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
