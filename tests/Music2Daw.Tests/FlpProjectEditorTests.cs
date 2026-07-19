using System.Buffers.Binary;
using System.Text;
using Monad.FLParser;
using Music2Daw.Core;

namespace Music2Daw.Tests;

public sealed class FlpProjectEditorTests
{
    [Fact]
    public void Edit_CopiesPluginInitializationAndParameterStateTogether()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"music2daw-plugin-copy-{Guid.NewGuid():N}");
        var sourcePath = Path.Combine(directory, "source.flp");
        var outputPath = Path.Combine(directory, "edited.flp");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(sourcePath, CreatePluginCopyProject());

        try
        {
            var service = new FlStudioProjectService();
            service.Edit(sourcePath, outputPath, new FlpEditRequest(
                PluginStateCopies: [new PluginStateCopyEdit(TargetChannelId: 1, SourceChannelId: 0)]));

            var output = File.ReadAllBytes(outputPath);
            Assert.Equal(SourcePluginInitialization, GetChannelEventPayload(output, 1, (byte)Enums.Event.DataNewPlugin));
            Assert.Equal(SourcePluginParameters, GetChannelEventPayload(output, 1, (byte)Enums.Event.DataPluginParams));
            var generator = Assert.IsType<GeneratorData>(Project.Load(outputPath, verbose: false).Channels[1].Data);
            Assert.Equal(SourcePluginInitialization, generator.PluginInitialization);
            Assert.Equal(SourcePluginParameters, generator.PluginSettings);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void PluginStateAnalyzer_FlagsKnownAndKeywordSequencedPresets()
    {
        var known = PluginStateAnalyzer.Analyze(Encoding.ASCII.GetBytes("Sense Gemini Magnificence\0Open Your Mind\0"));
        var keyword = PluginStateAnalyzer.Analyze(Encoding.ASCII.GetBytes("Factory\0Gated Sequence\0"));
        var melodic = PluginStateAnalyzer.Analyze(Encoding.ASCII.GetBytes("Histibe Electronica\0H Guitar\0"));

        Assert.True(known.IsLikelySequenced);
        Assert.Contains("Open Your Mind", known.SequenceRiskReason);
        Assert.True(keyword.IsLikelySequenced);
        Assert.Contains("sequence", keyword.SequenceRiskReason, StringComparison.OrdinalIgnoreCase);
        Assert.False(melodic.IsLikelySequenced);
        Assert.Contains("H Guitar", melodic.TextHints);
    }

    [Fact]
    public void Edit_AssignsUniqueFl25PlaylistItemIdsAndPreservesCropSentinels()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"music2daw-playlist-{Guid.NewGuid():N}");
        var sourcePath = Path.Combine(directory, "source.flp");
        var outputPath = Path.Combine(directory, "edited.flp");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(sourcePath, CreateProject());

        try
        {
            var service = new FlStudioProjectService();
            service.Edit(sourcePath, outputPath, new FlpEditRequest(
                Playlist:
                [
                    new PlaylistItemEdit(Track: 3, Type: "pattern", ItemId: 0, Position: 0, Length: 192),
                    new PlaylistItemEdit(Track: 3, Type: "pattern", ItemId: 0, Position: 192, Length: 192)
                ]));

            var payload = GetEventPayload(File.ReadAllBytes(outputPath), (byte)Enums.Event.DataPlayListItems);
            Assert.Equal(160, payload.Length);
            Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(32, 4)));
            Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(112, 4)));
            Assert.Equal(uint.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(24, 4)));
            Assert.Equal(uint.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(104, 4)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Edit_RewritesRequestedEventsAndPreservesUnknownData()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"music2daw-edit-{Guid.NewGuid():N}");
        var sourcePath = Path.Combine(directory, "source.flp");
        var outputPath = Path.Combine(directory, "edited.flp");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(sourcePath, CreateProject());

        try
        {
            var service = new FlStudioProjectService();
            var request = new FlpEditRequest(
                Tempo: 132.5,
                Channels:
                [
                    new ChannelEdit(ChannelId: 0, Name: "Renamed FLEX", Volume: 9000, Pan: 6100, MixerInsert: 2)
                ],
                PatternNotes:
                [
                    new PatternNotesEdit(0, 0,
                    [
                        new FlpNote(Position: 48, Length: 192, Key: 64, Velocity: 110)
                    ])
                ],
                Playlist:
                [
                    new PlaylistItemEdit(Track: 3, Type: "pattern", ItemId: 0, Position: 384, Length: 192)
                ],
                Mixer:
                [
                    new MixerInsertEdit(InsertId: 2, Volume: 10000, Pan: -300, StereoSeparation: 1200)
                ]);

            var result = service.Edit(sourcePath, outputPath, request);
            var project = Project.Load(outputPath, verbose: false);

            Assert.Equal(132.5, project.Tempo);
            var generator = Assert.IsType<GeneratorData>(project.Channels[0].Data);
            Assert.Equal("Renamed FLEX", project.Channels[0].Name);
            Assert.Equal(9000, generator.Volume);
            Assert.Equal(6100, generator.Panning);
            Assert.Equal(2, generator.Insert);
            var note = Assert.Single(project.Patterns[0].Notes[project.Channels[0]]);
            Assert.Equal(48, note.Position);
            Assert.Equal(192, note.Length);
            Assert.Equal(64, note.Key);
            Assert.Equal(110, note.Velocity);
            var playlistItem = Assert.IsType<PatternPlaylistItem>(Assert.Single(project.Tracks[3].Items));
            Assert.Equal(384, playlistItem.Position);
            Assert.Equal(192, playlistItem.Length);
            Assert.Equal(10000, project.Inserts[2].Volume);
            Assert.Equal(-300, project.Inserts[2].Pan);
            Assert.Equal(1200, project.Inserts[2].StereoSep);
            Assert.True(result.AppliedChanges >= 8);
            Assert.Contains(Convert.ToHexString(UnknownPayload), Convert.ToHexString(File.ReadAllBytes(outputPath)));
            Assert.NotEqual(File.ReadAllBytes(sourcePath), File.ReadAllBytes(outputPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static readonly byte[] UnknownPayload = [0xde, 0xad, 0xbe, 0xef, 0x25];
    private static readonly byte[] SourcePluginInitialization = [0x10, 0x20, 0x30, 0x40];
    private static readonly byte[] TargetPluginInitialization = [0x50, 0x60, 0x70, 0x80];
    private static readonly byte[] SourcePluginParameters = [0x01, 0x02, 0x03, 0x04];

    private static byte[] CreatePluginCopyProject()
    {
        using var events = new MemoryStream();
        WriteVariableEvent(events, (byte)Enums.Event.TextVersion, Encoding.UTF8.GetBytes("25.1.2.4896\0"));
        WriteFixedEvent(events, (byte)Enums.Event.WordNewChan, LittleEndian((ushort)0));
        WriteVariableEvent(events, (byte)Enums.Event.DataNewPlugin, SourcePluginInitialization);
        WriteVariableEvent(events, (byte)Enums.Event.DataPluginParams, SourcePluginParameters);
        WriteFixedEvent(events, (byte)Enums.Event.WordNewChan, LittleEndian((ushort)1));
        WriteVariableEvent(events, (byte)Enums.Event.DataNewPlugin, TargetPluginInitialization);
        WriteVariableEvent(events, (byte)Enums.Event.DataPluginParams, [0x05, 0x06, 0x07, 0x08]);

        using var project = new MemoryStream();
        using var writer = new BinaryWriter(project, Encoding.UTF8, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("FLhd"));
        writer.Write(6);
        writer.Write((short)0);
        writer.Write((short)2);
        writer.Write((short)96);
        writer.Write(Encoding.ASCII.GetBytes("FLdt"));
        writer.Write(checked((int)events.Length));
        events.Position = 0;
        events.CopyTo(project);
        return project.ToArray();
    }

    private static byte[] CreateProject()
    {
        using var events = new MemoryStream();
        WriteVariableEvent(events, (byte)Enums.Event.TextVersion, Encoding.UTF8.GetBytes("25.1.2.4896\0"));
        WriteFixedEvent(events, (byte)Enums.Event.DWordFineTempo, LittleEndian(128_000));
        WriteFixedEvent(events, (byte)Enums.Event.WordNewChan, LittleEndian((ushort)0));
        WriteVariableEvent(events, (byte)Enums.Event.TextPluginName, Encoding.Unicode.GetBytes("Original Channel\0"));
        WriteVariableEvent(events, (byte)Enums.Event.DataBasicChanParams, Join(LittleEndian(6400), LittleEndian(10000)));
        WriteFixedEvent(events, (byte)Enums.Event.ByteMixSliceNum, [1]);
        WriteFixedEvent(events, (byte)Enums.Event.WordNewPat, LittleEndian((ushort)1));
        WriteVariableEvent(events, (byte)Enums.Event.DataPatternNotes, CreateNote());
        WriteVariableEvent(events, (byte)Enums.Event.DataInsertParams, CreateMixerRecord(2, Enums.InsertParam.Volume, 12800));
        WriteVariableEvent(events, (byte)Enums.Event.DataPlayListItems, CreatePlaylistRecord());
        WriteVariableEvent(events, 250, UnknownPayload);

        using var project = new MemoryStream();
        using var writer = new BinaryWriter(project, Encoding.UTF8, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("FLhd"));
        writer.Write(6);
        writer.Write((short)0);
        writer.Write((short)1);
        writer.Write((short)96);
        writer.Write(Encoding.ASCII.GetBytes("FLdt"));
        writer.Write(checked((int)events.Length));
        events.Position = 0;
        events.CopyTo(project);
        return project.ToArray();
    }

    private static byte[] CreateNote()
    {
        var record = new byte[24];
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(0, 4), 0);
        record[6] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(8, 4), 96);
        record[12] = 60;
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(16, 2), 120);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(18, 2), 64);
        record[20] = 64;
        record[21] = 100;
        return record;
    }

    private static byte[] CreateMixerRecord(int insertId, Enums.InsertParam parameter, int value)
    {
        var record = new byte[12];
        record[4] = (byte)parameter;
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6, 2), checked((ushort)(insertId << 6)));
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(8, 4), value);
        return record;
    }

    private static byte[] CreatePlaylistRecord()
    {
        var record = new byte[80];
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(4, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6, 2), 2);
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(8, 4), 96);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(12, 2), 499);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(24, 4), uint.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(28, 4), uint.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(32, 4), 41);
        return record;
    }

    private static byte[] GetEventPayload(byte[] project, byte targetId)
    {
        var offset = 22;
        while (offset < project.Length)
        {
            var eventId = project[offset++];
            int length;
            if (eventId < (byte)Enums.Event.Word) length = 1;
            else if (eventId < (byte)Enums.Event.Int) length = 2;
            else if (eventId < (byte)Enums.Event.Text) length = 4;
            else
            {
                length = 0;
                var shift = 0;
                byte current;
                do
                {
                    current = project[offset++];
                    length |= (current & 0x7f) << shift;
                    shift += 7;
                } while ((current & 0x80) != 0);
            }

            if (eventId == targetId)
                return project.AsSpan(offset, length).ToArray();
            offset += length;
        }

        throw new InvalidDataException($"Event {targetId} was not found.");
    }

    private static byte[] GetChannelEventPayload(byte[] project, int targetChannel, byte targetId)
    {
        var offset = 22;
        var currentChannel = -1;
        while (offset < project.Length)
        {
            var eventId = project[offset++];
            int length;
            if (eventId < (byte)Enums.Event.Word) length = 1;
            else if (eventId < (byte)Enums.Event.Int) length = 2;
            else if (eventId < (byte)Enums.Event.Text) length = 4;
            else
            {
                length = 0;
                var shift = 0;
                byte current;
                do
                {
                    current = project[offset++];
                    length |= (current & 0x7f) << shift;
                    shift += 7;
                } while ((current & 0x80) != 0);
            }

            if (eventId == (byte)Enums.Event.WordNewChan)
                currentChannel = BinaryPrimitives.ReadUInt16LittleEndian(project.AsSpan(offset, 2));
            if (currentChannel == targetChannel && eventId == targetId)
                return project.AsSpan(offset, length).ToArray();
            offset += length;
        }

        throw new InvalidDataException($"Event {targetId} was not found for channel {targetChannel}.");
    }

    private static void WriteFixedEvent(Stream stream, byte id, byte[] payload)
    {
        stream.WriteByte(id);
        stream.Write(payload);
    }

    private static void WriteVariableEvent(Stream stream, byte id, byte[] payload)
    {
        stream.WriteByte(id);
        var length = payload.Length;
        do
        {
            var current = (byte)(length & 0x7f);
            length >>= 7;
            if (length != 0) current |= 0x80;
            stream.WriteByte(current);
        } while (length != 0);
        stream.Write(payload);
    }

    private static byte[] LittleEndian(ushort value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] LittleEndian(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] Join(params byte[][] values) => values.SelectMany(value => value).ToArray();
}