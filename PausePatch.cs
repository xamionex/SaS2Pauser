using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ProjectMage;
using ProjectMage.character;
using ProjectMage.gamestate;
using ProjectMage.map;
using ProjectMage.particles;
using ProjectMage.player;
using ProjectMage.player.menu;
using ProjectMage.player.menu.levels;

namespace SaS2Pauser;

[HarmonyPatch]
public static class PausePatch
{
    private static readonly MethodInfo GetMainPlayerMethod = AccessTools.Method(typeof(PlayerMgr), "GetMainPlayer");
    private static readonly FieldInfo LevelListField = AccessTools.Field(typeof(PlayerMenu), "level");
    private static readonly FieldInfo PlayersField = AccessTools.Field(typeof(PlayerMgr), "player") ?? AccessTools.Field(typeof(PlayerMgr), "players");
    
    // Time-based unpause for animation mode
    private static DateTime _unpauseExpireTime = DateTime.MinValue;

    public static void RequestUnpause()
    {
        if (Plugin.UnpauseWhenEquipping.Value)
            _unpauseExpireTime = DateTime.UtcNow + TimeSpan.FromSeconds(1);
    }

    // Get all local players (main + coop partners)
    private static IEnumerable<Player> GetAllLocalPlayers()
    {
        if (PlayersField != null)
        {
            var playersObj = PlayersField.GetValue(null);
            switch (playersObj)
            {
                case Player[] playersArr:
                    foreach (var p in playersArr)
                        if (p != null) yield return p;
                    yield break;
                case List<Player> playersList:
                    foreach (var p in playersList.Where(p => p != null)) yield return p;
                    yield break;
            }
        }

        // Fallback if the player array field isn't found
        if (GetMainPlayerMethod?.Invoke(null, null) is Player main)
            yield return main;
    }

    private static bool IsSettingsLevel(LevelBase level)
    {
        if (level is LevelSettings or LevelSettingsList or LevelMidChoice)
            return true;
        var typeName = level.GetType().Name;
        return typeName is "LevelFileBug" or "LevelBugReport" or "LevelReport";
    }

    private static bool IsAnySettingsLevelActive(List<LevelBase> levelList)
    {
        return levelList.Any(level => level.IsActive() && IsSettingsLevel(level));
    }

    public static bool IsPaused()
    {
        // Temporary unpause for equipment animation
        if (Plugin.UnpauseWhenEquipping.Value && DateTime.UtcNow < _unpauseExpireTime)
            return false;
        
        if (GameState.state != 1) return false;

        foreach (var player in GetAllLocalPlayers())
        {
            // Dialogs are not menu levels. Player.Update drives them, so they keep running while the world is paused.
            if (Plugin.PauseInDialogs.Value && player is { active: true, dialog.active: true })
                return true;

            if (player?.menu == null) continue;
            if (LevelListField?.GetValue(player.menu) is not List<LevelBase> levelList) continue;

            foreach (var level in levelList.Where(l => l.IsActive()))
            {
                if (level is LevelMainMenu or LevelPressStart or LevelNotification)
                    continue;
                if (level.screen?.uiFlag == null || !level.screen.uiFlag.Contains(9))
                    continue;

                // The pause menu is controlled only by PauseInMenu, matching SaS1.
                if (level is LevelGameMenu)
                {
                    if (Plugin.PauseInMenu.Value || Plugin.PauseInAllMenus.Value)
                        return true;
                    continue;
                }

                // Settings screens are controlled only by PauseInSettings, matching SaS1.
                if (IsSettingsLevel(level))
                    continue;

                if (Plugin.PauseInMenuSubmenus.Value || Plugin.PauseInAllMenus.Value)
                    return true;
            }

            if ((Plugin.PauseInSettings.Value || Plugin.PauseInAllMenus.Value) &&
                IsAnySettingsLevelActive(levelList))
                return true;
        }

        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(CharMgr), "Update")] public static bool CharMgrUpdatePatch() => !IsPaused();
    [HarmonyPrefix, HarmonyPatch(typeof(MapMgr), "Update")] public static bool MapMgrUpdatePatch() => !IsPaused();
    [HarmonyPrefix, HarmonyPatch(typeof(ParticleManager), "UpdateParticles")] public static bool ParticleManagerUpdatePatch() => !IsPaused();
    [HarmonyPrefix, HarmonyPatch(typeof(GameSession), "Update")] public static bool GameSessionUpdatePatch() => !IsPaused();
    [HarmonyPrefix, HarmonyPatch(typeof(NetworkMgr), "Update")] public static bool NetworkMgrUpdatePatch() => !IsPaused();
}