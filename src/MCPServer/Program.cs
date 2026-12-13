using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.AspNetCore.Authentication;
using System.Net.Http.Headers;
using System.Security.Claims;
using MCPServer.Prompts;
using MCPServer.Resources;
using MCPServer.Tools;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true); // real values, not committed

var serverUrl = "http://localhost:7071/";

// Configurações do Entra ID
var tenantId = builder.Configuration["AzureAd:TenantId"] ?? "your-tenant-id";
var clientId = builder.Configuration["AzureAd:ClientId"] ?? "your-client-id";
var entraIdAuthority = $"https://login.microsoftonline.com/{tenantId}/v2.0";
var issuer = builder.Configuration["AzureAd:Issuer"];

builder.Services.AddAuthentication(options =>
{
    options.DefaultChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    // Configure para validar tokens do Entra ID
    options.Authority = entraIdAuthority;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidAudience = $"api://{clientId}", // Client ID da aplicação registrada no Entra ID
        ValidIssuer = issuer,
        NameClaimType = "name",
        RoleClaimType = "roles",
        // Para tokens v2.0 do Entra ID
        ValidateTokenReplay = false
    };
    
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = context =>
        {
            var name = context.Principal?.Identity?.Name ?? "unknown";
            var email = context.Principal?.FindFirstValue("preferred_username") ?? 
                       context.Principal?.FindFirstValue("upn") ?? 
                       context.Principal?.FindFirstValue("email") ?? "unknown";
            var objectId = context.Principal?.FindFirstValue("oid") ?? "unknown";
            
            Console.WriteLine($"Token validated for: {name} ({email}) - Object ID: {objectId}");
            return Task.CompletedTask;
        },
        OnAuthenticationFailed = context =>
        {
            Console.WriteLine($"Authentication failed: {context.Exception.Message}");
            return Task.CompletedTask;
        },
        OnChallenge = context =>
        {
            Console.WriteLine($"Challenging client to authenticate with Entra ID");
            return Task.CompletedTask;
        }
    };
})
.AddMcp(options =>
{
    options.ResourceMetadata = new()
    {
        Resource = new Uri(serverUrl),
        ResourceDocumentation = new Uri("https://docs.example.com/api/weather"),
        AuthorizationServers = { new Uri(entraIdAuthority) },
        ScopesSupported = ["mcp:tools"], // Ou os scopes que você definiu no Entra ID
    };
});

builder.Services.AddAuthorization(options =>
{
    // Política de autorização adicional se necessário
    options.AddPolicy("McpAccess", policy =>
    {
        policy.RequireAuthenticatedUser();
        // Adicione requisitos específicos se necessário
        // policy.RequireClaim("scp", "mcp:tools");
    });
});

builder.Services.AddHttpContextAccessor();

builder.Services.AddMcpServer()
    .WithTools<WeatherTools>()
    .WithResources<WeatherResources>()
    .WithPrompts<StandardPrompts>()
    .WithHttpTransport();

// Configure HttpClientFactory for weather.gov API
builder.Services.AddHttpClient("WeatherApi", client =>
{
    client.BaseAddress = new Uri("https://api.weather.gov");
    client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("weather-tool", "1.0"));
});

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

// Use a política padrão do MCP ou uma específica
app.MapMcp().RequireAuthorization(); // ou .RequireAuthorization("McpAccess")

Console.WriteLine($"Starting MCP server with Entra ID authorization at {serverUrl}");
Console.WriteLine($"Using Entra ID authority: {entraIdAuthority}");
Console.WriteLine($"Client ID: {clientId}");
Console.WriteLine($"Protected Resource Metadata URL: {serverUrl}.well-known/oauth-protected-resource");
Console.WriteLine("Press Ctrl+C to stop the server");

app.Run(serverUrl);