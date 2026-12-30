using GuildTournament.Core.Board;
using GuildTournament.Core.Enums;
using GuildTournament.Core.Models;
namespace GuildTournament.Core.Services;
public sealed class RandomEventService
{
    private readonly Random _random;
    public RandomEventService(Random? random = null) => _random = random ?? Random.Shared;
    public RandomEventType Draw() => (RandomEventType)_random.Next(6);
    public int Apply(RandomEventType type, GameBoard board, Player player, RouteHistory history)
    {
        switch (type)
        {
            case RandomEventType.Chest: player.Seals++; break;
            case RandomEventType.Merchant: player.Scrolls++; player.Inventory.Add(ItemType.Amulet); break;
            case RandomEventType.Bandits:
                if (!player.Inventory.Remove(ItemType.Amulet)) player.SkipNextTurn = true;
                break;
            case RandomEventType.Storm: history.Retreat(player, 3); break;
            case RandomEventType.Tailwind: return 3;
            case RandomEventType.Portal:
                int? target = FindPortalTarget(board, player.Position);
                if (target.HasValue) { player.Position = target.Value; history.Reset(player); }
                break;
            default: throw new ArgumentOutOfRangeException(nameof(type));
        }
        return 0;
    }
    public static int? FindPortalTarget(GameBoard board, int start)
    {
        var visited = new HashSet<int> { start };
        var queue = new Queue<int>();
        queue.Enqueue(start);
        while (queue.TryDequeue(out int current))
        {
            if (current != start && board.GetCell(current).Type is CellType.Tower or CellType.Finish)
                return current;
            foreach (int next in board.GetNextCells(current))
                if (visited.Add(next)) queue.Enqueue(next);
        }
        return null;
    }
}
