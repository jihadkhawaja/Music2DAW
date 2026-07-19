namespace Music2Daw.Core;

public sealed record ProjectManifest(
    string SourcePath,
    string FlStudioVersion,
    double Tempo,
    int Ppq,
    string Title,
    string Author,
    int PlaylistItemCount,
    IReadOnlyList<ChannelManifest> Channels,
    IReadOnlyList<PatternManifest> Patterns,
    IReadOnlyList<InsertManifest> Inserts);

public sealed record ChannelManifest(
    int Id,
    string Name,
    string Generator,
    string Plugin,
    string PluginFile,
    string SampleFile,
    int MixerInsert,
    double Volume,
    double Panning,
    int MidiChannel,
    int GeneralMidiProgram,
    int PluginInitializationBytes,
    string PluginInitializationSha256,
    int PluginSettingsBytes,
    string PluginSettingsSha256,
    IReadOnlyList<string> PluginStateTextHints,
    bool IsLikelySequenced,
    string SequenceRiskReason);

public sealed record PatternManifest(int Id, string Name, int NoteCount);

public sealed record InsertManifest(
    int Id,
    string Name,
    int Volume,
    int Pan,
    IReadOnlyList<InsertSlotManifest> Slots);

public sealed record InsertSlotManifest(
    int Slot,
    int State,
    int Volume,
    string Plugin,
    string PluginFile,
    int PluginSettingsBytes,
    string PluginSettingsSha256);

public sealed record ExportBundleResult(
    string MidiPath,
    string ManifestPath,
    string PluginStatesDirectory,
    int ExportedNotes,
    int ExtractedPluginStates);