using Il2Cpp;

namespace WheelTuning;

internal static class MechanicShop
{
    // Only needed for a legacy purchase that was interrupted between writes.
    // Missing inventory is distinct from a real zero balance.
    internal static int? ReadLegacyBalance()
    {
        var manager = PlayerInventoryManager.Instance;
        if (!manager || manager.MoneyItemId == 0) return null;
        return manager.Inventory?.GetItemsCount(manager.MoneyItemId);
    }
}
