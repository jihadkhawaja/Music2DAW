using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Monad.FLParser;

namespace Music2Daw.Core;

public sealed class FlStudioProjectService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public Project Load(string flpPath)
    {
        var fullPath = ValidateFlpPath(flpPath);
        return Project.Load(fullPath, verbose: false);
    }

    public ProjectManifest Inspect(string flpPath)
    {
        var fullPath = ValidateFlpPath(flpPath);
        var project = Project.Load(fullPath, verbose: false);

        var channels = project.Channels.Select(channel =>
        {
            var generator = channel.Data as GeneratorData;
            var initialization = generator?.PluginInitialization ?? [];
            var settings = generator?.PluginSettings ?? [];
            var stateAnalysis = PluginStateAnalyzer.Analyze(settings);
            return new ChannelManifest(
                channel.Id,
                DisplayName(channel.Name, $"Channel {channel.Id + 1}"),
                generator?.GeneratorName ?? "Automation",
                generator?.Plugin?.Name ?? string.Empty,
                generator?.Plugin?.FileName ?? string.Empty,
                generator?.SampleFileName ?? string.Empty,
                generator?.Insert ?? -1,
                generator?.Volume ?? 0,
                generator?.Panning ?? 0,
                MidiExporter.GetMidiChannel(channel),
                MidiExporter.GetGeneralMidiProgram(channel),
                initialization.Length,
                GetSha256(initialization),
                settings.Length,
                GetSha256(settings),
                stateAnalysis.TextHints,
                stateAnalysis.IsLikelySequenced,
                stateAnalysis.SequenceRiskReason);
        }).ToArray();

        var patterns = project.Patterns
            .Select(pattern => new PatternManifest(
                pattern.Id,
                DisplayName(pattern.Name, $"Pattern {pattern.Id + 1}"),
                pattern.Notes.Values.Sum(notes => notes.Count)))
            .ToArray();

        var inserts = project.Inserts
            .Where(insert => IsUsedInsert(insert))
            .Select(insert => new InsertManifest(
                insert.Id,
                insert.Name,
                insert.Volume,
                insert.Pan,
                insert.Slots
                    .Select((slot, index) => (slot, index))
                    .Where(item => item.slot.PluginSettings is { Length: > 0 } ||
                                   !string.IsNullOrWhiteSpace(item.slot.Plugin?.Name))
                    .Select(item => new InsertSlotManifest(
                        item.index,
                        item.slot.State,
                        item.slot.Volume,
                        item.slot.Plugin?.Name ?? string.Empty,
                        item.slot.Plugin?.FileName ?? string.Empty,
                        item.slot.PluginSettings?.Length ?? 0,
                        GetSha256(item.slot.PluginSettings ?? [])))
                    .ToArray()))
            .ToArray();

        return new ProjectManifest(
            fullPath,
            project.VersionString,
            project.Tempo,
            project.Ppq,
            project.ProjectTitle,
            project.Author,
            project.Tracks.Sum(track => track.Items.Count),
            channels,
            patterns,
            inserts);
    }

    public FlpEditResult Edit(string flpPath, string outputPath, FlpEditRequest request)
    {
        var sourcePath = ValidateFlpPath(flpPath);
        if (string.IsNullOrWhiteSpace(outputPath))
            throw new ArgumentException("An output FLP path is required.", nameof(outputPath));

        var fullOutputPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(outputPath));
        if (!string.Equals(Path.GetExtension(fullOutputPath), ".flp", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The output file must have an .flp extension.", nameof(outputPath));
        if (string.Equals(sourcePath, fullOutputPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The output path must differ from the source FLP so the source is never modified in place.");

        var changes = FlpProjectEditor.Edit(sourcePath, fullOutputPath, request);
        return new FlpEditResult(sourcePath, fullOutputPath, changes, Inspect(fullOutputPath));
    }

    public ExportBundleResult ExportBundle(string flpPath, string? outputDirectory = null)
    {
        var fullPath = ValidateFlpPath(flpPath);
        var project = Project.Load(fullPath, verbose: false);
        var baseName = Path.GetFileNameWithoutExtension(fullPath);
        var directory = Path.GetFullPath(outputDirectory ?? Path.Combine(Path.GetDirectoryName(fullPath)!, $"{baseName}-music2daw"));
        Directory.CreateDirectory(directory);

        var midiPath = Path.Combine(directory, $"{baseName}.mid");
        var exportedNotes = MidiExporter.Export(project, midiPath);

        var manifestPath = Path.Combine(directory, $"{baseName}.manifest.json");
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(Inspect(fullPath), JsonOptions));

        var statesDirectory = Path.Combine(directory, "plugin-states");
        var extractedStates = ExtractPluginStates(project, statesDirectory);
        return new ExportBundleResult(midiPath, manifestPath, statesDirectory, exportedNotes, extractedStates);
    }

    public string ToJson(ProjectManifest manifest) => JsonSerializer.Serialize(manifest, JsonOptions);

    public int ExtractPluginStates(Project project, string outputDirectory)
    {
        var directory = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(directory);
        var count = 0;

        foreach (var channel in project.Channels)
        {
            if (channel.Data is not GeneratorData { PluginSettings.Length: > 0 } generator)
                continue;

            var name = SanitizeFileName(DisplayName(channel.Name, $"channel-{channel.Id + 1}"));
            File.WriteAllBytes(Path.Combine(directory, $"channel-{channel.Id:D3}-{name}.bin"), generator.PluginSettings);
            count++;
        }

        foreach (var insert in project.Inserts)
        {
            for (var slotIndex = 0; slotIndex < insert.Slots.Length; slotIndex++)
            {
                var settings = insert.Slots[slotIndex].PluginSettings;
                if (settings is not { Length: > 0 })
                    continue;

                var name = SanitizeFileName(DisplayName(insert.Name, $"insert-{insert.Id}"));
                File.WriteAllBytes(Path.Combine(directory, $"insert-{insert.Id:D3}-slot-{slotIndex:D2}-{name}.bin"), settings);
                count++;
            }
        }

        return count;
    }

    public int LaunchInFlStudio(string flpPath, string? executablePath = null)
    {
        var fullPath = ValidateFlpPath(flpPath);
        var executable = ResolveFlStudioExecutable(executablePath);
        var process = Process.Start(new ProcessStartInfo(executable, $"\"{fullPath}\"")
        {
            UseShellExecute = true
        }) ?? throw new InvalidOperationException("FL Studio did not start.");
        return process.Id;
    }

    private static string ValidateFlpPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("An FLP path is required.", nameof(path));

        var fullPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("FL Studio project not found.", fullPath);
        if (!string.Equals(Path.GetExtension(fullPath), ".flp", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The input file must have an .flp extension.", nameof(path));
        return fullPath;
    }

    private static string ResolveFlStudioExecutable(string? executablePath)
    {
        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            var explicitPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(executablePath));
            if (File.Exists(explicitPath))
                return explicitPath;
            throw new FileNotFoundException("FL Studio executable not found.", explicitPath);
        }

        var candidates = new[]
        {
            @"%ProgramFiles%\Image-Line\FL Studio 2025\FL64.exe",
            @"%ProgramFiles%\Image-Line\FL Studio 2024\FL64.exe",
            @"%ProgramFiles(x86)%\Image-Line\FL Studio 2025\FL64.exe"
        };

        return candidates
            .Select(Environment.ExpandEnvironmentVariables)
            .FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("FL Studio was not found. Pass executablePath explicitly.");
    }

    private static bool IsUsedInsert(Insert insert) =>
        insert.Id == 0 ||
        !string.Equals(insert.Name, $"Insert {insert.Id}", StringComparison.Ordinal) ||
        insert.Slots.Any(slot => slot.PluginSettings is { Length: > 0 });

    private static string DisplayName(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.TrimEnd('\0');

    private static string GetSha256(byte[] data) =>
        data.Length == 0 ? string.Empty : Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        return new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray());
    }
}