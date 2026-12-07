using System;
using System.Collections.Generic;

namespace RivalStations
{
    // NOTE: wire serialization is Newtonsoft (game-bundled). JsonUtility DROPS
    // List<T> fields in mod assemblies (netstandard facade type mismatch) —
    // never use it for protocol or persistence in this mod.

    [Serializable]
    public class HelloMsg
    {
        public int v = 1;
        public string t = "hello";
        public string modVersion = "";
        public string gameVersion = "";
        public string name = "";
        public string steamId = "";
        public string shopName = "";
        public string password = "";
        public List<string> mods = new List<string>();
    }

    [Serializable]
    public class WelcomeMsg
    {
        public int v = 1;
        public string t = "welcome";
        public string station = "";
        public int stationDay;
        public int yourSlot;
        public string parity = "ok";
        public List<string> serverMods = new List<string>();
    }

    [Serializable]
    public class RejectMsg
    {
        public int v = 1;
        public string t = "reject";
        public string reason = "";
        public string detail = "";
    }

    [Serializable]
    public class SummaryMsg
    {
        public int v = 1;
        public string t = "summary";
        public int slot;
        public int localDay;
        public int cash;
        public int attractiveness;
        public int heat;
        public string stockHash = "";
        public int stockCount;
        public List<StockRow> stock = new List<StockRow>();
        public List<SoldRow> sold = new List<SoldRow>();
    }

    [Serializable]
    public class SoldRow
    {
        public string itemId;
        public int uid;
        public string clientId;
        public string factionId;
        public int price;
    }

    /// <summary>
    /// One distinct owned item in the shop (identified by uniqueId). Payload
    /// stays lean: identifier + uniqueId + stack count + value + legality flags.
    /// Full item JSON (PlayerStore.EncodeItem) is reserved for commerce
    /// offers (v0.4) so the daily summary stays cheap.
    /// </summary>
    [Serializable]
    public class StockRow
    {
        public string itemId;      // GameItem.identifier (catalog id)
        public int uid;           // GameItem.uniqueId (per-save handle)
        public string name;       // display name
        public int count;         // unitCount (stack size)
        public int value;         // GetCurrentValue with markup
        public int baseValue;     // unitBaseValue (pre-modifier worth)
        public bool stolen;       // STOLEN_TAG
        public bool contraband;   // CONTRABAND_ITEM_TAG
    }

    [Serializable]
    public class DirectiveMsg
    {
        public int v = 1;
        public string t = "directive";
        public int stationDay;
        public int traffic = 100;
        public List<MarketShift> market = new List<MarketShift>();
        public List<Bulletin> bulletins = new List<Bulletin>();
        public List<LeaderRow> leaderboard = new List<LeaderRow>();
        public List<RivalRow> rivals = new List<RivalRow>();
        public InspectorState inspector;   // null = no inspection pressure today
        public List<AuditRow> audit = new List<AuditRow>(); // station's public shame log
    }

    /// <summary>
    /// Cross-shop heat verdict for THIS shop's day. active=false means the
    /// station sees no case; inDays=-1 = pressure but no scheduled visit.
    /// </summary>
    [Serializable]
    public class InspectorState
    {
        public bool active;
        public int evidence;     // 0..100, station-computed conviction strength
        public int inDays;      // days until the vanilla officer visit lands
    }

    [Serializable]
    public class MarketShift
    {
        public string type;
        public int pct;
        public string news = "";
        public int days = 1;
    }

    [Serializable]
    public class Bulletin
    {
        public string id;
        public string kind = "system";
        public string text = "";
        public string color = "8899aa";
    }

    [Serializable]
    public class LeaderRow
    {
        public int slot;
        public string name = "";
        public int cash;
        public int heat;
        public int days;
    }

    [Serializable]
    public class RivalRow
    {
        public int slot;
        public string name = "";
        public float priceIndex = 1f;
        public int heat;
        public int stockCount;
        public int stockValue;      // total reported stock worth (¢)
        public int hotItems;       // stolen+contraband items in stock
        public bool online;
    }

    [Serializable]
    public class IntelMsg
    {
        public int v = 1;
        public string t = "intel";
        public int stationDay;
        public List<RivalRow> rivals = new List<RivalRow>();
    }

    [Serializable]
    public class ChatMsg
    {
        public int v = 1;
        public string t = "chat";
        public string text = "";
    }

    [Serializable]
    public class ChatBcastMsg
    {
        public int v = 1;
        public string t = "chat_bcast";
        public int slot;
        public string name = "";
        public string text = "";
    }

    [Serializable]
    public class ErrorMsg
    {
        public int v = 1;
        public string t = "error";
        public string code = "";
        public string detail = "";
    }

    [Serializable]
    public class ByeMsg
    {
        public int v = 1;
        public string t = "bye";
        public string reason = "";
    }
}
