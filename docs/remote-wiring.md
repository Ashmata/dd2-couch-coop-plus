# Wiring remote play and protocol version 3 into `CoopBridge.cs`

For the builder who edits `src/Plugin/Coop/CoopBridge.cs` (and the host panel). Everything below already exists, is tested without the game (`tests/Bridge/RemoteTests.cs`, `tools/webhost-harness --selftest`), and compiles in the plugin today with the old wiring untouched. Until this task is done the game keeps using version 1 token links, and the build shows one warning in `CoopBridge.cs` (the old `MiniServer` constructor is marked obsolete): that warning is the to-do marker.

Background: `docs/protocol.md` (version 3 and its "Implementation notes (server, v3)"), `docs/sealed-channel.md`, `docs/remote-library.md`.

## 1. Server and hub (in `Start`, where both are made today)

Replace

```csharp
var server = new MiniServer(page, _session.SessionToken, s => Log("web: " + s));
var hub = new CoopHub(...);
server.OnClientConnected += hub.NetConnected;
server.OnText += hub.NetText;
server.OnClientClosed += hub.NetClosed;
```

with

```csharp
var server = new MiniServer(page, s => Log("web: " + s));   // no token: /ws?t=... can never be accepted
var hub = new CoopHub(...);                                  // unchanged arguments; it makes this launch's link key itself
HubServerLink.Wire(hub, server);                             // events + KnownKeyId + the version 1 switch
hub.AllowLegacyToken = false;
```

- `HubServerLink.Wire` (in `CoopHub.cs`) subscribes `OnClientOpened` / `OnText` / `OnClientClosed`, sets `server.KnownKeyId = hub.IsKnownKeyId` and `server.LegacyTokenAllowed = () => hub.AllowLegacyToken`. **Remove the three old `+=` lines**; do not keep both (a doubled `OnText` would feed every frame to the hub twice, and sealed connections would close on the second copy).
- `ServerTransport` stays as it is. The hub seals inside itself; the transport still carries plain strings.
- Nothing else in the frame loop changes: `hub.Pump()` also runs the 5-second hello timeout.

## 2. Links, QR and Copy link

The key goes in the fragment, never in the query. One call builds every link:

```csharp
string url = hub.BuildJoinUrl("http://" + c.Address + ":" + server.Port);   // -> http://192.168.1.20:26953/#k=<43 characters>
string local = hub.BuildJoinUrl("http://127.0.0.1:" + server.Port);
string remote = hub.BuildJoinUrl(remoteStatus.BaseUrl);                      // BaseUrl has a trailing slash; that is handled
```

- Use the result for `_urls`, the QR texture, the Copy link button and `RemotePanelModel.Link`. Remove both `"/?t=" + _session.SessionToken` concatenations.
- The link is the secret. Log it only where the token link is logged today (the `open http://...` lines at startup), or better, log `hub.KeyId` (safe, 11 characters) and stop logging full links. Never log `hub.KeyText` on its own.
- The link is about 14 characters longer than the old one. Check the QR still encodes (`QrMatrix.TryEncode`) for the longest case, a tunnel address (relay links are shorter).
- `hub.RotateKey()` makes a new key: every earlier link and QR stops working, sealed connections get `bye` and are closed, seats and device tokens survive (a player who opens the new link is back in the seat with no new Accept). Rebuild `_urls` and the QR afterwards. Suggested use: a "New link" button, and when remote play is switched **off** after having been on (the link was outside the house). Not needed on switching on.

## 3. Remote play: allow-list and PIN

Poll `remote.Status` in `Update` (it is an immutable snapshot). Whenever the reference changes:

```csharp
RemoteStatus s = _remote.Status;
if (!ReferenceEquals(s, _lastRemoteStatus))
{
    _lastRemoteStatus = s;
    _server.SetRemoteAllowList(s.AllowedHosts, s.AllowedOrigins);   // both empty unless Phase == On, so this also clears
    bool wanted = s.Phase == RemotePhase.Working || s.Phase == RemotePhase.On;   // PIN first, link second
    if (wanted && !_hub.PinRequired) _hub.SetPin(CoopHub.GeneratePin());
    if (!wanted && !_localPinSetting) _hub.SetPin(null);
    // rebuild the remote link: s.Phase == RemotePhase.On ? _hub.BuildJoinUrl(s.BaseUrl) : null
}
```

- `SetRemoteAllowList` is thread-safe and replaces the whole list; `ClearRemoteAllowList()` is the same as passing empty lists. Call it from `StopAll` too.
- PIN rule from the design: required while remote play is on; optional for local-only play (a setting, default off). The PIN must be on **before** the remote link is shown, hence `Working` in the snippet.
- Show `hub.Pin` on the host panel only. Never send it anywhere.
- `hub.JoinsPausedSeconds` > 0: show "Too many wrong PINs. New players can join again in N s." Seated players are not affected.
- `SetPin` with a different PIN restarts the wrong-PIN counting and ends a pause. `SetPin` returns false (and changes nothing) for anything but six digits, `null` or `""`.
- `remote.Stop()` from `OnApplicationQuit` and `OnDestroy`, as `docs/remote-library.md` says.

## 4. Accept prompt and connected devices

`Contracts.cs` was not this task's to change, so the extra facts come from two hub methods (main thread; each returns the same list object until something changes, so calling them every frame costs nothing):

```csharp
List<PendingDetail> waiting = hub.GetPendingDetails();   // Id, Name, How, From; same ids and order as hub.Panel.Pending
List<SeatDetail> seats = hub.GetSeatDetails();           // Seat, Name, IsHost, Connected, How, From, CanKick
```

- `How` is one of `this PC`, `home network`, `internet (direct)`, `internet (router)`, `internet (own port forward)`, `internet (relay)`, `internet (tunnel)`, `unknown` (`unknown` only for version 1 connections wired the old way).
- `From` is the whole address on the home network (`192.168.1.50`), the first half for internet addresses (`203.0.x.x`, `2001:db8:x:x`), `this PC`, `address not reported` (tunnel that named nobody), or `""`.
- Suggested Accept row: **Quinn** wants to join · internet (relay) · 198.51.x.x  [Accept] [Refuse]. For `internet (relay)` and `internet (tunnel)` the address is what the relay or tunnel reported; treat it as a hint, the PIN and the host knowing who they invited are the real check.
- Accept / Refuse stay `hub.ApprovePending(id)` / `hub.RejectPending(id)`.
- If the panel model should carry these instead, add `How` and `From` to `PanelPending` in `Contracts.cs` and fill them in `CoopHub.Derive()` from `GetPendingDetails()`; nothing else depends on the separate methods.

Kick (queue it with the other panel button presses so it runs in `Update`, not while drawing):

```csharp
hub.KickSeat(seat);                 // device gets "bye" and is closed; seat shows Away; the device MAY come back with its token
hub.KickSeat(seat, forget: true);   // its token is no longer honoured: PIN + Accept again
```

- Returns false for the host seat and for a seat that does not exist.
- **What "forget" does to the seat:** `forget: true` frees the seat (`Session.FreeSeat`): the old seat is gone, its heroes go to the host, and the device, once accepted again, gets a clean seat (often the same number). Suggested labels: "Disconnect" (`forget: false`, the device may come back to its seat) and "Remove a player" (`forget: true`).
- A plain kick does not keep anybody out who still has the link and their token. To shut a link out for good: `hub.RotateKey()`.

## 5. Things the page builder needs from the same change

- `GET /` now carries `Content-Security-Policy: default-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data:; connect-src 'self' ws: wss:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'`. Checked against the current page by reading it (no external files, no `eval`, no string timers, no `fetch`, WebSocket to `location.host` only), not in a browser. What it forbids: fonts or media from `data:` or other sites, `eval` / `new Function` / `setTimeout("text")`, `<form action>`, being framed. Constant: `MiniServer.PageCsp`.
- Server behaviour the page can rely on is listed in `docs/protocol.md`, "Implementation notes (server, v3)".

## 6. After wiring: checks

```
tools/build.sh                                   # 0 errors, and the CS0618 warning in CoopBridge.cs is gone
"$DOTNET" test "$(wslpath -w tests/Bridge/Dd2CouchCoopPlus.Bridge.Tests.csproj)" -nologo
"$DOTNET" run --project "$(wslpath -w tools/webhost-harness/WebHostHarness.csproj)" -- --selftest
```

Then, in the game (needs the page that speaks version 3): the QR opens the page and the page connects; an old `?t=` link shows the page but cannot connect; the PIN appears when remote play is switched on; Accept shows where the device is coming from; Disconnect drops a phone and it can return.

Once nothing uses version 1 any more: `AllowLegacyToken`, `LegacyTokenAllowed`, the obsolete `MiniServer` constructor, `CoopHub.NetConnected(int)` and the `_session.SessionToken` argument in `Hello` can be removed in a later tidy-up. `ExperimentSession.cs` / `WebHost.cs` (the old connection experiment, used by the harness) still use them.

## Router and own port forward

Status (2026-12-10, `wt/sturdy`): built and tested outside the game (`tests/Remote/PortClashTests`).

Both ways can end up on the same outside port (the router way asks for the game's port first; an own forward usually
uses it too). Then the two links are the same, and switching the router way off deletes "its" mapping, which on some
routers also deletes the forward the host made by hand. So the two never share a port:

- **Router way starts while the own port forward is switched on:** it never asks for that port (UPnP skips it, NAT-PMP
  suggests the next one and hands back a lease the router gives on it anyway) and says so in its warnings: "Port 26953
  is your own port forward, so the router opened port 26954 for this way instead. Both links work."
  (`RemoteRoutes.AvoidFor`, `PortMapperOptions.AvoidExternalPort`, `RemoteAccess.WarnSkippedOwnPort`).
- **Own port forward starts while the router way already holds its port:** it does not start, shows
  `RemoteRoutes.OwnPortClash` as its reason, and the router way keeps running. Switching the router way off and
  pressing Try again starts it.
- The own forward's port is the one typed under "My public address" (`host:port`), else the game's port
  (`RemoteRoutes.OwnPortExternal`, set by `CoopBridge`).
