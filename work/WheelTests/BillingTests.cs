using System;
using System.IO;

namespace WheelTuning;

internal static class BillingTests
{
    private sealed class Wallet : IPebbleWallet
    {
        internal Wallet(int pebbles) => Saved = Balance = pebbles;
        public int Balance { get; private set; }
        internal int Saved, Attempts, Debits, Refunds, Saves;
        internal bool Decline;
        internal Action Saving;
        public bool TrySpend(int amount)
        {
            ++Attempts;
            if (amount != 50) throw new InvalidOperationException("Unexpected debit " + amount);
            if (Decline || Balance < amount) return false;
            Balance -= amount;
            ++Debits;
            return true;
        }
        public void Refund(int amount)
        {
            if (amount != 50) throw new InvalidOperationException("Unexpected refund " + amount);
            ++Refunds;
            Balance += amount;
        }
        public void Save()
        {
            ++Saves;
            Saving?.Invoke();
            Saved = Balance;
        }
    }

    private static WheelPresets Load(string folder)
    {
        var presets = new WheelPresets(Path.Combine(folder, "presets.json"), "Player1", 123456789);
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

    internal static int Run()
    {
        int checks = 0;
        void Check(bool valid, string description)
        {
            if (!valid) throw new InvalidOperationException("Wheel billing: " + description);
            ++checks;
        }
        void RejectIo(Action operation, string description)
        {
            try { operation(); }
            catch (IOException) { ++checks; return; }
            throw new InvalidOperationException("Expected I/O failure: " + description);
        }

        const string car = "Burro";
        var stock = WheelSettings.Default;
        var bundle = new WheelSettings(1.40f, 1.60f, 1.15f, .30f, 2f);
        Check(WheelBilling.Price == 50, "fixed price");
        InProfile((root, presets, billing) =>
        {
            var wallet = new Wallet(100);
            Check(!billing.Purchase(car, stock, wallet), "stock on stock declined");
            Check(billing.Purchase(car, bundle, wallet), "five changes accepted together");
            Check(wallet.Balance == 50 && wallet.Saved == 50 && wallet.Debits == 1, "one persisted debit");
            Check(presets.Get(car) == bundle && Load(root).Get(car) == bundle, "purchase persisted");
            Check(!billing.Purchase(car, bundle, wallet), "duplicate purchase declined");
            Check(wallet.Attempts == 1 && wallet.Refunds == 0, "duplicate never debits or refunds");
            var restart = new WheelBilling(Load(root));
            restart.Recover(wallet);
            Check(wallet.Balance == 50 && !restart.Purchase(car, bundle, wallet), "no charge after reload");
            Check(restart.Purchase(car, stock, wallet), "explicit stock reset with exact balance");
            Check(wallet.Balance == 0 && wallet.Saved == 0 && wallet.Debits == 2 && wallet.Refunds == 0,
                "reset costs once without refunds");
            Check(Load(root).Get(car) == stock && !restart.Purchase(car, stock, wallet), "reset persisted");
            restart.Recover(wallet);
            restart.Recover(wallet);
            Check(wallet.Attempts == 2 && wallet.Refunds == 0 && wallet.Saved == 0, "clean recovery is idempotent");
        });
        InProfile((root, presets, billing) =>
        {
            var wallet = new Wallet(50);
            var other = stock with { Lift = .12f };
            presets.Commit("Mammoth", other);
            var wider = stock with { Track = 1.01f };
            Check(billing.Purchase(car, wider, wallet), "track alone is billable");
            var saved = Load(root);
            Check(saved.Get(car) == wider && saved.Get("Mammoth") == other, "unrelated vehicle preserved");
            Check(!billing.Purchase(car, stock, wallet) && wallet.Debits == 1 && wallet.Refunds == 0,
                "empty wallet cannot reset");
        });
        InProfile((root, presets, billing) =>
        {
            var low = new Wallet(49);
            Check(!billing.Purchase(car, bundle, low), "49 is insufficient");
            Check(low.Balance == 49 && low.Attempts == 0 && low.Saves == 0, "no debit below price");
            var denied = new Wallet(100) { Decline = true };
            Check(!billing.Purchase(car, bundle, denied), "wallet can still decline after balance check");
            Check(denied.Attempts == 1 && denied.Balance == 100 && denied.Refunds == 0, "no refund on decline");
            Check(presets.Get(car) == stock && Load(root).Get(car) == stock, "decline leaves vehicle unchanged");
            denied.Decline = false;
            billing.Recover(denied);
            Check(billing.Purchase(car, bundle, denied) && denied.Balance == 50, "retry once after decline");
        });
        InProfile((root, presets, billing) =>
        {
            var wallet = new Wallet(500);
            Check(!billing.Purchase(car, bundle, null), "missing wallet declined");
            bool nullRejected = false;
            try { billing.Recover(null); }
            catch (ArgumentNullException) { nullRejected = true; }
            Check(nullRejected, "missing recovery wallet rejected");
            foreach (string bad in new[] { null, "", "   " })
                Check(!billing.Purchase(bad, bundle, wallet), "no blank model");
            foreach (var bad in new[] { default(WheelSettings), bundle with { Diameter = .99f },
                bundle with { Width = .99f }, bundle with { Wheelbase = .99f }, bundle with { Track = .99f },
                bundle with { Lift = -.01f }, bundle with { Diameter = 1.41f }, bundle with { Width = 1.61f },
                bundle with { Wheelbase = 1.16f }, bundle with { Track = 2.01f }, bundle with { Lift = .31f },
                bundle with { Track = float.NaN }, bundle with { Lift = float.PositiveInfinity } })
                Check(!billing.Purchase(car, bad, wallet), "invalid dimensions rejected");
            Check(wallet.Attempts == 0 && wallet.Refunds == 0 && wallet.Saves == 0, "no wallet activity on invalid input");
            Check(presets.Get(car) == stock && Load(root).Get(car) == stock, "invalid input not applied");
        });
        InProfile((root, presets, billing) =>
        {
            // Put a file where the profile directory would be. This fails
            // on both Windows and Unix without changing access permissions.
            string blocked = Path.Combine(root, "not-a-directory");
            File.WriteAllText(blocked, "occupied");
            var target = Load(blocked);
            var wallet = new Wallet(75);
            var unavailable = new WheelBilling(target);
            RejectIo(() => unavailable.Purchase(car, bundle, wallet), "cannot write profile");
            Check(wallet.Balance == 75 && wallet.Saved == 75 && target.Get(car) == stock,
                "unwritable profile cannot consume funds");
        });
        InProfile((root, presets, billing) =>
        {
            var wallet = new Wallet(100);
            wallet.Saving = () =>
            {
                if (wallet.Saves == 1) throw new IOException("Interrupted wallet save");
            };
            RejectIo(() => billing.Purchase(car, bundle, wallet), "first wallet save fails");
            Check(wallet.Debits == 1 && wallet.Refunds == 1 && wallet.Balance == 100 && wallet.Saved == 100,
                "charge refunded once and rollback persisted");
            Check(presets.Get(car) == stock && Load(root).Get(car) == stock, "rollback leaves preset alone");
            Check(!File.Exists(presets.FilePath + ".pending"), "rollback clears receipt");
            Check(billing.Purchase(car, bundle, wallet) && wallet.Saved == 50 && wallet.Refunds == 1,
                "one successful retry after rollback");
        });
        foreach (bool debitSaved in new[] { false, true })
        {
            InProfile((root, presets, billing) =>
            {
                // Fail the second save as well, so recovery must use the
                // balance actually persisted before the interruption.
                string receipt = presets.FilePath + ".pending";
                var wallet = new Wallet(80);
                wallet.Saving = () =>
                {
                    if (!debitSaved || wallet.Saves != 1) throw new IOException("Wallet storage unavailable");
                    // Let the debit persist, then block the preset rename.
                    Directory.CreateDirectory(presets.FilePath);
                };
                RejectIo(() => billing.Purchase(car, bundle, wallet), "interrupted rollback");
                if (Directory.Exists(presets.FilePath)) Directory.Delete(presets.FilePath);
                Check(File.Exists(receipt) && presets.Get(car) == stock, "real pending order retained");
                Check(wallet.Saved == (debitSaved ? 30 : 80), "simulated disk balance");
                var reloadedWallet = new Wallet(wallet.Saved);
                var reloadedPresets = Load(root);
                var restarted = new WheelBilling(reloadedPresets);
                restarted.Recover(reloadedWallet);
                restarted.Recover(reloadedWallet);
                var expected = debitSaved ? bundle : stock;
                Check(reloadedPresets.Get(car) == expected && Load(root).Get(car) == expected,
                    "only the paid order is applied on restart");
                Check(reloadedWallet.Attempts == 0 && reloadedWallet.Refunds == 0 && !File.Exists(receipt),
                    "recovery clears order without moving money");
            });
        }
        InProfile((root, presets, billing) =>
        {
            string receipt = presets.FilePath + ".pending";
            byte[] order = null;
            var wallet = new Wallet(75) { Saving = () => order = File.ReadAllBytes(receipt) };
            Check(billing.Purchase(car, bundle, wallet) && order != null, "receipt precedes debit save");
            // Model an interruption after both saves but before receipt deletion.
            File.WriteAllBytes(receipt, order);
            var retry = new WheelBilling(Load(root));
            retry.Recover(wallet);
            Check(!File.Exists(receipt) && Load(root).Get(car) == bundle && wallet.Attempts == 1 &&
                wallet.Saved == 25 && wallet.Refunds == 0, "completed order never recharged");
        });
        InProfile((root, presets, billing) =>
        {
            var wallet = new Wallet(150) { Saving = () => throw new IOException("No wallet save") };
            RejectIo(() => billing.Purchase(car, bundle, wallet), "prepare ambiguous receipt");
            string receipt = presets.FilePath + ".pending";
            foreach (int balance in new[] { 151, 149, 101, 99 })
            {
                var uncertain = new Wallet(balance);
                var retry = new WheelBilling(Load(root));
                bool rejected = false;
                try { retry.Recover(uncertain); }
                catch (InvalidDataException) { rejected = true; }
                Check(rejected && File.Exists(receipt), "ambiguous balance keeps the order for reconciliation");
                Check(Load(root).Get(car) == stock && uncertain.Attempts == 0 && uncertain.Refunds == 0,
                    "unrelated wallet activity cannot unlock the setup or move money");
            }
        });
        return checks;
    }
}
