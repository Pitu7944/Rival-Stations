using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RivalStations
{
    /// <summary>
    /// Client UI built on the game's own CustomUIBuilder:
    ///   - Settings section in the vanilla Options screen (server address/port)
    ///   - Station panel: rivals, leaderboard, chat
    /// Open the panel via QuantumConsole: `rival-panel` (game's own console,
    /// openable with ModHelper.AddDebugFunction under the Mods menu too).
    /// </summary>
    public static class Ui
    {
        private const string SectionId = "rival-stations";
        private static CustomUIWindow _panel;
        private static bool _configReady;

        /// <summary>Defines config entries + registers the settings section. Idempotent.</summary>
        public static void EnsureSettingsSection()
        {
            if (_configReady) return;
            try
            {
                ModConfig config = ModHelper.GetConfig(ModId());

                RivalStationsMod.CfgServerAddress = config.Define(
                    "serverAddress", "", "Station", () => "Station address");
                RivalStationsMod.CfgServerPort = config.Define(
                    "serverPort", RivalStationsMod.DefaultPort, "Station",
                    () => "Station port", 1, 65535);
                RivalStationsMod.CfgAutoConnect = config.Define(
                    "autoConnect", true, "Station", () => "Auto-connect to station");
                ConfigEntry<bool> autoConnect = RivalStationsMod.CfgAutoConnect;

                ModHelper.AddGameOptionSection(ModId(), SectionId, () => "Rival Stations");
                ModHelper.AddGameOptionToggle(ModId(), SectionId, "autoConnect",
                    () => "Auto-connect to station",
                    () => autoConnect.Value,
                    autoConnect.Set,
                    () => "Connect automatically when the game starts");

                ModHelper.AddDebugFunction(ModId(), "Rival Stations", "Station panel",
                    TogglePanel);
                _configReady = true;
            }
            catch (Exception e) { Log.Warn("settings section: " + e.Message); }
        }

        public static void TogglePanel()
        {
            if (_panel != null) { _panel.Close(); _panel = null; return; }

            CustomUIBuilder builder = CustomUIManager.Window("rival-stations.panel", "RIVAL STATIONS");
            if (builder == null)
            {
                Log.Warn("station panel unavailable (no CustomUIManager — try inside a run)");
                return;
            }

            StationClient client = StationClient.Current;
            DirectiveMsg d = client?.LatestDirective;

            builder.SetDraggable(true)
                .SetCloseOnEscape(true)
                .SetSize(640f, 560f);

            builder.AddHeader($"Station — day {d?.stationDay ?? 0}");
            builder.AddLabel(ConnectedLabel(client));
            builder.AddSeparator();

            builder.AddHeader("Leaderboard");
            if (d?.leaderboard == null || d.leaderboard.Count == 0)
                builder.AddLabel("No summaries yet — sleep to sync.");
            foreach (LeaderRow row in (d?.leaderboard ?? new List<LeaderRow>()).Take(8))
                builder.AddLabel($"#{row.slot}  {row.name}  —  {row.cash}  (heat {row.heat})");

            builder.AddSeparator();
            builder.AddHeader("Rivals");
            foreach (RivalRow rival in (d?.rivals ?? new List<RivalRow>()).Take(8))
                builder.AddLabel($"{(rival.online ? "●" : "○")} {rival.name}  " +
                                 $"price {rival.priceIndex:0.00}  heat {rival.heat}  " +
                                 $"stock {rival.stockCount} ({rival.stockValue}¢" +
                                 (rival.hotItems > 0 ? $", {rival.hotItems} hot" : "") + ")");

            // inspector pressure (only when the server says something)
            if (d?.inspector != null)
                builder.AddWarning(d.inspector.active
                    ? $"⚠ Inspector en route — evidence {d.inspector.evidence}%" +
                      (d.inspector.inDays >= 0 ? $", lands in {d.inspector.inDays} day(s)" : "")
                    : $"Evidence trail at {d.inspector.evidence}% — keep it clean.");

            // station audit log — public shame entries (last 5)
            if (d?.audit != null && d.audit.Count > 0)
            {
                builder.AddSeparator();
                builder.AddHeader("Station audit");
                foreach (AuditRow row in d.audit)
                    builder.AddWarning($"day {row.day} — {row.text}");
            }

            builder.AddSeparator();
            builder.AddHeader("Station chatter");
            List<string> chat = StationClient.Current?.ChatLogSnapshot() ?? new List<string>();
            if (chat.Count == 0)
                builder.AddLabel("(quiet out there)");
            foreach (string line in chat.Take(8))
                builder.AddLabel(line);

            builder.AddSeparator();
            builder.AddButton("Taunt: 'undercutting you at noon'",
                () => StationClient.Current?.SendChat("undercutting you at noon"));

            _panel = builder.Show();
        }

        private static string ConnectedLabel(StationClient client) =>
            client == null ? "Not connected (single-player)"
            : client.Connected ? $"Connected ({client.Address})"
            : "Connection lost — single-player mode";

        private static string ModId() => RivalStationsMod.ModId;
    }
}
