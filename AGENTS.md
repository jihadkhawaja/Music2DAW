# Music2DAW Agent Guide

Music2DAW supports two equivalent agent execution modes. Choose one mode for a task and keep the FLP workflow reproducible in either mode.

## Setup

Run once after cloning or after changing the .NET projects:

```powershell
.\scripts\setup-agent-tools.ps1
```

This restores and builds the .NET 10 solution, runs tests, and produces the MCP server DLL used by `.vscode/mcp.json`.

## Mode 1: Skills and CLI

Use `.github/skills/create-flp-project/SKILL.md` for a new composition and `.github/skills/edit-flp-project/SKILL.md` for a revision. Execute operations through:

```powershell
dotnet run --project src\Music2Daw.Cli -- inspect <project.flp>
dotnet run --project src\Music2Daw.Cli -- edit <source.flp> <output.flp> <request.json>
dotnet run --project src\Music2Daw.Cli -- export <project.flp> [output-directory]
dotnet run --project src\Music2Daw.Cli -- launch <project.flp>
```

## Mode 2: MCP

Start the `music2daw` server from VS Code's `MCP: List Servers` command, then use:

- `fl_studio_capabilities`
- `inspect_flp`
- `edit_flp`
- `export_music_bundle`
- `launch_fl_studio_project`

The MCP `edit_flp` request has the same shape as the CLI's `edit-request.json`. Write that JSON file before calling the tool so the result remains reviewable and repeatable.

## Required Behavior

- Inspect before editing.
- Never modify a source FLP in place; always use a distinct output path.
- For a new composition, replace all inherited note-bearing pattern/channel pairs and the entire playlist.
- Preserve unknown FL events and opaque plugin states unless explicitly copying an existing state.
- Inspect and export the output, run tests after code changes, and use FL Studio for final audible validation.
- Follow `docs/AI_FIRST_FLP_WORKFLOW.md` for the complete create/edit loop.