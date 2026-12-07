using System;
using System.Linq;
using Steamworks;
using UnityEngine;

namespace RivalStations
{
    /// <summary>
    /// Rival Stations — competitive rival shops on one shared station.
    /// One mod, two run modes picked at OnEnable():
    ///   --rs-server            → run the station server (headless host machine)
    ///   (client / default)     → connect to a station and sync this shop.
    /// </summary>
    public class RivalStationsMod : IMod
    {
        public const string ModId = "rival-stations";
        public const string Version = "0.1.0";
        public const int DefaultPort = 27700;

        private static string _manifestName = "Rival Stations";
        private GameObject _go;

        private StationServer _server;
        private StationClient _client;

        public void Init(ModManifest manifest)
        {
            _manifestName = string.IsNullOrEmpty(manifest.Name) ? ModId : manifest.Name;
            Log.Info($"v{Version} init (game {Application.version})");
        }

        public void OnEnable()
        {
            if (_go != null) return;

            _go = new GameObject("RivalStations");
            UnityEngine.Object.DontDestroyOnLoad(_go);

            if (IsServerMode())
            {
                Log.Info("server mode (--rs-server)");
                _server = new StationServer(ResolveServerConfig());
                _server.Start();
            }
            else
            {
                Log.Info("client mode");
                _client = new StationClient(ResolveServerAddress());
                _client.Start();
                Ui.EnsureSettingsSection();
            }

            // NOTE: no manual PatchAll here — ModLoader already runs
            // harmony.PatchAll(assembly) over this assembly at load time
            // (verified in ModLoader.LoadModFromAssembly). Patch attribute
            // classes in this assembly are picked up automatically.
        }

        public void OnDisable()
        {
            _server?.Stop();
            _client?.Stop();
            if (_go != null) UnityEngine.Object.Destroy(_go);
            _go = null;
        }

        // --- mode resolution -------------------------------------------------

        private static bool IsServerMode()
        {
            try
            {
                return Environment.GetCommandLineArgs().Any(a =>
                    a != null && a.Trim().ToLowerInvariant() == "--rs-server");
            }
            catch { return false; }
        }

        private static ServerConfig ResolveServerConfig()
        {
            string configJson = null;
            string dataFolder = null;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                foreach (string a in args)
                {
                    if (a == null) continue;
                    if (a.StartsWith("--rs-config=", StringComparison.OrdinalIgnoreCase))
                        configJson = a.Substring("--rs-config=".Length);
                    else if (a.StartsWith("--rs-data=", StringComparison.OrdinalIgnoreCase))
                        dataFolder = a.Substring("--rs-data=".Length);
                }
            }
            catch (Exception e) { Log.Warn("arg parse failed: " + e.Message); }

            // order: --rs-config json > defaults; --rs-data ALWAYS wins for the
            // data folder (FromJson resets it to null by design)
            ServerConfig cfg = (configJson != null ? ServerConfig.FromJson(configJson) : null)
                               ?? ServerConfig.Defaults();
            if (!string.IsNullOrWhiteSpace(dataFolder))
                cfg.DataFolder = dataFolder;
            Log.Info($"server config: station '{cfg.Station}', port {cfg.Port}, " +
                     $"max {cfg.MaxPlayers}, data '{cfg.DataFolder}'");
            return cfg;
        }

        // config entries (typed, saved by the game's own ModConfig system)
        internal static ConfigEntry<string> CfgServerAddress;
        internal static ConfigEntry<int> CfgServerPort;
        internal static ConfigEntry<bool> CfgAutoConnect;

        private static ServerAddress ResolveServerAddress()
        {
            // Priority: typed config entry > last-connected cache.
            string host = null; int port = DefaultPort;
            try
            {
                if (CfgServerAddress != null && !string.IsNullOrWhiteSpace(CfgServerAddress.Value))
                {
                    host = CfgServerAddress.Value.Trim();
                    if (CfgServerPort != null && CfgServerPort.Value > 0 && CfgServerPort.Value < 65536)
                        port = CfgServerPort.Value;
                }
            }
            catch { }
            if (string.IsNullOrWhiteSpace(host))
            {
                string cached = StationState.GetModDataSafe("lastServer");
                if (!string.IsNullOrWhiteSpace(cached) && cached.Contains(':'))
                {
                    string[] parts = cached.Split(':');
                    host = parts[0];
                    int.TryParse(parts[1], out port);
                }
            }
            return new ServerAddress(host ?? "127.0.0.1", port);
        }

        // --- identity (Steam, capability-class at runtime — verified) --------

        public static string PersonaName()
        {
            try { return SteamManager.Initialized ? SteamFriends.GetPersonaName() : "Splicer"; }
            catch { return "Splicer"; }
        }

        public static string SteamIdString()
        {
            try { return SteamManager.Initialized ? SteamUser.GetSteamID().ToString() : "0"; }
            catch { return "0"; }
        }
    }
}
