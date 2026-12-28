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
        void Three() => Tick(k => k.digit3Key.wasPressedThisFrame = true);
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

        int lightPresses = 0;
        panel.ToggleRockLights = () => lightPresses++;
        Three();
        Check(lightPresses == 0, "3 needs driving access");
        panel.RockLightsAvailable = true;
        Three();
        Tick(k => k.digit3Key.isPressed = true);
        Check(lightPresses == 1 && !panel.IsOpen && !panel.TractionOpen && !Cursor.visible,
            "3 works off the tarp without opening a panel or repeating while held");
        Three();
        Check(lightPresses == 2, "second press can switch lights off");
        Application.isFocused = false;
        Three();
        Application.isFocused = true;
        Check(lightPresses == 2, "ignore 3 when unfocused");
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
        Three();
        Check(lightPresses == 2, "ignore 3 in text fields");
        Two();
        Check(!panel.TractionOpen, "ignore 2 in text field");
        EventSystem.current.currentSelectedGameObject.component = new Il2CppTMPro.TMP_InputField { isFocused = true };
        Three();
        Check(lightPresses == 2, "ignore 3 in TextMeshPro fields");
        Two();
        Check(!panel.TractionOpen, "ignore 2 in TextMeshPro field");
        EventSystem.current = null;
        Two();
        Check(panel.TractionOpen && !panel.IsOpen && Cursor.visible && Cursor.lockState == CursorLockMode.None,
            "2 opens off the tarp and captures the cursor");
        Three();
        Check(lightPresses == 2 && panel.TractionOpen, "3 leaves the traction panel alone");
        Check(GUI.labels.ContainsKey("Tire grip") && !GUI.labels.ContainsKey("Tire diameter") &&
            !GUI.labels.ContainsKey("Suspension travel") && !GUI.labels.ContainsKey("Illustrative range") &&
            !GUI.labels.ContainsKey("Engine power"),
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
        Three();
        Check(lightPresses == 2 && panel.IsOpen, "3 leaves a mechanic draft alone");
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
        Tick(k => k.upArrowKey.wasPressedThisFrame = true); // engine power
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

        Check(panel.Power == 1f && panel.PowerSupported, "fresh engine power defaults to fitted output");
        One();
        Tick(k => k.upArrowKey.wasPressedThisFrame = true);
        Right();
        panel.PreviewVisible = true;
        Tick();
        Check(panel.Power == 1f && GUI.labels.ContainsKey("100%  to  101%") &&
            GUI.labels.ContainsKey("Engine power changes after Apply.") && !GUI.labels.ContainsKey("Live preview") &&
            !panel.TryPreview(out _), "engine-only step never previews a static mesh or writes installed power");
        Tick(k => k.leftArrowKey.isPressed = true);
        Tick(k => k.leftArrowKey.isPressed = true);
        Check(GUI.labels.ContainsKey("No changes"), "engine lower limit is fitted power");
        float engineY = y + 6 * 68 + 46;
        for (int tick = 0; tick <= 100; tick++)
        {
            MouseAt(left + 374 * tick / 100f, engineY, true);
            string amount = tick == 0 ? "No changes" : $"100%  to  {100 + tick}%";
            Check(GUI.labels.ContainsKey(amount) && !panel.TryPreview(out _) && panel.Power == 1f &&
                GaugeBar("Stock").width == GaugeBar("Selected").width, "power drag detent " + tick);
        }
        MouseAt(left + 374, engineY, false);
        Right();
        Check(GUI.labels.ContainsKey("100%  to  200%"), "cannot exceed twice fitted engine power");
        panel.PowerSupported = false;
        Tick();
        Check(GUI.labels.ContainsKey("Host uses fitted power") &&
            GUI.labels.ContainsKey("This host uses fitted power. Apply saves your choice."),
            "older host explains the engine limit");
        Apply();
        var maxPower = WheelSettings.Default with { Power = 2f };
        Check(lastApplied == maxPower && applies == 6 && panel.Power == 2f && panel.Travel == 1f &&
            panel.TractionPercent == 102, "engine-only Apply changes neither travel nor grip");
        Check(!new PreviewFit(WheelSettings.Default, maxPower).Visible && !new PreviewFit(maxTravel, maxPower).Visible,
            "engine power and suspension travel differences cannot move a parked mesh");
        One();
        Check(panel.Power == 2f && GUI.labels.ContainsKey("Host uses fitted power"),
            "a legacy host does not discard saved engine power");
        panel.PowerSupported = true;
        Tick(k => k.homeKey.wasPressedThisFrame = true);
        Check(!panel.TryPreview(out _) && panel.Power == 2f && GUI.labels.ContainsKey("200%  to  100%"),
            "Home drafts fitted power");
        One();
        One();
        Check(panel.Power == 2f && GUI.labels.ContainsKey("No changes") &&
            GUI.labels.ContainsKey("Relative to fitted engine"), "discarded reset leaves the original power installed");
        Click("Stock   [Home]");
        Right();
        Check(panel.TryPreview(out draft) && draft.Power == 1f && draft.Diameter == 1.01f &&
            new PreviewFit(maxPower, draft).Visible, "power and tire draft previews the tire dimensions");
        Click("Stock   [Home]");
        MouseAt(left + 187, travelY, true);
        MouseAt(left + 187, travelY, false);
        Check(GUI.labels.ContainsKey("Travel and power change after Apply.") && !panel.TryPreview(out _),
            "combined engine and travel draft waits for Apply");
        Click("Stock   [Home]");
        Apply();
        Check(lastApplied == WheelSettings.Default && panel.Power == 1f && panel.Travel == 1f,
            "reset removes engine-only settings");

        foreach (var (w, h) in new[] { (640, 480), (800, 600), (1280, 720), (1920, 1080), (3840, 2160) })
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
            Rect power = GUI.labels["Engine power"];
            Rect foot = GUI.labels["Apply for free   [Ctrl+F10]"];
            Check(row.y > GUI.labels["Track width"].y && GaugeBar("Stock").y > row.y + row.height &&
                GaugeBar("Selected").y + GaugeBar("Selected").height < power.y && GaugeBar("Stock").width > 0 &&
                power.y + power.height < foot.y, "travel gauge, engine slider and Apply are separate " + h);
            // Infer the slider endpoints from the rendered title and button.
            float pointerY = row.y + row.height * 34 / 24;
            float pointerX = foot.x + foot.width;
            MouseAt(pointerX, pointerY, true);
            MouseAt(pointerX, pointerY, false);
            Check(MathF.Abs(GaugeBar("Selected").width - GaugeBar("Stock").width * 2) <= 1,
                "scaled travel drag reaches full range " + h);
            float enginePointer = power.y + power.height * 34 / 24;
            MouseAt(pointerX, enginePointer, true);
            MouseAt(pointerX, enginePointer, false);
            Click("Apply for free   [Ctrl+F10]");
            Check(lastApplied == (maxTravel with { Power = 2f }) && !panel.IsOpen,
                "scaled Apply accepts both travel and engine power " + h);
            One();
            Click("Stock   [Home]");
            Click("Apply for free   [Ctrl+F10]");
            Check(lastApplied == WheelSettings.Default && !panel.IsOpen, "scaled reset and apply " + h);
        }
        Screen.width = 1920;
        Screen.height = 1080;
        // Exercise an existing non-stock model rather than assuming all the
        // other settings are still at their defaults when power is edited.
        var fitted = new WheelSettings(1.473f, 1.234f, 1.374f, .165f, 1.582f, 1.713f);
        panel.Diameter = fitted.Diameter;
        panel.Width = fitted.Width;
        panel.Wheelbase = fitted.Wheelbase;
        panel.Lift = fitted.Lift;
        panel.Track = fitted.Track;
        panel.Travel = fitted.Travel;
        One();
        Check(GUI.labels.ContainsKey($"{123.4f:0.##}%") && GUI.labels.ContainsKey($"+{16.5f:0.##} cm"),
            "older width and lift display their actual fractional values");
        Tick(k => k.upArrowKey.wasPressedThisFrame = true);
        Right();
        Apply();
        var powered = fitted with { Power = 1.01f };
        Check(lastApplied == powered && !new PreviewFit(fitted, powered).Visible,
            "power-only apply preserves the exact installed suspension and wheel settings");
        One();
        MouseAt(left + 374, engineY, true);
        MouseAt(left + 374, engineY, false);
        MouseAt(left + 187, travelY, true);
        MouseAt(left + 187, travelY, false);
        Check(!panel.TryPreview(out _), "travel and power alone leave fitted meshes untouched");
        MouseAt(left + 187, y, true);
        MouseAt(left + 187, y, false);
        Check(panel.TryPreview(out draft) && draft.Power == 2f && draft.Travel == 1.5f && draft.Diameter == 1.9f,
            "mixed settings share one draft");
        var mixed = new PreviewFit(powered, draft);
        var visualOnly = new PreviewFit(powered, powered with { Diameter = 1.9f });
        var axle = FittedAxle.At(-1f, -1f, 1f);
        Check(mixed.Visible && mixed.DiameterRatio == visualOnly.DiameterRatio &&
            mixed.WidthRatio == visualOnly.WidthRatio && mixed.BodyRise(.42f) == visualOnly.BodyRise(.42f) &&
            mixed.WheelRise(.42f) == visualOnly.WheelRise(.42f) && mixed.Lateral(.85f) == visualOnly.Lateral(.85f) &&
            mixed.Longitudinal(axle) == visualOnly.Longitudinal(axle),
            "power and travel have no effect on the geometry projected by a mixed preview");
        One();
        Check(panel.Power == powered.Power && panel.Travel == powered.Travel &&
            panel.Diameter == powered.Diameter && lastApplied == powered, "discard keeps the fitted setup intact");
        One();
        Tick(k => k.homeKey.wasPressedThisFrame = true);
        Check(panel.TryPreview(out draft) && draft == WheelSettings.Default,
            "Home resets fractional presets as well as engine power");
        One();
        One();
        Right();
        Apply();
        Check(lastApplied == (powered with { Diameter = 1.48f }),
            "reopening after a canceled Home snaps only the row the driver edits");
        panel.Width = 1.003f;
        panel.Diameter = panel.Wheelbase = panel.Track = panel.Travel = panel.Power = 1f;
        panel.Lift = 0f;
        One();
        Check(!panel.TryPreview(out _), "baseline that rounds to stock does not create a draft");
        Click("Stock   [Home]");
        Check(panel.TryPreview(out draft) && draft == WheelSettings.Default, "explicit reset of sub-tick differences");
        Apply();
        Check(panel.Width == 1f && lastApplied == WheelSettings.Default && !panel.IsOpen,
            "explicit stock accepts even when all tick positions already match");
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
