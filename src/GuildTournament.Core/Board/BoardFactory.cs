using GuildTournament.Core.Enums;
namespace GuildTournament.Core.Board;
public static class BoardFactory
{
    public static GameBoard CreatePrototypeBoard()
    {
        var board = new GameBoard();
        for (int i = -1; i >= -4; i--) board.AddCell(new Cell(i, CellType.Start));
        CellType[] types = { CellType.Normal, CellType.Tower, CellType.Normal, CellType.Village, CellType.Wolf, CellType.Tower, CellType.Stop, CellType.RandomEvent, CellType.Tower, CellType.Normal, CellType.Trap, CellType.Tower, CellType.Village, CellType.Normal, CellType.Tower, CellType.RandomEvent, CellType.Village, CellType.Normal, CellType.Wolf };
        for (int i = 0; i < types.Length; i++) board.AddCell(new Cell(i + 1, types[i]));
        board.AddCell(new Cell(60, CellType.Finish));
        for (int i = -1; i >= -4; i--) board.ConnectCells(i, 1);
        int[][] routes = { new[]{1,2,3,4,5,6,7,8,9,60}, new[]{2,10,11,12,13,7}, new[]{5,14,15,16,17,60}, new[]{8,18,19,9}, new[]{60,1} };
        foreach (var route in routes)
            for (int i = 1; i < route.Length; i++) board.ConnectCells(route[i-1], route[i]);
        return board;
    }
}
