using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using Music2Daw.Core;

namespace Music2Daw.Mcp;

[McpServerToolType]
public static class FlStudioTools
{
    private static readonly FlStudioProjectService Service = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    [McpServerTool(Name = "fl_studio_capabilities", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("Explains what this FL Studio MCP can safely do and the limits of FLP decoding.")]
    public static string GetCapabilities() =>
        "Reads and losslessly rewrites FL Studio .flp projects, reports channels/instruments/mixer metadata, edits tempo/channel controls/pattern notes/playlist clips/mixer controls into a new project copy, exports arranged Standard MIDI plus a JSON manifest and raw plugin-state blobs, and launches a project in FL Studio. " +
        "It never modifies a source FLP in place. Exact third-party preset internals and live plugin creation remain opaque; untouched events and raw plugin states are preserved byte-for-byte.";

    [McpServerTool(Name = "inspect_flp", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("Decodes an FL Studio project and returns tempo, PPQ, channels, instruments, samples, mixer inserts, effects, patterns, playlist count, and plugin-state hashes as JSON.")]
    public static string InspectFlp(
        [Description("Absolute path to an existing .flp project file.")] string flpPath) =>
        Service.ToJson(Service.Inspect(flpPath));

    [McpServerTool(Name = "edit_flp", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false),
    Description("Writes a new FLP copy with atomic tempo, channel volume/pan/routing, pattern-note replacement or append, playlist replacement or clip additions, complete existing plugin-state bundle copies, and mixer volume/pan/stereo-separation edits. The source FLP is never modified.")]
    public static string EditFlp(
        [Description("Absolute path to the existing source .flp file.")] string flpPath,
        [Description("Absolute path for the edited .flp copy. Must differ from the source path.")] string outputPath,
        [Description("Requested edits. Pattern and channel IDs are zero-based; note positions and lengths use project ticks; playlist replacement is whole-arrangement when supplied.")] FlpEditRequest edits) =>
        JsonSerializer.Serialize(Service.Edit(flpPath, outputPath, edits), JsonOptions);

    [McpServerTool(Name = "export_music_bundle", Idempotent = true),
     Description("Exports an arranged Type 1 MIDI file, JSON instrument/mixer manifest, and raw FL plugin-state blobs without changing the source FLP.")]
    public static string ExportMusicBundle(
        [Description("Absolute path to an existing .flp project file.")] string flpPath,
        [Description("Optional output directory. Defaults beside the FLP in a '-music2daw' folder.")] string? outputDirectory = null) =>
        JsonSerializer.Serialize(Service.ExportBundle(flpPath, outputDirectory), JsonOptions);

    [McpServerTool(Name = "launch_fl_studio_project"),
     Description("Launches FL Studio with the specified project. This does not automate edits or save the project.")]
    public static string LaunchFlStudioProject(
        [Description("Absolute path to an existing .flp project file.")] string flpPath,
        [Description("Optional absolute path to FL64.exe when auto-detection does not find FL Studio.")] string? executablePath = null)
    {
        var processId = Service.LaunchInFlStudio(flpPath, executablePath);
        return JsonSerializer.Serialize(new { processId, flpPath = Path.GetFullPath(flpPath) }, JsonOptions);
    }
}