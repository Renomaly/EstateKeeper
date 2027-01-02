using System.Numerics;
using EstateKeeper.Core.Gardening;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;

namespace EstateKeeper.Reading;

/// <summary>Reads where the player is from the running game.</summary>
internal sealed unsafe class PlaceReader : IPlaceGame
{
    /// <inheritdoc/>
    public bool Inside => HousingManager.Instance() is var housing && housing != null && housing->IsInside();

    /// <inheritdoc/>
    public bool Outside => HousingManager.Instance() is var housing && housing != null && housing->IsOutside();

    /// <inheritdoc/>
    public ulong IndoorHouse => HousingManager.Instance() is var housing && housing != null ? (ulong)housing->GetCurrentIndoorHouseId() : 0;

    /// <inheritdoc/>
    public int Ward => HousingManager.Instance() is var housing && housing != null ? housing->GetCurrentWard() : -1;

    /// <inheritdoc/>
    public int Plot => HousingManager.Instance() is var housing && housing != null ? housing->GetCurrentPlot() : -1;

    /// <inheritdoc/>
    public uint Territory => Plugin.ClientState.TerritoryType;

    /// <inheritdoc/>
    public (uint Id, string Name)? World =>
        Plugin.ObjectTable.LocalPlayer is { } player && player.CurrentWorld.IsValid ? (player.CurrentWorld.RowId, player.CurrentWorld.Value.Name.ToString()) : null;

    /// <inheritdoc/>
    public Vector3? Standing => Plugin.ObjectTable.LocalPlayer?.Position;

    /// <inheritdoc/>
    public bool InRooms => HousingManager.Instance() is var housing && housing != null && housing->IsInside()
        && housing->IndoorTerritory != null && housing->IndoorTerritory->HouseId.Id == housing->GetCurrentIndoorHouseId().Id;

    /// <inheritdoc/>
    public IPieceTable? Here
    {
        get
        {
            var housing = HousingManager.Instance();
            var manager = housing == null ? null : housing->GetFurnitureManager();
            return manager == null ? null : new PieceTable(manager);
        }
    }

    /// <inheritdoc/>
    public IPieceTable? Rooms
    {
        get
        {
            var housing = HousingManager.Instance();
            return housing == null || housing->IndoorTerritory == null ? null : new PieceTable(&housing->IndoorTerritory->FurnitureManager);
        }
    }

    /// <inheritdoc/>
    public IPieceTable? Yards
    {
        get
        {
            var housing = HousingManager.Instance();
            return housing == null || !housing->IsOutside() || housing->OutdoorTerritory == null ? null : new PieceTable(&housing->OutdoorTerritory->FurnitureManager);
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<int>? ExteriorParts
    {
        get
        {
            var world = LayoutWorld.Instance();
            var layout = world == null ? null : world->ActiveLayout;
            var housing = HousingManager.Instance();
            if (layout == null || layout->InitState != 7 || layout->HousingLayoutDataUpdatePending || layout->OutdoorExteriorData == null || housing == null)
            {
                return null;
            }

            var plots = layout->OutdoorExteriorData->Plots;
            var plot = (int)housing->GetCurrentPlot();
            if (plot < 0 || plot >= plots.Length)
            {
                return null;
            }

            var parts = new List<int>();
            foreach (var id in plots[plot].HousingExteriorIds)
            {
                parts.Add(id);
            }

            return parts;
        }
    }

    /// <inheritdoc/>
    public ulong Owned(OwnedHome kind, int slot = 0) => kind == OwnedHome.Shared
        ? (ulong)HousingManager.GetOwnedHouseId(EstateType.SharedEstate, slot)
        : (ulong)HousingManager.GetOwnedHouseId(kind switch
        {
            OwnedHome.Personal => EstateType.PersonalEstate,
            OwnedHome.Company => EstateType.FreeCompanyEstate,
            OwnedHome.Chamber => EstateType.PersonalChambers,
            _ => EstateType.ApartmentRoom,
        });

    private sealed class PieceTable(HousingFurnitureManager* manager) : IPieceTable
    {
        // Where a placed piece's SharedGroupStainInfo (0xE0 bytes) keeps the key of the design applied to it.
        private const int DecorationKeyOffset = 0xCC;

        private readonly HousingFurnitureManager* manager = manager;

        /// <inheritdoc/>
        public int Rows => manager->FurnitureMemory.Length;

        /// <inheritdoc/>
        public int Drawn => manager->ObjectManager.ObjectArray.Objects.Length;

        /// <inheritdoc/>
        public PlacedRow Row(int row)
        {
            ref var entry = ref manager->FurnitureMemory[row];
            return new(entry.Id, entry.Stain, entry.Position);
        }

        /// <inheritdoc/>
        public DrawnPiece? Piece(int piece)
        {
            var thing = At(piece);
            return thing == null ? null : new(
                thing->HousingObjectId.Id,
                thing->HousingObjectId.EntryId,
                thing->HousingObjectId.Type switch
                {
                    HousingObjectType.Furniture => DrawnKind.Room,
                    HousingObjectType.YardObject => DrawnKind.Yard,
                    _ => DrawnKind.Other,
                },
                thing->HousingFurnitureIndex,
                thing->Position);
        }

        /// <inheritdoc/>
        public ushort? DesignOn(int piece)
        {
            var thing = At(piece);

            // FFXIVClientStructs has no name for this field; Re:MakePlace reads the same one for its layouts.
            return thing == null || thing->SharedGroupLayoutInstance == null || thing->SharedGroupLayoutInstance->StainInfo == null
                ? null
                : *(ushort*)((byte*)thing->SharedGroupLayoutInstance->StainInfo + DecorationKeyOffset);
        }

        // Eight sets of numbers for one piece, as many as a deluxe patch has beds.
        public IReadOnlyList<BedNumbers>? BedsOf(int row)
        {
            if (!manager->ObjectManager.DataMap.TryGetValuePointer((ushort)row, out var data) || data == null)
            {
                return null;
            }

            var beds = new List<BedNumbers>();
            foreach (var set in data->ValueSets)
            {
                beds.Add(new(set.Value1, set.Value2, set.Value3, set.Value4, set.Value5));
            }

            return beds;
        }

        private HousingObject* At(int piece) => (HousingObject*)manager->ObjectManager.ObjectArray.Objects[piece].Value;
    }
}
