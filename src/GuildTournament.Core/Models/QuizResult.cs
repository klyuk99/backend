namespace GuildTournament.Core.Models;
public sealed record QuizResult(bool Correct, bool TimedOut, int SealDelta, int ScrollDelta, int RetreatSteps);
