using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Web;

// Carregar configuração
var configuration = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true) // real values, not committed
    .AddEnvironmentVariables()
    .Build();

var serverUrl = configuration["McpClient:ServerUrl"] ?? "http://localhost:7071/";
var tenantId = configuration["EntraId:TenantId"] ?? throw new InvalidOperationException("TenantId não configurado");
var clientId = configuration["EntraId:ClientId"] ?? throw new InvalidOperationException("ClientId não configurado");
var clientSecret = configuration["EntraId:ClientSecret"]; // Opcional para public clients
var redirectUri = configuration["McpClient:RedirectUri"] ?? "http://localhost:1179/callback";
var scopes = configuration.GetSection("EntraId:Scopes").Get<string[]>() ?? ["mcp:tools"];

Console.WriteLine("Protected MCP Client with Entra ID (Manual OAuth)");
Console.WriteLine($"Server URL: {serverUrl}");
Console.WriteLine($"Tenant ID: {tenantId}");
Console.WriteLine($"Client ID: {clientId}");
Console.WriteLine($"Scopes: {string.Join(", ", scopes)}");
Console.WriteLine();

// Obter token de acesso diretamente
var accessToken = await GetAccessTokenAsync(tenantId, clientId, clientSecret, redirectUri, scopes);
if (string.IsNullOrEmpty(accessToken))
{
    Console.WriteLine("Failed to obtain access token");
    return;
}

Console.WriteLine("Access token obtained successfully");

// Configurar HttpClient com token
var httpClient = new HttpClient();
httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

var consoleLoggerFactory = LoggerFactory.Create(builder =>
{
    builder.AddConsole().SetMinimumLevel(LogLevel.Information);
});

// Usar transporte HTTP simples sem OAuth automático
var transport = new SseClientTransport(new SseClientTransportOptions
{
    Endpoint = new Uri(serverUrl),
    Name = "Secure Weather Client with Entra ID"
}, httpClient, consoleLoggerFactory);

try
{
    var client = await McpClientFactory.CreateAsync(transport, loggerFactory: consoleLoggerFactory);

    var tools = await client.ListToolsAsync();
    if (tools.Count == 0)
    {
        Console.WriteLine("No tools available on the server.");
        return;
    }

    Console.WriteLine($"Found {tools.Count} tools on the server:");
    foreach (var tool in tools)
    {
        Console.WriteLine($"  - {tool.Name}: {tool.Description}");
    }
    Console.WriteLine();

    if (tools.Any(t => t.Name == "get_alerts"))
    {
        Console.WriteLine("Calling get_alerts tool...");

        var result = await client.CallToolAsync(
            "get_alerts",
            new Dictionary<string, object?> { { "state", "WA" } }
        );

        Console.WriteLine("Result: " + ((TextContentBlock)result.Content[0]).Text);
        Console.WriteLine();
    }

    // Exemplo de chamada para outro tool se existir
    if (tools.Any(t => t.Name == "get_forecast"))
    {
        Console.WriteLine("Calling get_forecast tool...");

        var result = await client.CallToolAsync(
            "get_forecast",
            new Dictionary<string, object?> 
            { 
                { "latitude", 47.6062 }, 
                { "longitude", -122.3321 } // Seattle coordinates
            }
        );

        Console.WriteLine("Forecast: " + ((TextContentBlock)result.Content[0]).Text);
    }
}
catch (UnauthorizedAccessException)
{
    Console.WriteLine("Authentication failed. Token may be invalid or expired.");
}
catch (Exception ex)
{
    Console.WriteLine($"Error: {ex.Message}");
}

/// <summary>
/// Obtém um token de acesso do Entra ID usando Authorization Code Flow
/// </summary>
static async Task<string?> GetAccessTokenAsync(string tenantId, string clientId, string? clientSecret, string redirectUri, string[] scopes)
{
    try
    {
        // Primeiro, obter o código de autorização
        var authCode = await GetAuthorizationCodeAsync(tenantId, clientId, redirectUri, scopes);
        if (string.IsNullOrEmpty(authCode))
        {
            return null;
        }

        // Trocar o código por um token de acesso
        return await ExchangeCodeForTokenAsync(tenantId, clientId, clientSecret, redirectUri, authCode, scopes);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Error getting access token: {ex.Message}");
        return null;
    }
}

/// <summary>
/// Obtém código de autorização via browser
/// </summary>
static async Task<string?> GetAuthorizationCodeAsync(string tenantId, string clientId, string redirectUri, string[] scopes)
{
    var authUrl = BuildEntraIdAuthorizationUrl(tenantId, clientId, redirectUri, scopes);
    
    Console.WriteLine("Starting Authorization Code flow...");
    Console.WriteLine($"Opening browser to: {authUrl}");

    var listenerPrefix = new Uri(redirectUri).GetLeftPart(UriPartial.Authority);
    if (!listenerPrefix.EndsWith("/")) listenerPrefix += "/";

    using var listener = new HttpListener();
    listener.Prefixes.Add(listenerPrefix);

    try
    {
        listener.Start();
        Console.WriteLine($"👂 Listening for OAuth callback...");

        OpenBrowser(new Uri(authUrl));

        var context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromMinutes(5));
        var query = HttpUtility.ParseQueryString(context.Request.Url?.Query ?? string.Empty);
        var code = query["code"];
        var error = query["error"];

        // Resposta simples
        var responseHtml = error == null && !string.IsNullOrEmpty(code) 
            ? "<html><body><h1>Success</h1><p>You can close this window.</p></body></html>"
            : $"<html><body><h1>Error</h1><p>{error}</p></body></html>";

        var buffer = Encoding.UTF8.GetBytes(responseHtml);
        context.Response.ContentLength64 = buffer.Length;
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.OutputStream.WriteAsync(buffer);
        context.Response.Close();

        if (!string.IsNullOrEmpty(error))
        {
            Console.WriteLine($"Authorization error: {error}");
            return null;
        }

        Console.WriteLine("Authorization code received");
        return code;
    }
    finally
    {
        if (listener.IsListening) listener.Stop();
    }
}

/// <summary>
/// Troca código de autorização por token de acesso
/// </summary>
static async Task<string?> ExchangeCodeForTokenAsync(string tenantId, string clientId, string? clientSecret, string redirectUri, string authCode, string[] scopes)
{
    var tokenUrl = $"https://login.microsoftonline.com/{tenantId}/oauth2/v2.0/token";
    
    var parameters = new Dictionary<string, string>
    {
        ["client_id"] = clientId,
        ["code"] = authCode,
        ["redirect_uri"] = redirectUri,
        ["grant_type"] = "authorization_code",
        ["scope"] = string.Join(" ", scopes)
    };

    // Adicionar client_secret se fornecido (para confidential clients)
    if (!string.IsNullOrEmpty(clientSecret))
    {
        parameters["client_secret"] = clientSecret;
    }

    using var client = new HttpClient();
    var content = new FormUrlEncodedContent(parameters);

    Console.WriteLine("🔄 Exchanging authorization code for access token...");
    
    var response = await client.PostAsync(tokenUrl, content);
    var responseContent = await response.Content.ReadAsStringAsync();

    if (!response.IsSuccessStatusCode)
    {
        Console.WriteLine($"❌ Token exchange failed: {response.StatusCode}");
        Console.WriteLine($"   Response: {responseContent}");
        return null;
    }

    var tokenResponse = JsonSerializer.Deserialize<JsonElement>(responseContent);
    
    if (tokenResponse.TryGetProperty("access_token", out var accessTokenElement))
    {
        Console.WriteLine("✅ Access token obtained successfully");
        return accessTokenElement.GetString();
    }

    Console.WriteLine("❌ No access token in response");
    return null;
}

/// <summary>
/// Constrói URL de autorização do Entra ID
/// </summary>
static string BuildEntraIdAuthorizationUrl(string tenantId, string clientId, string redirectUri, string[] scopes)
{
    var baseUrl = $"https://login.microsoftonline.com/{tenantId}/oauth2/v2.0/authorize";
    var scopeString = string.Join(" ", scopes);
    
    var parameters = new Dictionary<string, string>
    {
        ["client_id"] = clientId,
        ["response_type"] = "code",
        ["redirect_uri"] = redirectUri,
        ["response_mode"] = "query",
        ["scope"] = scopeString,
        ["state"] = Guid.NewGuid().ToString("N")[..16],
        ["prompt"] = "select_account"
    };

    var queryString = string.Join("&", parameters.Select(p => $"{HttpUtility.UrlEncode(p.Key)}={HttpUtility.UrlEncode(p.Value)}"));
    return $"{baseUrl}?{queryString}";
}

/// <summary>
/// Abre URL no browser padrão
/// </summary>
static void OpenBrowser(Uri url)
{
    try
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = url.ToString(),
            UseShellExecute = true
        });
        Console.WriteLine("🌐 Browser opened successfully.");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"❌ Error opening browser: {ex.Message}");
        Console.WriteLine($"   Please manually open: {url}");
    }
}