[CmdletBinding()]
param(
	[switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$solutionPath = Join-Path $repositoryRoot "Music2Daw.slnx"
$mcpServerPath = Join-Path $repositoryRoot "src\Music2Daw.Mcp\bin\Debug\net10.0\Music2Daw.Mcp.dll"

$dotnetVersion = [Version](dotnet --version)
if ($dotnetVersion.Major -lt 10) {
	throw "Music2DAW requires .NET SDK 10 or newer. Found $dotnetVersion."
}

dotnet restore $solutionPath
if ($LASTEXITCODE -ne 0) {
	throw "dotnet restore failed."
}

dotnet build $solutionPath --no-restore
if ($LASTEXITCODE -ne 0) {
	throw "dotnet build failed."
}

if (-not $SkipTests) {
	dotnet test (Join-Path $repositoryRoot "tests\Music2Daw.Tests\Music2Daw.Tests.csproj") --no-build
	if ($LASTEXITCODE -ne 0) {
		throw "dotnet test failed."
	}
}

if (-not (Test-Path $mcpServerPath -PathType Leaf)) {
	throw "The MCP server was not produced at $mcpServerPath."
}

Write-Host "Music2DAW agent tools are ready."
Write-Host "CLI: dotnet run --project src\Music2Daw.Cli -- <command>"
Write-Host "MCP: start 'music2daw' from VS Code's MCP: List Servers command."