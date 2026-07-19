# AI-First FLP Workflow

Music2DAW treats an FL Studio project as a reproducible build artifact:

```text
song brief + structural template + edit request -> FLP -> inspection/export report
```

## Agent Execution Modes

Run `.\scripts\setup-agent-tools.ps1` once to build and validate both interfaces. An agent can then use either mode for the complete workflow:

- **Skills + CLI**: follow the repository skills and run `dotnet run --project src\Music2Daw.Cli -- inspect|edit|export|launch`.
- **MCP**: start the checked-in `music2daw` server and call `inspect_flp`, `edit_flp`, `export_music_bundle`, and `launch_fl_studio_project`.

Both modes call the same core service and use the same `FlpEditRequest` shape. Always save the request as `edit-request.json`, including when MCP performs the edit, so another agent can reproduce the build through the CLI.

## Project Layout

```text
projects/<song-slug>/
  README.md
  song-brief.yaml
  edit-request.json
  base-template.flp
  <song-name>.flp
  export/
```

`base-template.flp` supplies FL Studio's undocumented container structure and already-installed generator/effect states. It is not a composition source. A new song must replace every inherited note-bearing pair and the whole playlist.

## Create Loop

1. **Inspect**: Record FL version, PPQ, tempo, channel IDs, generator types, pattern IDs, playlist count, plugin initialization and parameter hashes, embedded text hints, and sequence-risk warnings.
1. **Inspect**: Record FL version, PPQ, tempo, channel IDs, generator types, pattern IDs, playlist count, plugin parameter hashes, embedded text hints, and sequence-risk warnings.
2. **Brief**: Define musical intent before events: key, tempo, meter, sections, instrument roles, energy curve, and mix target.
3. **Plan**: Generate `edit-request.json`. Use zero-based IDs and project ticks.
4. **Build**: Run the declarative CLI edit command into a new path.
5. **Verify**: Inspect the output and compare expected names, tempo, note counts, playlist count, and plugin-state hashes.
6. **Export**: Generate MIDI, manifest, and raw state files for review and interoperability.
7. **Listen**: Launch FL Studio. Check preset loading, clipping, balance, transitions, tails, and missing samples.
8. **Iterate**: Save each revision as a new FLP and update the edit plan or add a clearly named revision plan.

## Instrument Behavior Gate

Inspection extracts conservative text hints from opaque plugin states. `isLikelySequenced` is set for curated known sequencer presets and names containing sequence-oriented terms such as `sequence`, `arp`, `rhythmic`, `pattern`, `gated`, or `loop`. Treat this as a warning, not full DSP decoding. Do not use a flagged state for written melody, chords, or bass unless its internal pattern is intentional and has been auditioned.

## Edit Loop

For an existing song, first state one falsifiable hypothesis, such as: "the chorus feels narrow because the lead and counterline share center pan." Apply one coherent change and verify the relevant property before changing another subsystem.

## Tick Math

For PPQ $p$ in 4/4:

- quarter note: $p$
- eighth note: $p / 2$
- sixteenth note: $p / 4$
- one bar: $4p$
- $n$ bars: $4pn$

At PPQ 96, one bar is 384 ticks and four bars are 1536 ticks.

## Required Validation

```powershell
dotnet build Music2Daw.slnx
dotnet test tests\Music2Daw.Tests\Music2Daw.Tests.csproj
dotnet run --project src\Music2Daw.Cli -- inspect <output.flp>
dotnet run --project src\Music2Daw.Cli -- export <output.flp> <export-directory>
```

Verify the source hash is unchanged when risk is high. For FLP parser/editor changes, test against FL Studio 25 playlist records.

## Limits

Music2DAW does not synthesize a fully formed FLP container or instantiate arbitrary plugins from nothing. It rewrites known FL events inside a valid structural template. Plugin states remain opaque; a complete copy includes initialization and parameter payloads, while changing the visible name is a separate operation. Final sonic quality requires listening in FL Studio.
Music2DAW does not synthesize a fully formed FLP container or instantiate arbitrary plugins from nothing. It rewrites known FL events inside a valid structural template. Plugin states remain opaque; parameter payloads, instance/window metadata, and visible names are separate. Native preset loading must be confirmed in FL Studio; when cloning is unreliable, reuse the known-good source channel directly. Final sonic quality requires listening in FL Studio.
