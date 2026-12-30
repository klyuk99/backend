using GuildTournament.Core.Models;
using GuildTournament.Core.Enums;
namespace GuildTournament.Core.Services;
public class ResourceService
{
    public bool ExchangeScrolls(Player player)
    {
        if (player.Scrolls < 2) return false;
        player.Scrolls -= 2;
        player.Seals++;
        return true;
    }
    public bool SpendScrollAtStop(Player player, Board.GameBoard board)
    {
        if (board.GetCell(player.Position).Type != CellType.Stop || player.Scrolls < 1) return false;
        player.Scrolls--;
        return true;
    }
    public bool ConsumeAmulet(Player player) => player.Inventory.Remove(ItemType.Amulet);
    public int UseHorse(Player player, int steps)
    {
        if (steps < 0) throw new ArgumentOutOfRangeException(nameof(steps));
        return player.Inventory.Remove(ItemType.Horse) ? steps + 2 : steps;
    }
}
