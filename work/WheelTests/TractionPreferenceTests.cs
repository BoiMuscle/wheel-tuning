using System;
using System.IO;
using WheelTuning;

internal static class TractionPreferenceTests
{
    internal static int Run()
    {
        string folder = Path.Combine(Path.GetTempPath(), "wheel-grip-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "traction-percent.txt");
        var prefs = new TractionPreference(folder);
        int checks = 0;
        void Check(bool ok, string label) { if (!ok) throw new Exception("Grip preference: " + label); checks++; }
        try
        {
            Check(prefs.Load() == 100, "new install starts at baseline");
            prefs.Save(100);
            Check(!File.Exists(path), "opening the menu alone writes nothing");
            prefs.Save(163);
            Check(new TractionPreference(folder).Load() == 163, "driver setting survives a restart");
            prefs.Save(200);
            Check(new TractionPreference(folder).Load() == 200, "maximum persists");
            prefs.Save(100);
            Check(new TractionPreference(folder).Load() == 100, "reset persists");
            foreach (string broken in new[] { "NaN", "99", "201", "1.5", "", new string('9', 40) })
            {
                File.WriteAllText(path, broken);
                Check(prefs.Load() == 100, "invalid setting falls back to baseline");
            }
            prefs.Save(125);
            try { prefs.Save(99); throw new Exception("Out-of-range grip accepted"); }
            catch (ArgumentOutOfRangeException) { checks++; }
            Check(prefs.Load() == 125, "rejected edit preserves previous setting");
            return checks;
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
