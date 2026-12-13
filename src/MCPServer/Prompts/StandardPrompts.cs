// Sugerido: MCPServer/Prompts/StandardPrompts.cs
using System.Text.Json;

namespace MCPServer.Prompts;

// Ajuste os nomes de interfaces e tipos conforme sua lib MCP .NET
public interface IMcpPromptProvider
{
    IEnumerable<McpPromptDescriptor> ListPrompts();
    McpRenderedPrompt Render(string name, JsonElement? arguments = null);
}

public sealed record McpPromptDescriptor(
    string Name,
    string Description,
    JsonElement InputSchema,
    string? Version = null
);

public sealed class McpRenderedPrompt
{
    public required IReadOnlyList<McpMessage> Messages { get; init; }
}

public sealed record McpMessage(string Role, IReadOnlyList<McpContentPart> Content);

public sealed record McpContentPart(string Type, string Text);

public sealed class StandardPrompts : IMcpPromptProvider
{
    public IEnumerable<McpPromptDescriptor> ListPrompts()
    {
        // Schema de entrada do prompt (JSON Schema). Ajuste conforme necessário.
        var schemaJson = """
        {
          "type": "object",
          "properties": {
            "tom": { "type": "string", "enum": ["neutro", "executivo", "didatico"], "default": "neutro" },
            "tamanho": { "type": "string", "enum": ["curto", "medio", "longo"], "default": "curto" }
          },
          "required": [],
          "additionalProperties": false
        }
        """;

        var schema = JsonDocument.Parse(schemaJson).RootElement;

        yield return new McpPromptDescriptor(
            Name: "resumo_de_documento",
            Description: "Gera um resumo objetivo do documento fornecido pelo usuário.",
            InputSchema: schema,
            Version: "v1"
        );
    }

    public McpRenderedPrompt Render(string name, JsonElement? arguments = null)
    {
        if (!string.Equals(name, "resumo_de_documento", StringComparison.OrdinalIgnoreCase))
            throw new KeyNotFoundException($"Prompt não encontrado: {name}");

        var tom = arguments is { } a && a.TryGetProperty("tom", out var tomEl) && tomEl.ValueKind == JsonValueKind.String
            ? tomEl.GetString()!
            : "neutro";

        var tamanho = arguments is { } b && b.TryGetProperty("tamanho", out var tamEl) && tamEl.ValueKind == JsonValueKind.String
            ? tamEl.GetString()!
            : "curto";

        // Gera mensagens para o contexto do LLM
        var systemText =
            $"Você gera resumos com tom {tom} e comprimento {tamanho}. " +
            "Seja claro, objetivo e mantenha pontos-chave.";

        var userText = "Cole abaixo o conteúdo a ser resumido.";

        return new McpRenderedPrompt
        {
            Messages =
            [
                new McpMessage("system", [new McpContentPart("text", systemText)]),
                new McpMessage("user", [new McpContentPart("text", userText)])
            ]
        };
    }
}