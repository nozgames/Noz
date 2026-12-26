# NoZ.Steam

Steam's networking for the engine: Valve's `steam_api` library through its flat C functions
(`steam_api_flat.h`), and a transport (`SteamTransport : INetTransport`) that carries the game's
packets over Steam's peer-to-peer sockets, through Valve's relay. It is written against the
Steamworks SDK 1.65, which a game brings itself (it is Valve's, and not in here).

No package. `SteamNative.Load` opens the library with `NativeLibrary.TryLoad` and looks up every
function it calls into unmanaged function pointers; a missing library, one that isn't Valve's, or
one without a function only means "Steam off", with the reason. The same code runs under Native
AOT. C++ `bool` is a `byte` here.

| File | What |
|------|------|
| `SteamNative.cs` | The 56 functions: start and stop (`SteamAPI_InitFlat`), manual dispatch, the seven interfaces (`SteamNetworkingSockets_SteamAPI_v013`, `SteamNetworkingUtils_SteamAPI_v004`, `SteamUser_v023`, `SteamFriends_v018`, `SteamMatchmaking_v009`, `SteamUtils_v011`, `SteamApps_v009`), sockets, relay, config values, friends, lobbies |
| `SteamLayout.cs` | Each struct's size and offsets on Windows (pack 8) and on a Mac (pack 4), `Current` the one in use. `SteamNetConnectionStatusChangedCallback_t`, `CallbackMsg_t`, `LobbyCreated_t`, `LobbyDataUpdate_t`, `LobbyKicked_t` and `PersonaStateChange_t` differ |
| `SteamApi.cs` | Starting (`Start`: the library, Steam, signed in, always relayed, the send rate, the connect time, the relay), why it is off (`OffKind`, `OffReason`), the callbacks each frame (`RunCallbacks`), the transports it hands them to, stopping (`Shutdown`); `StandIn`, a fake Steam in its place for tests and diagnostics |
| `SteamGame.cs` | What every game does with it: whether to start (`Wanted`: `--steam on\|off`, no app id, an agent's run), `Start` where `steam_appid.txt` is, how it stands for a screen (`SteamState`), a log line a peer every 30 s (`LogPeers`) |
| `SteamNames.cs` | Players' names as a game's fonts can draw them, typed, from Steam or off the wire |
| `ISteamSocial.cs` | Friends, rich presence, lobbies, invites and the overlay as the game calls them, and the events that answer: an interface, so a stand-in can play Steam |
| `FakeSteamSocial.cs` | That stand-in: friends, lobbies and invites made up, for a game's tests and an agent's pictures |
| `SteamSocial.cs` | The same over Valve's library: its callbacks read into events, text as UTF-8 both ways without allocating |
| `ISteamSockets.cs` | What the transport calls of Steam's sockets, an interface so the tests' fake Steam (`tests/NoZ.Engine.Tests/Steam/FakeSteam.cs`) can stand in |
| `SteamTransport.cs` | The peer table (a SteamID to a connection handle), sending, receiving on a poll group, a connection's changes, the lost peers the server and client read (`TryGetLost`), closing a peer (`ClosePeer`) and closing in order (`Dispose`) |

## How a frame uses it

`SteamApi.RunCallbacks` runs once a frame before the server (the game calls it): Steam's own work,
then each callback in turn (`SteamAPI_ManualDispatch_GetNextCallback`), on this thread, with no
delegate. A connection's change (`SteamNetConnectionStatusChangedCallback_t`, 1221) goes to the
transport that owns it; the relay's status (1281) is kept for the log and a game's diagnostics.
Then the server and the client poll the transport like any other: `TryReceive` reads messages from
the poll group into their buffer and releases each, `Send` sends unreliable with no delay. Nothing
is allocated in a frame; a log line when a connection changes is the only text.

- **Listening** (`SteamApi.Listen(capacity)`): a P2P listen socket on virtual port 0. A request is
  first the game's to decide (`Admit`, with the SteamID Valve has proved: any reason but `None` refuses it),
  then accepted while there is room, refused with Steam end reason 1000 + `ServerFull` when there isn't;
  a second request from a SteamID already connected replaces the first, the old one handed to the
  server as lost (a rejoin after a crash).
- **Connecting** (`SteamApi.Connect(steamId)`): `ConnectP2P` to the host's SteamID; the client
  gives it 20 s (`NetClientConfig.SteamConnectTimeoutMs`), and so does Steam (`TimeoutInitial`).
- **A peer gone**: when Steam ends a connection the transport queues the address and our reason
  (`ReasonFor`: closed by the other side, its end reason 1000.. is ours, any other `PeerClosed`; a
  problem found here is `ConnectFailed` before it was ever connected, then `Timeout` for Steam's
  timeouts and `ConnectionProblem` for the rest). The server frees that player's slot at once, the client ends its session at once,
  instead of after 10 s of silence.
- **Closing**: `ClosePeer` closes with linger and our reason as Steam's end reason (1000 + reason),
  so the other side learns why even if our goodbyes are lost. `Dispose` closes every connection
  first, then the listen socket, then the poll group: a listen socket closed first would cut every
  player off without a word.
- **A peer without a slot**: `NetServer` looks at the peers (`TryGetPeer`) and closes one it refused after 1 s, when the refusal
  has been read, and one that never became a player after 30 s. So nobody holds a place who doesn't play.
- **Split packets**: each message sent is compared with the connection's `MTU_DataSize`; the count
  over it is `messagesSplit` in `query <inst> net` and `split` in the 30-s status lines.

## What a game adds

`SteamGame.Start(args, options, checkoutFile)` before the window, with its own app id in the options (0 while
it has none; the engine knows none) and, in a development build, the name of a file only its checkout has, so
that a run from there gets its `steam_appid.txt`. Each frame before the server `SteamApi.RunCallbacks`, its own
friends' page, `SteamGame.LogPeers`. `SteamApi.Listen` as one of the host's transports, `SteamApi.Connect` for a
`steam:<number>` address, `SteamApi.Shutdown` at quit, and Valve's library
(the SDK's `redistributable_bin/`) copied beside the program. The words for a `SteamState` are the
game's. What the friends of `FakeSteamSocial` say and open (`Person.Presence`, `SetLobby`) is in the game's own
language, so the game writes it.

## Tests

`tests/NoZ.Engine.Tests/Steam/`; the ones that need the SDK's own files are skipped without them:

- `SteamLayoutTests`: the tables against `steam_layout.cpp`'s output on both systems (committed,
  and compiled and run again with this system's compiler: MSVC on Windows, clang++ on a Mac);
  reading the status callback in both layouts; every reason Steam is off (no library, a Git LFS
  pointer, a library that isn't Valve's, each `SteamAPI_InitFlat` result); `steam:` addresses;
  Valve's library has every function the binding calls (loaded and let go, Steam never started).
- `SteamGameTests`: when it is started, from which folder, why it is off, names, the stand-in.
- `SteamSocialTests`: the friends and lobby callbacks read in both layouts, text cut between
  characters, `Admit`'s refusals heard by the player.
- `SteamTransportTests`: the transport against a fake Steam (`FakeSteam.cs`): accepting, refusing
  when full, replacing, sending and receiving, sends refused and split, the closing order, every
  end reason, a server and a client playing over it (a host that quits, a player who vanishes, a
  kick, a player who leaves, a host nobody answers for 20 s), and no allocation in steady play.
