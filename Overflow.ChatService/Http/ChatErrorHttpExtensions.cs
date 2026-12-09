using System.Globalization;

namespace Overflow.ChatService.Http;

public static class ChatErrorHttpExtensions
{
    public static IResult ToHttpResult(this ChatError error, HttpResponse response)
    {
        var body = new { code = error.Code, message = error.Message };
        switch (error.Kind)
        {
            case ChatErrorKind.NotFound:
                return Results.NotFound(body);
            case ChatErrorKind.Conflict:
                return Results.Conflict(body);
            case ChatErrorKind.RateLimited:
                if (error.RetryAfter is { } retry)
                {
                    var seconds = Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds));
                    response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                }
                return Results.Json(body, statusCode: StatusCodes.Status429TooManyRequests);
            case ChatErrorKind.Unavailable:
                return Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable);
            default:
                return Results.BadRequest(body);
        }
    }
}
