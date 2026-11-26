namespace GuildTournament.Core.Board;
public class GameBoard
{
    private readonly Dictionary<int, Cell> _cells = new();
    public IReadOnlyCollection<Cell> Cells => _cells.Values;
    public void AddCell(Cell cell) => _cells.Add(cell.Id, cell);
    public Cell GetCell(int cellId) => _cells[cellId];
    public bool HasCell(int cellId) => _cells.ContainsKey(cellId);
    public void ConnectCells(int fromId, int toId) { var from = GetCell(fromId); GetCell(toId); from.AddConnection(toId); }
    public IReadOnlyList<int> GetNextCells(int cellId) => GetCell(cellId).NextCellIds.AsReadOnly();
}
