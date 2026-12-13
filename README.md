# MCP server and client protected with Microsoft Entra ID

> Part of my [Microsoft Agent Framework content](https://github.com/carlosmachel/maf-azurebrasil-hub) for AzureBrasil.Cloud (videos in PT-BR, code in C# / .NET 10).

An MCP server in ASP.NET Core that only answers requests carrying a valid **Entra ID** access token, and a console client that gets the token (OAuth authorization code flow) and calls the server's tools.

## Projects

| Project | What it does |
|---|---|
| [`src/MCPServer`](src/MCPServer) | `AddMcpServer()` with weather tools (`get_alerts`, `get_forecast`), resources and prompts. JWT bearer validation against Entra ID (issuer, audience `api://<server-app-id>`, lifetime) and `app.MapMcp().RequireAuthorization()`. |
| [`src/MCPClient`](src/MCPClient) | Opens the browser for sign-in, receives the code on `http://localhost:1179/callback`, exchanges it for a token, then connects over HTTP with the `Authorization: Bearer` header, lists the tools and calls `get_alerts`. |

## Setup

1. Register two apps in Entra ID: one for the **server** (expose an API, `api://<server-app-id>`) and one for the **client** (redirect URI `http://localhost:1179/callback`, permission to the server's API).
2. Put the real values in an `appsettings.Local.json` next to each `appsettings.json` (same shape, git-ignored). The committed `appsettings.json` files only have placeholders.
3. Run the server, then the client:
   ```bash
   dotnet run --project src/MCPServer   # http://localhost:7071
   dotnet run --project src/MCPClient
   ```
