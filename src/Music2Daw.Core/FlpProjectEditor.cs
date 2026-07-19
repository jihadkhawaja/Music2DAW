using System.Buffers.Binary;
using System.Text;
using Monad.FLParser;

namespace Music2Daw.Core;

internal static class FlpProjectEditor
{
    private const int Fl25PlaylistRecordSize = 80;
    private const int Fl21PlaylistRecordSize = 60;
    private const int LegacyPlaylistRecordSize = 32;

    public static int Edit(string sourcePath, string outputPath, FlpEditRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request);

        var sourceBytes = File.ReadAllBytes(sourcePath);
        var document = FlpDocument.Read(sourceBytes);
        var changes = Apply(document, request);
        if (changes == 0)
            throw new InvalidOperationException("The request did not match any editable FLP events.");

        var outputBytes = document.Write();
        var outputDirectory = Path.GetDirectoryName(outputPath)!;
        Directory.CreateDirectory(outputDirectory);
        var temporaryPath = Path.Combine(outputDirectory, $".{Path.GetFileName(outputPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            File.WriteAllBytes(temporaryPath, outputBytes);
            Project.Load(temporaryPath, verbose: false);
            File.Move(temporaryPath, outputPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }

        return changes;
    }

    private static int Apply(FlpDocument document, FlpEditRequest request)
    {
        var channelEdits = request.Channels?.ToDictionary(edit => edit.ChannelId) ?? [];
        var noteEdits = request.PatternNotes?.ToDictionary(edit => (edit.PatternId, edit.ChannelId)) ?? [];
        var mixerEdits = request.Mixer?.ToDictionary(edit => edit.InsertId) ?? [];
        var pluginCopies = request.PluginStateCopies?.ToDictionary(edit => edit.TargetChannelId) ?? [];
        var changedNoteKeys = new HashSet<(int PatternId, int ChannelId)>();
        var changedChannels = new HashSet<int>();
        var changedMixer = new HashSet<(int InsertId, Enums.InsertParam Parameter)>();
        var currentChannel = -1;
        var currentPattern = -1;
        var versionMajor = 0;
        var tempoChanged = false;
        var playlistChanged = false;
        var pluginStates = new Dictionary<(int ChannelId, Enums.Event EventId), byte[]>();
        var noteTemplates = new Dictionary<int, byte[]>();
        var changes = 0;

        currentChannel = -1;
        foreach (var flEvent in document.Events)
        {
            var eventId = (Enums.Event)flEvent.Id;
            if (eventId == Enums.Event.WordNewChan)
                currentChannel = BinaryPrimitives.ReadUInt16LittleEndian(flEvent.Payload);
            else if (IsPluginStateEvent(eventId) && currentChannel >= 0 && currentChannel <= 127)
                pluginStates[(currentChannel, eventId)] = flEvent.Payload;
            else if (eventId == Enums.Event.DataPatternNotes && flEvent.Payload.Length % 24 == 0)
            {
                for (var offset = 0; offset < flEvent.Payload.Length; offset += 24)
                    noteTemplates.TryAdd(flEvent.Payload[offset + 6], flEvent.Payload.AsSpan(offset, 24).ToArray());
            }
        }

        currentChannel = -1;

        foreach (var flEvent in document.Events)
        {
            var eventId = (Enums.Event)flEvent.Id;
            if (eventId == Enums.Event.WordNewChan)
                currentChannel = BinaryPrimitives.ReadUInt16LittleEndian(flEvent.Payload);
            else if (eventId == Enums.Event.WordNewPat)
                currentPattern = BinaryPrimitives.ReadUInt16LittleEndian(flEvent.Payload) - 1;
            else if (eventId == Enums.Event.TextVersion)
                versionMajor = ParseVersionMajor(flEvent.Payload);

            if (IsPluginStateEvent(eventId) && currentChannel >= 0 && currentChannel <= 127)
            {
                if (pluginCopies.TryGetValue(currentChannel, out var copy))
                {
                    if (!pluginStates.TryGetValue((copy.SourceChannelId, eventId), out var sourceState))
                        throw new InvalidOperationException($"The source plugin state event {eventId} was not found for channel {copy.SourceChannelId}.");
                    flEvent.Payload = sourceState.ToArray();
                    changes++;
                }
            }

            if (request.Tempo is not null && !tempoChanged && eventId == Enums.Event.DWordFineTempo)
            {
                flEvent.Payload = LittleEndian((uint)Math.Round(request.Tempo.Value * 1000));
                tempoChanged = true;
                changes++;
            }

            if (channelEdits.TryGetValue(currentChannel, out var channelEdit))
            {
                if ((eventId == Enums.Event.TextChanName || eventId == Enums.Event.TextPluginName) && channelEdit.Name is not null)
                {
                    flEvent.Payload = Encoding.Unicode.GetBytes(channelEdit.Name + "\0");
                    changedChannels.Add(currentChannel);
                    changes++;
                }
                else if (eventId == Enums.Event.DataBasicChanParams && flEvent.Payload.Length >= 8)
                {
                    if (channelEdit.Pan is not null)
                        BinaryPrimitives.WriteInt32LittleEndian(flEvent.Payload.AsSpan(0, 4), channelEdit.Pan.Value);
                    if (channelEdit.Volume is not null)
                        BinaryPrimitives.WriteInt32LittleEndian(flEvent.Payload.AsSpan(4, 4), channelEdit.Volume.Value);
                    if (channelEdit.Pan is not null || channelEdit.Volume is not null)
                    {
                        changedChannels.Add(currentChannel);
                        changes++;
                    }
                }
                else if (eventId == Enums.Event.ByteMixSliceNum && channelEdit.MixerInsert is not null)
                {
                    flEvent.Payload[0] = checked((byte)channelEdit.MixerInsert.Value);
                    changedChannels.Add(currentChannel);
                    changes++;
                }
            }

            if (eventId == Enums.Event.DataPatternNotes && currentPattern >= 0)
                changes += ReplacePatternNotes(flEvent, currentPattern, noteEdits, noteTemplates, changedNoteKeys);

            if (eventId == Enums.Event.DataInsertParams && mixerEdits.Count > 0)
                changes += RewriteMixer(flEvent, mixerEdits, changedMixer);

            if (!playlistChanged && request.Playlist is not null && IsPlaylistEvent(flEvent, eventId, versionMajor))
            {
                flEvent.Payload = BuildPlaylist(flEvent.Payload, request.Playlist, versionMajor, document.ChannelCount, document.Ppq, replaceExisting: true);
                playlistChanged = true;
                changes++;
            }

            if (!playlistChanged && request.PlaylistAdditions is not null && IsPlaylistEvent(flEvent, eventId, versionMajor))
            {
                flEvent.Payload = BuildPlaylist(flEvent.Payload, request.PlaylistAdditions, versionMajor, document.ChannelCount, document.Ppq, replaceExisting: false);
                playlistChanged = true;
                changes += request.PlaylistAdditions.Count;
            }
        }

        if (request.Tempo is not null && !tempoChanged)
            throw new InvalidOperationException("The FLP has no fine-tempo event to edit safely.");
        EnsureMatched(channelEdits.Keys, changedChannels, "channel");
        EnsureMatched(noteEdits.Keys, changedNoteKeys, "pattern/channel note set");
        EnsureMixerMatched(mixerEdits, changedMixer);
        foreach (var copy in pluginCopies.Values)
        {
            if (!pluginStates.ContainsKey((copy.TargetChannelId, Enums.Event.DataPluginParams)))
                throw new InvalidOperationException($"No plugin state was found for target channel {copy.TargetChannelId}.");
            if (!pluginStates.ContainsKey((copy.SourceChannelId, Enums.Event.DataPluginParams)))
                throw new InvalidOperationException($"No plugin state was found for source channel {copy.SourceChannelId}.");
        }
        if ((request.Playlist is not null || request.PlaylistAdditions is not null) && !playlistChanged)
            throw new InvalidOperationException("The FLP has no recognized playlist event to replace.");

        return changes;
    }

    private static bool IsPluginStateEvent(Enums.Event eventId) =>
        eventId is Enums.Event.DataNewPlugin or Enums.Event.DataPluginParams;

    private static int ReplacePatternNotes(
        FlpEvent flEvent,
        int patternId,
        IReadOnlyDictionary<(int PatternId, int ChannelId), PatternNotesEdit> edits,
        IReadOnlyDictionary<int, byte[]> noteTemplates,
        ISet<(int PatternId, int ChannelId)> changed)
    {
        const int recordSize = 24;
        if (flEvent.Payload.Length % recordSize != 0)
            return 0;

        var matching = edits.Where(item => item.Key.PatternId == patternId).ToArray();
        if (matching.Length == 0)
            return 0;

        var localTemplates = new Dictionary<int, byte[]>();
        for (var offset = 0; offset < flEvent.Payload.Length; offset += recordSize)
        {
            var channelId = flEvent.Payload[offset + 6];
            localTemplates.TryAdd(channelId, flEvent.Payload.AsSpan(offset, recordSize).ToArray());
        }

        using var stream = new MemoryStream();
        for (var offset = 0; offset < flEvent.Payload.Length; offset += recordSize)
        {
            var channelId = flEvent.Payload[offset + 6];
            if (!matching.Any(item => item.Key.ChannelId == channelId) || matching.Any(item => item.Key.ChannelId == channelId && item.Value.Append))
                stream.Write(flEvent.Payload, offset, recordSize);
        }

        foreach (var (key, edit) in matching)
        {
            var template = localTemplates.GetValueOrDefault(edit.ChannelId) ??
                           noteTemplates.GetValueOrDefault(edit.ChannelId) ??
                           new byte[recordSize];
            foreach (var note in edit.Notes.OrderBy(note => note.Position))
                WriteNote(stream, edit.ChannelId, note, template);
            changed.Add(key);
        }

        flEvent.Payload = stream.ToArray();
        return matching.Length;
    }

    private static void WriteNote(Stream stream, int channelId, FlpNote note, byte[] template)
    {
        Span<byte> record = stackalloc byte[24];
        template.AsSpan().CopyTo(record);
        BinaryPrimitives.WriteInt32LittleEndian(record[0..4], note.Position);
        record[6] = checked((byte)channelId);
        BinaryPrimitives.WriteInt32LittleEndian(record[8..12], note.Length);
        record[12] = checked((byte)note.Key);
        BinaryPrimitives.WriteUInt16LittleEndian(record[16..18], checked((ushort)note.FinePitch));
        BinaryPrimitives.WriteUInt16LittleEndian(record[18..20], checked((ushort)note.Release));
        record[20] = checked((byte)note.Pan);
        record[21] = checked((byte)note.Velocity);
        stream.Write(record);
    }

    private static int RewriteMixer(
        FlpEvent flEvent,
        IReadOnlyDictionary<int, MixerInsertEdit> edits,
        ISet<(int InsertId, Enums.InsertParam Parameter)> changed)
    {
        const int recordSize = 12;
        if (flEvent.Payload.Length % recordSize != 0)
            return 0;

        using var stream = new MemoryStream();
        stream.Write(flEvent.Payload);
        var changes = 0;

        for (var offset = 0; offset < flEvent.Payload.Length; offset += recordSize)
        {
            var parameter = (Enums.InsertParam)flEvent.Payload[offset + 4];
            var channelData = BinaryPrimitives.ReadUInt16LittleEndian(flEvent.Payload.AsSpan(offset + 6, 2));
            var insertId = (channelData >> 6) & 0x7f;
            if (!edits.TryGetValue(insertId, out var edit) || !TryGetMixerValue(edit, parameter, out var value))
                continue;

            BinaryPrimitives.WriteInt32LittleEndian(stream.GetBuffer().AsSpan(offset + 8, 4), value);
            changed.Add((insertId, parameter));
            changes++;
        }

        foreach (var edit in edits.Values)
        {
            changes += AppendMissingMixerRecord(stream, edit, Enums.InsertParam.Volume, edit.Volume, changed);
            changes += AppendMissingMixerRecord(stream, edit, Enums.InsertParam.Pan, edit.Pan, changed);
            changes += AppendMissingMixerRecord(stream, edit, Enums.InsertParam.StereoSep, edit.StereoSeparation, changed);
        }

        flEvent.Payload = stream.ToArray();
        return changes;
    }

    private static int AppendMissingMixerRecord(
        Stream stream,
        MixerInsertEdit edit,
        Enums.InsertParam parameter,
        int? value,
        ISet<(int InsertId, Enums.InsertParam Parameter)> changed)
    {
        if (value is null || changed.Contains((edit.InsertId, parameter)))
            return 0;

        Span<byte> record = stackalloc byte[12];
        record[4] = (byte)parameter;
        BinaryPrimitives.WriteUInt16LittleEndian(record[6..8], checked((ushort)(edit.InsertId << 6)));
        BinaryPrimitives.WriteInt32LittleEndian(record[8..12], value.Value);
        stream.Write(record);
        changed.Add((edit.InsertId, parameter));
        return 1;
    }

    private static bool TryGetMixerValue(MixerInsertEdit edit, Enums.InsertParam parameter, out int value)
    {
        int? candidate = parameter switch
        {
            Enums.InsertParam.Volume => edit.Volume,
            Enums.InsertParam.Pan => edit.Pan,
            Enums.InsertParam.StereoSep => edit.StereoSeparation,
            _ => null
        };
        value = candidate.GetValueOrDefault();
        return candidate is not null;
    }

    private static bool IsPlaylistEvent(FlpEvent flEvent, Enums.Event eventId, int versionMajor)
    {
        if (eventId == Enums.Event.DataPlayListItems)
            return GetPlaylistRecordSize(flEvent.Payload.Length, versionMajor) != 0;
        return eventId == Enums.Event.DataInsertRoutes &&
               flEvent.Payload.Length > 1 &&
               GetPlaylistRecordSize(flEvent.Payload.Length, versionMajor) != 0;
    }

    private static byte[] BuildPlaylist(
        byte[] existing,
        IReadOnlyList<PlaylistItemEdit> items,
        int versionMajor,
        int channelCount,
        int ppq,
        bool replaceExisting)
    {
        var recordSize = GetPlaylistRecordSize(existing.Length, versionMajor);
        var patternBase = existing.Length >= 8
            ? BinaryPrimitives.ReadUInt16LittleEndian(existing.AsSpan(4, 2))
            : checked((ushort)channelCount);
        using var stream = new MemoryStream();

        if (!replaceExisting)
            stream.Write(existing);

        var nextItemId = replaceExisting ? 1u : GetNextPlaylistItemId(existing, recordSize);

        for (var itemIndex = 0; itemIndex < items.Count; itemIndex++)
        {
            var item = items[itemIndex];
            var isChannel = item.Type.Equals("channel", StringComparison.OrdinalIgnoreCase);
            var templateOffset = FindPlaylistTemplate(existing, recordSize, isChannel);
            var recordBytes = existing.Length >= recordSize
                ? existing.AsSpan(templateOffset, recordSize).ToArray()
                : new byte[recordSize];
            var record = recordBytes.AsSpan();
            BinaryPrimitives.WriteInt32LittleEndian(record[0..4], item.Position);
            BinaryPrimitives.WriteUInt16LittleEndian(record[4..6], patternBase);
            var encodedItemIndex = isChannel
                ? item.ItemId
                : patternBase + item.ItemId + 1;
            BinaryPrimitives.WriteUInt16LittleEndian(record[6..8], checked((ushort)encodedItemIndex));
            BinaryPrimitives.WriteInt32LittleEndian(record[8..12], item.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(record[12..14], checked((ushort)(499 - item.Track)));
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(record[18..20]);
            flags = item.Muted ? (ushort)(flags | 0x2000) : (ushort)(flags & ~0x2000);
            BinaryPrimitives.WriteUInt16LittleEndian(record[18..20], flags);
            if (item.StartOffset != 0)
                BinaryPrimitives.WriteSingleLittleEndian(record[24..28], item.StartOffset / (float)ppq);
            if (item.EndOffset != 0)
                BinaryPrimitives.WriteSingleLittleEndian(record[28..32], item.EndOffset / (float)ppq);
            if (recordSize >= 36)
                BinaryPrimitives.WriteUInt32LittleEndian(record[32..36], nextItemId++);
            stream.Write(record);
        }

        return stream.ToArray();
    }

    private static int FindPlaylistTemplate(byte[] existing, int recordSize, bool channel)
    {
        for (var offset = 0; offset + recordSize <= existing.Length; offset += recordSize)
        {
            var patternBase = BinaryPrimitives.ReadUInt16LittleEndian(existing.AsSpan(offset + 4, 2));
            var itemIndex = BinaryPrimitives.ReadUInt16LittleEndian(existing.AsSpan(offset + 6, 2));
            if ((itemIndex <= patternBase) == channel)
                return offset;
        }

        return 0;
    }

    private static uint GetNextPlaylistItemId(byte[] existing, int recordSize)
    {
        if (recordSize < 36)
            return 1;

        uint maximum = 0;
        for (var offset = 0; offset + recordSize <= existing.Length; offset += recordSize)
            maximum = Math.Max(maximum, BinaryPrimitives.ReadUInt32LittleEndian(existing.AsSpan(offset + 32, 4)));
        return maximum + 1;
    }

    private static int GetPlaylistRecordSize(int length, int versionMajor)
    {
        if (versionMajor >= 25 && length > 0 && length % Fl25PlaylistRecordSize == 0)
            return Fl25PlaylistRecordSize;
        if (versionMajor >= 21 && length > 0 && length % Fl21PlaylistRecordSize == 0)
            return Fl21PlaylistRecordSize;
        if (length > 0 && length % LegacyPlaylistRecordSize == 0)
            return LegacyPlaylistRecordSize;
        return 0;
    }

    private static void ValidateRequest(FlpEditRequest request)
    {
        if (request.Tempo is <= 0 or > 999)
            throw new ArgumentOutOfRangeException(nameof(request), "Tempo must be between 0 and 999 BPM.");

        foreach (var edit in request.PatternNotes ?? [])
        foreach (var note in edit.Notes)
        {
            if (note.Position < 0 || note.Length <= 0 || note.Key is < 0 or > 127 ||
                note.Velocity is < 1 or > 127 || note.Pan is < 0 or > 127)
                throw new ArgumentOutOfRangeException(nameof(request), "Notes require non-negative positions, positive lengths, and MIDI-range key, velocity, and pan values.");
        }

            foreach (var edit in request.Channels ?? [])
            {
                if (edit.Name is { Length: 0 })
                throw new ArgumentOutOfRangeException(nameof(request), "Channel names cannot be empty.");
            }

        foreach (var item in request.Playlist ?? [])
        {
            if (item.Track is < 0 or >= Project.MaxTrackCount || item.Position < 0 || item.Length <= 0 ||
                (!item.Type.Equals("pattern", StringComparison.OrdinalIgnoreCase) &&
                 !item.Type.Equals("channel", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentOutOfRangeException(nameof(request), "Playlist items require track 0-499, non-negative position, positive length, and type 'pattern' or 'channel'.");
        }

            foreach (var copy in request.PluginStateCopies ?? [])
            {
                if (copy.TargetChannelId < 0 || copy.SourceChannelId < 0 || copy.TargetChannelId == copy.SourceChannelId)
                throw new ArgumentOutOfRangeException(nameof(request), "Plugin state copies require distinct non-negative source and target channel IDs.");
            }
    }

    private static void EnsureMatched<T>(IEnumerable<T> requested, ISet<T> changed, string label) where T : notnull
    {
        var missing = requested.Where(item => !changed.Contains(item)).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException($"No editable FLP event was found for {label}: {string.Join(", ", missing)}.");
    }

    private static void EnsureMixerMatched(
        IReadOnlyDictionary<int, MixerInsertEdit> edits,
        ISet<(int InsertId, Enums.InsertParam Parameter)> changed)
    {
        foreach (var edit in edits.Values)
        {
            if (edit.Volume is not null && !changed.Contains((edit.InsertId, Enums.InsertParam.Volume)) ||
                edit.Pan is not null && !changed.Contains((edit.InsertId, Enums.InsertParam.Pan)) ||
                edit.StereoSeparation is not null && !changed.Contains((edit.InsertId, Enums.InsertParam.StereoSep)))
                throw new InvalidOperationException($"No mixer parameter block was found for insert {edit.InsertId}.");
        }
    }

    private static int ParseVersionMajor(byte[] payload)
    {
        var value = Encoding.UTF8.GetString(payload).TrimEnd('\0');
        return int.TryParse(value.Split('.')[0], out var major) ? major : 0;
    }

    private static byte[] LittleEndian(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    private sealed class FlpDocument
    {
        private readonly byte[] _prefix;
        private readonly byte[] _suffix;

        private FlpDocument(byte[] prefix, byte[] suffix, int channelCount, int ppq, List<FlpEvent> events)
        {
            _prefix = prefix;
            _suffix = suffix;
            ChannelCount = channelCount;
            Ppq = ppq;
            Events = events;
        }

        public int ChannelCount { get; }
        public int Ppq { get; }
        public List<FlpEvent> Events { get; }

        public static FlpDocument Read(byte[] bytes)
        {
            if (bytes.Length < 22 || Encoding.ASCII.GetString(bytes, 0, 4) != "FLhd")
                throw new InvalidDataException("The source is not an FL Studio project.");

            var channelCount = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(10, 2));
            var ppq = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(12, 2));
            var chunkOffset = 14;
            while (chunkOffset + 8 <= bytes.Length)
            {
                var length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(chunkOffset + 4, 4));
                if (length < 0 || chunkOffset + 8L + length > bytes.Length)
                    throw new InvalidDataException("The FLP contains an invalid chunk length.");
                if (Encoding.ASCII.GetString(bytes, chunkOffset, 4) == "FLdt")
                {
                    var dataStart = chunkOffset + 8;
                    var events = ReadEvents(bytes.AsSpan(dataStart, length));
                    return new FlpDocument(bytes[..chunkOffset], bytes[(dataStart + length)..], channelCount, ppq, events);
                }
                chunkOffset += 8 + length;
            }

            throw new InvalidDataException("The FLP has no FLdt event chunk.");
        }

        public byte[] Write()
        {
            using var data = new MemoryStream();
            foreach (var flEvent in Events)
                flEvent.Write(data);

            using var output = new MemoryStream();
            output.Write(_prefix);
            output.Write(Encoding.ASCII.GetBytes("FLdt"));
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(length, checked((int)data.Length));
            output.Write(length);
            data.Position = 0;
            data.CopyTo(output);
            output.Write(_suffix);
            return output.ToArray();
        }

        private static List<FlpEvent> ReadEvents(ReadOnlySpan<byte> data)
        {
            var events = new List<FlpEvent>();
            var offset = 0;
            while (offset < data.Length)
            {
                var id = data[offset++];
                int length;
                if (id < (byte)Enums.Event.Word) length = 1;
                else if (id < (byte)Enums.Event.Int) length = 2;
                else if (id < (byte)Enums.Event.Text) length = 4;
                else
                {
                    length = ReadVariableLength(data, ref offset);
                }

                if (length < 0 || offset + length > data.Length)
                    throw new InvalidDataException($"FL event {id} has an invalid payload length.");
                events.Add(new FlpEvent(id, data.Slice(offset, length).ToArray()));
                offset += length;
            }
            return events;
        }

        private static int ReadVariableLength(ReadOnlySpan<byte> data, ref int offset)
        {
            var length = 0;
            var shift = 0;
            byte current;
            do
            {
                if (offset >= data.Length || shift > 28)
                    throw new InvalidDataException("Invalid FL event variable-length integer.");
                current = data[offset++];
                length |= (current & 0x7f) << shift;
                shift += 7;
            } while ((current & 0x80) != 0);
            return length;
        }
    }

    private sealed class FlpEvent(byte id, byte[] payload)
    {
        public byte Id { get; } = id;
        public byte[] Payload { get; set; } = payload;

        public void Write(Stream stream)
        {
            stream.WriteByte(Id);
            if (Id >= (byte)Enums.Event.Text)
                WriteVariableLength(stream, Payload.Length);
            stream.Write(Payload);
        }

        private static void WriteVariableLength(Stream stream, int value)
        {
            do
            {
                var current = (byte)(value & 0x7f);
                value >>= 7;
                if (value != 0) current |= 0x80;
                stream.WriteByte(current);
            } while (value != 0);
        }
    }
}