# Remote play network library (`src/Plugin/Remote/`)

Makes the mod's local web server (TCP 26953 by default) reachable from the internet. Since 2026-12-08 the default is **Auto Relay**: the mod calls our relay at `play.ashmatonia.dev` (`RelayLink.cs`, `RelayGuest.cs`; plain words in `relay/README.md`, wire details in the relay section of `docs/protocol.md`). The older ways, following `docs/remote-design.md`, are still there as choices: router port opening with the Cloudflare quick tunnel as fallback (Auto), router only, tunnel only, and do-it-yourself port forwarding.

Plain .NET only: no Unity, game or BepInEx types. The same files compile into the plugin (net472), the tests (`tests/Remote`, net7.0) and the manual harness (`tools/remote-harness`). Namespace `Dd2CouchCoopPlus.Plugin.Remote`.

Status: wired into the plugin (`CoopBridge`, host panel). The tunnel helper is **no longer bundled** (see "Tunnel helper" below); the tunnel modes only work if the player installs cloudflared themselves.

## Rules every class follows

- `Start...()` returns immediately; work runs on a background thread; the caller polls a `Status`/`Result` property (an immutable snapshot, safe to read every frame from the Unity main thread).
- Nothing throws to the caller. Every network call has a timeout. `Stop()`/`RemoveAll()` are idempotent and return within about 3 seconds.
- Logging goes through an injected `Action<string>`. It is called from background threads (BepInEx's `ManualLogSource` is fine with that; Unity API calls are not).
- Text in `Step`, `Explanation` and `Warnings` is plain language meant to be shown to the player as is. `Detail` is technical and for the log only.

## What the plugin calls (the only class it needs)

```csharp
// once, e.g. in Awake
var options = new RemoteAccessOptions { Port = 26953, Mode = RemoteMode.Auto };
remote = RemoteAccess.CreateDefault(options,
    pluginFolder: Path.GetDirectoryName(Info.Location),   // folder holding the plugin DLL; helper\cloudflared.exe lives below it
    explicitHelperPath: configValueOrNull,
    pinnedHelperSha256: BuildInfo.HelperSha256,            // constant set by the packaging step; null/"" in dev builds
    log: s => Logger.LogInfo("[remote] " + s));

remote.Start();                    // host flips the switch on
RemoteStatus s = remote.Status;    // poll from Update/OnGUI
remote.Stop();                     // switch off, AND from OnApplicationQuit and OnDestroy
remote.UseManualAddress(host, port); // "use my forwarded port" / typed address; returns false if the text is not a plain host
```

`RemoteStatus` fields:

| Field | Meaning |
|---|---|
| `Phase` | `Off`, `Working`, `On`, `Failed` |
| `Step` | Current step while working, result when on, reason when failed |
| `Method` | `DirectUpnp`, `DirectNatPmp`, `Tunnel`, `Manual`, `None` |
| `AllowedHosts` | Exact `Host` header values the web server must accept in addition to its local ones, e.g. `93.184.216.34:26953` or `name.trycloudflare.com`. Empty unless `On`. |
| `AllowedOrigins` | Exact `Origin` values, e.g. `http://93.184.216.34:26953` or `https://name.trycloudflare.com`. Empty unless `On`. |
| `BaseUrl` | Link/QR base with a trailing `/` and no secret. The caller appends `#k=<key>`. Null unless `On`. |
| `Warnings` | Sentences to show while on (home address visible, could not confirm reachability, tunnel goes through Cloudflare, ...) |
| `Reachability` | `NotTested`, `Inconclusive`, `LooksReachable` (see below) |
| `Instructions` | Port-forwarding steps (title + ordered sentences); filled in Manual mode and whenever `Failed` |
| `HelperMissing`, `HelperTampered` | Why the tunnel could not be used |
| `LanAddress`, `Port`, `PublicAddress`, `PublicPort` | For the panel and the manual instructions |

Integrator duties:

1. Each time `Status` changes, replace the web server's remote allow-list with `AllowedHosts`/`AllowedOrigins`. They are empty in every phase but `On`, so stopping or failing clears them.
2. Call `Stop()` from `OnApplicationQuit` **and** `OnDestroy`. The library also hooks `AppDomain.ProcessExit` as a backstop, but that is not reliable inside Unity.
3. `Start()` is a no-op while already started; after a `Failed` it retries from scratch. To change mode: `Stop()`, set `Options.Mode`, `Start()`.
4. When served through the tunnel the page arrives over `https`, so it must use `wss:`; all tunnel traffic reaches the server from loopback, so loopback must not be treated as trusted (see the design note).
5. The Windows firewall must allow inbound TCP on the port for direct and manual methods (installer step, not this library). The tunnel needs no inbound rule.

## Modes

- **Auto**: `PortMapper` and `PublicAddress` run together. Direct is accepted only if a mapping was created **and** the router's external address is a real public one **and** it does not contradict the STUN/web-lookup address. Otherwise the mapping is removed and `TunnelHelper` starts. If the address could not be cross-checked, direct is still accepted with a warning.
- **DirectOnly**: as above without the tunnel; failure gives the reason plus the manual instructions.
- **TunnelOnly**: never talks to the router. Needs a cloudflared the player installed.
- **Relay**: no router, no helper. The mod calls the relay and keeps the line open; the status turns `On` with the relay's host and origin as the allow-list. If the relay drops, it keeps trying by itself with the same link. With no relay address set it turns `Failed` with `RemoteAccess.NoRelayAddress` (it no longer falls back to anything).
- **Manual**: changes nothing on the network. Looks up the public address (STUN/web lookup only), and turns on with the typed host/port or, if none was typed, the detected address and the local port. Always carries the instructions and the "could not confirm" warning.

## Connection ways side by side (`RemoteRoutes.cs`, since 2026-12-09)

Ashmata's decision (2026-12-09): keep every connection option available as long as they don't interfere, each switched on or off on its own for testing.

**Before:** one `RemoteAccess` ran one mode at a time. The mode came from the settings entry "How to connect" (`CoopBridge.BindSettings`), the F8 panel arrows stepped through Relay / Auto / DirectOnly / TunnelOnly / Manual (only while off or failed), and Start ran the chosen one. Auto chained router then tunnel. An empty "Relay address" quietly turned Relay into TunnelOnly.

**Now:** `RemoteRoutes` owns one `RemoteAccess` per way (`RemoteRoute.Relay` → mode Relay, `Router` → DirectOnly, `OwnPort` → Manual, `Tunnel` → TunnelOnly). Each has its own `PortMapper` and `TunnelHelper`, so stopping one never removes another's router mapping or kills another's helper. Same Wi-Fi is the web server's `MiniServer.AllowHomeNetwork`.

| Setting (section "Remote play") | Default | What it does |
|---|---|---|
| Same Wi-Fi | on | Off = requests naming this PC's home-network address are refused; 127.0.0.1/localhost and the internet allow-list still work. The home link is hidden. |
| Use Auto Relay | on | The relay way. Needs "Relay address" (default `https://play.ashmatonia.dev/`). |
| Use the router (UPnP or NAT-PMP) | off | Router port mapping only; never falls back to the tunnel. |
| Use my own port forward | off | Manual mode with "My public address". |
| Use the Cloudflare tunnel | off | Player-installed cloudflared only. |
| Tunnel program | empty | Explicit path to cloudflared.exe (not hash-checked: the player's own copy). |
| Link shown | Relay | Which way's link and QR code the panel shows. The panel arrows change it. |
| How to connect | Relay | Old setting. Any other value is turned into the switches once (Auto = router + tunnel both on), then set back to Relay. |

Rules the code keeps (tests: `tests/Remote/RemoteRoutesTests.cs`, `tests/Bridge/RemotePanelTests.cs`, `tests/Bridge/HomeNetworkSwitchTests.cs`):

- **Start** starts every switched-on way that is not already starting or on (so it is also "Try again" for failed ones). **Stop** stops all. A switch flipped while playing starts or stops that way only.
- **No quiet switching.** A way that cannot work (no relay address, no cloudflared, router refuses) shows its own reason and the others keep running. No way switched on = `Failed` with `RemoteRoutes.NoneOn`. Nothing is started in a failed way's place.
- **Allow-list** = union of the hosts and origins of every way that is `On`. **PIN** stays on while remote play is wanted and not every way has failed.
- **The link and QR code** come from the way named by "Link shown" and nothing else. If that way is not on, the panel shows no internet link and says why (`RemotePanelModel.ShownNote`).
- The overall phase is `On` if any way is on, `Working` if any is still starting, else `Failed` with every reason listed.

How a guest came in: the bridge hands the hub every host name of every way that is on (`RemotePanelPresenter.RouteHosts` → `CoopHub.SetRouteHosts`), and the hub labels each guest by the Host it used: "internet (relay)", "internet (tunnel)", "internet (router)", "internet (own port forward)"; same Wi-Fi stays "home network". The address must fit (relay/tunnel only for forwarded loopback guests, router/own port only for direct internet ones). Router and own port forward on one identical address read "internet (direct)". Words only. Router and own port forward use the same local port: if the host forwarded that same external port by hand, the router's UPnP request may clash with it on the router.

Reachability: the only self-test is a connection to our own public address from inside ("hairpin"). Many routers cannot do that, so a failure is reported as `Inconclusive` with the warning "Could not confirm that the port is reachable; ask your friend to try the link." It never causes `Failed`. No third-party port-checking site is contacted.

## Parts

| Class | File | What it does |
|---|---|---|
| `RemoteAccess` | `RemoteAccess.cs` | Coordinator described above; while on, renews the router lease and notices a lost mapping or a dead helper (status becomes `Failed`). |
| `PortMapper` | `PortMapper.cs`, `Ssdp.cs`, `UpnpIgd.cs`, `NatPmp.cs` | UPnP IGD: SSDP search on every IPv4 interface (IGD:1/2, WANIPConnection:1/2, WANPPPConnection:1; 3 s), description fetch (max 256 KB), `GetExternalIPAddress`, `AddPortMapping` (TCP, lease 3600 s, description `DD2 Couch Co-op+`), `GetSpecificPortMappingEntry` to verify, `DeletePortMapping`. Error 718: tries up to 4 next ports. Error 725: retries with a permanent lease and marks `Permanent`. Then NAT-PMP against the default gateway. Renews at half the lease. `RemoveAll()` removes the mapping. PCP is not implemented. |
| `PublicAddress` | `PublicAddress.cs`, `Stun.cs` | STUN binding request (primary) plus an HTTPS plain-text lookup (cross-check) behind `IPublicIpLookup`. `CompareWithRouter()` gives `Match`/`Mismatch`/`Unknown`. |
| `RelayLink`, `RelayGuest` | `RelayLink.cs`, `RelayGuest.cs` | The line to the relay; for each guest there, a connection to our own web server on this PC. |
| `TunnelHelper` | `TunnelHelper.cs`, `HelperLocator.cs`, `ProcessRunner.cs` | Finds, verifies, starts, watches and stops cloudflared (tunnel modes only; not bundled since 2026-12-08). |
| `PortForwardInstructions` | `PortForwardInstructions.cs` | Generic steps with the PC's address, TCP and the port filled in. No vendor wording. |
| `AddressClassifier` | `AddressClassifier.cs` | `Public` / `PrivateRange` (double NAT) / `CarrierGradeNat` (100.64.0.0/10) / `Unknown`; strict IPv4 parsing. |
| `SocketHttpTransport`, `TinyXml` | `NetAbstractions.cs`, `TinyXml.cs` | Small raw-socket HTTP client (IP-literal hosts only, no DNS, no redirects, size and time limits) and a small defensive XML reader (no DTDs, bounded depth and size). Hand-rolled so the plugin needs no extra assembly references. |

Safety limits on router traffic: a router's description and control addresses must be plain `http`, an IPv4 literal in a home-network range, on the same subnet as the interface that discovered it. Anything else is ignored without a request being sent.

Everything touching the network sits behind a small interface (`INetworkInfo`, `ISsdpTransport`, `IHttpTransport`, `INatPmpTransport`, `IPublicIpLookup`, `IProcessRunner`) so tests script a fake router, gateway, metrics page and helper process.

## Tunnel helper

**History:** from 2026-12-06 the helper was bundled with the mod. Since 2026-12-08 it is **not** in the package (`tools/package/package.sh`); the relay took its place. The code below still runs when a player picks a tunnel mode and has cloudflared installed. Nothing is downloaded. `IHelperFetcher` / `NotAvailableHelperFetcher` in `HelperLocator.cs` are an unused extension point with no download code.

- Lookup order: `<plugin folder>\helper\cloudflared.exe` (the old bundled place; still hash-checked against `CoopBridge.HelperSha256`, the 2026.11.2 release), then the explicit path setting, then `%ProgramFiles(x86)%\cloudflared`, `%ProgramFiles%\cloudflared`, the WinGet links folder and `PATH`.
- Integrity: a helper in the old bundled place is hashed (SHA-256) before every start and compared with the pinned value. Mismatch: it is not run, and the player sees `TunnelHelper.TamperedText` (take it out of that folder and install cloudflared the normal way). Since nothing is bundled any more, the pin rejects **every** other cloudflared build put in that folder, including newer official ones; it was kept on purpose so a swapped file in the mod's own folder is still never run. Copies installed the normal way (Program Files, WinGet, PATH) or named in "Tunnel program" are not pinned. A null/empty pinned hash means "not configured": it runs and a warning is logged (development builds). Hashing happens on the worker thread and is cached per path + size + last-write time. A helper found through the explicit path or on the system is the player's own install and is not hash-checked (logged).
- Command: `cloudflared tunnel --config "<empty file in a private temp folder>" --no-autoupdate --url http://127.0.0.1:<port> --metrics 127.0.0.1:<first free port in 20241-20299>`. The empty config is what keeps a player's own `~/.cloudflared/config.yml` out of it. No window; output captured (last 200 lines via `RecentLog()`). The command line is never logged.
- Address: polls `/quicktunnel` on the metrics port for up to 30 s, accepts only `^[a-z0-9-]+\.trycloudflare\.com` (whole string), falls back to the `https://….trycloudflare.com` line in the helper's log. It then waits for `/ready` (or a "Registered tunnel connection" log line) so the link is not shown before the tunnel is connected.
- If no address or connection arrives and the log points at blocked UDP/QUIC (or an address was issued but never connected), it retries once with `--protocol http2`.
- Lifetime: on Windows the child is put in a Job Object with kill-on-close, so it dies with the game even on a crash. If that fails, exit handlers are used instead, `Containment` reads `exit-handler`, and the status carries a warning. `Stop()` kills it and deletes the temp config. A helper that dies later is reported as "The tunnel helper stopped unexpectedly."

### What the packaging step used to do (history, until 2026-12-08)

1. Put the official cloudflared **Windows amd64** release binary in the mod's `helper/` folder as `cloudflared.exe` (official asset pattern: `HelperRelease.UrlFor(version)`, i.e. `https://github.com/cloudflare/cloudflared/releases/download/<version>/cloudflared-windows-amd64.exe`).
2. Set the pinned version and the pinned SHA-256 of exactly that file as build constants and pass the hash as `pinnedHelperSha256` (and the version as `TunnelOptions.PinnedVersion` if shown). Take the hash from the official release, not from a file of unknown origin.
3. Include cloudflared's licence notice with the mod. We believe it is Apache-2.0: **to be verified at release time**, together with any NOTICE file requirement.
4. Check the download size impact (the installed 2026.11.2 build is about 53 MB) and how antivirus tools react to a bundled tunnelling program.

For reference only: the copy installed on the development PC reports `cloudflared version 2026.11.2`. Its hash is deliberately not recorded here as the pin, because it has not been compared with the official release.

## Tests and manual harness

```
DOTNET="/mnt/c/Program Files/dotnet/dotnet.exe"
"$DOTNET" test "$(wslpath -w tests/Remote/Dd2CouchCoopPlus.Remote.Tests.csproj)" -nologo
"$DOTNET" run --project "$(wslpath -w tools/remote-harness/RemoteHarness.csproj)" -- live [path\to\cloudflared.exe]
```

`live` is read-only: lists interfaces, SSDP search plus `GetExternalIPAddress`, NAT-PMP address request, one STUN query, helper lookup with `--version` and hash. It opens no port and starts no tunnel.

`run auto|direct|tunnel|manual --allow-network-changes [port]` drives the real coordinator and **may open a router port or start a tunnel**. Use only with the owner's go-ahead.

Result of `live` on the development PC, 2026-12-06: no UPnP gateway answered on either interface; no NAT-PMP answer from the default gateway; STUN returned a public address in 72 ms; `cloudflared version 2026.11.2` found and ran. So on this network Auto would go straight to the tunnel.

## Things that may differ inside the game (Unity 2022.3 Mono)

Only desktop .NET 7 has run this code so far. To check on first in-game run:

- **HTTPS lookup** (`HttpsTextIpLookup`, `HttpWebRequest`): Unity's TLS layer may reject certificates or be missing. It is only a cross-check; on failure the result is simply "not confirmed". Swap in another `IPublicIpLookup` if needed.
- **`System.Diagnostics.Process`** with redirected output and `CreateNoWindow`: expected to work under Unity Mono on Windows, unverified. If the game was built with code stripping, parts of it could be missing; that would surface as "The tunnel helper could not be started."
- **Job Object P/Invoke**: uses `OpenProcess` by process id rather than `Process.Handle`, to avoid depending on Mono's handle type. If Steam or the game already runs inside a job that forbids nesting, containment falls back to exit handlers and a warning is shown.
- **`NetworkInterface`**: `IPv4Mask` is not implemented on some Mono builds; the code then assumes 255.255.255.0, which could wrongly refuse a router on a larger subnet (result: tunnel instead of direct).
- **`Task.Run` and the thread pool**: used for short parallel waits. No `async/await`, no synchronisation context.
- **Multicast send per interface** (SSDP): relies on binding to the interface address plus the `MulticastInterface` option; behaviour on multi-adapter PCs under Mono is unverified.
- **`AppDomain.ProcessExit`**: often not raised by Unity; hence duty 2 above.
- **`Regex`, `SHA256`, `RandomNumberGenerator`, sockets**: standard, expected fine.

## Known limits

- IPv4 only. No PCP. No IPv6 direct path.
- A router that silently accepts a mapping but drops traffic cannot be detected from inside; hence the warning rather than a false "reachable".
- If the game is killed while a router mapping exists, the mapping stays until its lease ends (1 hour), or forever on routers that only accept permanent mappings; the player would have to remove it in the router. `Stop()` on a normal exit removes it.
- If removal cannot be confirmed within 3 seconds, `PortMapper.Result.RemovalConfirmed` is false and the explanation says what to do.
- Quick tunnels (tunnel modes only) are a free Cloudflare service described as for testing, with no uptime promise; the address changes on every start.
