using GuildTournament.Core.Board;
using GuildTournament.Core.Models;
using GuildTournament.Core.Enums;
namespace GuildTournament.Core.Services;

public class MovementService
{
    public IReadOnlyList<int> GetNextCells(GameBoard board, Player player)
        => board.GetNextCells(player.Position);

    public void MoveOneStep(GameBoard board, Player player, int destination)
    {
        if (!board.GetNextCells(player.Position).Contains(destination))
            throw new InvalidOperationException("Destination is not connected to current cell.");
        player.Position = destination;
    }

    public int Move(GameBoard board, Player player, IReadOnlyList<int> route, int steps)
    {
        if (steps < 0 || route.Count > steps)
            throw new ArgumentOutOfRangeException(nameof(steps));
        int position = player.Position;
        foreach (int destination in route)
        {
            if (!board.GetNextCells(position).Contains(destination))
                throw new InvalidOperationException("Invalid route.");
            position = destination;
            if (board.GetCell(position).Type == CellType.Stop) break;
        }
        int moved = 0;
        foreach (int destination in route)
        {
            MoveOneStep(board, player, destination);
            moved++;
            if (board.GetCell(destination).Type == CellType.Stop) break;
        }
        return moved;
    }
}
