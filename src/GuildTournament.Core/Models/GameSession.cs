using GuildTournament.Core.Board;
using GuildTournament.Core.Enums;
namespace GuildTournament.Core.Models;

public class GameSession
{
    public Guid Id { get; } = Guid.NewGuid();
    public GameMode Mode { get; }
    public GameBoard Board { get; }
    public IReadOnlyList<Player> Players { get; }
    public int CurrentPlayerIndex { get; private set; }
    public Player CurrentPlayer => Players[CurrentPlayerIndex];
    public Player? Winner { get; private set; }
    public bool IsFinished => Winner != null;

    public GameSession(GameMode mode, IEnumerable<Player> players, GameBoard? board = null)
    {
        var roster = players.ToList();
        if (roster.Count != 4 || roster.Select(p => p.Id).Distinct().Count() != 4)
            throw new ArgumentException("Four distinct players required.", nameof(players));
        if (mode != GameMode.Solo && mode != GameMode.Team)
            throw new ArgumentOutOfRangeException(nameof(mode));
        if (mode == GameMode.Team && (roster.Any(p => p.TeamId == null) ||
            roster.GroupBy(p => p.TeamId).Count() != 2 ||
            roster.GroupBy(p => p.TeamId).Any(g => g.Count() != 2)))
            throw new ArgumentException("Two teams of two required.", nameof(players));
        Mode = mode;
        Board = board ?? BoardFactory.CreatePrototypeBoard();
        for (int i = 0; i < 4; i++)
            if (!Board.HasCell(-i - 1)) throw new ArgumentException("Missing start cell.");
        for (int i = 0; i < 4; i++) roster[i].Position = -i - 1;
        Players = roster.AsReadOnly();
    }

    public void AdvanceTurn()
    {
        if (IsFinished) throw new InvalidOperationException("Game is finished.");
        do
        {
            AdvanceOneSeat();
            if (!CurrentPlayer.SkipNextTurn) return;
            CurrentPlayer.SkipNextTurn = false;
        } while (true);
    }

    internal bool AdvanceOneSeat()
    {
        CurrentPlayerIndex = (CurrentPlayerIndex + 1) % Players.Count;
        return CurrentPlayerIndex == 0;
    }

    public bool TryFinish()
    {
        if (IsFinished) return true;
        var player = CurrentPlayer;
        if (player.Position != BoardFactory.ThroneId) return false;
        int seals = Mode == GameMode.Solo ? player.Seals :
            Players.Where(p => p.TeamId == player.TeamId).Sum(p => p.Seals);
        if (seals < (Mode == GameMode.Solo ? 5 : 6)) return false;
        Winner = player;
        return true;
    }
}
