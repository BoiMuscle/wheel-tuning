using System;
using System.IO;
using System.Text.Json;

namespace WheelTuning;

internal interface IPebbleWallet
{
    int Balance { get; }
    bool TrySpend(int amount);
    void Refund(int amount);
    void Save();
}

internal sealed class WheelBilling
{
    internal const int Price = 50;
    private readonly WheelPresets presets;
    private readonly string receipt;
    private readonly record struct Order(string Model, int StartingBalance, WheelSettings Before, WheelSettings After);

    internal WheelBilling(WheelPresets presets)
    {
        this.presets = presets;
        receipt = presets.FilePath + ".pending";
    }

    // The game wallet and our per-profile preset are saved by separate systems.
    // Record the intent before debiting so recovery never has to debit again.
    internal void Recover(IPebbleWallet wallet)
    {
        ArgumentNullException.ThrowIfNull(wallet);
        if (!File.Exists(receipt)) return;
        var order = JsonSerializer.Deserialize<Order>(File.ReadAllBytes(receipt));
        if (string.IsNullOrWhiteSpace(order.Model) || !order.Before.IsValid
            || !order.After.IsValid || order.Before == order.After || order.StartingBalance < Price)
            throw new InvalidDataException("Unreadable pending wheel purchase.");
        var saved = presets.Get(order.Model);
        // A purchase can also have completed before just the receipt cleanup failed.
        if (saved == order.Before && wallet.Balance != order.StartingBalance)
        {
            if (wallet.Balance != order.StartingBalance - Price)
                throw new InvalidDataException("The pending wheel purchase has an unexpected Pebble balance.");
            presets.Commit(order.Model, order.After);
        }
        File.Delete(receipt);
    }

    internal bool Purchase(string model, WheelSettings proposed, IPebbleWallet wallet)
    {
        if (wallet == null || string.IsNullOrWhiteSpace(model) || !proposed.IsValid) return false;
        Recover(wallet);
        var existing = presets.Get(model);
        int balance = wallet.Balance;
        if (existing == proposed || balance < Price) return false;
        var order = new Order(model, balance, existing, proposed);
        Directory.CreateDirectory(Path.GetDirectoryName(receipt)!);
        string temp = receipt + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, order);
                file.Flush(true);
            }
            File.Move(temp, receipt);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }

        try
        {
            if (!wallet.TrySpend(Price))
            {
                if (wallet.Balance != balance) throw new IOException("The game could not confirm the payment.");
                File.Delete(receipt);
                return false;
            }
            if (wallet.Balance != balance - Price) throw new IOException("Unconfirmed Pebble balance.");
            wallet.Save();
            presets.Commit(model, proposed);
        }
        catch
        {
            if (wallet.Balance == balance - Price)
            {
                wallet.Refund(Price);
                wallet.Save();
            }
            if (wallet.Balance == balance) File.Delete(receipt);
            throw;
        }
        // The order has been fulfilled. A leftover receipt is harmless on retry.
        try { File.Delete(receipt); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return true;
    }
}
