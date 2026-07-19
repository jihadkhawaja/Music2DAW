using Monad.FLParser;

if (args.Length != 1)
{
	Console.Error.WriteLine("Usage: Music2Daw.Probe <project.flp>");
	return 2;
}

var project = Project.Load(args[0], verbose: false);
var noteCount = project.Patterns.Sum(pattern => pattern.Notes.Values.Sum(notes => notes.Count));
var playlistItemCount = project.Tracks.Sum(track => track.Items.Count);

Console.WriteLine($"Version: {project.VersionString}");
Console.WriteLine($"Tempo: {project.Tempo}; PPQ: {project.Ppq}");
Console.WriteLine($"Channels: {project.Channels.Count}; Patterns: {project.Patterns.Count}");
Console.WriteLine($"Notes: {noteCount}; Playlist items: {playlistItemCount}");

return 0;
