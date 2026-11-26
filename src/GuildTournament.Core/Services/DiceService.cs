using GuildTournament.Core.Enums;
namespace GuildTournament.Core.Services;
public class DiceService
{
    private readonly Random _random;
    public DiceService(Random? random = null) => _random = random ?? Random.Shared;
    public int Roll(ChampionType champion) => GetSteps(champion, _random.Next(1, 7));
    public static int GetSteps(ChampionType champion, int face)
    {
        if (face < 1 || face > 6) throw new ArgumentOutOfRangeException(nameof(face));
        return champion switch
        {
            ChampionType.Engineer => Math.Max(3, face),
            ChampionType.Pathfinder => face + 1,
            ChampionType.Healer or ChampionType.Scientist => face,
            _ => throw new ArgumentOutOfRangeException(nameof(champion))
        };
    }
}
