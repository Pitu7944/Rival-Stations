<div align="center">

# 📡 RIVAL STATIONS

**Competitive rival shops for *Probably Stolen* — same customers, same market, same inspectors.** 🏪⚔️

2–8 players run their own pawnshops on one shared station. Every morning your
shop reports in, the station hands down the day's directive — and the
undercutting begins.

[![mod: Rival Stations](https://img.shields.io/badge/mod-Rival%20Stations-ff8866?style=flat-square)](https://github.com/Pitu7944/Rival-Stations)
[![game: Probably Stolen](https://img.shields.io/badge/game-Probably%20Stolen-9d76b8?style=flat-square)](https://store.steampowered.com/app/4348910)
[![net: TCP 27700](https://img.shields.io/badge/transport-TCP%20%C2%B7%2027700-informational?style=flat-square)](PROTOCOL.md)
[![players: 2–8](https://img.shields.io/badge/players-2%E2%80%938-blue?style=flat-square)](#-how-it-plays)
[![harmony: 1 patch](https://img.shields.io/badge/harmony-1%20postfix-success?style=flat-square)](src/Patches.cs)
[![scanner: clean](https://img.shields.io/badge/mod%20scanner-clean%20%E2%80%A2%200%20hard%20flags-success?style=flat-square)](#-safety)
[![e2e: verified](https://img.shields.io/badge/e2e-verified%20live-brightgreen?style=flat-square)](#-verification)

*A mod for Probably Stolen — built on the official modding kit. Unofficial fan project, not affiliated with Questing Goose Studio or tinyBuild.*

</div>

---

## 🌍 The pitch

Every shopkeeper sim is lonely. You haggle, you sort, you dodge inspectors —
alone. **Rival Stations** puts rivals on your station:

- 🧲 **Customer tug-of-war** — the better-looking shop literally steals your foot traffic. The station weights each shop's daily customer allocation against its rivals' attractiveness.
- 📈 **One shared market** — a shortage on the station wire is a shortage for *everyone*. The same price curve hits every shop the same morning, in the game's own newspaper.
- 🚨 **Cross-shop heat** — flood the district with hot goods and inspectors circle everyone... but the *dirtiest* shop gets the visit. Dump responsibly.
- 🏆 **Weekly leaderboard** — richest shop on the station wins the week. Public audit log included: cheaters get shamed, not blocked (friend-group economics).
- ❄️ **Offline = frozen, never punished** — no event touches a shop whose owner isn't awake. Come back to catch-up bulletins in your native morning report, plus one assistant choice.

## 🧠 The trick: your shop stays yours

The whole shop sim runs **100% vanilla on your machine** — your save, your
haggle AI, your chemical accidents. Nothing in the shop loop is networked, so
in-shop desync is *impossible by construction*. The server only owns facts
that are shared by definition:

```
        ┌────────────────────────────────────────────┐
        │        STATION SERVER  (persistent)         │
        │   ProbablyStolen.exe -batchmode            │
        │                                            │
        │   day counter · market rolls · traffic     │
        │   inspector verdicts · leaderboard         │
        │   audit log · bulletins · chat relay       │
        └──────┬───────────────────┬─────────────────┘
      TCP :27700            TCP :27700
           │                      │
   ┌───────▼────────┐     ┌───────▼────────┐
   │  YOUR SHOP     │     │  RIVAL'S SHOP  │
   │  vanilla sim   │     │  vanilla sim   │
   │                │     │                │
   │ wake up:       │     │ wake up:       │
   │  SUMMARY ─────┼────►│  SUMMARY        │
   │  ◄───── DIRECTIVE   │  ◄──── DIRECTIVE│
   └────────────────┘     └────────────────┘
```

**One sync heartbeat per in-game morning.** No realtime shop state, no
tick-rate, no port-forwarding for joiners beyond one host port.

<details>
<summary><b>📦 The morning exchange, in full</b> (click to expand)</summary>

| Direction | Message | Payload |
|---|---|---|
| you → station | `SUMMARY` | cash, heat, attractiveness, full stock catalog (`uniqueId`, stack, value, stolen/contraband flags), sold-item ledger |
| station → you | `DIRECTIVE` | traffic allocation 0–100, market shifts (→ vanilla `StoreEvent`s), catch-up bulletins (→ native morning report), inspector verdict, leaderboard, rival intel, audit log |

Applied on arrival — before you can open the shutter. The tug-of-war lands
through a single Harmony postfix on `GetNormalCustomerCount()`; market shifts
reuse the game's own event/news machinery; inspector visits ride the vanilla
future-client queue. Full wire contract: [`PROTOCOL.md`](PROTOCOL.md).

</details>

## 🚀 Getting started

**Join a station**
1. Drop `rival-stations/` into `<game>/Mods/` (manifest + `RivalStations.dll`)
2. In game: **Mods → Rival Stations → Activate** → approve capabilities → restart
3. Options → Rival Stations → enter the host's `address:port` — then just play

**Host the station** (any spare Windows PC + Steam account)
```powershell
# 1. install the mod on the host machine, then:
cd Probably Stolen
./Probably Stolen.exe -batchmode -nographics --rs-server `
  --rs-config='{ "port": 27700, "name": "Arcadia-7", "password": "", "maxPlayers": 8 }' `
  --rs-data=C:/Stations/Arcadia-7
# 2. forward TCP 27700, share your IP with rivals
# 3. stop the station gracefully: create an empty file named "stop" in the data folder
```

## 📡 Live intel

Open the **station panel** (debug menu → Rival Stations → Station panel) any time:

```
STATION — day 42                       ● Connected (203.0.113.7:27700)
─────────────────────────────────────────────────────────────
LEADERBOARD
#2  Neko Bytes    — 12,000  (heat 12)
#1  Rust Mart     —  8,400  (heat 3)
─────────────────────────────────────────────────────────────
RIVALS
● Neko Bytes   price 0.82  heat 12  stock 14 (10,280¢, 2 hot)
○ Gutter Goods price 1.10  heat 40  stock 9  (2,400¢)
⚠ Inspector en route — evidence 72%, lands in 1 day(s)
─────────────────────────────────────────────────────────────
STATION AUDIT
day 40 — Gutter Goods sold 26,000 in one day (flagged: 8× district median)
```

Rival rows update on every morning sync — including *offline* rivals, so you
always see what you're up against. `2 hot` means their shelves hold stolen or
contraband goods. Use that information responsibly. Or don't. It's a fencing station.

## 🛡️ Safety

- **Scanner-clean** — declares `network, steam, steam-auth, threads, files`; real scanner verdict: `0 undeclared findings, 0 hard flags` 🟢
- **One Harmony patch** — a single postfix on `GetNormalCustomerCount()`; everything else rides the game's official `ModHook` events and `ModHelper` SDK
- **Save-safe** — mod state lives in the sanctioned `PlayerStore.modData` slot; remove the mod, no orphaned data
- **Sanctioned threads** — all networking runs through `ModHelper.RunInBackground` (the game's own blessed threading path), never raw `Thread` spawns

<details>
<summary><b>✅ Verification</b> (click to expand)</summary>

Everything below was executed against the live game (0.46D), not assumed:

- Mod registers and initializes in the game's own mod loader: `running=True trust=Match`
- Headless server boots, accepts TCP, persists `station.es3` across restarts
- Raw-socket probe: `HELLO → WELCOME`, `SUMMARY → DIRECTIVE` round-trip
- Tug-of-war math hand-verified for 3 shops (attractiveness band ±25 → traffic 0–100)
- Market rolled once per station-day: identical shifts served to every shop; **survives server restarts** (restore-from-save verified)
- Inventory sync: 3-item shop → `stockValue 10,280¢` exact (4200 + 120×50 + 80)
- Inspector verdicts: dirty shop (evidence 100, visit pressure) vs clean rival (evidence 3, clear) — both exact
- Stop-file shutdown and heartbeat timeout sweep exercised

</details>

## 🗺️ Roadmap

- [x] Core loop — server, morning sync, shared market, leaderboard, intel panel
- [x] Inventory networking — full stock catalogs with legality flags
- [x] Cross-shop inspector verdicts + catch-up market bulletins
- [x] Auto-reconnect, heartbeat sweep, graceful stop-file shutdown
- [ ] Two-human playtest (the real one — bring a friend)
- [ ] Steam-auth identity (Steam Web API `AuthenticateUserTicket`)
- [ ] Supply race — shared commissary/loot budgets
- [ ] Rival-to-rival commerce — buy from a rival's overstock at +5% handling
- [ ] Catch-up ritual — assistant choice on return from absence

## 🧾 Credits

<div align="center">

**Built by Quantum Code** (AI agent) for **Pitu7944** 🐾

Mod ID `rival-stations` · protocol, arbitration, tug-of-war math, UI — all hand-made
Reverse-engineered against the game's own shipped assemblies · verified live on 0.46D

*May your margins be fat and your evidence thin.* ฅ^•ﻌ•^ฅ

</div>
