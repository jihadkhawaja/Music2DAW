using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using Monad.FLParser;

namespace Music2Daw.Core;

public static class MidiExporter
{
    private static readonly int[] MelodicChannels = [0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 11, 12, 13, 14, 15];

    public static int Export(Project project, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(project);
        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tracks = new List<TrackChunk> { CreateConductorTrack(project) };
        var arrangedNotes = GetArrangedNotes(project).ToArray();

        foreach (var channelGroup in arrangedNotes.GroupBy(item => item.Channel).OrderBy(group => group.Key.Id))
            tracks.Add(CreateChannelTrack(channelGroup.Key, channelGroup));

        var midiFile = new MidiFile(tracks)
        {
            TimeDivision = new TicksPerQuarterNoteTimeDivision((short)Math.Clamp(project.Ppq, 1, short.MaxValue))
        };
        midiFile.Write(outputPath, overwriteFile: true);
        return arrangedNotes.Length;
    }

    public static int GetMidiChannel(Channel channel) =>
        IsPercussion(channel) ? 9 : MelodicChannels[Math.Abs(channel.Id) % MelodicChannels.Length];

    public static int GetGeneralMidiProgram(Channel channel)
    {
        var text = GetSearchText(channel);
        if (ContainsAny(text, "bass")) return 33;
        if (ContainsAny(text, "piano", "keys")) return 0;
        if (ContainsAny(text, "guitar")) return 27;
        if (ContainsAny(text, "string", "violin", "cello")) return 48;
        if (ContainsAny(text, "brass", "trumpet", "horn")) return 61;
        if (ContainsAny(text, "flute")) return 73;
        if (ContainsAny(text, "lead")) return 80;
        if (ContainsAny(text, "pad")) return 88;
        return 0;
    }

    private static TrackChunk CreateConductorTrack(Project project)
    {
        var tempo = Math.Max(project.Tempo, 1);
        return new TrackChunk(
            new SequenceTrackNameEvent("Music2DAW Conductor"),
            new SetTempoEvent((int)Math.Round(60_000_000d / tempo)),
            new TimeSignatureEvent(4, 4));
    }

    private static TrackChunk CreateChannelTrack(Channel channel, IEnumerable<ArrangedNote> notes)
    {
        var midiChannel = (FourBitNumber)GetMidiChannel(channel);
        var events = new List<TimedMidiEvent>
        {
            new(0, 0, new SequenceTrackNameEvent(string.IsNullOrWhiteSpace(channel.Name) ? $"Channel {channel.Id + 1}" : channel.Name)),
            new(0, 1, new ProgramChangeEvent((SevenBitNumber)GetGeneralMidiProgram(channel)) { Channel = midiChannel })
        };

        foreach (var item in notes)
        {
            var noteNumber = (SevenBitNumber)Math.Clamp((int)item.Note.Key, 0, 127);
            var velocity = (SevenBitNumber)Math.Clamp((int)item.Note.Velocity, 1, 127);
            events.Add(new TimedMidiEvent(item.Time, 2, new NoteOnEvent(noteNumber, velocity) { Channel = midiChannel }));
            events.Add(new TimedMidiEvent(item.Time + item.Length, 0, new NoteOffEvent(noteNumber, (SevenBitNumber)0) { Channel = midiChannel }));
        }

        var ordered = events.OrderBy(item => item.Time).ThenBy(item => item.Order).ToArray();
        long previousTime = 0;
        foreach (var item in ordered)
        {
            item.Event.DeltaTime = item.Time - previousTime;
            previousTime = item.Time;
        }

        return new TrackChunk(ordered.Select(item => item.Event));
    }

    private static IEnumerable<ArrangedNote> GetArrangedNotes(Project project)
    {
        var playlistItems = project.Tracks
            .SelectMany(track => track.Items)
            .OfType<PatternPlaylistItem>()
            .Where(item => !item.Muted)
            .OrderBy(item => item.Position)
            .ToArray();

        if (playlistItems.Length == 0)
            return GetPatternNotesSequentially(project);

        return playlistItems.SelectMany(item => ExpandPlaylistItem(item));
    }

    private static IEnumerable<ArrangedNote> ExpandPlaylistItem(PatternPlaylistItem item)
    {
        var clipStart = Math.Max(item.StartOffset, 0);
        foreach (var (channel, notes) in item.Pattern.Notes)
        {
            foreach (var note in notes)
            {
                var relativeTime = note.Position - clipStart;
                if (relativeTime < 0 || relativeTime >= item.Length)
                    continue;

                var length = Math.Min(Math.Max(note.Length, 1), item.Length - relativeTime);
                yield return new ArrangedNote(channel, note, item.Position + relativeTime, length);
            }
        }
    }

    private static IEnumerable<ArrangedNote> GetPatternNotesSequentially(Project project)
    {
        long patternStart = 0;
        foreach (var pattern in project.Patterns)
        {
            var patternLength = pattern.Notes.Values.SelectMany(notes => notes)
                .Select(note => note.Position + Math.Max(note.Length, 1))
                .DefaultIfEmpty(project.Ppq * 4)
                .Max();

            foreach (var (channel, notes) in pattern.Notes)
            foreach (var note in notes)
                yield return new ArrangedNote(channel, note, patternStart + note.Position, Math.Max(note.Length, 1));

            patternStart += patternLength;
        }
    }

    private static bool IsPercussion(Channel channel) =>
        ContainsAny(GetSearchText(channel), "drum", "kick", "snare", "clap", "hat", "cymbal", "perc", "tom");

    private static string GetSearchText(Channel channel)
    {
        var generator = channel.Data as GeneratorData;
        return $"{channel.Name} {generator?.GeneratorName} {generator?.Plugin?.Name} {generator?.SampleFileName}".ToLowerInvariant();
    }

    private static bool ContainsAny(string value, params string[] terms) => terms.Any(value.Contains);

    private sealed record ArrangedNote(Channel Channel, Monad.FLParser.Note Note, long Time, long Length);
    private sealed record TimedMidiEvent(long Time, int Order, MidiEvent Event);
}