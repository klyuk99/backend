using GuildTournament.Core.Enums;

namespace GuildTournament.Core.Match;

public sealed partial class GameMatch
{
    private MatchAction ChooseBotAction() => _phase switch
    {
        MatchPhase.AwaitRoll => new(Active.Scrolls >= 2 && !HasVictorySeals
            ? ActionKind.ExchangeScrolls : ActionKind.Roll),
        MatchPhase.Moving => ChooseBotMove(),
        MatchPhase.Stop when Active.Scrolls > 0 => new(ActionKind.PayStopWithScroll),
        MatchPhase.Stop when Active.Inventory.Contains(ItemType.Amulet) => new(ActionKind.PayStopWithAmulet),
        MatchPhase.Stop => new(ActionKind.StopHere),
        MatchPhase.Trap => new(ActionKind.BypassTrap),
        MatchPhase.QuizDifficulty => new(ActionKind.ChooseDifficulty, (int)QuizDifficulty.Medium),
        MatchPhase.QuizAnswer when QuestionExpired => new(ActionKind.ExpireQuiz),
        MatchPhase.QuizAnswer => new(ActionKind.Answer, BotAnswer()),
        MatchPhase.Duel => new(ActionKind.AcceptDuel),
        _ => throw new InvalidOperationException("Unexpected bot phase.")
    };

    private MatchAction ChooseBotMove()
    {
        var desired = HasVictorySeals ? CellType.Finish : CellType.Tower;
        if (_session.Board.GetCell(Active.Position).Type == desired &&
            _movedThisTurn)
        {
            return new(ActionKind.EndMovement);
        }

        if (!_horseUsed && Active.Inventory.Contains(ItemType.Horse)) return new(ActionKind.UseHorse);
        return new MatchAction(ActionKind.Move,
            Destinations().OrderBy(cell => DistanceTo(cell, desired)).First());
    }

    private int BotAnswer()
    {
        int correct = _question!.CorrectIndex;
        if (_random.NextDouble() < 0.65) return correct;
        return (correct + _random.Next(1, _question.Options.Count)) % _question.Options.Count;
    }

    private int DistanceTo(int start, CellType desired)
    {
        var visited = new HashSet<int> { start };
        var queue = new Queue<(int Cell, int Distance)>();
        queue.Enqueue((start, 0));
        while (queue.TryDequeue(out var current))
        {
            if (_session.Board.GetCell(current.Cell).Type == desired) return current.Distance;
            foreach (int next in _session.Board.GetNextCells(current.Cell))
            {
                if (visited.Add(next)) queue.Enqueue((next, current.Distance + 1));
            }
        }
        return int.MaxValue;
    }
}
