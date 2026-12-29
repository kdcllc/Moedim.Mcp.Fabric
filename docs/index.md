---
title: Home
nav_order: 1
---

# Moedim.Mcp.Fabric

Model Context Protocol (MCP) server that exposes Microsoft Fabric semantic models, tables, and DAX queries to AI assistants.

It offers eleven read-only MCP tools over two transports: stdio (default) and HTTP at `/mcp`, with optional Microsoft Entra ID authentication and the On-Behalf-Of flow.

## Install

```bash
dotnet add package Moedim.Mcp.Fabric
```

Set `Fabric:WorkspaceId` (environment variable `Fabric__WorkspaceId`), sign in with `az login`, then start the server as described in the [Quickstart](quickstart.html).

## Documentation

- [Overview](overview.html): features, transports and the available tools
- [Quickstart](quickstart.html): run the server and configure an MCP client
- [App Registration](app-registration.html): set up Microsoft Entra ID for authenticated HTTP mode
- [Configuration](configuration.html): all settings and defaults
- [Security](security.html): security behaviour and known limitations
- [Releases](releases.html): branching and versioning
- [Changelog](changelog.html)

## Links

- [Source on GitHub](https://github.com/kdcllc/Moedim.Mcp.Fabric)
- [NuGet package](https://www.nuget.org/packages/Moedim.Mcp.Fabric)
