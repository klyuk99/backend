using GuildTournament.Core.Enums;

namespace GuildTournament.Core.Board;

public static class BoardFactory
{
    public const int ThroneId = 60;

    public static GameBoard CreatePrototypeBoard()
    {
        var board = new GameBoard();
        for (int id = -4; id < 0; id++)
        {
            board.AddCell(new Cell(id, CellType.Start));
        }

        var specialCells = new Dictionary<int, CellType>
        {
            [2] = CellType.Tower, [4] = CellType.Village, [5] = CellType.Wolf,
            [6] = CellType.Tower, [7] = CellType.Stop, [8] = CellType.RandomEvent,
            [9] = CellType.Tower, [11] = CellType.Trap, [12] = CellType.Tower,
            [13] = CellType.Village, [15] = CellType.Tower, [16] = CellType.RandomEvent,
            [17] = CellType.Village, [19] = CellType.Wolf, [27] = CellType.RandomEvent,
            [32] = CellType.Wolf, [40] = CellType.Trap, [45] = CellType.RandomEvent,
            [50] = CellType.Village, [54] = CellType.Stop, [65] = CellType.RandomEvent,
            [74] = CellType.Trap, [ThroneId] = CellType.Finish
        };
        for (int id = 1; id <= 83; id++)
        {
            board.AddCell(new Cell(id, specialCells.GetValueOrDefault(id, CellType.Normal)));
        }

        for (int id = -4; id < 0; id++)
        {
            board.ConnectCells(id, 1);
        }

        Connect(1, 20, 21, 22, 23, 2, 3, 24, 25, 26, 27, 4, 5, 28, 29,
            30, 31, 32, 6, 33, 34, 35, 36, 7, 37, 38, 39, 40, 8, 41, 42,
            43, 44, 45, 9, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56,
            57, 58, 59, ThroneId, 1);
        Connect(2, 10, 61, 62, 11, 63, 64, 12, 65, 66, 67, 13, 7);
        Connect(5, 14, 68, 69, 70, 15, 71, 16, 72, 73, 74, 17, 75, 76, 55);
        Connect(8, 18, 77, 78, 79, 19, 80, 81, 82, 83, 9);
        return board;

        void Connect(params int[] route)
        {
            for (int index = 1; index < route.Length; index++)
            {
                board.ConnectCells(route[index - 1], route[index]);
            }
        }
    }
}
