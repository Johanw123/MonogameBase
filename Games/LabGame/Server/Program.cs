using System;
using System.Globalization;
using System.Net;
using LabGame.Relay;

const string usage =
  """
  Usage: LabGame.Relay [--port N] [--max-rooms N] [--max-connections N]
    --port N              Listen on port N on every interface. Default: $PORT, else 8080.
    --max-rooms N         Rooms open at once (default 250).
    --max-connections N   WebSocket connections at once (default 1000).
  Endpoints: /ws (WebSocket), /health (plain text counts), / (banner).
  """;

var options = new RelayOptions();
int port = 8080;
if (Environment.GetEnvironmentVariable("PORT") is { Length: > 0 } envPort && !TryParse(envPort, 1, 65535, out port))
  return Fail($"PORT must be a port number, not '{envPort}'.");

for (int i = 0; i < args.Length; i++)
{
  string Value() => i + 1 < args.Length ? args[++i] : "";
  int value;
  switch (args[i])
  {
    case "--port":
      if (!TryParse(Value(), 1, 65535, out port)) return Fail("--port needs a port number.");
      break;
    case "--max-rooms":
      if (!TryParse(Value(), 1, 1_000_000, out value)) return Fail("--max-rooms needs a positive number.");
      options.MaxRooms = value;
      break;
    case "--max-connections":
      if (!TryParse(Value(), 1, 1_000_000, out value)) return Fail("--max-connections needs a positive number.");
      options.MaxConnections = value;
      break;
    case "--help":
    case "-h":
      Console.WriteLine(usage);
      return 0;
    default:
      return Fail($"Unknown option '{args[i]}'.");
  }
}

var app = RelayApp.Build(options, new IPEndPoint(IPAddress.IPv6Any, port));
app.Run();
return 0;

static bool TryParse(string text, int min, int max, out int value) =>
  int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;

static int Fail(string message)
{
  Console.Error.WriteLine(message);
  Console.Error.WriteLine(usage);
  return 2;
}
