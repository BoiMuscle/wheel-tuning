using System;
using System.IO;
using System.Text.Json;

namespace WheelTuning;

internal static class BillingTests
{
    private static WheelPresets Load(string folder, long created = 123456789)
    {
        var presets = new WheelPresets(Path.Combine(folder, "presets.json"), "Player1", created);
        presets.Load();
        return presets;
    }

    private static void InProfile(Action<string, WheelPresets, WheelBilling> test)
    {
        string root = Path.Combine(Path.GetTempPath(), "wheel-billing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var presets = Load(root);
            test(root, presets, new WheelBilling(presets));
        }
        finally { Directory.Delete(root, true); }
    }

    // The old format stored a snapshot immediately before trying to spend 50.
    private static string LegacyReceipt(WheelPresets presets, string car, int balance, WheelSettings before, WheelSettings after)
    {
        // Serialize exactly the original five fields, even as WheelSettings evolves.
        static object OldFit(WheelSettings fit) => new { fit.Diameter, fit.Width, fit.Wheelbase, fit.Lift, fit.Track };
        string path = presets.FilePath + ".pending";
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            Model = car,
            StartingBalance = balance,
            Before = OldFit(before),
            After = OldFit(after)
        }));
        return path;
    }

    private static int? NoInventoryRead() =>
        throw new InvalidOperationException("A free apply or completed receipt should not access inventory.");

    internal static int Run()
    {
        int checks = 0;
        void Check(bool valid, string description)
        {
            if (!valid) throw new InvalidOperationException("Wheel fitment: " + description);
            ++checks;
        }
        void Reject<T>(Action operation, string description) where T : Exception
        {
            try { operation(); }
            catch (T) { ++checks; return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name + ": " + description);
        }

        const string car = "Burro";
        var stock = WheelSettings.Default;
        var previous = new WheelSettings(1.40f, 1.60f, 1.15f, .30f, 2f);
        var extended = new WheelSettings(2.80f, 1.60f, 1.725f, .30f, 2f, 2f, 2f);
        InProfile((root, presets, billing) =>
        {
            Check(billing.Recover(NoInventoryRead), "no wallet needed for a new profile");
            Check(!billing.Apply(car, stock) && !File.Exists(presets.FilePath), "unchanged stock is a no-op");
            Check(billing.Apply(car, extended), "all seven settings apply together without a wallet");
            Check(presets.Get(car) == extended && Load(root).Get(car) == extended, "extended fit persisted");
            Check(!billing.Apply(car, extended), "repeated apply is a no-op");
            Check(Directory.GetFiles(root).Length == 1, "only the profile is written");
            var restart = new WheelBilling(Load(root));
            Check(restart.Recover(NoInventoryRead), "reload without a balance check");
            Check(restart.Apply(car, stock) && Load(root).Get(car) == stock, "stock reset is free and persists");
            Check(!File.Exists(presets.FilePath + ".pending"), "free reset creates no purchase receipt");
        });
        InProfile((root, presets, billing) =>
        {
            presets.Commit("Mammoth", previous);
            var other = Load(root, 42);
            other.Commit(car, previous);
            Check(billing.Apply(car, extended), "new fit with old paid profiles");
            Check(Load(root).Get("Mammoth") == previous, "keep other vehicles' paid settings");
            Check(Load(root, 42).Get(car) == previous, "keep paid settings in a different save");
            Check(billing.Apply(car, stock) && Load(root).Get("Mammoth") == previous, "reset is vehicle-specific");
        });
        InProfile((root, presets, billing) =>
        {
            foreach (string bad in new[] { null, "", "   " })
                Check(!billing.Apply(bad, extended), "blank vehicle rejected");
            foreach (var bad in new[] { default(WheelSettings), extended with { Diameter = .99f },
                extended with { Width = .99f }, extended with { Wheelbase = .99f }, extended with { Track = .99f },
                extended with { Lift = -.01f }, extended with { Diameter = 2.801f }, extended with { Width = 1.61f },
                extended with { Wheelbase = 1.726f }, extended with { Track = 2.01f }, extended with { Lift = .31f },
                extended with { Travel = 0f }, extended with { Travel = 2.01f }, extended with { Travel = float.NaN },
                extended with { Power = .99f }, extended with { Power = 2.01f }, extended with { Power = float.NaN },
                extended with { Track = float.NaN }, extended with { Lift = float.PositiveInfinity } })
                Check(!billing.Apply(car, bad), "invalid dimensions rejected");
            Check(presets.Get(car) == stock && !File.Exists(presets.FilePath), "invalid input leaves profile unchanged");
        });
        InProfile((root, presets, billing) =>
        {
            string blocked = Path.Combine(root, "not-a-directory");
            File.WriteAllText(blocked, "occupied");
            var target = Load(blocked);
            var unavailable = new WheelBilling(target);
            Reject<IOException>(() => unavailable.Apply(car, extended), "unwritable profile");
            Check(target.Get(car) == stock, "failed apply leaves live setup untouched");
        });

        // Both purchase and reset receipts existed in paid versions. If a
        // debit persisted, finish the install even when the balance is zero.
        foreach (bool reset in new[] { false, true })
        foreach (bool debited in new[] { false, true })
        {
            InProfile((root, presets, billing) =>
            {
                var before = reset ? previous : stock;
                var after = reset ? stock : previous;
                presets.Commit(car, before);
                string path = LegacyReceipt(presets, car, 50, before, after);
                Check(!billing.Recover(() => null) && File.Exists(path), "wait for missing inventory");
                Check(presets.Get(car) == before, "missing inventory is distinct from zero");
                Check(billing.Recover(() => debited ? 0 : 50), "recognized old balance");
                var expected = debited ? after : before;
                Check(!File.Exists(path) && presets.Get(car) == expected && Load(root).Get(car) == expected,
                    "recover only a completed debit and retire receipt");
                Check(billing.Recover(NoInventoryRead) && new WheelBilling(Load(root)).Recover(NoInventoryRead),
                    "repeated recovery after restart cannot re-charge");
                Check(billing.Apply(car, extended), "a zero balance does not block the next free apply");
            });
        }
        foreach (var saved in new[] { previous, extended, stock with { Travel = 1.25f }, stock with { Power = 1.5f } })
        {
            InProfile((root, presets, billing) =>
            {
                presets.Commit(car, saved);
                string path = LegacyReceipt(presets, car, 150, stock, previous);
                Check(billing.Recover(NoInventoryRead) && !File.Exists(path), "retire an already settled receipt");
                Check(Load(root).Get(car) == saved, "do not overwrite a completed or superseded setup");
            });
        }
        InProfile((root, presets, billing) =>
        {
            string path = LegacyReceipt(presets, car, 150, stock, previous);
            string original = File.ReadAllText(path);
            foreach (int balance in new[] { 151, 149, 101, 99 })
            {
                Reject<InvalidDataException>(() => billing.Recover(() => balance), "unknown balance change");
                Check(File.ReadAllText(path) == original && Load(root).Get(car) == stock,
                    "ambiguous order stays intact without changing the car");
            }
            Check(billing.Apply("Mammoth", extended) && File.Exists(path), "different car can still apply for free");
            Check(billing.Apply(car, extended) && !File.Exists(path), "newer choice supersedes only its own receipt");
            Check(billing.Apply(car, stock) && new WheelBilling(Load(root)).Recover(NoInventoryRead),
                "returning to the former baseline does not resurrect an order");
        });
        InProfile((root, presets, billing) =>
        {
            string path = LegacyReceipt(presets, car, 50, stock, previous);
            Check(!billing.Recover(() => null), "no wallet available during migration");
            Check(billing.Apply(car, extended) && !File.Exists(path) && Load(root).Get(car) == extended,
                "unavailable inventory does not block a free replacement");
        });
        InProfile((root, presets, billing) =>
        {
            string path = LegacyReceipt(presets, car, 50, stock, previous);
            string original = File.ReadAllText(path);
            Directory.CreateDirectory(presets.FilePath);
            try
            {
                bool failed = false;
                try { billing.Recover(() => 0); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { failed = true; }
                Check(failed && File.ReadAllText(path) == original && presets.Get(car) == stock,
                    "failed recovery write retains receipt and baseline");
                failed = false;
                try { billing.Apply(car, extended); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { failed = true; }
                Check(failed && File.ReadAllText(path) == original, "failed replacement retains old receipt");
            }
            finally { Directory.Delete(presets.FilePath); }
            Check(new WheelBilling(Load(root)).Recover(() => 0) && !File.Exists(path) && Load(root).Get(car) == previous,
                "retry on next startup completes the old purchase");
        });
        InProfile((root, presets, billing) =>
        {
            foreach (var invalid in new[] { previous with { Diameter = 1.41f }, previous with { Wheelbase = 1.16f }, stock })
            {
                string path = LegacyReceipt(presets, car, 50, stock, invalid);
                Reject<InvalidDataException>(() => billing.Recover(NoInventoryRead), "impossible legacy dimensions");
                Check(File.Exists(path) && presets.Get(car) == stock, "bad receipt is retained for inspection");
            }
            string corrupt = LegacyReceipt(presets, car, 49, stock, previous);
            Reject<InvalidDataException>(() => billing.Recover(NoInventoryRead), "legacy balance below old price");
            foreach (float travel in new[] { 0f, 1.5f })
            {
                File.WriteAllText(corrupt, JsonSerializer.Serialize(new
                {
                    Model = car, StartingBalance = 50, Before = stock, After = previous with { Travel = travel }
                }));
                Reject<InvalidDataException>(() => billing.Recover(NoInventoryRead),
                    "old purchase cannot install a forged travel value");
            }
            foreach (float power in new[] { 0f, 1.5f, 2f })
            {
                File.WriteAllText(corrupt, JsonSerializer.Serialize(new
                {
                    Model = car, StartingBalance = 50, Before = stock, After = previous with { Power = power }
                }));
                Reject<InvalidDataException>(() => billing.Recover(NoInventoryRead),
                    "old purchase cannot install a forged power value");
            }
            File.WriteAllText(corrupt, "{");
            Reject<JsonException>(() => billing.Recover(NoInventoryRead), "malformed receipt");
            Check(billing.Apply(car, extended) && File.ReadAllText(corrupt) == "{", "bad receipt cannot block free fitment");
        });
        return checks;
    }
}
