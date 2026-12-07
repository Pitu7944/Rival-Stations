# Rival Stations wire protocol v1

Transport: TCP (default 27700). Frames: `[u32 length LE][UTF-8 JSON]`.
Every message: `{ "v": 1, "t": "<type>", ... }`.

## Handshake

```
C→S HELLO       { "v":1, "t":"hello", "modVersion":"0.1.0", "gameVersion":"0.46D",
                  "name":"<Steam persona>", "steamId":"7656119...", 
                  "shopName":"Neko Bytes", "mods":["modA@1.2", ...] }
S→C WELCOME     { "v":1, "t":"welcome", "station":"Arcadia-7", "stationDay":42,
                  "serverMods":["modA@1.2"], "yourSlot":2,
                  "parity": ok | missing, "missingMods":[{"id":"modA","link":"..."}] }
S→C REJECT      { "v":1, "t":"reject", "reason":"mod-parity"|"version"|"full"|"banned",
                  "detail":"..." }
```

## Day-boundary sync (the heartbeat)

Sent by the client inside `OnWakingUpEarly` (its own local morning):

```
C→S SUMMARY     { "v":1, "t":"summary", "slot":2, "localDay":41,
                  "cash": 8420, "attractiveness": 512, "heat": 87,
                  "stockHash": "a1b2c3", "stockCount": 14,
                  "stock": [ {"itemId":"cyberdeck_mk1", "uid":204, "name":"Cyberdeck Mk1",
                              "count":1, "value":420, "baseValue":300,
                              "stolen":true, "contraband":false},
                             {"itemId":"ammo_box", "uid":311, "name":"Ammo Box",
                              "count":50, "value":120, "baseValue":100,
                              "stolen":false, "contraband":false} ],
                  "sold": [ {"itemId":"cyberdeck_mk1", "uid":204, "clientId":"spacer4",
                             "factionId":"FACTION_LOWER_LEVEL", "price":420} ] }
```

`stock` is the full owned-inventory catalog (one row per distinct item,
`uid` = the game's `GameItem.uniqueId`). The server stores the catalog in the
roster, aggregates `stockValue`, flags stolen/contraband rows as `hotItems`
for intel, and will reuse the catalog for commerce offers in v0.4 (transfers
then carry full item JSON; the daily summary stays lean by design).

Server recomputes plausibility, updates the leaderboard, then answers with the
directive the client applies in `OnWakingUpLate`:

```
S→C DIRECTIVE   { "v":1, "t":"directive", "stationDay":42,
                  "traffic": 100,                       // tug-of-war allocation 0..100
                  "market": [ {"type":"FOOD","pct":-20,
                               "news":"Nutrifruit harvest floods the market",
                               "days":3} ],              // → vanilla StoreEvents
                  "bulletins": [ {"id":"b-918","kind":"market|heat|rival|system",
                                  "text":"Inspector raided Neko Bytes (-3 hot items)",
                                  "color":"cc7755"} ],    // → AddNightLog lines
                  "inspector": {"active":true,"evidence":72},
                  "leaderboard": [ {"slot":1,"name":"Neko Bytes","cash":12000,
                                    "heat":12,"days":42} ],
                  "rivals": [ {"slot":1,"name":"...","priceIndex":0.82,
                               "heat":12,"stockCount":9,"stockValue":4200,
                               "hotItems":3,"online":true} ] }
```

## Live messages (in-day, optional both ways)

```
C→S CHAT        { "v":1, "t":"chat", "text":"undercutting you at noon" }
S→C CHAT_BCAST  { "v":1, "t":"chat_bcast", "slot":2, "name":"...", "text":"..." }
C→S HEARTBEAT   { "v":1, "t":"hb", "t0":<ms epoch> }   // every 10 s
S→C HB_ACK      { "v":1, "t":"hb_ack", "t0":<echo>, "stationDay":42 }
```

## Commerce (v0.4, reserved now)

```
C→S OFFER       { "v":1, "t":"offer", "item":"<EncodeItem JSON>", "price":500 }
S→C OFFER_BCAST { "v":1, "t":"offer_bcast", "slot":2, "offerId":"o-71",
                  "itemId":"cyberdeck_mk1", "price":500 }
C→S BUY         { "v":1, "t":"buy", "offerId":"o-71" }
S→C TRANSFER    { "v":1, "t":"transfer", "offerId":"o-71",
                  "item":"<EncodeItem JSON>", "cashDelta":-525 }   // +5% handling
```

## Error / admin

```
S→C ERROR       { "v":1, "t":"error", "code":"bad-summary", "detail":"..." }
C→S BYE / S→C BYE  { "v":1, "t":"bye", "reason":"..." }
```

## Rules
- Server never sends a DIRECTIVE for a station day a shop has not reached —
  offline shops are frozen (their `EndNight()` never runs → nothing decays).
- SUMMARY is only accepted if `localDay == stationDay - 1` or `localDay == stationDay`
  (late/join-mid-session); anything else → ERROR `bad-summary`.
- JSON property order is not guaranteed. Unknown fields ignored. Unknown
  message types → WARN log, not disconnect.
