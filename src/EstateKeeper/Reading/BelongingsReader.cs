using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper.Reading;

/// <summary>Reads what the character has from the running game.</summary>
internal sealed unsafe class BelongingsReader : IBelongingsGame
{
    /// <inheritdoc/>
    public bool Ready => InventoryManager.Instance() != null;

    /// <inheritdoc/>
    public long Gil => InventoryManager.Instance()->GetGil();

    /// <inheritdoc/>
    public IReadOnlyList<long>? RetainersGil
    {
        get
        {
            var retainers = RetainerManager.Instance();
            if (retainers == null || !retainers->IsReady)
            {
                return null;
            }

            List<long> gil = [];
            var count = retainers->GetRetainerCount();
            for (uint i = 0; i < count; i++)
            {
                var retainer = retainers->GetRetainerBySortedIndex(i);
                if (retainer != null && retainer->Available)
                {
                    gil.Add(retainer->Gil);
                }
            }

            return gil;
        }
    }

    /// <inheritdoc/>
    public (ulong Id, string Name)? Retainer
    {
        get
        {
            var retainers = RetainerManager.Instance();
            var active = retainers != null && retainers->IsReady ? retainers->GetActiveRetainer() : null;
            return active != null && active->RetainerId != 0 ? (active->RetainerId, active->NameString) : null;
        }
    }

    /// <inheritdoc/>
    public bool Loaded(InventoryType container) => Find(container) != null;

    /// <inheritdoc/>
    public bool Read(InventoryType container, List<HeldPiece> into)
    {
        var bag = Find(container);
        if (bag == null)
        {
            return false;
        }

        for (var i = 0; i < bag->Size; i++)
        {
            var slot = bag->GetInventorySlot(i);
            if (slot != null && slot->GetBaseItemId() is var item and not 0)
            {
                into.Add(new(item, (int)slot->GetQuantity(), slot->GetStain(0), slot->IsHighQuality()));
            }
        }

        return true;
    }

    private static InventoryContainer* Find(InventoryType type)
    {
        var inventory = InventoryManager.Instance();
        var container = inventory == null ? null : inventory->GetInventoryContainer(type);
        return container != null && container->IsLoaded ? container : null;
    }
}
