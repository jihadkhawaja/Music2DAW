using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Interaction;
using Monad.FLParser;
using Music2Daw.Core;

namespace Music2Daw.Tests;

public sealed class MidiExporterTests
{
    [Fact]
    public void Export_ArrangesAndClipsPlaylistNotes()
    {
        var channel = new Channel
        {
            Id = 0,
            Name = "Piano",
            Data = new GeneratorData { GeneratorName = "FL Keys" }
        };
        var pattern = new Pattern { Id = 0, Name = "Verse" };
        pattern.Notes[channel] =
        [
            new Monad.FLParser.Note { Position = 24, Length = 120, Key = 60, Velocity = 100 }
        ];

        var project = new Project { Ppq = 96, Tempo = 120 };
        project.Channels.Add(channel);
        project.Patterns.Add(pattern);
        project.Tracks[0].Items.Add(new PatternPlaylistItem
        {
            Position = 100,
            Length = 96,
            StartOffset = 4,
            Pattern = pattern
        });

        var path = Path.Combine(Path.GetTempPath(), $"music2daw-{Guid.NewGuid():N}.mid");
        try
        {
            var exportedNotes = MidiExporter.Export(project, path);
            var midi = MidiFile.Read(path);
            var noteEvents = midi.GetTimedEvents()
                .Where(item => item.Event is NoteOnEvent or NoteOffEvent)
                .OrderBy(item => item.Time)
                .ToArray();

            Assert.Equal(1, exportedNotes);
            Assert.Equal((short)96, Assert.IsType<TicksPerQuarterNoteTimeDivision>(midi.TimeDivision).TicksPerQuarterNote);
            Assert.Collection(
                noteEvents,
                item =>
                {
                    Assert.Equal(120, item.Time);
                    Assert.IsType<NoteOnEvent>(item.Event);
                },
                item =>
                {
                    Assert.Equal(196, item.Time);
                    Assert.IsType<NoteOffEvent>(item.Event);
                });
        }
        finally
        {
            File.Delete(path);
        }
    }
}