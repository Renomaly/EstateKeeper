using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Entries;

/// <summary>The plot whose placard a character last had open, for sale or already someone's house.</summary>
/// <param name="CharacterId">The content id of the character.</param>
/// <param name="District">The plot's district.</param>
/// <param name="Ward">Its ward.</param>
/// <param name="Plot">Its number.</param>
/// <param name="At">When the placard was last seen open.</param>
public sealed record PlacardVisit(ulong CharacterId, ResidentialDistrict District, int Ward, int Plot, DateTimeOffset At);
