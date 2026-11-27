using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace GuildTournament.Api;

internal static class ApiErrors
{
    public static IResult BadRequest(string code) => TypedResults.Problem(statusCode: 400, title: code);
    public static IResult Conflict(string code) => TypedResults.Problem(statusCode: 409, title: code);

    public static bool ValidName(string? value, out string name)
    {
        name = value?.Trim() ?? "";
        return name.Length is > 0 and <= 40 && !name.Any(char.IsControl);
    }
}

internal sealed class RoomSecurityOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (!context.ApiDescription.ActionDescriptor.EndpointMetadata.OfType<IAuthorizeData>().Any()) return;

        operation.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            }] = Array.Empty<string>()
        });
        operation.Responses.TryAdd("401", new OpenApiResponse { Description = "Missing or invalid room token" });
        operation.Responses.TryAdd("403", new OpenApiResponse { Description = "Token lacks access to this room or operation" });
    }
}
