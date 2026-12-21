# Remote play network library (`src/Plugin/Remote/`)

Makes the mod's local web server (TCP 26953 by default) reachable from the internet. Since 2026-12-08 the default is **Auto Relay**: the mod calls our relay at `play.ashmatonia.dev` (`RelayLink.cs`, `RelayGuest.cs`; plain words in `relay/README.md`, wire details in the relay section of `docs/protocol.md`). Two older ways, following `docs/remote-design.md`, are still there, off by default and under "Advanced" on the panel: router port opening (UPnP or NAT-PMP port mapping) and do-it-yourself port forwarding (manual TCP port forwarding). The Cloudflare quick tunnel, and the Auto mode that fell back to it, were removed from the mod on 2026-12-21 for the 1.0.2 release (Ashmata's decision); the removed files are kept outside the repository, not deleted.

Plain .NET only: no Unity, game or BepInEx types. The same files compile into the plugin (net472), the tests (`tests/Remote`, net7.0) and the manual harness (`tools/remote-harness`). Namespace `Dd2CouchCoopPlus.Plugin.Remote`.

Status: wired into the plugin (`CoopBridge`, host panel). Auto Relay is tested end to end; the two direct ways have had no real test against a router or over a forwarded port and are marked untested on the panel.

## Rules every class follows

- `Start...()` returns immediately; work runs on a background thread; the caller polls a `Status`/`Result` property (an immutable snapshot, safe to read every frame from the Unity main thread).
- Nothing throws to the caller. Every network call has a timeout. `Stop()`/`RemoveAll()` are idempotent and return within about 3 seconds.
- Logging goes through an injected `Action<string>`. It is called from background threads (BepInEx's `ManualLogSource` is fine with that; Unity API calls are not).
- Text in `Step`, `Explanation` and `Warnings` is plain language meant to be shown to the player as is. `Detail` is technical and for the log only.

## What the plugin calls

One `RemoteAccess` runs one way. The plugin makes one per way through `RemoteRoutes` (see "Connection ways side by side").

```csharp
// once per way, e.g. in Awake
var options = new RemoteAccessOptions { Port = 26953, Mode = RemoteMode.Relay, Relay = () => new RelayLink(...) };
remote = RemoteAccess.CreateDefault(options, log: s => Logger.LogInfo("[remote] " + s));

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
| `Method` | `Relay`, `DirectUpnp`, `DirectNatPmp`, `Manual`, `None` |
| `AllowedHosts` | Exact `Host` header values the web server must accept in addition to its local ones, e.g. `play.ashmatonia.dev` or `93.184.216.34:26953`. Empty unless `On`. |
| `AllowedOrigins` | Exact `Origin` values, e.g. `https://play.ashmatonia.dev` or `http://93.184.216.34:26953`. Empty unless `On`. |
| `BaseUrl` | Link/QR base with a trailing `/` and no secret. The caller appends `#k=<key>`. Null unless `On`. |
| `Warnings` | Sentences to show while on (home address visible, the direct link is not encrypted by the browser, could not confirm reachability, the relay is not answering, ...) |
| `Reachability` | `NotTested`, `Inconclusive`, `LooksReachable` (see below) |
| `Instructions` | Port-forwarding steps (title + ordered sentences); filled in Manual mode and whenever `Failed` |
| `LanAddress`, `Port`, `PublicAddress`, `PublicPort` | For the panel and the manual instructions |

Integrator duties:

1. Each time `Status` changes, replace the web server's remote allow-list with `AllowedHosts`/`AllowedOrigins`. They are empty in every phase but `On`, so stopping or failing clears them.
2. Call `Stop()` from `OnApplicationQuit` **and** `OnDestroy`. The library also hooks `AppDomain.ProcessExit` as a backstop, but that is not reliable inside Unity.
3. `Start()` is a no-op while already started; after a `Failed` it retries from scratch. To change mode: `Stop()`, set `Options.Mode`, `Start()`.
4. Through the relay the page arrives over `https`, so it uses `wss:`; every relay guest reaches the server from loopback (the mod's own line to the relay), so loopback must not be treated as trusted (see the design note).
5. The Windows firewall must allow inbound TCP on the port for the router way and the own port forward (installer step, not this library). The relay needs no inbound rule.

## Modes

- **Relay** (the default): no router, no port opened. The mod calls the relay and keeps the line open; the status turns `On` with the relay's host and origin as the allow-list. If the relay drops, it keeps trying by itself with the same link. With no relay address set it turns `Failed` with `RemoteAccess.NoRelayAddress` (it no longer falls back to anything).
- **DirectOnly** (the router way): `PortMapper` and `PublicAddress` run together. The way turns on only if a mapping was created **and** the router's external address is a real public one **and** it does not contradict the STUN/web-lookup address. Otherwise the mapping is removed and the way is `Failed` with the reason plus the manual instructions; nothing else is tried in its place. If the address could not be cross-checked, it still turns on, with a warning.
- **Manual** (the host's own port forward): changes nothing on the network. Looks up the public address (STUN/web lookup only), and turns on with the typed host/port or, if none was typed, the detected address and the local port. Always carries the instructions and the "could not confirm" warning.

## Connection ways side by side (`RemoteRoutes.cs`, since 2026-12-09)

Ashmata's decision (2026-12-09): keep every connection option available as long as they don't interfere, each switched on or off on its own for testing.

**Before:** one `RemoteAccess` ran one mode at a time. The mode came from the settings entry "How to connect" (`CoopBridge.BindSettings`), the F8 panel arrows stepped through Relay / Auto / DirectOnly / TunnelOnly / Manual (only while off or failed), and Start ran the chosen one. Auto chained router then tunnel. An empty "Relay address" quietly turned Relay into TunnelOnly. (Auto, TunnelOnly and the tunnel itself were removed on 2026-12-21.)

**Now:** `RemoteRoutes` owns one `RemoteAccess` per way (`RemoteRoute.Relay` → mode Relay, `Router` → DirectOnly, `OwnPort` → Manual). Each has its own `PortMapper` and relay line, so stopping one never removes another's router mapping or drops another's line. `RemoteRoutes.Direct` names the two ways that sit under "Advanced" on the panel. Same Wi-Fi is the web server's `MiniServer.AllowHomeNetwork`.

| Setting (section "Remote play") | Default | What it does |
|---|---|---|
| Same Wi-Fi | on | Off = requests naming this PC's home-network address are refused; 127.0.0.1/localhost and the internet allow-list still work. The home link is hidden. |
| Use Auto Relay | on | The relay way. Needs "Relay address" (default `https://play.ashmatonia.dev/`). |
| Use the router (UPnP or NAT-PMP) | off | Advanced, untested. Router port mapping only; nothing is tried in its place. |
| Use my own port forward | off | Advanced, untested. Manual mode with "My public address". |
| Link shown | Relay | Which way's link and QR code the panel and the invite show: `Relay`, `Router` or `OwnPort`. "Invite link from" on the panel changes it. Anything else counts as Relay. |
| How to connect | Relay | Old setting, kept as a plain word. `DirectOnly` or `Manual` is turned into the matching switch once; `Auto` or `TunnelOnly` becomes Auto Relay alone. Then it is set back to Relay. |

**A settings file from 1.0.1 or earlier** (`RemoteRoutes.FromSaved`, tests in `tests/Remote/RemoteRoutesTests.cs`). The entries "Use the Cloudflare tunnel" and "Tunnel program" are no longer read (BepInEx keeps unknown lines in the file as they are); nothing is switched on in their place.

| The file said | After loading |
|---|---|
| Only the tunnel on | No way is on. Start says "No way to connect over the internet is switched on…" (`RemoteRoutes.NoneOn`) and the host turns one on. |
| Tunnel and relay on | Auto Relay on, as before; nothing else. |
| Link shown = Tunnel | Link shown = Relay (also written back to the file). |
| How to connect = Auto or TunnelOnly | Auto Relay on, both direct ways off, link shown = Relay. |
| How to connect = DirectOnly or Manual | That one direct way on, as the host had picked, and its link shown. On the panel it is named under the closed "Advanced" fold. |

Rules the code keeps (tests: `tests/Remote/RemoteRoutesTests.cs`, `tests/Bridge/RemotePanelTests.cs`, `tests/Bridge/HomeNetworkSwitchTests.cs`):

- **Start** starts every switched-on way that is not already starting or on (so it is also "Try again" for failed ones). **Stop** stops all. A switch flipped while playing starts or stops that way only.
- **No quiet switching.** A way that cannot work (no relay address, router refuses) shows its own reason and the others keep running. No way switched on = `Failed` with `RemoteRoutes.NoneOn`. Nothing is started in a failed way's place.
- **Allow-list** = union of the hosts and origins of every way that is `On`.
- **The link and QR code** come from the way named by "Link shown" and nothing else. If that way is not on, the panel shows no internet link and says why (`RemotePanelModel.ShownNote`). Switching a way on or off never changes "Link shown"; only the host's "Invite link from" does.
- The overall phase is `On` if any way is on, `Working` if any is still starting, else `Failed` with every reason listed.

How a guest came in: the bridge hands the hub every host name of every way that is on (`RemotePanelPresenter.RouteHosts` → `CoopHub.SetRouteHosts`), and the hub labels each guest by the Host it used: "internet (relay)", "internet (router)", "internet (own port forward)"; same Wi-Fi stays "home network". The address must fit (relay only for forwarded loopback guests, router/own port only for direct internet ones). A forwarded loopback guest under a name no way gave (a reverse proxy of the host's own on this PC) reads "internet (proxy)". Router and own port forward on one identical address read "internet (direct)". Words only. Router and own port forward use the same local port: if the host forwarded that same external port by hand, the router's UPnP request may clash with it on the router.

Reachability: the only self-test is a connection to our own public address from inside ("hairpin"). Many routers cannot do that, so a failure is reported as `Inconclusive` with the warning "Could not confirm that the port is reachable; ask your friend to try the link." It never causes `Failed`. No third-party port-checking site is contacted.

## Parts

| Class | File | What it does |
|---|---|---|
| `RemoteAccess` | `RemoteAccess.cs` | Coordinator described above; while on through the router, renews the lease and notices a lost mapping (status becomes `Failed`). |
| `PortMapper` | `PortMapper.cs`, `Ssdp.cs`, `UpnpIgd.cs`, `NatPmp.cs` | UPnP IGD: SSDP search on every IPv4 interface (IGD:1/2, WANIPConnection:1/2, WANPPPConnection:1; 3 s), description fetch (max 256 KB), `GetExternalIPAddress`, `AddPortMapping` (TCP, lease 3600 s, description `DD2 Couch Co-op+`), `GetSpecificPortMappingEntry` to verify, `DeletePortMapping`. Error 718: tries up to 4 next ports. Error 725: retries with a permanent lease and marks `Permanent`. Then NAT-PMP against the default gateway. Renews at half the lease. `RemoveAll()` removes the mapping. PCP is not implemented. |
| `PublicAddress` | `PublicAddress.cs`, `Stun.cs` | STUN binding request (primary) plus an HTTPS plain-text lookup (cross-check) behind `IPublicIpLookup`. `CompareWithRouter()` gives `Match`/`Mismatch`/`Unknown`. |
| `RelayLink`, `RelayGuest` | `RelayLink.cs`, `RelayGuest.cs` | The line to the relay; for each guest there, a connection to our own web server on this PC. |
| `WindowsJob` | `WindowsJob.cs` | A Windows job object with kill-on-close. Not used by remote play any more: the screen share's browser window (`Coop/ShareBrowser.cs`) is tied to the game with it. |
| `PortForwardInstructions` | `PortForwardInstructions.cs` | Generic steps with the PC's address, TCP and the port filled in. No vendor wording. |
| `AddressClassifier` | `AddressClassifier.cs` | `Public` / `PrivateRange` (double NAT) / `CarrierGradeNat` (100.64.0.0/10) / `Unknown`; strict IPv4 parsing. |
| `SocketHttpTransport`, `TinyXml` | `NetAbstractions.cs`, `TinyXml.cs` | Small raw-socket HTTP client (IP-literal hosts only, no DNS, no redirects, size and time limits) and a small defensive XML reader (no DTDs, bounded depth and size). Hand-rolled so the plugin needs no extra assembly references. |

Safety limits on router traffic: a router's description and control addresses must be plain `http`, an IPv4 literal in a home-network range, on the same subnet as the interface that discovered it. Anything else is ignored without a request being sent.

Everything touching the network sits behind a small interface (`INetworkInfo`, `ISsdpTransport`, `IHttpTransport`, `INatPmpTransport`, `IPublicIpLookup`) so tests script a fake router and gateway.

## Tests and manual harness

```
DOTNET="/mnt/c/Program Files/dotnet/dotnet.exe"
"$DOTNET" test "$(wslpath -w tests/Remote/Dd2CouchCoopPlus.Remote.Tests.csproj)" -nologo
"$DOTNET" run --project "$(wslpath -w tools/remote-harness/RemoteHarness.csproj)" -- live
```

`live` is read-only: lists interfaces, SSDP search plus `GetExternalIPAddress`, NAT-PMP address request, one STUN query. It opens no port.

`run direct|manual --allow-network-changes [port]` drives the real coordinator for one direct way; `direct` **may open a router port**. Use only with the owner's go-ahead.

Result of `live` on the development PC, 2026-12-06: no UPnP gateway answered on either interface; no NAT-PMP answer from the default gateway; STUN returned a public address in 72 ms. So on this network the router way cannot work, which is one reason it has had no real test.

## Things that may differ inside the game (Unity 2022.3 Mono)

Only desktop .NET 7 has run this code so far. To check on first in-game run:

- **HTTPS lookup** (`HttpsTextIpLookup`, `HttpWebRequest`): Unity's TLS layer may reject certificates or be missing. It is only a cross-check; on failure the result is simply "not confirmed". Swap in another `IPublicIpLookup` if needed.
- **`NetworkInterface`**: `IPv4Mask` is not implemented on some Mono builds; the code then assumes 255.255.255.0, which could wrongly refuse a router on a larger subnet (result: the router way fails with its reason).
- **`Task.Run` and the thread pool**: used for short parallel waits. No `async/await`, no synchronisation context.
- **Multicast send per interface** (SSDP): relies on binding to the interface address plus the `MulticastInterface` option; behaviour on multi-adapter PCs under Mono is unverified.
- **`AppDomain.ProcessExit`**: often not raised by Unity; hence duty 2 above.
- **`Regex`, `SHA256`, `RandomNumberGenerator`, sockets**: standard, expected fine.

## Known limits

- IPv4 only. No PCP. No IPv6 direct path.
- A router that silently accepts a mapping but drops traffic cannot be detected from inside; hence the warning rather than a false "reachable".
- If the game is killed while a router mapping exists, the mapping stays until its lease ends (1 hour), or forever on routers that only accept permanent mappings; the player would have to remove it in the router. `Stop()` on a normal exit removes it.
- If removal cannot be confirmed within 3 seconds, `PortMapper.Result.RemovalConfirmed` is false and the explanation says what to do.
- On the two direct ways the phone page arrives over plain `http` from the host's PC, which the open port makes reachable from the internet; someone on the network path could change the page (`docs/sealed-channel.md`, "What this protects, and what it does not"). The relay is the only internet way with `https` and no open port. That is why the direct ways are off by default and sit under "Advanced" with a warning.
