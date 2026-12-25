using System.Net.Http.Headers;
using System.Net.Http.Json;
using AuthService.Core.DTOs;
using AuthService.Core.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AuthService.IntegrationTests.Infrastructure;

public static class TestAuthentication
{
    public static async Task<AuthResponse> LoginAsync(
        HttpClient client,
        ApplicationUser user,
        string password)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            LoginRequestBuilder.Create(user.Email!, password));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    public static void SetBearerToken(HttpClient client, string token) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    public static async Task AssignRoleAsync(
        IServiceProvider services,
        ApplicationUser user,
        string role)
    {
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var result = await userManager.AddToRoleAsync(user, role);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Could not assign role '{role}': {string.Join("; ", result.Errors.Select(error => error.Description))}");
        }
    }
}
