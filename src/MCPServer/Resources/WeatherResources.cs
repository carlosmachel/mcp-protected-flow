// Sugerido: MCPServer/Resources/WeatherResources.cs

namespace MCPServer.Resources;

// Ajuste os nomes de interfaces e tipos conforme sua lib MCP .NET
public interface IMcpResourceProvider
{
    IAsyncEnumerable<McpResourceDescriptor> ListResourcesAsync(CancellationToken ct = default);
    Task<McpResourceReadResult> ReadResourceAsync(string uri, CancellationToken ct = default);
}

// Descritor de resource (exibido em resources/list)
public sealed record McpResourceDescriptor(
    string Name,
    string Description,
    string Uri,
    string MimeType
);

// Resultado de leitura (conteúdo retornado em resources/read)
public sealed class McpResourceReadResult
{
    public required string MimeType { get; init; }
    public required IReadOnlyList<McpContentPart> Content { get; init; }

    public static McpResourceReadResult FromText(string text, string mimeType = "text/plain")
        => new()
        {
            MimeType = mimeType,
            Content = new[] { new McpContentPart("text", text) }
        };
}

// Parte de conteúdo (padrão MCP: type + payload)
public sealed record McpContentPart(string Type, string Text);

public sealed class WeatherResources : IMcpResourceProvider
{
    private readonly IHttpClientFactory _httpClientFactory;

    public WeatherResources(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    // Lista os recursos disponíveis
    public async IAsyncEnumerable<McpResourceDescriptor> ListResourcesAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        // Recurso estático: alertas ativos
        yield return new McpResourceDescriptor(
            Name: "alertas_ativos_weather",
            Description: "Alertas de clima ativos do weather.gov (JSON).",
            Uri: "weather://alerts/active",
            MimeType: "application/json"
        );

        // Exemplo de recurso “parametrizado” por URI (documente o formato)
        yield return new McpResourceDescriptor(
            Name: "previsao_gridpoint",
            Description: "Previsão por gridpoint (ex: weather://gridpoint/SEW/124,67).",
            Uri: "weather://gridpoint/<OFFICE>/<X>,<Y>",
            MimeType: "application/json"
        );

        await Task.CompletedTask;
    }

    // Lê um recurso específico
    public async Task<McpResourceReadResult> ReadResourceAsync(string uri, CancellationToken ct = default)
    {
        var client = _httpClientFactory.CreateClient("WeatherApi");

        if (uri == "weather://alerts/active")
        {
            using var resp = await client.GetAsync("/alerts/active", ct);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct);
            return McpResourceReadResult.FromText(json, "application/json");
        }

        // Suporte ao padrão de gridpoint “weather://gridpoint/<OFFICE>/<X>,<Y>”
        if (uri.StartsWith("weather://gridpoint/", StringComparison.OrdinalIgnoreCase))
        {
            // Parse simples do URI
            // Ex.: weather://gridpoint/SEW/124,67 -> office=SEW gridX=124 gridY=67
            var path = uri["weather://gridpoint/".Length..];
            var firstSlash = path.IndexOf('/');
            if (firstSlash <= 0) throw new ArgumentException("URI inválido para gridpoint.");
            var office = path[..firstSlash];
            var grid = path[(firstSlash + 1)..];
            var parts = grid.Split(',', 2);
            if (parts.Length != 2) throw new ArgumentException("URI inválido: esperava X,Y.");

            var gridX = parts[0];
            var gridY = parts[1];

            var endpoint = $"/gridpoints/{office}/{gridX},{gridY}/forecast";
            using var resp = await client.GetAsync(endpoint, ct);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct);
            return McpResourceReadResult.FromText(json, "application/json");
        }

        throw new KeyNotFoundException($"Resource não suportado: {uri}");
    }
}