using System;
using System.IO;
using WheelTuning;

int assertions = WireTests.Run() + BillingTests.Run() + PreviewTests.Run() + TractionTests.Run()
    + TractionPreferenceTests.Run() + PanelTests.Run() + SuspensionTests.Run() + PowerTests.Run()
    + RockLightTests.Run() + WheelSimulationTests.Run() + WheelDimensionTests.Run() + WheelPoseWireTests.Run()
    + WheelPosePlaybackTests.Run();
var root = Path.Combine(Path.GetTempPath(), "wheel-tuning-test-" + Guid.NewGuid().ToString("N"));
string path = Path.Combine(root, "presets.json");
try
{
    void Check(bool yes, string label) { if (!yes) throw new Exception("Preset assertion failed: " + label); ++assertions; }
    void Throws<T>(Action action, string label) where T : Exception
    {
        try { action(); }
        catch (T) { ++assertions; return; }
        throw new Exception("Expected error: " + label);
    }
    var stock = WheelSettings.Default;
    Check(stock.Travel == 1f && stock.IsValid, "fresh setup has stock travel");
    Check(stock.Power == 1f && WheelSettings.MaxPower == 2f, "engine starts fitted and doubles at most");
    var paid = new WheelSettings(1.10f, 1.20f, 1.05f, .15f, 1.17f);
    WheelPresets Open(string name, long born)
    {
        var p = new WheelPresets(path, name, born);
        p.Load();
        return p;
    }
    Throws<ArgumentException>(() => new WheelPresets(path, " ", 1), "blank profile");
    Throws<ArgumentOutOfRangeException>(() => new WheelPresets(path, "A", 0), "missing creation time");
    Throws<InvalidOperationException>(() => new WheelPresets(path, "A", 1).Commit("Burro", paid), "unloaded");
    Check(Open("A", 1).Get("Burro") == stock, "fresh profile");
    Directory.CreateDirectory(root);
    string legacy = @"{
        ""Burro"":{""Diameter"":1.4,""Width"":0.7,""Wheelbase"":0.85},
        ""Mammoth"":{""Diameter"":0.8,""Width"":1.3,""Wheelbase"":1.05,""Lift"":0.15},
        ""Down"":{""Diameter"":0.8,""Width"":0.9,""Wheelbase"":0.97},
        ""Small"":{""Diameter"":0.79,""Width"":1.5,""Wheelbase"":1},
        ""Narrow"":{""Diameter"":1.3,""Width"":0.69,""Wheelbase"":1},
        ""Short"":{""Diameter"":1.3,""Width"":1,""Wheelbase"":0.84},
        ""Large"":{""Diameter"":1.41,""Width"":1.3,""Wheelbase"":1},
        ""High"":{""Diameter"":1.3,""Width"":1,""Wheelbase"":1,""Lift"":0.31},
        ""Travel"":{""Diameter"":1.3,""Width"":1,""Wheelbase"":1,""Travel"":1.5},
        ""Power"":{""Diameter"":1.3,""Width"":1,""Wheelbase"":1,""Power"":1.5},
        ""Bad"":{""Diameter"":""NaN"",""Width"":1.3,""Wheelbase"":1},
        ""Infinite"":{""Diameter"":1e999,""Width"":1.3,""Wheelbase"":1},
        ""Empty"":null
    }";
    File.WriteAllText(path, legacy);
    var presets = Open("A", 1);
    Check(File.ReadAllText(path) == legacy, "original retained");
    Check(presets.Get("Burro") == new WheelSettings(1.4f, 1f, 1f), "legacy three fields");
    var mammoth = new WheelSettings(1f, 1.3f, 1.05f, .15f);
    Check(presets.Get("Mammoth") == mammoth, "legacy four fields");
    foreach (string car in new [] { "Down", "Small", "Narrow", "Short", "Large", "High", "Travel", "Power", "Bad", "Infinite", "Empty" })
        Check(presets.Get(car) == stock, "legacy limits " + car);
    var second = Open("B", 1);
    var reused = Open("A", 2);
    Check(second.Get("Burro") == stock && reused.Get("Mammoth") == stock, "one-time migration");
    Check(second.FilePath != presets.FilePath && reused.FilePath != presets.FilePath, "profile identity");
    Check(Path.GetDirectoryName(Open("../unsafe", 3).FilePath) == root, "name stays inside directory");
    foreach (var bad in new [] { paid with { Track = .99f }, paid with { Track = 2.01f },
        paid with { Diameter = .8f }, paid with { Width = .95f }, paid with { Wheelbase = .87f },
        paid with { Lift = float.NaN }, paid with { Width = float.PositiveInfinity },
        paid with { Travel = .99f }, paid with { Travel = 2.01f }, paid with { Travel = float.NaN },
        paid with { Travel = float.PositiveInfinity },
        paid with { Power = .99f }, paid with { Power = 2.01f }, paid with { Power = float.NaN },
        paid with { Power = float.PositiveInfinity }, paid with { Power = float.NegativeInfinity },
        paid with { Wheelbase = 1.726f }, paid with { Diameter = 2.801f } })
        Throws<ArgumentOutOfRangeException>(() => presets.Commit("Burro", bad), "invalid purchase");
    Check(presets.Get("Burro") == new WheelSettings(1.4f, 1f, 1f), "invalid purchases rejected");
    presets.Commit("Burro", paid);
    var restored = Open("A", 1);
    Check(restored.Get("Burro") == paid, "all five purchased dimensions persisted");
    Check(restored.Get("Mammoth") == mammoth, "other vehicles preserved");
    // Paid and extended fits had five fields. The next version added travel.
    File.WriteAllText(second.FilePath, @"{
        ""Burro"":{""Diameter"":1.1,""Width"":1.2,""Wheelbase"":1.05,""Lift"":0.15,""Track"":1.3},
        ""Sixteen"":{""Diameter"":2.8,""Width"":1.6,""Wheelbase"":1.725,""Lift"":0.3,""Track"":2},
        ""Seventeen"":{""Diameter"":2.8,""Width"":1.6,""Wheelbase"":1.725,""Lift"":0.3,""Track"":2,""Travel"":1.83}
    }");
    Check(Path.GetFileName(second.FilePath).StartsWith("presets-v3-"), "v3 paid profile path retained");
    string previous = File.ReadAllText(second.FilePath);
    var updated = Open("B", 1);
    Check(updated.Get("Burro") == (paid with { Track = 1.3f }), "older paid v3 dimensions retained");
    Check(updated.Get("Sixteen") == new WheelSettings(2.8f, 1.6f, 1.725f, .30f, 2f, 1f),
        "five-field extended profile keeps all dimensions and defaults to stock travel");
    Check(updated.Get("Seventeen") == new WheelSettings(2.8f, 1.6f, 1.725f, .30f, 2f, 1.83f, 1f),
        "six-field profile keeps suspension travel and defaults to fitted engine power");
    Check(File.ReadAllText(second.FilePath) == previous, "loading v3 never rewrites purchases");
    updated.Commit("Mammoth", paid with { Track = 2f });
    Check(Open("B", 1).Get("Mammoth") == (paid with { Track = 2f }), "200 percent track persisted");
    var extended = new WheelSettings(2.8f, 1.6f, 1.725f, .30f, 2f, 2f, 2f);
    updated.Commit("Burro", extended);
    Check(Open("B", 1).Get("Burro") == extended, "extended diameter and half-percent wheelbase persist exactly");
    Check(Open("B", 1).Get("Mammoth") == (paid with { Track = 2f }), "larger Burro setup leaves other vehicles intact");
    updated.Commit("Scout", stock with { Travel = 1.37f });
    Check(Open("B", 1).Get("Scout") == (stock with { Travel = 1.37f }), "travel-only setup persists");
    Check(Open("A", 1).Get("Scout") == stock, "travel stays with its profile");
    updated.Commit("Scout", stock);
    Check(Open("B", 1).Get("Scout") == stock, "travel reset persists");
    updated.Commit("Scout", stock with { Power = 1.47f });
    Check(Open("B", 1).Get("Scout") == (stock with { Power = 1.47f }), "engine-only setup persists");
    Check(Open("A", 1).Get("Scout") == stock && Open("B", 1).Get("Burro") == extended,
        "power stays with the active model and profile");
    updated.Commit("Scout", stock);
    Check(Open("B", 1).Get("Scout") == stock && !File.ReadAllText(updated.FilePath).Contains("Scout"),
        "stock engine reset removes an otherwise empty fitment");
    Check(Open("A", 1).Get("Burro") == paid, "other profile does not overwrite purchase");
    Check(Open("A", 2).Get("Burro") == stock, "reused slot stays clean");
    restored.Commit("Burro", stock);
    restored.Commit("Mammoth", stock);
    Check(File.ReadAllText(restored.FilePath).Trim() == "{}", "full reset");
    Check(Open("A", 1).Get("Burro") == stock, "legacy cannot override reset");
    Check(Open("B", 1).Get("Burro") == extended, "reset scoped to active profile");

    // Occupy the intended destination with a directory to force the final
    // rename to fail, without depending on platform-specific permissions.
    Directory.CreateDirectory(reused.FilePath);
    try
    {
        bool failed = false;
        try { reused.Commit("Burro", paid); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed = true; }
        Check(failed && reused.Get("Burro") == stock, "failed write never changes live settings");
        Check(Directory.GetFiles(root, "*.tmp").Length == 0, "failed write cleans temporary file");
    }
    finally { Directory.Delete(reused.FilePath); }
    reused.Commit("Burro", paid);
    Check(Open("A", 2).Get("Burro") == paid, "successful retry");
    File.WriteAllText(reused.FilePath, @"{
        ""Down"":{""Diameter"":0.8,""Width"":1.4,""Wheelbase"":1,""Lift"":0,""Track"":1},
        ""NoTrack"":{""Diameter"":1.1,""Width"":1.4,""Wheelbase"":1,""Lift"":0},
        ""BadTrack"":{""Diameter"":1.1,""Width"":1.4,""Wheelbase"":1,""Lift"":0,""Track"":2.01},
        ""ZeroTravel"":{""Diameter"":1.1,""Width"":1.4,""Wheelbase"":1,""Lift"":0,""Track"":1,""Travel"":0},
        ""BadTravel"":{""Diameter"":1.1,""Width"":1.4,""Wheelbase"":1,""Lift"":0,""Track"":1,""Travel"":2.01},
        ""NullTravel"":{""Diameter"":1.1,""Width"":1.4,""Wheelbase"":1,""Lift"":0,""Track"":1,""Travel"":null},
        ""TextTravel"":{""Diameter"":1.1,""Width"":1.4,""Wheelbase"":1,""Lift"":0,""Track"":1,""Travel"":""1.5""}
    }");
    reused.Load();
    foreach (string car in new [] { "Burro", "Down", "NoTrack", "BadTrack", "ZeroTravel", "BadTravel", "NullTravel", "TextTravel" })
        Check(reused.Get(car) == stock, "v3 rejects invalid or missing values " + car);
    foreach (string malformed in new[] { "null", "true", "\"1.5\"", "{}", "0", "0.99", "2.01", "1e999" })
    {
        File.WriteAllText(reused.FilePath, @"{""Burro"":{""Diameter"":1.1,""Width"":1.4,""Wheelbase"":1,
            ""Lift"":0,""Track"":1,""Travel"":1.5,""Power"":" + malformed + "}}");
        reused.Load();
        Check(reused.Get("Burro") == stock, "v3 rejects a malformed power field " + malformed);
    }
    File.WriteAllText(reused.FilePath, "null");
    Throws<InvalidDataException>(() => reused.Load(), "bad document");
    Throws<InvalidOperationException>(() => reused.Commit("Burro", paid), "no overwrite after load failure");
    Console.WriteLine($"{assertions} checks passed.");
}
finally
{
    if (Directory.Exists(root))
    {
        foreach (var file in Directory.GetFiles(root)) File.Delete(file);
        Directory.Delete(root);
    }
}
