using System;
using System.IO;
using System.Text.Json;

namespace WheelTuning;

// New fitments write only to the profile. A balance is read solely to settle
// a receipt left by a version that charged for changes.
internal sealed class WheelBilling
{
    private const int LegacyPrice = 50;
    private readonly WheelPresets presets;
    private readonly string receipt;
    private string pendingModel;
    private readonly record struct Order(string Model, int StartingBalance, JsonElement Before, JsonElement After);

    internal WheelBilling(WheelPresets presets)
    {
        this.presets = presets;
        receipt = presets.FilePath + ".pending";
    }

    private static bool LegacyFit(WheelSettings value) => value.IsValid && value.Travel == 1f && value.Power == 1f &&
        value.Diameter <= WheelSettings.LegacyMaxDiameter && value.Wheelbase <= WheelSettings.LegacyMaxWheelbase;

    // False means inventory is still loading. Never guess the outcome from an
    // unrelated balance change or let an old receipt replace a newer fitment.
    internal bool Recover(Func<int?> readLegacyBalance)
    {
        if (!File.Exists(receipt)) return true;
        var order = JsonSerializer.Deserialize<Order>(File.ReadAllBytes(receipt));
        var before = WheelSettings.Read(order.Before);
        var after = WheelSettings.Read(order.After);
        if (string.IsNullOrWhiteSpace(order.Model) || !LegacyFit(before) ||
            !LegacyFit(after) || before == after || order.StartingBalance < LegacyPrice)
            throw new InvalidDataException("Unreadable pending wheel purchase.");
        pendingModel = order.Model;
        if (presets.Get(order.Model) == before)
        {
            int? balance = readLegacyBalance();
            if (balance == null) return false;
            if (balance == order.StartingBalance - LegacyPrice)
                presets.Commit(order.Model, after);
            else if (balance != order.StartingBalance)
                throw new InvalidDataException("The pending wheel purchase has an unexpected Pebble balance.");
        }
        RetireReceipt();
        return true;
    }

    internal bool Apply(string model, WheelSettings proposed)
    {
        if (string.IsNullOrWhiteSpace(model) || !proposed.IsValid || presets.Get(model) == proposed)
            return false;
        presets.Commit(model, proposed);
        if (model == pendingModel)
        {
            // The driver's explicit choice supersedes this car's old order.
            // Never discard the order before the replacement is durable.
            try { RetireReceipt(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return true;
    }

    private void RetireReceipt()
    {
        File.Delete(receipt);
        pendingModel = null;
    }
}
