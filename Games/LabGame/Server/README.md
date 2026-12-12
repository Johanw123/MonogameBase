# LabGame relay and network transport

| Folder | What |
| --- | --- |
| `Net/` | `LabGame.Net`: the transport the game uses (`ITransport`, `IHostTransport`, `IClientTransport`), the relay transport, an in-memory loopback relay and a latency/jitter wrapper. Plain `net10.0`, no MonoGame, no reflection; it runs on desktop and in the browser build. The wire protocol is documented in `Net/RelayProtocol.cs`. |
| `Server/` | `LabGame.Relay`: the WebSocket relay (ASP.NET Core, Kestrel). One process, rooms in memory, no storage. |
| `NetTests/` | Console test runner: starts the relay in-process on a free port and exercises it over real WebSockets, plus the loopback and latency wrapper. |

Commands below run from `Games/LabGame`. The relay and the tests need the ASP.NET Core
runtime. The system SDK on this machine lacks it; the private SDK has it:

```sh
export DOTNET_ROOT=~/.local/share/dotnet-wasm PATH=~/.local/share/dotnet-wasm:$PATH
```

(The game itself and `Net/` build with either SDK.)

## Run the relay locally

```sh
dotnet run --project Server/LabGame.Relay.csproj -- --port 5000
curl http://localhost:5000/health        # ok rooms=0 connections=0
```

The port comes from `--port`, else the `PORT` environment variable, else 8080. It listens on
every interface. `--max-rooms N` and `--max-connections N` override the defaults; `--help`
lists everything. Endpoints: `/ws` (WebSocket), `/health` (plain-text counts), `/` (banner).
Ctrl+C or SIGTERM closes every connection with `ServerShutdown` and exits within 5 s.

## Tests

```sh
dotnet run --project NetTests/LabGame.NetTests.csproj -c Release            # everything, ~30 s
dotnet run --project NetTests/LabGame.NetTests.csproj -c Release -- --quick # skip the 10 s throughput run
dotnet run --project NetTests/LabGame.NetTests.csproj -c Release -- relay   # only tests whose name contains "relay"
```

Exit code 0 when every test passed. The throughput test prints delivered counts, latency
percentiles and game-thread allocations per message.

## Smoke test in the game

The client has a throwaway smoke test (`Client/NetSmokeTest.cs`): it creates or joins a room,
exchanges a counter the host echoes, logs `[net]` lines to stdout or the browser console and
shows a panel in the bottom-left corner.

```sh
dotnet run --project Server/LabGame.Relay.csproj -- --port 5000          # terminal 1
dotnet bin/Debug/net10.0/LabGame.dll --relay ws://localhost:5000/ws       # terminal 2: hosts, prints the room code
dotnet bin/Debug/net10.0/LabGame.dll --relay ws://localhost:5000/ws --join kxqpt
```

In the browser (Debug web build served as in `../README.md`):
`http://localhost:8080/?relay=ws://localhost:5000/ws` hosts and
`http://localhost:8080/?relay=ws://localhost:5000/ws&join=KXQPT` joins.

## Docker

```sh
docker build -f Server/Dockerfile -t labgame-relay .     # context is Games/LabGame: the image needs Net/ too
docker run --rm -p 8080:8080 labgame-relay
```

`Server/Dockerfile.dockerignore` keeps the context to `Net/` and `Server/`. The container
listens on `$PORT` (8080 by default), runs as the image's non-root `app` user and needs no
volume.

## Hosting it publicly

- **TLS.** A page served over https may only open `wss://` sockets, so the public relay URL
  is `wss://relay.example.com/ws`. The relay itself speaks plain HTTP. TLS ends in front of
  it: a reverse proxy (Caddy does certificates by itself:
  `relay.example.com { reverse_proxy localhost:8080 }`; nginx needs `proxy_http_version 1.1`
  and the `Upgrade`/`Connection` headers), or the platform's HTTPS front door (Fly.io,
  Render, Railway, Cloud Run, Azure Container Apps all pass WebSockets through). The game
  just gets the `wss://` URL. Desktop builds may use `ws://` or `wss://`.
- **Proxy timeouts.** The relay sends a heartbeat to every connection after 5 s of silence
  and expects one at least every 30 s, so any proxy idle timeout of 15 s or more is safe.
  Turn off response buffering for `/ws` if the proxy has it.
- **One instance.** Rooms live in one process's memory. Scale up, not out; or route by room
  code to a fixed instance if it ever has to grow.
- **Health checks.** Point them at `/health` (HTTP 200, plain text).
- **Per-IP limits** are not in the relay: behind a proxy every connection comes from the
  proxy's address. Put connection-rate limits per client IP in the proxy (Caddy rate-limit
  module, nginx `limit_conn`/`limit_req`) or the platform's firewall.
- **Memory.** About 1 GB covers the defaults' worst case (1000 connections that all stall
  with a full 1.1 MB outbox); a normal room uses a few hundred KB.

## Limits (`Server/RelayOptions.cs`)

| Limit | Default | On breach |
| --- | --- | --- |
| Rooms | 250 | `ServerFull` close |
| Connections | 1000 | `ServerFull` close (Kestrel refuses above +50) |
| Peers per room | host + 3 | `RoomFull` close |
| Message payload | 64 KB (`RelayProtocol.MaxPayloadSize`) | `MessageTooLarge` close; the transports throw `ArgumentException` before sending |
| Handshake frame | 256 bytes | `MessageTooLarge` close |
| Handshake time | 10 s after connecting | `TimedOut` close |
| Idle | 30 s without any message (heartbeats count) | `TimedOut` close |
| Host rate | 240 msg/s and 512 KB/s, 2 s burst | `RateLimited` close |
| Peer rate | 120 msg/s and 64 KB/s, 2 s burst | `RateLimited` close |
| Outbox per connection | 512 messages or 1.1 MB unsent | `SlowConsumer` (connection aborted) |
| WebSocket ping | every 15 s, 15 s to answer | connection aborted |
| Malformed frame (text frame, unknown type, bad lengths, client-to-client, data before the handshake) | | `ProtocolError` close, sender only |

Closes carry WebSocket status 4000 + `DisconnectReason`, which the transport reports as the
disconnect reason. A peer closed for any reason reaches the host as `PeerLeft` with that
reason; when the host goes, its peers get `HostLeft` and the room code is freed.

A room code is one guess per WebSocket connection (a failed join closes it): 3.2 million
codes against at most 250 open rooms.
