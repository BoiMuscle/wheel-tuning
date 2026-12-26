using Il2Cpp;

namespace WheelTuning;

internal static class MechanicShop
{
    internal static bool TryWallet(out GameWallet wallet)
    {
        wallet = null;
        var manager = PlayerInventoryManager.Instance;
        if (!manager || manager.MoneyItemId == 0) return false;
        var inventory = manager.Inventory;
        if (inventory == null) return false;
        wallet = new GameWallet(inventory, manager.MoneyItemId);
        return true;
    }

    internal sealed class GameWallet : IPebbleWallet
    {
        private readonly PlayerInventory inventory;
        private readonly uint item;
        internal GameWallet(PlayerInventory inventory, uint item)
        {
            this.inventory = inventory;
            this.item = item;
        }
        public int Balance => inventory.GetItemsCount(item);
        public bool TrySpend(int amount) => inventory.TryRemoveItem(item, amount);
        public void Refund(int amount) => inventory.AddItem(item, amount, false, false, OverlandSaver.CurrentProfileSave);
        public void Save() => OverlandSaver.SaveGame(false);
    }
}
