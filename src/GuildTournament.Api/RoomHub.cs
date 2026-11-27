using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace GuildTournament.Api;

public interface IRoomClient
{
    Task RoomUpdated(RoomState state);
}

[Authorize]
internal sealed class RoomHub(Rooms rooms) : Hub<IRoomClient>
{
    public Task Subscribe(Guid roomId)
    {
        if (RoomAuthentication.MemberFor(Context.User!, roomId) is not { } memberId || !rooms.Exists(roomId))
            throw new HubException("room_unavailable");

        return Groups.AddToGroupAsync(Context.ConnectionId, MemberGroup(memberId), Context.ConnectionAborted);
    }

    internal static string MemberGroup(Guid memberId) => memberId.ToString();
}
