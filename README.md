# RIVAL STATIONS

Competitive rival shops for *Probably Stolen*. 2–8 players run their own pawnshops
on one shared station: same customers, same market, same inspectors. Whoever
corners the station wins the week.

**Unofficial fan project. Not affiliated with Questing Goose Studio or tinyBuild.**

## How it plays

- Your shop is **your** vanilla save and **your** local sim — nothing in the
  shop loop is networked, so there are no in-shop desyncs.
- Every morning (`OnWakingUp`), your client uploads a **summary** (cash, sales
  ledger, heat, stock fingerprint) to the station server and receives a
  **directive**: market shifts, customer allocation ("traffic"), bulletins,
  leaderboard.
- The server owns only *shared facts*: market price events, customer tug-of-war,
  cross-shop heat pressure, leaderboard, audit log.
- Offline shops are **frozen**, never punished: no event touches a shop whose
  owner isn't awake. On return you get catch-up bulletins in the native
  morning report.

## Architecture (v0.1 "FIRST CONTACT")

```
Station Server                Clients (each own shop)
ProbablyStolen.exe            vanilla sim + RivalStations client
-batchmode -nographics        ┌──────────────────────────────┐
  TcpListener :27700          │ OnWakingUpEarly → SUMMARY    │
  - station day arbitration   │ OnWakingUpLate  ← DIRECTIVE │
  - market StoreEvents        │ GetNormalCustomerCount()     │
  - traffic allocation        │   +postfix (traffic lever)   │
  - bulletins, leaderboard    │ AddNightLog(bulletins)       │
  - audit log                └──────────────────────────────┘
```

Sync heartbeat only — no realtime shop state. Full contract: `PROTOCOL.md`.

## Install

1. Copy this folder to `<game>/Mods/rival-stations` (or subscribe on Workshop
   once published) so it contains `manifest.xml` + `RivalStations.dll`.
2. In game: **Mods → Rival Stations → Activate**, approve the capability
   prompts (internet, Steam features, threads), restart.
3. To host the station, run `server/start-station.ps1` on a spare PC/account
   and share `IP:27700` with your rivals. To join, put the address in the mod
   config and just play.

## Files

```
manifest.xml            — mod manifest (capabilities: network, steam, steam-auth, threads, files)
PROTOCOL.md             — wire contract v1
src/
  RivalStationsMod.cs   — IMod entry, mode resolution (--rs-server vs client)
  StationServer.cs      — accept loop, sessions, arbitration, tug-of-war, audit
  StationClient.cs      — connect, heartbeat, directive intake, morning exchange
  Messages.cs           — all wire DTOs (JsonUtility-shaped)
  Patches.cs            — the ONE Harmony postfix (customer count ← traffic)
  Ui.cs                 — settings section + station panel (CustomUIBuilder)
  Wire.cs               — [len u32][JSON] frame codec + connection
  Support.cs            — logging, modData state, server config
  build.ps1             — compiles against the game's own Managed/ assemblies
server/
  start-station.ps1     — headless server launcher
```

## Status

- [x] Protocol v1 drafted (`PROTOCOL.md`)
- [x] Mod skeleton (IMod + client/server mode split)
- [x] Server: accept, sessions, summary→directive, tug-of-war, audit, persistence
- [x] Client: connect, hello, morning exchange, market bridge, bulletin intake
- [x] Harmony: 1 postfix, `GetNormalCustomerCount` (traffic lever)
- [ ] Compile pass against 0.46D (`src/build.ps1`) ← next milestone
- [ ] Two-shop playtest: hello → summary → directive round-trip
- [ ] Intel panel polish + chat UX
- [ ] v0.2: steam-auth verify (Steam Web API AuthenticateUserTicket)

## Roadmap

| Version | Vector |
|---|---|
| v0.1 | core loop: server, sync, market, leaderboard, intel panel |
| v0.2 | customer tug-of-war tuning + steam-auth identity |
| v0.3 | supply race (shared commissary/loot budgets) + cross-shop heat |
| v0.4 | rival-to-rival commerce (`EncodeItem`/`DecodeNodes` transfers) |
| v0.5 | catch-up ritual polish (assistant choice on return) |

## Known limits

- Server needs a Windows PC + signed-in Steam (headless game instance); host
  can't play on that account while serving.
- Game updates can break the single Harmony postfix and `GameVersions` is only
  a warning in the game's UI — pin `manifest.xml` per release.
- `steam-auth` verify via Steam Web API is v0.2; v0.1 trusts friend-group +
  public audit log.
