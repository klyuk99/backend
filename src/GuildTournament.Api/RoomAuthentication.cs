using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace GuildTournament.Api;

internal sealed class RoomAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    GameDatabase database) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "RoomBearer";
    private const string RoomClaim = "game_room";
    public const string HubPath = "/hubs/rooms";

    public static string CreateToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    public static Guid? MemberFor(ClaimsPrincipal user, Guid roomId) =>
        user.FindFirstValue(RoomClaim) == roomId.ToString() &&
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var memberId) ? memberId : null;

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? token = null;
        if (AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header) &&
            header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase))
        {
            token = header.Parameter;
        }
        else if (Request.Path == HubPath && (Context.WebSockets.IsWebSocketRequest ||
                     Request.Headers.Accept.ToString().Contains("text/event-stream", StringComparison.OrdinalIgnoreCase)))
        {
            token = Request.Query["access_token"];
        }

        if (token is null) return Task.FromResult(AuthenticateResult.NoResult());
        if (token.Length != 64 || !token.All(Uri.IsHexDigit) || database.FindMember(Hash(token)) is not { } member)
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid room token."));
        }

        Claim[] claims =
        [
            new(RoomClaim, member.RoomId.ToString()),
            new(ClaimTypes.NameIdentifier, member.MemberId.ToString())
        ];
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
