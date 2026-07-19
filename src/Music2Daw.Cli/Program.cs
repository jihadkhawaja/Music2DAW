using System.Text.Json;
using Music2Daw.Core;

if (args.Length < 2)
{
	PrintUsage();
	return 2;
}

try
{
	var service = new FlStudioProjectService();
	switch (args[0].ToLowerInvariant())
	{
		case "inspect":
			Console.WriteLine(service.ToJson(service.Inspect(args[1])));
			break;
		case "export":
			var result = service.ExportBundle(args[1], args.Length > 2 ? args[2] : null);
			Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
			break;
		case "edit" when args.Length == 4:
			var request = JsonSerializer.Deserialize<FlpEditRequest>(
				File.ReadAllText(args[3]),
				new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
				?? throw new InvalidDataException("The edit request JSON is empty or invalid.");
			Console.WriteLine(JsonSerializer.Serialize(
				service.Edit(args[1], args[2], request),
				new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
			break;
		case "launch":
			var processId = service.LaunchInFlStudio(args[1], args.Length > 2 ? args[2] : null);
			Console.WriteLine($"FL Studio process started: {processId}");
			break;
		default:
			PrintUsage();
			return 2;
	}

	return 0;
}
catch (Exception exception)
{
	Console.Error.WriteLine(exception.Message);
	return 1;
}

static void PrintUsage()
{
	Console.Error.WriteLine("Usage:");
	Console.Error.WriteLine("  music2daw inspect <project.flp>");
	Console.Error.WriteLine("  music2daw export <project.flp> [output-directory]");
	Console.Error.WriteLine("  music2daw edit <source.flp> <output.flp> <request.json>");
	Console.Error.WriteLine("  music2daw launch <project.flp> [FL64.exe]");
}
