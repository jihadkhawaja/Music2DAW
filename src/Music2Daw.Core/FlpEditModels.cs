namespace Music2Daw.Core;

public sealed record FlpEditRequest(
    double? Tempo = null,
    IReadOnlyList<ChannelEdit>? Channels = null,
    IReadOnlyList<PatternNotesEdit>? PatternNotes = null,
    IReadOnlyList<PlaylistItemEdit>? Playlist = null,
    IReadOnlyList<PlaylistItemEdit>? PlaylistAdditions = null,
    IReadOnlyList<PluginStateCopyEdit>? PluginStateCopies = null,
    IReadOnlyList<MixerInsertEdit>? Mixer = null);

public sealed record ChannelEdit(
    int ChannelId,
    string? Name = null,
    int? Volume = null,
    int? Pan = null,
    int? MixerInsert = null);

public sealed record PatternNotesEdit(
    int PatternId,
    int ChannelId,
    IReadOnlyList<FlpNote> Notes,
    bool Append = false);

public sealed record FlpNote(
    int Position,
    int Length,
    int Key,
    int Velocity = 100,
    int Pan = 64,
    int FinePitch = 120,
    int Release = 64);

public sealed record PlaylistItemEdit(
    int Track,
    string Type,
    int ItemId,
    int Position,
    int Length,
    int StartOffset = 0,
    int EndOffset = 0,
    bool Muted = false);

public sealed record MixerInsertEdit(
    int InsertId,
    int? Volume = null,
    int? Pan = null,
    int? StereoSeparation = null);

public sealed record PluginStateCopyEdit(
    int TargetChannelId,
    int SourceChannelId);

public sealed record FlpEditResult(
    string SourcePath,
    string OutputPath,
    int AppliedChanges,
    ProjectManifest Project);