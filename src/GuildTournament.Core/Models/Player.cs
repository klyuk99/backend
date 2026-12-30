
using GuildTournament.Core.Enums;

namespace GuildTournament.Core.Models;

public class Player
{
    public Guid Id { get; } = Guid.NewGuid();

    public string Name { get; set; }

    public ChampionType Champion { get; set; }

    public int Position { get; set; }

    public int Seals { get; set; }

    public int Scrolls { get; set; }

    public int? TeamId { get; set; }

    public bool SkipNextTurn { get; set; }

    public List<ItemType> Inventory { get; } = new();

    public Player(string name, ChampionType champion)
    {
        Name = name;
        Champion = champion;
        Position = 0;
        Seals = 0;
        Scrolls = 0;
        SkipNextTurn = false;
    }
}
