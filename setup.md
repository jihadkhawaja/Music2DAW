# Music2DAW CLI and VS Code Skills Setup

Each published GitHub release includes a Windows x64 bundle containing a
self-contained `music2daw.exe` and the agent resources needed to use it from
VS Code. The CLI does not require a separately installed .NET runtime or SDK.

## Install the CLI

1. Download `Music2DAW-<version>-win-x64.zip` from the desired GitHub release.
2. Extract it to a stable location, such as `C:\Tools\Music2DAW`.
3. In PowerShell, unblock the downloaded executable and add its directory to
   your user `PATH`:

   ```powershell
   $installDirectory = "C:\Tools\Music2DAW"
   Unblock-File "$installDirectory\music2daw.exe"

   $userPath = [Environment]::GetEnvironmentVariable("Path", "User")
   if (($userPath -split ";") -notcontains $installDirectory) {
       [Environment]::SetEnvironmentVariable(
           "Path",
           (($userPath.TrimEnd(";"), $installDirectory) -join ";"),
           "User")
   }
   $env:Path = "$env:Path;$installDirectory"
   ```

4. Verify the CLI from the same terminal:

   ```powershell
   music2daw inspect "C:\path\to\project.flp"
   ```

Restart VS Code after changing `PATH` so agent terminals inherit it.

## Add the Skills to a Workspace

Copy the bundled skills into the repository where the agent will work:

```powershell
$installDirectory = "C:\Tools\Music2DAW"
$workspace = "C:\path\to\your\workspace"

New-Item "$workspace\.github\skills" -ItemType Directory -Force | Out-Null
Copy-Item "$installDirectory\.github\skills\*" `
    "$workspace\.github\skills" -Recurse -Force
```

The bundle also contains reusable prompts under `.github\prompts`, project
templates under `templates\flp-project`, and the full AI-first workflow under
`docs`. Copy those directories into the workspace when the agent needs the
composition prompts or project scaffolding.

Open or reload the workspace in VS Code. Copilot can then discover the
`create-flp-project` and `edit-flp-project` skills and invoke the installed
`music2daw` command from its terminal.

## Safe Usage

Always inspect an FLP before editing it, keep `edit-request.json` with the
project, and write edits to a distinct output path. Music2DAW never requires
the source project to be overwritten. Open the result in FL Studio for final
audible validation.