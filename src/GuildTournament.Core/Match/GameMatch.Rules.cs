using GuildTournament.Core.Board;
using GuildTournament.Core.Enums;
using GuildTournament.Core.Models;
using GuildTournament.Core.Services;

namespace GuildTournament.Core.Match;

public sealed partial class GameMatch
{
    private bool TryApply(MatchAction action)
    {
        switch (action.Kind)
        {
            case ActionKind.Roll or ActionKind.AllIn when _phase == MatchPhase.AwaitRoll:
                Roll(action.Kind == ActionKind.AllIn);
                return true;
            case ActionKind.Move when _phase == MatchPhase.Moving &&
                action.Value is int cell && Destinations().Contains(cell):
                MoveTo(cell);
                return true;
            case ActionKind.EndMovement when _phase == MatchPhase.Moving && _movedThisTurn:
                Land();
                return true;
            case ActionKind.ExchangeScrolls when _phase is MatchPhase.AwaitRoll or MatchPhase.Moving:
                if (!_resources.ExchangeScrolls(Active)) return false;
                Log(MatchEventKind.Exchange, value: 1);
                return true;
            case ActionKind.UseHorse when _phase == MatchPhase.Moving && !_horseUsed &&
                Active.Inventory.Contains(ItemType.Horse):
                _steps = _resources.UseHorse(Active, _steps);
                _horseUsed = true;
                Log(MatchEventKind.Horse, value: _steps);
                return true;
            case ActionKind.PlaceTrap when _phase is MatchPhase.AwaitRoll or MatchPhase.Moving &&
                action.Value is int target:
                return PlaceTrap(target);
            case ActionKind.PayStopWithScroll when _phase == MatchPhase.Stop &&
                _resources.SpendScrollAtStop(Active, _session.Board):
            case ActionKind.PayStopWithAmulet when _phase == MatchPhase.Stop && _resources.ConsumeAmulet(Active):
                ContinueMovement();
                return true;
            case ActionKind.StopHere when _phase == MatchPhase.Stop:
                EndTurn();
                return true;
            case ActionKind.RiskTrap or ActionKind.BypassTrap when _phase == MatchPhase.Trap:
                ResolveTrap(action.Kind == ActionKind.BypassTrap);
                return true;
            case ActionKind.ChooseDifficulty when _phase == MatchPhase.QuizDifficulty &&
                action.Value is int difficulty && Enum.IsDefined((QuizDifficulty)difficulty):
                StartQuestion((QuizDifficulty)difficulty);
                return true;
            case ActionKind.Answer when _phase == MatchPhase.QuizAnswer &&
                action.Value is >= 0 and < 4 && (_hint is null || _hint.Contains(action.Value.Value)):
                ResolveQuestion(action.Value);
                return true;
            case ActionKind.ExpireQuiz when _phase == MatchPhase.QuizAnswer && QuestionExpired:
                ResolveQuestion(null);
                return true;
            case ActionKind.Hint when _phase == MatchPhase.QuizAnswer && !QuestionExpired &&
                Active.Champion == ChampionType.Scientist && _hint is null:
                _hint = _quiz.GetFiftyFiftyOptions(_question!, Active.Champion, _random).ToArray();
                return true;
            case ActionKind.AcceptDuel or ActionKind.DeclineDuel when _phase == MatchPhase.Duel:
                if (action.Kind == ActionKind.AcceptDuel) ResolveDuel();
                EndTurn();
                return true;
            default:
                return false;
        }
    }

    private void Roll(bool allIn)
    {
        int first = _random.Next(1, 7);
        int second = allIn ? _random.Next(1, 7) : 0;
        if (allIn && first + second <= 5)
        {
            Log(MatchEventKind.Roll, value: 0);
            Retreat(2);
            EndTurn();
            return;
        }

        int steps = DiceService.GetSteps(Active.Champion, first) + second;
        int penalty = _movementPenalties.Remove(Active.Id, out int pending) ? pending : 0;
        _steps = Math.Max(0, steps - penalty);
        Log(MatchEventKind.Roll, value: _steps);
        if (_steps == 0 || Destinations().Count == 0) EndTurn();
        else _phase = MatchPhase.Moving;
    }

    private void MoveTo(int cell)
    {
        _history.Step(_session.Board, Active, cell);
        _movedThisTurn = true;
        _steps--;
        Log(MatchEventKind.Move, cell, _steps);
        var type = _session.Board.GetCell(cell).Type;
        if (_traps.TryGetValue(cell, out Guid owner) &&
            IsOpponent(_session.Players.Single(player => player.Id == owner)))
        {
            _traps.Remove(cell);
            _phase = MatchPhase.Trap;
        }
        else if (type == CellType.Trap)
        {
            _phase = MatchPhase.Trap;
        }
        else if (type == CellType.Stop)
        {
            Log(MatchEventKind.Stop, cell);
            _phase = MatchPhase.Stop;
        }
        else if (type == CellType.Finish || _steps == 0 || Destinations().Count == 0)
        {
            Land();
        }
    }

    private bool PlaceTrap(int cell)
    {
        if (!Destinations().Contains(cell) || _session.Board.GetCell(cell).Type != CellType.Normal ||
            _session.Players.Any(player => player.Position == cell) || _traps.ContainsKey(cell) ||
            !Active.Inventory.Remove(ItemType.Trap))
        {
            return false;
        }

        _traps.Add(cell, Active.Id);
        Log(MatchEventKind.TrapPlaced, cell);
        return true;
    }

    private void ResolveTrap(bool bypass)
    {
        if (bypass)
        {
            _movementPenalties[Active.Id] = 1;
            Log(MatchEventKind.Trap, Active.Position, -1);
        }
        else
        {
            bool passed = _obstacles.ResolveTrap(Active);
            Log(MatchEventKind.Trap, Active.Position, passed ? 1 : 0);
            if (!passed)
            {
                EndTurn();
                return;
            }
        }

        ContinueMovement();
    }

    private void ContinueMovement()
    {
        if (_steps > 0 && Destinations().Count > 0) _phase = MatchPhase.Moving;
        else OfferDuel();
    }

    private void Land()
    {
        _steps = 0;
        switch (_session.Board.GetCell(Active.Position).Type)
        {
            case CellType.Finish:
                if (_session.TryFinish())
                {
                    _phase = MatchPhase.Finished;
                    Log(MatchEventKind.Won, Active.Position);
                    return;
                }
                Log(MatchEventKind.ThroneLocked, Active.Position);
                break;
            case CellType.Tower:
                _phase = MatchPhase.QuizDifficulty;
                return;
            case CellType.Wolf:
                bool passed = _obstacles.ResolveWolf(Active);
                Log(MatchEventKind.Wolf, Active.Position, passed ? 1 : 0);
                break;
            case CellType.Village:
                Active.Scrolls++;
                var item = (ItemType)_random.Next(Enum.GetValues<ItemType>().Length);
                Active.Inventory.Add(item);
                Log(MatchEventKind.Village, Active.Position, 1);
                break;
            case CellType.RandomEvent when _eventsDrawn == 0:
                ResolveEvent();
                return;
        }
        OfferDuel();
    }

    private void ResolveEvent()
    {
        _eventsDrawn++;
        var type = _randomEvents.Draw();
        int before = Active.Position;
        Log(MatchEventKind.RandomEvent, before, randomEvent: type);
        _steps = _randomEvents.Apply(type, _session.Board, Active, _history);
        if (type == RandomEventType.Portal && before != Active.Position)
        {
            Log(MatchEventKind.Portal, Active.Position);
            Land();
        }
        else if (_steps > 0 && Destinations().Count > 0)
        {
            _phase = MatchPhase.Moving;
        }
        else
        {
            _steps = 0;
            if (before != Active.Position) Log(MatchEventKind.Retreat, Active.Position);
            OfferDuel();
        }
    }

    private int _quizDuration;
    private bool QuestionExpired =>
        _clock.GetElapsedTime(_questionStarted) >= TimeSpan.FromSeconds(_quizDuration);

    private void StartQuestion(QuizDifficulty difficulty)
    {
        var pool = _questions[difficulty];
        var available = pool.Where(question => !_usedQuestions.Contains(question.Id)).ToArray();
        if (available.Length == 0)
        {
            foreach (var question in pool) _usedQuestions.Remove(question.Id);
            available = pool;
        }
        var selected = available[_random.Next(available.Length)];
        var indices = Enumerable.Range(0, selected.Options.Count).ToArray();
        _random.Shuffle(indices);
        _question = new QuizQuestion(selected.Id, selected.Text, selected.Difficulty,
            indices.Select(index => selected.Options[index]), Array.IndexOf(indices, selected.CorrectIndex));
        _usedQuestions.Add(selected.Id);
        _quizDuration = QuizService.GetTimeLimit(difficulty, Active.Champion);
        _questionStarted = _clock.GetTimestamp();
        _deadline = _clock.GetUtcNow().AddSeconds(_quizDuration);
        _phase = MatchPhase.QuizAnswer;
    }

    private void ResolveQuestion(int? answer)
    {
        var result = _quiz.Evaluate(_question!, Active.Champion, answer, _clock.GetElapsedTime(_questionStarted));
        _quiz.ApplyResources(Active, result);
        Log(MatchEventKind.Quiz, Active.Position, quiz: result);
        _question = null;
        _hint = null;
        if (result.RetreatSteps > 0) Retreat(result.RetreatSteps);
        OfferDuel();
    }

    private void Retreat(int steps)
    {
        int moved = _history.Retreat(Active, steps);
        Log(MatchEventKind.Retreat, Active.Position, moved);
    }

    private void OfferDuel()
    {
        _steps = 0;
        _duelOpponent = _session.Players.FirstOrDefault(player =>
            player.Position == Active.Position && IsOpponent(player));
        if (_duelOpponent is null) EndTurn();
        else _phase = MatchPhase.Duel;
    }

    private void ResolveDuel()
    {
        var opponent = _duelOpponent!;
        int score = _random.Next(1, 7) - _random.Next(1, 7);
        if (score > 0) Active.Scrolls++;
        if (score < 0) opponent.Scrolls++;
        Log(MatchEventKind.Duel, Active.Position, Math.Sign(score), opponent: opponent.Id);
    }

    private void EndTurn()
    {
        _steps = 0;
        _horseUsed = false;
        _movedThisTurn = false;
        _eventsDrawn = 0;
        _duelOpponent = null;
        do
        {
            AdvanceSeat();
            if (!Active.SkipNextTurn) break;
            Active.SkipNextTurn = false;
            Log(MatchEventKind.Skipped, Active.Position);
        } while (true);
        _phase = MatchPhase.AwaitRoll;
    }

    private void AdvanceSeat()
    {
        if (_session.AdvanceOneSeat()) _round++;
    }
}
