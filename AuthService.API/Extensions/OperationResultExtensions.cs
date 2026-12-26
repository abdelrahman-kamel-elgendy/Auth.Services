using AuthService.API.Models;
using AuthService.Application.Results;
using Microsoft.AspNetCore.Mvc;

namespace AuthService.API.Extensions;

public static class OperationResultExtensions
{
    public static IActionResult ToActionResult<T>(
        this ControllerBase controller,
        OperationResult<T> result)
    {
        object? value = result.Data;
        if (result.ApiEnvelope)
        {
            var response = new ApiResponse<T>(
                (int)result.StatusCode < 400,
                result.Data,
                result.Message);
            if (result.Errors is not null)
            {
                response.Errors = result.Errors.ToList();
            }

            value = response;
        }

        return (int)result.StatusCode == StatusCodes.Status200OK
            ? controller.Ok(value)
            : controller.StatusCode((int)result.StatusCode, value);
    }
}
