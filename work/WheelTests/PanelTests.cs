using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using WheelTuning;

internal static class PanelTests
{
    internal static int Run()
    {
        int checks = 0, applies = 0, discards = 0, saves = 0, saved = 0;
        var panel = new WheelPanel();
        var lastApplied = WheelSettings.Default;
        panel.TryApply = value => { applies++; lastApplied = value; return true; };
        panel.Closed = () => discards++;
        panel.TractionClosed = () =>
        {
            Check(!panel.TractionOpen && Cursor.lockState == CursorLockMode.Locked && !Cursor.visible,
                "save runs after cursor release");
            saves++;
            saved = panel.TractionPercent;
        };
        void Check(bool ok, string label)
        {
            if (!ok) throw new Exception("Panel input: " + label);
            checks++;
        }
        void Tick(Action<Keyboard> press = null, float seconds = .5f)
        {
            Keyboard.current = new Keyboard();
            press?.Invoke(Keyboard.current);
            Time.unscaledTime += seconds;
            panel.Update();
            GUI.labels.Clear();
            GUI.fills.Clear();
            panel.OnGUI();
        }
        void One() => Tick(k => k.digit1Key.wasPressedThisFrame = true);
        void Two() => Tick(k => k.digit2Key.wasPressedThisFrame = true);
        void Right(float seconds = .5f) => Tick(k => k.rightArrowKey.isPressed = true, seconds);
        void Apply() => Tick(k => k.ctrlKey.isPressed = k.f10Key.wasPressedThisFrame = true);
        void MouseAt(float x, float y, bool down)
        {
            var mouse = Mouse.current;
            mouse.position = new Vector2(x, Screen.height - y);
            mouse.leftButton.wasPressedThisFrame = down && !mouse.leftButton.isPressed;
            mouse.leftButton.isPressed = down;
            Tick();
            mouse.leftButton.wasPressedThisFrame = false;
        }
        void Click(string label)
        {
            Rect r = GUI.labels[label];
            MouseAt(r.x + r.width / 2, r.y + r.height / 2, true);
            MouseAt(r.x + r.width / 2, r.y + r.height / 2, false);
        }
        Rect GaugeBar(string caption)
        {
            Rect label = GUI.labels[caption];
            // The colored portion is drawn over the full-length background.
            return GUI.fills.FindLast(r => r.x >= label.x + label.width &&
                r.y >= label.y && r.y + r.height <= label.y + label.height);
        }

        Check(panel.TractionPercent == 100, "starts at 100%");
        panel.TractionPercent = int.MaxValue;
        Check(panel.TractionPercent == 200, "clamps above maximum");
        panel.TractionPercent = int.MinValue;
        Check(panel.TractionPercent == 100, "clamps below minimum");
        panel.HasVehicle = true;
        Two();
        Check(!panel.TractionOpen && !Cursor.visible, "mechanic access alone cannot grant traction");
        panel.TractionAvailable = true;
        panel.HasVehicle = false;
        Tick();
        Check(GUI.labels.Count == 0, "no driving HUD while closed");
        EventSystem.current = new EventSystem { currentSelectedGameObject = new GameObject() };
        EventSystem.current.currentSelectedGameObject.component = new UnityEngine.UI.InputField { isFocused = true };
        Two();
        Check(!panel.TractionOpen, "ignore 2 in text field");
        EventSystem.current.currentSelectedGameObject.component = new Il2CppTMPro.TMP_InputField { isFocused = true };
        Two();
        Check(!panel.TractionOpen, "ignore 2 in TextMeshPro field");
        EventSystem.current = null;
        Two();
        Check(panel.TractionOpen && !panel.IsOpen && Cursor.visible && Cursor.lockState == CursorLockMode.None,
            "2 opens off the tarp and captures the cursor");
        Check(GUI.labels.ContainsKey("Tire grip") && !GUI.labels.ContainsKey("Tire diameter") &&
            !GUI.labels.ContainsKey("Suspension travel") && !GUI.labels.ContainsKey("Illustrative range"),
            "only grip controls are drawn");
        panel.Close();
        One();
        Check(panel.TractionOpen && saves == 0, "leaving the tarp and pressing 1 off the tarp do not close grip");
        Right();
        Right(.1f);
        Check(panel.TractionPercent == 101 && GUI.labels.ContainsKey("101%"), "one live step before repeat delay");
        Right(.3f);
        Right(.06f);
        Check(panel.TractionPercent == 103, "held key repeats");
        Tick(k => k.leftArrowKey.isPressed = true);
        Check(panel.TractionPercent == 102, "reverse direction immediately");
        Tick(k => k.homeKey.wasPressedThisFrame = true);
        Check(panel.TractionPercent == 100, "Home resets live grip");
        Tick(k => k.leftArrowKey.isPressed = true);
        Check(panel.TractionPercent == 100, "minimum enforced while adjusting");
        // At 1080p the panel has a 20px right inset and the track spans x=20..394.
        float left = Screen.width - 414, y = 20 + 90 + 34;
        MouseAt(left, y, true);
        for (int i = 0; i <= 100; i++)
        {
            MouseAt(left + 374 * i / 100f, y, true);
            Check(panel.TractionPercent == 100 + i && !panel.TryPreview(out _) && saves == 0,
                "live grip drag at step " + i);
        }
        MouseAt(left + 440, y, true);
        Check(panel.TractionPercent == 200, "drag beyond right edge");
        MouseAt(left - 100, y, true);
        Check(panel.TractionPercent == 100, "drag beyond left edge");
        MouseAt(left + 187, y, true);
        MouseAt(left + 187, y, false);
        Apply();
        Check(panel.TractionPercent == 150 && applies == 0 && panel.TractionOpen, "grip does not apply dimensions");
        Click("Close   [2]");
        panel.CloseTraction();
        Check(saves == 1 && saved == 150 && discards == 0, "mouse close saves once");
        Two();
        Check(panel.TractionPercent == 150, "reopen keeps applied value");
        Click("Reset   [Home]");
        Check(panel.TractionPercent == 100, "mouse reset");
        Right();
        Two();
        Check(saved == 101 && saves == 2 && !panel.TractionOpen, "key close retains current value");

        panel.HasVehicle = true;
        One();
        Right();
        Check(panel.TryPreview(out var draft) && draft.Diameter == 1.01f && panel.Diameter == 1,
            "mechanic draft remains separate from installed values");
        Two();
        Check(!panel.IsOpen && panel.TractionOpen && !panel.TryPreview(out _) && discards == 1,
            "switching to grip cancels the unconfirmed preview");
        Apply();
        Right();
        One();
        Check(!panel.TractionOpen && panel.IsOpen && saved == 102 && saves == 3 && !panel.TryPreview(out _),
            "switching back to mechanic saves grip and starts a clean draft");
        Check(applies == 0 && panel.Diameter == 1, "switches never apply a draft");
        Right();
        Apply();
        Check(applies == 1 && panel.Diameter == 1.01f && panel.TractionPercent == 102 && !panel.IsOpen,
            "free fitment works independently");
        One();
        Apply();
        Check(applies == 1 && panel.IsOpen, "unchanged setup cannot be applied again");
        MouseAt(left + 374, y, true);
        MouseAt(left + 374, y, false);
        float axleY = y + 2 * 68;
        MouseAt(left + 374, axleY, true);
        MouseAt(left + 374, axleY, false);
        Check(panel.TryPreview(out draft) && draft.Diameter == 2.8f && draft.Wheelbase == 1.725f,
            "mouse reaches both exact expanded maxima in preview");
        Check(GUI.labels.ContainsKey($"{172.5f:0.#}%") && GUI.labels.ContainsKey("280%"),
            "exact maximum labels");
        Tick(k => k.leftArrowKey.isPressed = true);
        Check(panel.TryPreview(out draft) && draft.Wheelbase == 1.72f, "one half-percent wheelbase step");
        Right();
        Click("Apply for free   [Ctrl+F10]");
        Check(applies == 2 && lastApplied == (WheelSettings.Default with { Diameter = 2.8f, Wheelbase = 1.725f }) &&
            !panel.IsOpen, "free apply receives both exact previewed maxima");
        One();
        Check(panel.Wheelbase == 1.725f && !panel.TryPreview(out _), "reopened panel keeps fractional wheelbase");
        Tick(k => k.homeKey.wasPressedThisFrame = true);
        Apply();
        Check(applies == 3 && lastApplied == WheelSettings.Default, "free stock reset");
        Check(panel.Travel == 1f, "travel starts at 100%");
        One();
        Check(GUI.labels.ContainsKey("Suspension travel") && GUI.labels.ContainsKey("Illustrative range"),
            "sixth slider and travel comparison visible");
        Check(GaugeBar("Stock").width > 0 && GaugeBar("Selected").width == GaugeBar("Stock").width,
            "stock and selected ranges start equal");
        Tick(k => k.upArrowKey.wasPressedThisFrame = true);
        Right();
        Check(!panel.TryPreview(out _) && panel.Travel == 1f && GUI.labels.ContainsKey("100%  to  101%"),
            "keyboard reaches travel in one-percent steps without moving the parked car");
        panel.PreviewVisible = true; // stale result from a prior render pass
        Tick();
        Check(!GUI.labels.ContainsKey("Live preview") && GUI.labels.ContainsKey("Apply to test travel on uneven ground."),
            "travel does not claim a static preview");
        float travelY = y + 5 * 68;
        MouseAt(left + 187, travelY, true);
        Check(GaugeBar("Selected").width == 1.5f * GaugeBar("Stock").width && panel.Travel == 1f,
            "150 percent range displayed during drag without committing");
        MouseAt(left + 374, travelY, true);
        MouseAt(left + 374, travelY, false);
        Right();
        Check(GaugeBar("Selected").width == 2 * GaugeBar("Stock").width && !panel.TryPreview(out _),
            "travel clamps at 200 percent with a double range bar");
        panel.TravelSupported = false;
        Tick();
        Check(GUI.labels.ContainsKey("This host uses stock travel. Apply saves your choice."),
            "legacy host limits are clear before Apply");
        Apply();
        var maxTravel = WheelSettings.Default with { Travel = 2f };
        Check(applies == 4 && panel.Travel == 2f && lastApplied == maxTravel && panel.TractionPercent == 102,
            "travel alone applies without editing grip");
        Check(!new PreviewFit(WheelSettings.Default, maxTravel).Visible,
            "a changed travel limit alone cannot move the static preview");
        One();
        Check(GUI.labels.ContainsKey("This host uses stock travel.") && panel.Travel == 2f,
            "legacy host keeps saved travel and shows its active limit");
        panel.TravelSupported = true;
        Tick(k => k.homeKey.wasPressedThisFrame = true);
        Check(panel.Travel == 2f && GaugeBar("Stock").width == GaugeBar("Selected").width,
            "Home drafts stock without changing installed travel");
        One();
        One();
        Check(panel.Travel == 2f && GaugeBar("Selected").width == GaugeBar("Stock").width * 2,
            "closing discards the reset draft");
        Click("Stock   [Home]");
        Right();
        Check(panel.TryPreview(out draft) && draft.Travel == 1f && draft.Diameter == 1.01f &&
            new PreviewFit(maxTravel, draft).Visible, "mixed drafts still preview the tire change");
        Click("Stock   [Home]");
        Apply();
        Check(applies == 5 && panel.Travel == 1f && lastApplied == WheelSettings.Default, "reset travel to stock");

        foreach (var (w, h) in new[] { (640, 480), (1280, 720), (3840, 2160) })
        {
            Screen.width = w;
            Screen.height = h;
            One();
            foreach (var rect in GUI.labels.Values)
                Check(rect.x >= 0 && rect.y >= 0 && rect.x + rect.width <= w && rect.y + rect.height <= h,
                    "label fits viewport " + h);
            Check(GUI.fills.TrueForAll(r => r.x >= 0 && r.y >= 0 && r.x + r.width <= w && r.y + r.height <= h),
                "control backgrounds fit viewport " + h);
            Rect row = GUI.labels["Suspension travel"];
            Rect foot = GUI.labels["Apply for free   [Ctrl+F10]"];
            Check(row.y > GUI.labels["Track width"].y && GaugeBar("Selected").y > row.y + row.height &&
                GaugeBar("Selected").y < foot.y && GaugeBar("Stock").width > 0, "gauge fits above Apply " + h);
            // Infer the slider endpoints from the rendered title and button.
            float pointerY = row.y + row.height * 34 / 24;
            float pointerX = foot.x + foot.width;
            MouseAt(pointerX, pointerY, true);
            MouseAt(pointerX, pointerY, false);
            Check(MathF.Abs(GaugeBar("Selected").width - GaugeBar("Stock").width * 2) <= 1,
                "scaled travel drag reaches full range " + h);
            Click("Apply for free   [Ctrl+F10]");
            Check(lastApplied == maxTravel && !panel.IsOpen, "scaled Apply accepts travel " + h);
            One();
            Click("Stock   [Home]");
            Click("Apply for free   [Ctrl+F10]");
            Check(lastApplied == WheelSettings.Default && !panel.IsOpen, "scaled reset and apply " + h);
        }
        Screen.width = 1920;
        Screen.height = 1080;
        Two();
        MouseAt(left + 374, y, true);
        panel.TractionAvailable = false;
        Check(!panel.TractionOpen && saves == 4 && saved == 200, "authority loss immediately ends drag");
        panel.TractionAvailable = true;
        Two();
        MouseAt(left, y, false);
        Check(panel.TractionPercent == 200, "stale drag cleared on reentry");
        Application.isFocused = false;
        Two();
        Check(!panel.TractionOpen && saves == 5, "loss of focus closes instead of reopening");
        Application.isFocused = true;
        Cursor.lockState = CursorLockMode.Confined;
        Cursor.visible = true;
        panel.TractionClosed = null;
        Two();
        Two();
        Check(Cursor.lockState == CursorLockMode.Confined && Cursor.visible,
            "restore original visible cursor and confinement");
        Console.WriteLine($"PASS {checks} wheel and live traction panel checks");
        return checks;
    }
}
