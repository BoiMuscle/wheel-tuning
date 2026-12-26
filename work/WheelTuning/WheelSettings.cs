using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WheelTuning;

internal readonly record struct WheelSettings(float Diameter, float Width, float Wheelbase,
    float Lift = 0f, float Track = 1f, float Travel = 1f, float Power = 1f)
{
    internal static readonly WheelSettings Default = new(1f, 1f, 1f);
    internal const float LegacyMaxDiameter = 1.4f, MaxDiameter = 2.8f;
    internal const float LegacyMaxWheelbase = 1.15f, MaxWheelbase = 1.725f;
    internal const float MaxTravel = 2f;
    internal const float MaxPower = 2f;

    internal bool IsValid => Diameter is >= 1f and <= MaxDiameter
                          && Width is >= 1f and <= 1.60f
                          && Wheelbase is >= 1f and <= MaxWheelbase
                          && Lift is >= 0f and <= .30f
                          && Track is >= 1f and <= 2f
                          && Travel is >= 1f and <= MaxTravel
                          && Power is >= 1f and <= MaxPower;

    // Early v3 profiles and interrupted orders predate travel and engine power.
    // Default only an absent field. A present zero, null or malformed value
    // is invalid and must not be mistaken for an old save.
    internal static WheelSettings Read(JsonElement obj, bool migrating = false)
    {
        if (obj.ValueKind != JsonValueKind.Object) return default;
        float Number(string field, float missing = float.NaN)
        {
            if (!obj.TryGetProperty(field, out var value)) return missing;
            return value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out float result)
                ? result : float.NaN;
        }
        float diameter = Number("Diameter"), width = Number("Width"), wheelbase = Number("Wheelbase");
        float lift = Number("Lift", migrating ? 0f : float.NaN);
        float track = Number("Track", migrating ? 1f : float.NaN);
        float travel = Number("Travel", 1f);
        float power = Number("Power", 1f);
        if (migrating)
        {
            // Only global presets supported dimensions below stock.
            if (!(diameter is >= .8f and <= LegacyMaxDiameter && width >= .7f &&
                  wheelbase is >= .85f and <= LegacyMaxWheelbase &&
                  track == 1f && travel == 1f && power == 1f)) return default;
            diameter = Math.Max(1f, diameter);
            width = Math.Max(1f, width);
            wheelbase = Math.Max(1f, wheelbase);
        }
        return new WheelSettings(diameter, width, wheelbase, lift, track, travel, power);
    }
}

internal sealed class WheelPresets
{
    private readonly string path, legacy, ownerPath;
    internal string FilePath => path;
    private Dictionary<string, WheelSettings> settings = new();
    private bool loaded;

    internal WheelPresets(string legacyPath, string profileName, long creationTicks)
    {
        if (string.IsNullOrWhiteSpace(profileName)) throw new ArgumentException("Missing profile name.");
        if (creationTicks <= 0) throw new ArgumentOutOfRangeException(nameof(creationTicks));
        legacy = Path.GetFullPath(legacyPath);
        string folder = Path.GetDirectoryName(legacy)!;
        string identity = creationTicks.ToString(CultureInfo.InvariantCulture) + ":" + profileName;
        // Never use an in-game display name as part of a filesystem path.
        string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        path = Path.Combine(folder, "presets-v3-" + id + ".json");
        ownerPath = Path.Combine(folder, "presets-v3-legacy-owner.txt");
    }

    internal void Load()
    {
        loaded = false;
        var next = new Dictionary<string, WheelSettings>();
        if (File.Exists(path)) next = Read(path, false);
        else if (File.Exists(legacy) && OwnsLegacy())
        {
            next = Read(legacy, true);
            Store(next);
        }
        settings = next;
        loaded = true;
    }

    // Earlier releases had one global preset file. The first active profile
    // claims it once. Never overwrite the original or import it into a second
    // profile. The marker lets the same profile retry an interrupted import.
    private bool OwnsLegacy()
    {
        string owner = Path.GetFileName(path);
        if (!File.Exists(ownerPath))
        {
            try { WheelFiles.AtomicWrite(ownerPath, Encoding.UTF8.GetBytes(owner), false); }
            catch (IOException) when (File.Exists(ownerPath)) { }
        }
        return File.ReadAllText(ownerPath) == owner;
    }

    private static Dictionary<string, WheelSettings> Read(string file, bool migrating)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The preset file must contain an object.");
        var next = new Dictionary<string, WheelSettings>();
        foreach (var row in doc.RootElement.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(row.Name)) continue;
            var value = WheelSettings.Read(row.Value, migrating);
            if (value.IsValid && value != WheelSettings.Default) next[row.Name] = value;
        }
        return next;
    }

    internal WheelSettings Get(string car) =>
        settings.TryGetValue(car, out var value) ? value : WheelSettings.Default;

    internal void Commit(string car, WheelSettings value)
    {
        if (!loaded) throw new InvalidOperationException("Load the active profile before saving a setup.");
        if (string.IsNullOrWhiteSpace(car)) throw new ArgumentException("Missing vehicle.");
        if (!value.IsValid) throw new ArgumentOutOfRangeException(nameof(value));
        if (Get(car) == value) return;
        var next = new Dictionary<string, WheelSettings>(settings);
        if (value == WheelSettings.Default) next.Remove(car);
        else next[car] = value;
        Store(next);
        settings = next;
    }

    private void Store(Dictionary<string, WheelSettings> next) =>
        WheelFiles.AtomicWrite(path, JsonSerializer.SerializeToUtf8Bytes(next,
            new JsonSerializerOptions { WriteIndented = true }), true);
}

internal static class WheelFiles
{
    internal static void AtomicWrite(string path, byte[] data, bool overwrite)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(data);
                output.Flush(true);
            }
            File.Move(tmp, path, overwrite);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
