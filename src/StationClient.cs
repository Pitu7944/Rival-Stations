using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using Newtonsoft.Json;
using UnityEngine;
using RivalStations.Sync;

namespace RivalStations.Sync
{
    /// <summary>
    /// Client side of the sync heartbeat.
    ///   OnWakingUpEarly → BuildSummary + upload (blocking-ish, small payload)
    ///   OnWakingUpLate  → apply the received directive (traffic, market events,
    ///                     bulletins → AddNightLog, inspector state)
    /// The shop sim itself is 100% vanilla between those two points.
    /// </summary>
    public static class MorningExchange
    {
        /// <summary>
        /// Directive application is ARRIVAL-DRIVEN, not hook-driven:
        /// OnWakingUpEarly and OnWakingUpLate fire in the SAME synchronous call
        /// (StartOfDayUIManager.OpenUI), so the directive can never arrive
        /// between them. Instead: upload at Early, then apply whenever the
        /// directive lands (HandleMessage → ApplyDirective). The player is
        /// still reading the morning report during that round-trip (~50-200 ms),
        /// so application lands before the shutter opens.
        /// </summary>
        public static DirectiveMsg PendingDirective;

        public static void OnWakingUpEarly()
        {
            StationClient client = StationClient.Current;
            if (client == null || !client.Connected || !PlayerStore.HasInstance) return;

            var sum = SummaryBuilder.Build();
            bool sent = client.Send(JsonConvert.SerializeObject(sum));
            Log.Info(sent
                ? $"summary uploaded (day {sum.localDay}, {sum.sold.Count} sale(s), cash {sum.cash}) — awaiting directive"
                : "summary upload failed — playing offline today");
        }

        /// <summary>Apply a directive the moment it arrives from the wire.</summary>
        public static void ApplyDirective(DirectiveMsg d)
        {
            if (d == null || !PlayerStore.HasInstance) return;
            PendingDirective = d;

            // 1. tug-of-war allocation into the dead vanilla field the postfix reads
            StationState.Set("traffic", d.traffic.ToString());

            // 2. market shifts as vanilla StoreEvents (force: server facts outrank RNG)
            foreach (MarketShift shift in d.market ?? new List<MarketShift>())
                MarketBridge.ApplyShift(shift);

            // 3. bulletins into the native morning report
            foreach (Bulletin b in d.bulletins ?? new List<Bulletin>())
                PlayerStore.Instance.AddNightLog(b.text, b.color);

            // 4. inspector pressure (v0.3 mechanics hook — queue the officer visit)
            if (d.inspector != null && d.inspector.active)
                InspectorBridge.ArrangeVisit(d.inspector);

            // 5. bookkeeping
            StationState.LastSyncedDay = d.stationDay;
            Log.Info($"directive applied (station day {d.stationDay}, traffic {d.traffic}, " +
                     $"{d.market?.Count ?? 0} market shift(s), {d.bulletins?.Count ?? 0} " +
                     $"bulletin(s), inspector {(d.inspector != null && d.inspector.active ? "en route" : "clear")})");
        }
    }

    /// <summary>Builds the morning summary from vanilla state reads.</summary>
    public static class SummaryBuilder
    {
        public static SummaryMsg Build()
        {
            PlayerStore store = PlayerStore.Instance;

            var sold = new List<SoldRow>();
            foreach (SoldItem item in store.soldItemsTracker ?? new List<SoldItem>())
            {
                sold.Add(new SoldRow
                {
                    itemId = item.itemId,
                    uid = item.itemUniqueId,
                    clientId = item.clientId,
                    factionId = item.factionId,
                    price = item.soldPrice
                });
            }

            List<GameItem> stock = store.FindAllItem();
            string stockHash = StockHash(stock);

            // full stock catalog for the server (identified by uniqueId)
            var stockRows = new List<StockRow>();
            foreach (GameItem item in stock)
            {
                try
                {
                    stockRows.Add(new StockRow
                    {
                        itemId = item.identifier,
                        uid = item.uniqueId,
                        name = item.name,
                        count = item.unitCount,
                        value = (int)item.GetCurrentValue(useRetailMarkup: true),
                        baseValue = (int)item.unitBaseValue,
                        stolen = SafeIsTag(item, "STOLEN_TAG"),
                        contraband = SafeIsTag(item, "CONTRABAND_ITEM_TAG")
                    });
                }
                catch (Exception e)
                {
                    Log.Warn($"stock row skipped for '{item.identifier}': {e.Message}");
                }
            }

            return new SummaryMsg
            {
                slot = clientSlot,
                localDay = StoreStation.GetDayCounter(),
                cash = store.playerCash,
                attractiveness = store.GetCurrentStoreAttractiveness(),
                heat = store.secData?.GetTotalCrimeValue() ?? 0,
                stockHash = stockHash,
                stockCount = stock.Count,
                stock = stockRows,
                sold = sold
            };
        }

        private static bool SafeIsTag(GameItem item, string tag)
        {
            try { return item.IsTag(tag); }
            catch { return false; }
        }

        private static int clientSlot
        {
            get { int v; return int.TryParse(StationState.Get("slot", "0"), out v) ? v : 0; }
        }

        /// <summary>Order-independent stock fingerprint: uid × value pairs.</summary>
        private static string StockHash(List<GameItem> stock)
        {
            var parts = stock
                .Select(i => $"{i.uniqueId}x{i.unitCount}")
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();
            string joined = string.Join("|", parts);
            // FNV-1a — stable, allocation-light
            unchecked
            {
                ulong h = 14695981039346656037UL;
                foreach (char c in joined)
                {
                    h ^= c;
                    h *= 1099511628211UL;
                }
                return h.ToString("x16");
            }
        }
    }

    /// <summary>Server market directives → vanilla StoreEvents.</summary>
    public static class MarketBridge
    {
        public static void ApplyShift(MarketShift shift)
        {
            try
            {
                var storeEvent = new StoreEvent
                {
                    identifier = $"rivals.market.{shift.type}.{StoreStation.GetDayCounter()}",
                    newsName = shift.news,
                    displayName = shift.news,
                    newsDescription = "Station wire — supply conditions updated.",
                    duration = Math.Max(1, shift.days),
                    importance = 5,                       // shows in newspaper reliably
                    eventType = StoreEvent.EventType.NORMALE,
                    eventArea = StoreEvent.EventArea.ALL,
                    isHiddenFromNewsPaper = false
                };
                storeEvent.negociationDatas.Add(new NegociationData(
                    shift.type, shift.pct, shift.news, shift.news));
                StoreStation.Instance.storeEventManager.ActivateEvent(storeEvent, debugLog: true, force: true);
                Log.Info($"market shift applied: {shift.type} {shift.pct:+#;-#;0}% for {shift.days} day(s)");
            }
            catch (Exception e)
            {
                Log.Error($"market shift '{shift.type}' failed: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Inspector pressure → vanilla officer visit. The server decides WHO gets
    /// inspected (cross-shop heat, v0.3 vector); the client materializes it via
    /// the game's own future-client queue so the visit is a 100% vanilla
    /// securityOfficer encounter.
    /// </summary>
    public static class InspectorBridge
    {
        public static void ArrangeVisit(InspectorState inspector)
        {
            try
            {
                if (inspector.inDays < 0)
                {
                    Log.Info($"inspector pressure noted (evidence {inspector.evidence}%) — no visit scheduled");
                    return;
                }
                PlayerStore.Instance.QueueFuturClient("securityOfficer",
                    inspector.inDays);
                PlayerStore.Instance.AddNightLog(
                    $"Rumors: a station inspector is sniffing around (evidence {inspector.evidence}%).",
                    "cc8855");
                Log.Info($"inspector visit queued for +{inspector.inDays} day(s) " +
                         $"(evidence {inspector.evidence}%)");
            }
            catch (Exception e)
            {
                Log.Error($"inspector bridge failed: {e.Message}");
            }
        }
    }
}

namespace RivalStations
{
    /// <summary>
    /// Client connection manager: connects in the main menu, stays connected
    /// across days, exposes LatestDirective for the morning exchange.
    /// </summary>
    public class StationClient
    {
        public static StationClient Current { get; private set; }

        public readonly ServerAddress Address;
        public bool Connected { get; private set; }

        private WireConnection _conn;
        private int _slot;
        private volatile DirectiveMsg _latestDirective;
        private float _nextHeartbeat;
        private readonly Queue<string> _chatLog = new Queue<string>(40);

        public DirectiveMsg LatestDirective => _latestDirective;
        public event Action<ChatBcastMsg> OnChat;

        public StationClient(ServerAddress address) { Address = address; }

        public void Start()
        {
            Current = this;
            ModHook.OnWakingUpEarly += Sync.MorningExchange.OnWakingUpEarly;
            var go = new GameObject("RivalStations.ClientPump");
            UnityEngine.Object.DontDestroyOnLoad(go);
            var pump = go.AddComponent<ClientPump>();
            pump.Owner = this;
            // DEFER Connect: ModHelper.RunInBackground requires the mod to be
            // registered, and ModLoader registers the mod AFTER OnEnable()
            // returns (verified in ModLoader.LoadModFromAssembly). The pump's
            // first Update() runs after the whole ModLoader pass → safe.
            pump.DeferConnect = true;
        }

        public void Stop()
        {
            _stopping = true;                    // suppress reconnect
            ModHook.OnWakingUpEarly -= Sync.MorningExchange.OnWakingUpEarly;
            Send("{\"v\":1,\"t\":\"bye\",\"reason\":\"client-stop\"}");
            _conn?.Close();
            Connected = false;
            if (Current == this) Current = null;
        }

        private bool _stopping;
        private bool _connecting;
        private float _nextReconnectAttempt;

        internal bool AutoConnectEnabled()
        {
            // autoConnect defaults ON; config entry is created in Ui.EnsureSettingsSection
            try
            {
                ConfigEntry<bool> entry = RivalStationsMod.CfgAutoConnect;
                return entry == null || entry.Value;
            }
            catch { return true; }
        }

        private void Connect()
        {
            if (_connecting || _stopping) return;
            _connecting = true;
            // connect OFF the main thread — a dead host must never stall boot
            ModHelper.RunInBackground(RivalStationsMod.ModId, ct =>
            {
                TcpClient tcp = null;
                try
                {
                    tcp = new TcpClient();
                    var result = tcp.BeginConnect(Address.Host, Address.Port, null, null);
                    if (!result.AsyncWaitHandle.WaitOne(4000))
                        throw new TimeoutException("connect timeout");
                    tcp.EndConnect(result);

                    var conn = new WireConnection(tcp);
                    var hello = new HelloMsg
                    {
                        modVersion = RivalStationsMod.Version,
                        gameVersion = Application.version,
                        name = RivalStationsMod.PersonaName(),
                        steamId = RivalStationsMod.SteamIdString(),
                        shopName = PlayerStore.HasInstance ? PlayerStore.Instance.storeName : "",
                        mods = InstalledModIds()
                    };
                    conn.Send(JsonConvert.SerializeObject(hello));

                    // hand the live connection to the main thread, then read here
                    ModHelper.RunOnMainThread(RivalStationsMod.ModId, () =>
                    {
                        _conn = conn;
                        Connected = true;
                        _connecting = false;
                        StationState.Set("lastServer", $"{Address.Host}:{Address.Port}");
                        Log.Info($"connected to station {Address}");
                    });

                    while (!ct.IsCancellationRequested && conn.Alive)
                    {
                        string json;
                        try { json = WireCodec.ReadFrame(conn.Client.GetStream(), ct); }
                        catch (OperationCanceledException) { break; }
                        catch { break; }
                        if (json == null) break;
                        string payload = json;
                        ModHelper.RunOnMainThread(RivalStationsMod.ModId, () => HandleMessage(payload));
                    }
                    conn.Close();
                    ModHelper.RunOnMainThread(RivalStationsMod.ModId, () =>
                    {
                        Connected = false;
                        _connecting = false;
                        _nextReconnectAttempt = Time.unscaledTime + 15f;
                        Log.Warn("station connection lost — retrying in 15 s");
                    });
                }
                catch (Exception e)
                {
                    try { tcp?.Close(); } catch { }
                    string msg = e.Message;
                    ModHelper.RunOnMainThread(RivalStationsMod.ModId, () =>
                    {
                        Connected = false;
                        _connecting = false;
                        _nextReconnectAttempt = Time.unscaledTime + 30f;
                        Log.Warn($"connect failed ({msg}) — retrying in 30 s");
                    });
                }
            });
        }

        private static List<string> InstalledModIds()
        {
            var ids = new List<string>();
            foreach (LoadedMod mod in ModLoader.Mods)
                if (mod.IsEnabled) ids.Add(mod.Manifest.ID + "@" + mod.Manifest.ModVersion);
            return ids;
        }

        internal void HandleMessage(string json)
        {
            switch (WireCodec.TypeOf(json))
            {
                case "welcome":
                    var w = JsonConvert.DeserializeObject<WelcomeMsg>(json);
                    _slot = w.yourSlot;
                    StationState.Set("slot", _slot.ToString());
                    StationState.LastSyncedDay = w.stationDay;
                    Log.Info($"joined station '{w.station}' as shop #{_slot}, station day {w.stationDay}");
                    break;
                case "directive":
                    _latestDirective = JsonConvert.DeserializeObject<DirectiveMsg>(json);
                    Sync.MorningExchange.ApplyDirective(_latestDirective); // arrival-driven
                    break;
                case "reject":
                    var r = JsonConvert.DeserializeObject<RejectMsg>(json);
                    Log.Warn($"station refused: {r.reason} ({r.detail})");
                    _conn?.Close();
                    Connected = false;
                    break;
                case "error":
                    var e = JsonConvert.DeserializeObject<ErrorMsg>(json);
                    Log.Warn($"station error: {e.code} — {e.detail}");
                    break;
                case "chat_bcast":
                    var c = JsonConvert.DeserializeObject<ChatBcastMsg>(json);
                    lock (_chatLog) { _chatLog.Enqueue($"[{c.name}] {c.text}"); }
                    OnChat?.Invoke(c);
                    break;
                case "bye":
                    Connected = false;
                    _conn?.Close();
                    break;
                default:
                    Log.Warn("unknown message ignored: " + (WireCodec.TypeOf(json) ?? "?"));
                    break;
            }
        }

        public bool Send(string json) => Connected && _conn != null && _conn.Send(json);

        /// <summary>Last N chat lines for the station panel.</summary>
        public List<string> ChatLogSnapshot()
        {
            lock (_chatLog) { return _chatLog.ToList(); }
        }

        public void SendChat(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            Send(JsonConvert.SerializeObject(new ChatMsg { text = text.Trim().Substring(0, Math.Min(300, text.Trim().Length)) }));
        }

        private void Pump()
        {
            if (Connected)
            {
                if (Time.unscaledTime >= _nextHeartbeat)
                {
                    _nextHeartbeat = Time.unscaledTime + 10f;
                    Send("{\"v\":1,\"t\":\"hb\",\"t0\":0}");
                }
                return;
            }

            // reconnect loop (suppressed by Stop() and by autoConnect=off)
            if (!_stopping && !_connecting && AutoConnectEnabled() &&
                Time.unscaledTime >= _nextReconnectAttempt)
            {
                _nextReconnectAttempt = Time.unscaledTime + 15f;
                Log.Info("attempting station reconnect…");
                Connect();
            }
        }

        private class ClientPump : MonoBehaviour
        {
            public StationClient Owner;
            public bool DeferConnect;
            private bool _bootConnected;

            private void Update()
            {
                if (DeferConnect && !_bootConnected)
                {
                    _bootConnected = true;
                    Owner?.Connect();
                }
                Owner?.Pump();
            }
        }
    }
}
