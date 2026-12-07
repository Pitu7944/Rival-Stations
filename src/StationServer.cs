using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Newtonsoft.Json;
using UnityEngine;
using Random = System.Random;

namespace RivalStations
{
    /// <summary>
    /// The Station Server. Owns the shared layer ONLY:
    ///   - station day counter arbitration
    ///   - market curve (published to clients as vanilla StoreEvent directives)
    ///   - customer tug-of-war allocation (traffic 0..100)
    ///   - bulletins + leaderboard + audit log
    /// It never simulates a shop. Client shops run vanilla logic on their
    /// machines and report summaries; the server only publishes shared facts.
    ///
    /// Runs on the game's own exe: launch with
    ///   ProbablyStolen.exe -batchmode -nographics --rs-server --rs-config=<json|path> --rs-data=<folder>
    /// Accept loop + per-connection readers run via ModHelper.RunInBackground
    /// (sanctioned threads); game mutations marshal through ModHelper.RunOnMainThread.
    /// </summary>
    public class StationServer
    {
        public ServerConfig Config { get; }
        public int StationDay { get; private set; } = 1;
        public bool Running { get; private set; }

        private TcpListener _listener;
        private readonly ConcurrentDictionary<int, StationSession> _sessions = new();
        private readonly ConcurrentQueue<(StationSession s, string json)> _inbound = new();
        private int _nextSlot = 1;
        private readonly Random _rng = new();
        private int _mainThreadId = -1;

        // shared station state (persisted via ES3 under DataFolder)
        private StationSave _save = new StationSave();
        private string SavePath => Path.Combine(Config.DataFolder ?? ".", "station.es3");

        public StationServer(ServerConfig config) { Config = config; }

        // ---------------------------------------------------------------- start/stop

        public void Start()
        {
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
            System.IO.Directory.CreateDirectory(Config.DataFolder ?? ".");
            LoadState();

            _listener = new TcpListener(IPAddress.Any, Config.Port);
            _listener.Start();
            Running = true;
            Log.Info($"station '{Config.Station}' listening on TCP {Config.Port}, " +
                     $"day {StationDay}, {_save.Leaderboard.Count} known shop(s)");

            // DEFER threads: ModHelper.RunInBackground needs the mod registered,
            // which happens AFTER OnEnable() returns (ModLoader order). The
            // ticker's first Update runs post-registration → safe.
            ServerTicker.Ensure(() =>
            {
                // stop-file shutdown (Accomplice pattern): create a file named
                // "stop" in the data folder to end the server gracefully
                try
                {
                    if (System.IO.File.Exists(Path.Combine(Config.DataFolder ?? ".", "stop")))
                    {
                        Log.Info("stop file detected — shutting down");
                        System.IO.File.Delete(Path.Combine(Config.DataFolder ?? ".", "stop"));
                        Stop();
                        return;
                    }
                }
                catch { }

                if (!_acceptStarted)
                {
                    _acceptStarted = true;
                    // accept loop on a background thread (threads capability)
                    ModHelper.RunInBackground(RivalStationsMod.ModId, AcceptLoop);
                }

                // sweep sessions whose client stopped heartbeating (crash/kill
                // without TCP close). 30 s grace covers the 10 s heartbeat cycle.
                float now = UnityEngine.Time.realtimeSinceStartup;
                foreach (StationSession session in _sessions.Values.ToList())
                {
                    if (session.Authenticated && session.LastHeartbeatUtc > 0f &&
                        now - session.LastHeartbeatUtc > 30f && session.Alive)
                    {
                        Log.Info($"shop '{session.ShopName}' missed heartbeats — dropping");
                        session.Disconnect("heartbeat-timeout");
                    }
                }

                // drain inbound messages every tick (ServerTicker holds ONE
                // action — dispatch must live in the same lambda)
                DispatchInbound();
            });
        }

        private bool _acceptStarted;

        public void Stop()
        {
            if (!Running) return;
            Running = false;
            try { _listener?.Stop(); } catch { }
            foreach (var s in _sessions.Values) s.Disconnect("server-shutdown");
            SaveState();
            Log.Info("station server stopped — quitting game process");
            // server mode = headless instance; exit the whole game exe
            UnityEngine.Application.Quit();
        }

        // ---------------------------------------------------------------- accept

        private void AcceptLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && Running)
            {
                TcpClient client;
                try { client = _listener.AcceptTcpClient(); }
                catch (SocketException) { break; } // listener stopped
                catch (ObjectDisposedException) { break; }

                var conn = new WireConnection(client);
                var session = new StationSession(_nextSlot++, conn, this);
                _sessions[session.Slot] = session;
                session.StartReading(RivalStationsMod.ModId, json => _inbound.Enqueue((session, json)));
                Log.Info($"connection #{session.Slot} from " +
                          (client.Client.RemoteEndPoint?.ToString() ?? "?"));
            }
        }

        // ---------------------------------------------------------------- dispatch

        private void DispatchInbound()
        {
            while (_inbound.TryDequeue(out var item))
            {
                try { Handle(item.s, item.json); }
                catch (Exception e) { Log.Error($"msg from #{item.s.Slot}: {e.Message}"); }
            }
        }

        private void Handle(StationSession s, string json)
        {
            string t = WireCodec.TypeOf(json);
            switch (t)
            {
                case "hello": HandleHello(s, json); break;
                case "summary": HandleSummary(s, json); break;
                case "hb":
                    s.LastHeartbeatUtc = UnityEngine.Time.realtimeSinceStartup;
                    s.Send($"{{\"v\":1,\"t\":\"hb_ack\",\"t0\":0,\"stationDay\":{StationDay}}}");
                    break;
                case "chat": BroadcastChat(s, json); break;
                case "bye": s.Disconnect("client-bye"); break;
                default: Log.Warn($"unhandled type '{t}' from #{s.Slot}"); break;
            }
        }

        // ---------------------------------------------------------------- hello

        private void HandleHello(StationSession s, string json)
        {
            var hello = JsonConvert.DeserializeObject<HelloMsg>(json);
            if (hello == null || string.IsNullOrWhiteSpace(hello.steamId))
            { s.Reject("bad-hello", "malformed hello"); return; }
            if (!string.IsNullOrEmpty(hello.gameVersion) && hello.gameVersion != Application.version)
            { s.Reject("version", $"server on {Application.version}, you on {hello.gameVersion}"); return; }
            if (!string.IsNullOrEmpty(Config.Password) && hello.password != Config.Password)
            { s.Reject("password", "wrong station password"); return; }

            // one Steam account = one shop (reconnects reclaim their slot)
            StationSession previous = _sessions.Values.FirstOrDefault(x =>
                x.Authenticated && x.SteamId == hello.steamId && x != s);
            if (previous != null)
            {
                Log.Info($"steam reconnect: slot {previous.Slot} reclaimed");
                previous.Disconnect("reconnected");
            }

            if (_sessions.Values.Count(x => x.Authenticated) >= Config.MaxPlayers && previous == null)
            { s.Reject("full", $"station full ({Config.MaxPlayers})"); return; }

            s.Authenticate(hello);

            var welcome = new WelcomeMsg
            {
                station = Config.Station,
                stationDay = StationDay,
                yourSlot = s.Slot,
                parity = "ok",
                serverMods = hello.mods ?? new List<string>()
            };
            s.Send(JsonConvert.SerializeObject(welcome));
            BroadcastIntel(exclude: s);
            Log.Info($"shop '{s.ShopName}' (slot {s.Slot}, {s.SteamId}) joined station day {StationDay}");

            // remember the roster across restarts even before the first summary
            _save.UpsertShop(new ShopStanding
            {
                slot = s.Slot,
                steamId = s.SteamId,
                shopName = s.ShopName,
                lastSeenDay = StationDay,
                online = true
            });
            SaveState();
        }

        // ---------------------------------------------------------------- summary → directive

        private void HandleSummary(StationSession s, string json)
        {
            var sum = JsonConvert.DeserializeObject<SummaryMsg>(json);
            if (sum == null) { s.SendError("bad-summary", "unparseable"); return; }
            if (sum.slot != s.Slot) { s.SendError("bad-summary", "slot mismatch"); return; }
            if (!s.Authenticated) { s.Reject("bad-hello", "summary before hello"); return; }

            // day guard: client may be at our day, one ahead (they woke first —
            // the station follows its leading shop), or behind (catch-up mode)
            if (sum.localDay > StationDay)
            {
                Log.Info($"station advances: day {StationDay} → {sum.localDay} " +
                         $"('{s.ShopName}' woke first)");
                StationDay = sum.localDay;
                _todayMarket = null;              // roll a fresh shared market
                _todayMarketDay = -1;             // (TodayMarket handles the rest)
            }
            else if (sum.localDay < StationDay - 1)
            {
                s.SendError("bad-summary",
                    $"station on day {StationDay}, you reported {sum.localDay} — rejoin to resync");
                return;
            }

            SanityCheck(s, sum);

            // leaderboard + intel update (stock catalog + stock value included)
            List<StockRow> stockCatalog = sum.stock ?? new List<StockRow>();
            long totalStockValue = stockCatalog.Sum(r => (long)r.value * Math.Max(1, r.count));
            _save.UpsertShop(new ShopStanding
            {
                slot = s.Slot,
                steamId = s.SteamId,
                shopName = s.ShopName,
                cash = sum.cash,
                heat = sum.heat,
                attractiveness = sum.attractiveness,
                stockCount = sum.stockCount,
                stockValue = totalStockValue > int.MaxValue ? int.MaxValue : (int)totalStockValue,
                stock = stockCatalog,
                lastSeenDay = sum.localDay,
                online = true
            });
            SaveState();

            // build the directive for THIS shop's next day
            var directive = new DirectiveMsg
            {
                stationDay = StationDay,
                traffic = AllocateTraffic(s),
                market = TodayMarket(),
                bulletins = BuildBulletins(s),
                leaderboard = _save.Leaderboard.Select(l => new LeaderRow
                {
                    slot = l.slot, name = l.shopName, cash = l.cash,
                    heat = l.heat, days = l.lastSeenDay
                }).ToList(),
                rivals = _save.Leaderboard
                    .Where(l => l.slot != s.Slot)
                    .Select(ToRivalRow)
                    .ToList(),
                inspector = JudgeInspection(s, sum),
                audit = _save.AuditLog.Skip(Math.Max(0, _save.AuditLog.Count - 5)).ToList()
            };
            s.Send(JsonConvert.SerializeObject(directive));
            BroadcastIntel(exclude: s);
        }

        // ---------------------------------------------------------------- shared-layer rules

        /// <summary>Tug-of-war: attractiveness vs. the station average, clamped to 0..100.</summary>
        private int AllocateTraffic(StationSession s)
        {
            List<ShopStanding> others = _save.Leaderboard.Where(l => l.slot != s.Slot).ToList();
            if (others.Count == 0) return 100;

            int myAtt = _save.Leaderboard.FirstOrDefault(l => l.slot == s.Slot)?.attractiveness ?? 250;
            int avg = (int)others.Average(o => o.attractiveness);
            int traffic = 100 + (myAtt - avg) / 4;   // ±25 spread max
            return Math.Max(0, Math.Min(100, traffic));
        }

        /// <summary>
        /// Cross-shop heat verdict (v0.3 vector). District pressure: every shop's
        /// hot inventory raises the baseline for all; the DIRTIEST shop gets the
        /// visit. Own heat (evidence trail) is the primary factor, district heat
        /// the multiplier. Deterministic per shop per day (seeded by slot+day).
        /// </summary>
        private InspectorState JudgeInspection(StationSession s, SummaryMsg sum)
        {
            List<ShopStanding> roster = _save.Leaderboard;

            // district pressure = total hot items across all visible shops
            int districtHot = roster.Sum(l => l.stock?.Count(r => r.stolen || r.contraband) ?? 0);
            int myHot = (sum.stock ?? new List<StockRow>()).Count(r => r.stolen || r.contraband);

            // conviction strength: own heat 70% + relative hotness 30%
            int evidence = Math.Min(100, (int)(sum.heat * 0.7 + myHot * 30));

            // the visit only targets the current dirtiest shop (own hot items)
            ShopStanding dirtiest = roster
                .OrderByDescending(l => l.stock?.Count(r => r.stolen || r.contraband) ?? 0)
                .FirstOrDefault();
            bool iAmDirtiest = dirtiest != null && dirtiest.slot == s.Slot && myHot > 0;

            // deterministic daily roll
            int roll = new Random(StationDay * 1009 + s.Slot).Next(100);

            // visit: dirty shop under district pressure (chance grows with district heat)
            if (iAmDirtiest && roll < 25 + districtHot)
            {
                return new InspectorState
                {
                    active = true,
                    evidence = Math.Max(evidence, 60),
                    inDays = roll < 10 ? 0 : 1      // 10% same-day raid, else tomorrow
                };
            }

            // heat pressure without a scheduled visit — client shows a warning line
            return new InspectorState
            {
                active = evidence >= 60,
                evidence = evidence,
                inDays = -1
            };
        }

        /// <summary>
        /// Shared market for the current station day: rolled ONCE per day, then
        /// cached — every shop that wakes on this station day sees the same
        /// shifts. A day is station-wide, so all directives agree.
        /// </summary>
        private List<MarketShift> _todayMarket;

        private List<MarketShift> TodayMarket()
        {
            if (_todayMarket != null && _todayMarketDay == StationDay) return _todayMarket;

            // restore persisted roll if it is still for this station day
            if (_todayMarket == null && _save.MarketDay == StationDay && _save.Market != null)
            {
                _todayMarket = _save.Market;
                _todayMarketDay = StationDay;
                Log.Info($"market restored from save (day {StationDay}, {_todayMarket.Count} shift(s))");
                return _todayMarket;
            }

            List<MarketShift> shifts = new List<MarketShift>();
            string[] types = { "FOOD", "WATER", "MEDICAL", "WEAPON", "ENERGY_CELL", "SEED" };
            foreach (string type in types)
            {
                int roll = _rng.Next(100);
                if (roll < 20)
                {
                    shifts.Add(new MarketShift
                    {
                        type = type,
                        pct = roll < 10 ? -20 : 25,           // glut or shortage
                        days = _rng.Next(2, 4),
                        news = roll < 10
                            ? $"{type} shipments flood the dock — prices sag"
                            : $"{type} supplies disrupted — prices climb"
                    });
                }
            }
            _todayMarket = shifts;
            _todayMarketDay = StationDay;
            _save.MarketDay = StationDay;
            _save.Market = shifts;
            // ring buffer of recent shifts for catch-up bulletins (cap 30)
            _save.MarketHistory.AddRange(shifts);
            if (_save.MarketHistory.Count > 30)
                _save.MarketHistory.RemoveRange(0, _save.MarketHistory.Count - 30);
            SaveState();
            return shifts;
        }

        private int _todayMarketDay = -1;

        /// <summary>Catch-up bulletins: everything that happened while this shop slept.</summary>
        private List<Bulletin> BuildBulletins(StationSession s)
        {
            List<Bulletin> bulletins = new List<Bulletin>();
            ShopStanding me = _save.Leaderboard.FirstOrDefault(l => l.slot == s.Slot);
            int lastSeen = me?.lastSeenDay ?? StationDay;
            bool missedDays = StationDay - lastSeen > 1;

            foreach (ShopStanding shop in _save.Leaderboard.Where(l => l.slot != s.Slot))
            {
                if (shop.lastSeenDay > lastSeen && shop.cash > 0)
                {
                    bulletins.Add(new Bulletin
                    {
                        id = $"b-{shop.slot}-{shop.lastSeenDay}",
                        kind = "rival",
                        text = $"{shop.shopName} did brisk business on day {shop.lastSeenDay}",
                        color = "8899aa"
                    });
                }
                if (shop.heat >= 80)
                {
                    bulletins.Add(new Bulletin
                    {
                        id = $"b-heat-{shop.slot}",
                        kind = "heat",
                        text = $"{shop.shopName} is swimming in evidence — inspectors circling",
                        color = "cc7755"
                    });
                }
            }

            // catch-up: market headlines the shop slept through (dedup by text)
            if (missedDays && _save.MarketHistory.Count > 0)
            {
                HashSet<string> seen = new HashSet<string>();
                int cap = 3;   // keep the catch-up report readable
                foreach (MarketShift shift in Enumerable.Reverse(_save.MarketHistory))
                {
                    if (cap <= 0) break;
                    if (!seen.Add(shift.news)) continue;
                    bulletins.Add(new Bulletin
                    {
                        id = $"b-market-{shift.type}-{shift.news.GetHashCode():x8}",
                        kind = "market",
                        text = $"While you were out: {shift.news} ({shift.pct:+#;-#;0}%)",
                        color = "88aa88"
                    });
                    cap--;
                }
            }
            return bulletins;
        }

        // ---------------------------------------------------------------- trust

        private void SanityCheck(StationSession s, SummaryMsg sum)
        {
            int soldTotal = sum.sold?.Sum(x => x.price) ?? 0;
            // crude plausibility: daily sales income beyond 25k is audit-flagged
            if (soldTotal > 25000)
            {
                _save.AuditLog.Add(new AuditRow
                {
                    day = StationDay, slot = s.Slot, shopName = s.ShopName,
                    text = $"sold {soldTotal} in one day (flagged: extreme volume)"
                });
                Log.Warn($"audit: '{s.ShopName}' sold {soldTotal}¢ on day {StationDay}");
            }
        }

        // ---------------------------------------------------------------- intel/chat broadcast

        private void BroadcastIntel(StationSession exclude = null)
        {
            var rows = _save.Leaderboard.Select(ToRivalRow).ToList();
            string payload = JsonConvert.SerializeObject(new IntelMsg { stationDay = StationDay, rivals = rows });
            foreach (var session in _sessions.Values.Where(x => x.Authenticated && x != exclude))
                session.Send(payload);
        }

        /// <summary>Roster entry → intel row (shared by directive + broadcast).</summary>
        private RivalRow ToRivalRow(ShopStanding l)
        {
            return new RivalRow
            {
                slot = l.slot,
                name = l.shopName,
                priceIndex = l.priceIndex,
                heat = l.heat,
                stockCount = l.stockCount,
                stockValue = l.stockValue,
                hotItems = l.stock?.Count(r => r.stolen || r.contraband) ?? 0,
                online = _sessions.Values.Any(x => x.Slot == l.slot && x.Authenticated)
            };
        }

        private void BroadcastChat(StationSession from, string json)
        {
            var chat = JsonConvert.DeserializeObject<ChatMsg>(json);
            if (chat == null || string.IsNullOrWhiteSpace(chat.text)) return;
            chat.text = chat.text.Length > 300 ? chat.text.Substring(0, 300) : chat.text;
            string payload = JsonConvert.SerializeObject(new ChatBcastMsg
            { slot = from.Slot, name = from.ShopName, text = chat.text });
            foreach (var s in _sessions.Values.Where(x => x.Authenticated))
                s.Send(payload);
        }

        internal void OnSessionGone(StationSession s)
        {
            ShopStanding standing = _save.Leaderboard.FirstOrDefault(l => l.slot == s.Slot);
            if (standing != null) standing.online = false;
            Log.Info($"shop '{s.ShopName}' disconnected");
            BroadcastIntel();
        }

        internal void RemoveSession(int slot)
        {
            _sessions.TryRemove(slot, out _);
        }

        // ---------------------------------------------------------------- persistence

        private void LoadState()
        {
            try
            {
                if (File.Exists(SavePath))
                    _save = JsonConvert.DeserializeObject<StationSave>(File.ReadAllText(SavePath)) ?? new StationSave();
            }
            catch (Exception e) { Log.Warn("station save unreadable, fresh state: " + e.Message); }
            if (_save.Leaderboard == null) _save.Leaderboard = new List<ShopStanding>();
            if (_save.AuditLog == null) _save.AuditLog = new List<AuditRow>();
            StationDay = _save.StationDay > 0 ? _save.StationDay : 1;
        }

        private void SaveState()
        {
            try
            {
                _save.StationDay = StationDay;
                File.WriteAllText(SavePath, JsonConvert.SerializeObject(_save));
            }
            catch (Exception e) { Log.Warn("station save failed: " + e.Message); }
        }
    }

    // ---------------------------------------------------------------- session

    public class StationSession
    {
        public readonly int Slot;
        public bool Authenticated;
        public string SteamId = "";
        public string ShopName = "???";
        public volatile float LastHeartbeatUtc;

        private readonly WireConnection _conn;
        private readonly StationServer _server;

        public StationSession(int slot, WireConnection conn, StationServer server)
        { Slot = slot; _conn = conn; _server = server; }

        public bool Alive => _conn.Alive;

        public void StartReading(string modId, Action<string> onMessage)
        {
            ModHelper.RunInBackground(modId, ct =>
            {
                while (!ct.IsCancellationRequested && _conn.Alive)
                {
                    string json;
                    try { json = WireCodec.ReadFrame(_conn.Client.GetStream(), ct); }
                    catch (OperationCanceledException) { break; }
                    catch { break; } // reset / malformed frame
                    if (json == null) break; // EOF
                    onMessage(json);
                }
                _conn.Close();
                // session bookkeeping on the main thread
                ModHelper.RunOnMainThread(modId, () =>
                {
                    _sessionsRemove();
                    _server?.OnSessionGone(this);
                });
            });
        }

        private void _sessionsRemove()
        {
            // removed from registry via server to keep the collection ownership clear
            _server?.RemoveSession(Slot);
        }

        public void Authenticate(HelloMsg hello)
        {
            const int maxName = 32;
            Authenticated = true;
            SteamId = hello.steamId;
            ShopName = string.IsNullOrWhiteSpace(hello.shopName)
                ? $"Shop {Slot}"
                : (hello.shopName.Length > maxName ? hello.shopName.Substring(0, maxName) : hello.shopName);
        }

        public bool Send(string json) => _conn.Send(json);

        public void Reject(string reason, string detail)
        {
            _conn.Send(JsonConvert.SerializeObject(new RejectMsg { reason = reason, detail = detail }));
            _conn.Close();
        }

        public void SendError(string code, string detail) =>
            _conn.Send(JsonConvert.SerializeObject(new ErrorMsg { code = code, detail = detail }));

        public void Disconnect(string reason)
        {
            _conn.Send(JsonConvert.SerializeObject(new ByeMsg { reason = reason }));
            _conn.Close();
        }
    }

    // ---------------------------------------------------------------- ticker

    /// <summary>Main-thread pump: drains server work every second while a run is not loaded.</summary>
    internal static class ServerTicker
    {
        private static bool _installed;
        internal static void Ensure(Action tick)
        {
            if (_installed) return;
            _installed = true;
            var go = new GameObject("RivalStations.Ticker");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<TickerBehaviour>().Tick = tick;
        }

        private class TickerBehaviour : MonoBehaviour
        {
            public Action Tick;
            private float _next;
            private void Update()
            {
                if (Time.unscaledTime < _next) return;
                _next = Time.unscaledTime + 1f;
                try { Tick?.Invoke(); } catch (Exception e) { Log.Error("ticker: " + e.Message); }
            }
        }
    }

    // ---------------------------------------------------------------- persistence models

    [Serializable]
    public class StationSave
    {
        public int StationDay = 1;
        public List<ShopStanding> Leaderboard = new List<ShopStanding>();
        public List<AuditRow> AuditLog = new List<AuditRow>();
        public int MarketDay;                          // station day the market was rolled for
        public List<MarketShift> Market = new List<MarketShift>(); // that day's shared roll
        public List<MarketShift> MarketHistory = new List<MarketShift>(); // recent shifts, for catch-up bulletins

        public void UpsertShop(ShopStanding standing)
        {
            ShopStanding existing = Leaderboard.FirstOrDefault(l => l.slot == standing.slot);
            if (existing != null) Leaderboard.Remove(existing);
            Leaderboard.Add(standing);
            Leaderboard.Sort((a, b) => b.cash.CompareTo(a.cash)); // leaderboard = richest first
        }
    }

    [Serializable]
    public class ShopStanding
    {
        public int slot;
        public string steamId = "";
        public string shopName = "";
        public int cash;
        public int heat;
        public int attractiveness = 250;
        public int stockCount;
        public int stockValue;                       // total value of owned stock
        public List<StockRow> stock = new List<StockRow>(); // last reported catalog
        public float priceIndex = 1f;
        public int lastSeenDay;
        public bool online;
    }

    [Serializable]
    public class AuditRow
    {
        public int day;
        public int slot;
        public string shopName = "";
        public string text = "";
    }
}
