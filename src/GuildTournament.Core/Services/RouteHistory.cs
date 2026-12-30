using GuildTournament.Core.Board;
using GuildTournament.Core.Models;
namespace GuildTournament.Core.Services;
public sealed class RouteHistory
{
    private readonly Dictionary<Guid, Stack<int>> _history = new();
    public void Step(GameBoard board, Player player, int destination)
    {
        if (!board.GetNextCells(player.Position).Contains(destination))
            throw new InvalidOperationException("Invalid route.");
        if (!_history.TryGetValue(player.Id, out var stack))
            _history[player.Id] = stack = new();
        stack.Push(player.Position);
        player.Position = destination;
    }
    public int Retreat(Player player, int steps)
    {
        if (steps < 0) throw new ArgumentOutOfRangeException(nameof(steps));
        int moved = 0;
        if (_history.TryGetValue(player.Id, out var stack))
            while (moved < steps && stack.TryPop(out int previous))
            { player.Position = previous; moved++; }
        return moved;
    }
    public void Reset(Player player) => _history.Remove(player.Id);
}
