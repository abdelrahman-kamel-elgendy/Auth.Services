using AuthService.API.Extensions;
using AuthService.Application;
using AuthService.Application.Configuration;
using AuthService.Infrastructure;
using AuthService.Infrastructure.Services;

var builder = WebApplication.CreateBuilder(args);
var settings = AuthServiceSettings.Load(builder.Configuration);
var keyMaterial = new JwtKeyMaterial(settings.JwtPrivateKeyPem, settings.JwtKeyId);

builder.ConfigureAuthServiceLogging();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(
    builder.Configuration,
    settings,
    keyMaterial,
    builder.Environment.IsDevelopment(),
    builder.Environment.IsEnvironment("Testing"));
builder.Services.AddApiServices(builder.Configuration, settings, keyMaterial);

var app = builder.Build();
app.UseApiPipeline();
await app.InitializeDatabaseAsync();
app.Run();

public partial class Program { }
