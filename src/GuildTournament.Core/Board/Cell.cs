using GuildTournament.Core.Enums;
namespace GuildTournament.Core.Board;
public class Cell
{
    public int Id { get; }
    public CellType Type { get; }
    public List<int> NextCellIds { get; } = new();
    public Cell(int id, CellType type) { Id = id; Type = type; }
    public void AddConnection(int cellId) { if (!NextCellIds.Contains(cellId)) NextCellIds.Add(cellId); }
}
