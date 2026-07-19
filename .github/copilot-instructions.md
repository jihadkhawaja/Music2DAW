# Music2DAW repository instructions

- Target .NET 10 and C# with nullable reference types enabled for first-party projects.
- Keep FLP reading isolated behind `Music2Daw.Core`; never modify a source FLP in place.
- Preserve raw plugin-state bytes when a newer nested plugin format is not understood.
- MCP server implementation follows the official C# SDK documentation: https://github.com/modelcontextprotocol/csharp-sdk
- MCP protocol documentation: https://modelcontextprotocol.io/docs
- Send stdio MCP logs to stderr; stdout is reserved for JSON-RPC messages.
- Validate parser changes against FL 25 playlist records and run `dotnet test`.
- Treat FLP work as reproducible builds: inspect first, write a song brief and JSON edit request, create a new output copy, then inspect/export/listen. See `docs/AI_FIRST_FLP_WORKFLOW.md`.
- For a new composition, use a valid FLP only as a structural/plugin-state template and replace every inherited note-bearing pattern/channel pair plus the entire playlist.
- Use the `create-flp-project` and `edit-flp-project` skills for song creation and revision workflows.
- Choose one execution mode per task: use the CLI commands when MCP tools are unavailable, or use the equivalent `music2daw` MCP tools when connected. Persist `edit-request.json` in both modes.