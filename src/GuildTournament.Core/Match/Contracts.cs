using GuildTournament.Core.Enums;
using GuildTournament.Core.Models;

namespace GuildTournament.Core.Match;

public enum MatchPhase
{
    AwaitRoll, Moving, Stop, Trap, QuizDifficulty, QuizAnswer, Duel, Finished
}

public enum ActionKind
{
    Roll, AllIn, Move, EndMovement, ExchangeScrolls, UseHorse, PlaceTrap,
    PayStopWithScroll, PayStopWithAmulet, StopHere, RiskTrap, BypassTrap,
    ChooseDifficulty, Answer, Hint, ExpireQuiz, AcceptDuel, DeclineDuel
}

public enum MatchEventKind
{
    Roll, Move, Retreat, Skipped, Portal, RandomEvent, Wolf, Trap, Stop,
    Village, Quiz, Duel, Exchange, Horse, TrapPlaced, Won, ThroneLocked
}

public sealed record Seat(string Name, ChampionType Champion, bool IsBot = false, int? TeamId = null);
public sealed record MatchAction(ActionKind Kind, int? Value = null);
public sealed record PlayerView(Guid Id, string Name, ChampionType Champion, bool IsBot, int? TeamId,
    int CellId, int Seals, int Scrolls, bool SkipNextTurn, IReadOnlyList<ItemType>? Inventory);
public sealed record CellView(int Id, CellType Type, IReadOnlyList<int> NextCellIds);
public sealed record QuestionView(Guid Id, string Text, IReadOnlyList<string> Options,
    IReadOnlyList<int> AvailableIndices, DateTimeOffset Deadline);
public sealed record MatchEvent(MatchEventKind Kind, Guid PlayerId, int? CellId = null,
    int? Value = null, RandomEventType? RandomEvent = null, QuizResult? Quiz = null,
    Guid? OpponentId = null);
public sealed record MatchView(Guid Id, long Revision, GameMode Mode, int Round, MatchPhase Phase,
    Guid ActivePlayerId, Guid? WinnerId, int? WinningTeamId, int StepsLeft,
    IReadOnlyList<PlayerView> Players, IReadOnlyList<int> Destinations, QuestionView? Question,
    Guid? DuelOpponentId, IReadOnlyList<MatchEvent> Events);
public sealed record MatchReply(bool Accepted, string? Error, MatchView View);
