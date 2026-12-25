using System.Net;
using System.Text.Json;
using AuthService.API.Models;

namespace AuthService.API.Middleware;

public class ExceptionHandlingMiddleware(
    RequestDelegate next,
    IWebHostEnvironment env)
{
    private readonly RequestDelegate _next = next;
    private readonly IWebHostEnvironment _env = env;

    public async Task InvokeAsync(HttpContext context)
    {
        try { await _next(context); }
        catch (Exception ex) { await HandleExceptionAsync(context, ex); }
    }

    private async Task HandleExceptionAsync(HttpContext context, Exception exception)
    {
        var response = context.Response;
        response.ContentType = "application/json";

        ApiResponse<object> apiResponse = new(false, null, null);

        switch (exception)
        {
            default:
                response.StatusCode = (int)HttpStatusCode.InternalServerError;
                apiResponse.Message = "An internal server error occurred. Please try again later.";
                if (_env.IsDevelopment())
                    apiResponse.Errors = [exception.Message, exception.StackTrace ?? string.Empty];
                break;
        }

        await response.WriteAsync(JsonSerializer.Serialize(
            apiResponse,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }
}