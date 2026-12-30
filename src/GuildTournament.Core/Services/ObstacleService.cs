using GuildTournament.Core.Enums;
using GuildTournament.Core.Models;
namespace GuildTournament.Core.Services;
public sealed class ObstacleService
{
    private readonly Random _random;
    public ObstacleService(Random? random = null) => _random = random ?? Random.Shared;
    public bool TryPass(Player player) => _random.NextDouble() < (player.Champion == ChampionType.Healer ? 0.75 : 0.5);
    public bool ResolveWolf(Player player)
    {
        if (TryPass(player)) { player.Scrolls++; return true; }
        if (player.Inventory.Remove(ItemType.Amulet)) return true;
        player.SkipNextTurn = true;
        return false;
    }
    public bool ResolveTrap(Player player)
    {
        if (TryPass(player) || player.Inventory.Remove(ItemType.Amulet)) return true;
        player.SkipNextTurn = true;
        return false;
    }
}
