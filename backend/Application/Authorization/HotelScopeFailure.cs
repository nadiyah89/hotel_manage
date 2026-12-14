using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;

namespace Dotnetdashboard.Application.Authorization;

public sealed class HotelScopeUnavailableException : UnauthorizedAccessException
{
    public HotelScopeUnavailableException() : base("An authorized organization and property context is required.") { }
}

public static class HotelScopeFailure
{
    public static async Task HandleAsync(HttpContext http, RequestDelegate next)
    {
        try { await next(http); }
        catch (HotelScopeUnavailableException) when (!http.Response.HasStarted)
        {
            if (http.Request.Path.StartsWithSegments("/api"))
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                await http.Response.WriteAsJsonAsync(new { message = "An authorized organization and property context is required." });
            }
            else await http.ForbidAsync(); // Preserve the application's existing cookie access-denied behavior.
        }
    }
}
