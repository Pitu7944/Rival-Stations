using System;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace RivalStations
{
    public static class Log
    {
        private const string Tag = "RivalStations";
        public static void Info(string m)  => Debug.Log($"[{Tag}] {m}");
        public static void Warn(string m)  => Debug.LogWarning($"[{Tag}] {m}");
        public static void Error(string m) => Debug.LogError($"[{Tag}] {m}");
    }

    public class ServerAddress
    {
        public string Host;
        public int Port;
        public ServerAddress(string host, int port) { Host = host; Port = port; }
        public override string ToString() => $"{Host}:{Port}";
    }

    /// <summary>Per-run persisted state via ModHelper's sanctioned modData slot.</summary>
    public static class StationState
    {
        private const string KeyPrefix = "rival-stations:";

        public static string Get(string key, string fallback = null)
            => ModHelper.GetModData(RivalStationsMod.ModId, KeyPrefix + key, fallback);

        public static void Set(string key, string value)
            => ModHelper.SetModData(RivalStationsMod.ModId, KeyPrefix + key, value);

        public static string GetModDataSafe(string key)
        {
            try { return Get(key); } catch { return null; }
        }

        public static int LastSyncedDay
        {
            get { int v; return int.TryParse(Get("lastSyncedDay", "0"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out v) ? v : 0; }
            set { Set("lastSyncedDay", value.ToString(CultureInfo.InvariantCulture)); }
        }
    }

    /// <summary>Server-side config (station.json) + runtime persistence.</summary>
    public class ServerConfig
    {
        public string Station = "Arcadia-7";
        public string Password = "";
        public int Port = RivalStationsMod.DefaultPort;
        public int MaxPlayers = 8;
        public string DataFolder = null; // resolved by caller; server writes here

        public static ServerConfig Defaults() => new ServerConfig
        {
            DataFolder = ModHelper.GetModDataFolder(RivalStationsMod.ModId)
        };

        public static ServerConfig FromJson(string json)
        {
            try
            {
                var c = JsonConvert.DeserializeObject<ServerConfigJson>(json);
                var cfg = new ServerConfig
                {
                    Station = string.IsNullOrWhiteSpace(c.station) ? "Arcadia-7" : c.station,
                    Password = c.password ?? "",
                    Port = c.port > 0 ? c.port : RivalStationsMod.DefaultPort,
                    MaxPlayers = c.maxPlayers > 0 ? c.maxPlayers : 8,
                    DataFolder = null
                };
                return cfg;
            }
            catch { return null; }
        }
    }

    [Serializable]
    public class ServerConfigJson
    {
        public string station;
        public string password;
        public int port;
        public int maxPlayers;
    }
}
