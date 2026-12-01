using System;
using System.Collections.Generic;
using System.Text;
using BlightBlossom.Data;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace BlightBlossom.Discovery
{
    /// <summary>
    /// When the mod is added to a world that has already been played, farms were built for vanilla's
    /// water rules and will behave differently straight away. Each player gets a one-time chat
    /// warning (with handbook links) the first time they join after that. New worlds get nothing:
    /// their players learn the rules from the start.
    /// </summary>
    public class ExistingWorldNotice
    {
        const string WorldKey = "blightblossom-addedto";
        public const string PlayerKey = "blightblossom:existingworldnotice";

        /// <summary>The world had been played before the mod was first loaded in it.</summary>
        public bool AddedToExistingWorld { get; private set; }

        readonly ICoreServerAPI sapi;
        readonly Func<BlightConfig> config;

        public ExistingWorldNotice(ICoreServerAPI sapi, Func<BlightConfig> config)
        {
            this.sapi = sapi;
            this.config = config;
        }

        /// <summary>Decide once, on the first load with the mod, whether this is an existing world, and remember it.</summary>
        public void OnSaveGameLoaded()
        {
            var save = sapi.WorldManager.SaveGame;
            var stored = save.GetData(WorldKey);
            if (stored != null)
            {
                AddedToExistingWorld = Encoding.UTF8.GetString(stored) == "existing";
                return;
            }
            AddedToExistingWorld = IsExistingWorld(save.IsNew, sapi.World.Calendar.ElapsedDays);
            save.StoreData(WorldKey, Encoding.UTF8.GetBytes(AddedToExistingWorld ? "existing" : "new"));
            if (AddedToExistingWorld)
                sapi.Logger.Notification("[blightblossom] Added to an existing world: players will be warned once about the new water rules.");
        }

        /// <summary>An existing world: not created this session, and more than a day has passed in it.</summary>
        public static bool IsExistingWorld(bool isNewSave, double elapsedDays) => !isNewSave && elapsedDays > 1;

        public void OnPlayerNowPlaying(IServerPlayer player)
        {
            var data = player?.ServerData?.CustomPlayerData;
            if (!AddedToExistingWorld || data == null || data.ContainsKey(PlayerKey)) return;
            if (Send(player)) data[PlayerKey] = "1";
        }

        /// <summary>Sends the warning (also used by /blight notice). Returns false if there was nothing to warn about.</summary>
        public bool Send(IServerPlayer player)
        {
            var lines = Lines(config(), player.LanguageCode, player.HasPrivilege(Privilege.controlserver));
            if (lines.Count == 0) return false;
            foreach (var line in lines)
                player.SendMessage(GlobalConstants.GeneralChatGroup, line, EnumChatType.Notification);
            return true;
        }

        /// <summary>The warning text for the features that are switched on. Empty if neither is.</summary>
        public static List<string> Lines(BlightConfig cfg, string lang, bool isAdmin)
        {
            var lines = new List<string>();
            bool water = cfg?.Irrigation?.RealisticWater == true;
            bool growth = cfg?.Growing?.IdealMoistureGrowth == true;
            if (!water && !growth) return lines;

            lines.Add(Lang.GetL(lang, "blightblossom:existingworld-title"));
            if (water) lines.Add(Lang.GetL(lang, "blightblossom:existingworld-water"));
            if (growth) lines.Add(Lang.GetL(lang, "blightblossom:existingworld-growth"));
            lines.Add(Lang.GetL(lang, "blightblossom:existingworld-fix"));
            if (isAdmin) lines.Add(Lang.GetL(lang, "blightblossom:existingworld-admin"));
            return lines;
        }
    }
}
