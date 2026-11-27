using System.ComponentModel.DataAnnotations;
using GuildTournament.Core.Enums;
using GuildTournament.Core.Match;

namespace GuildTournament.Api;

public sealed record CreateRoomRequest([property: Required] GameMode? Mode,
    [property: Required] string? Name, [property: Required] ChampionType? Champion, int? TeamId);
public sealed record JoinRoomRequest([property: Required] string? Name,
    [property: Required] ChampionType? Champion, int? TeamId);
public sealed record CommandRequest([property: Required] long? Revision,
    [property: Required] ActionKind? Kind, int? Value);
public sealed record RoomPlayer(Guid MemberId, string Name, ChampionType Champion, int? TeamId, bool IsBot, Guid? PlayerId = null);
public sealed record RoomState(Guid RoomId, long Version, GameMode Mode, Guid HostId,
    IReadOnlyList<RoomPlayer> Players, MatchView? Match);
public sealed record RoomAccess(Guid MemberId, string AccessToken, RoomState State);
public sealed record CommandResponse(bool Accepted, string? Error, RoomState State);
public sealed record MatchResult(Guid RoomId, Guid MatchId, GameMode Mode, Guid WinnerId,
    int? WinningTeamId, int Rounds, DateTimeOffset FinishedAt, IReadOnlyList<ResultPlayer> Players);
public sealed record ResultPlayer(Guid MemberId, Guid PlayerId, string Name, int? TeamId,
    bool IsBot, int Seals, int Scrolls);
