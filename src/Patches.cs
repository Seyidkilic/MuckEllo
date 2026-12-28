using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MuckArena
{
    [HarmonyPatch(typeof(LocalClient), "InitializeClientData")]
    internal static class Patch_ClientHandlers
    {
        private static void Postfix() { Net.Bind(); }
    }

    [HarmonyPatch(typeof(Server), "InitializeServerPackets")]
    internal static class Patch_ServerHandlers
    {
        private static void Postfix() { Net.Bind(); }
    }

    // ================================================================ fighting

    /// <summary>During a match a hit on a player goes to the match rules, not to the game's friendly-fire check.</summary>
    [HarmonyPatch(typeof(HitableActor), nameof(HitableActor.Hit))]
    internal static class Patch_HitPlayer
    {
        private static bool Prefix(HitableActor __instance, int damage, int hitEffect, Vector3 pos, int hitWeaponType)
        {
            Match m = Match.Instance;
            if (__instance.actorType != HitableActor.ActorType.Player || !m.Running) return true;
            if (!m.Mine || !m.Fighting || PlayerStatus.Instance.IsPlayerDead()) return false;
            InventoryItem held = Hotbar.Instance.currentItem;
            Net.HitRequest(__instance.GetId(), damage, held != null ? held.id : -1, hitEffect, pos, hitWeaponType == 1);
            return false;
        }
    }

    /// <summary>No damage while choosing, counting down or looking at the result.</summary>
    [HarmonyPatch(typeof(PlayerStatus), "HandleDamage")]
    internal static class Patch_NoDamageOutsideFight
    {
        private static bool Prefix() { return !LocalFighter.Instance.InArena || Match.Instance.Fighting; }
    }

    [HarmonyPatch(typeof(PlayerStatus), "PlayerDied")]
    internal static class Patch_Death
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(int damageFromPlayer)
        {
            if (!LocalFighter.Instance.InArena) return true;
            LocalFighter.Instance.KnockOut(damageFromPlayer);
            return false;
        }
    }

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.CheckIfGameOver))]
    internal static class Patch_NoGameOver
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix() { return !Match.Instance.Running; }
    }

    /// <summary>Orbs, bomb and flag change how fast the local player runs.</summary>
    [HarmonyPatch(typeof(PowerupInventory), nameof(PowerupInventory.GetSpeedMultiplier))]
    internal static class Patch_Speed
    {
        private static void Postfix(int[] playerPowerups, ref float __result)
        {
            if (playerPowerups == null && LocalFighter.Instance != null) __result *= LocalFighter.Instance.SpeedFactor;
        }
    }

    /// <summary>The beginner tasks must not go on because of arena weapons.</summary>
    [HarmonyPatch(typeof(Tutorial), "Update")]
    internal static class Patch_Tutorial
    {
        private static bool Prefix() { return LocalFighter.Instance == null || !LocalFighter.Instance.InArena; }
    }

    // ================================================================ the world waits

    [HarmonyPatch(typeof(GameLoop), "Update")]
    internal static class Patch_NoNewDay
    {
        private static bool Prefix() { return !Match.Instance.Running; }
    }

    [HarmonyPatch(typeof(GameLoop), "CheckMobSpawns")]
    internal static class Patch_NoMobSpawns
    {
        private static bool Prefix(GameLoop __instance)
        {
            if (!Match.Instance.Running) return true;
            __instance.Invoke("CheckMobSpawns", 5f);
            return false;
        }
    }

    /// <summary>The clock stands still during a match; whoever plays in an arena sees daylight.</summary>
    [HarmonyPatch(typeof(DayCycle), "Update")]
    internal static class Patch_Clock
    {
        private static void Prefix(DayCycle __instance, out Vector2 __state)
        {
            __state = new Vector2(-1f, 0f);
            if (!Match.Instance.Running) return;
            __state = new Vector2(__instance.timeSpeed, DayCycle.time);
            __instance.timeSpeed = 0f;
            if (Match.Instance.Mine) DayCycle.time = 0.25f;
        }

        private static void Postfix(DayCycle __instance, Vector2 __state)
        {
            if (__state.x < 0f) return;
            __instance.timeSpeed = __state.x;
            DayCycle.time = __state.y;
        }
    }

    // ================================================================ arena items stay in the arena

    [HarmonyPatch]
    internal static class Patch_NoWorldActions
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return new[] { "DropItem", "DropItemAtPosition", "PickupItem", "PickupInteract", "RequestBuild" }.Select(n => (MethodBase)AccessTools.Method(typeof(ClientSend), n)).Where(m => m != null);
        }

        private static bool Prefix() { return !LocalFighter.Instance.InArena; }
    }

    [HarmonyPatch(typeof(ClientSend), nameof(ClientSend.RequestChest))]
    internal static class Patch_NoChests
    {
        private static bool Prefix(bool use) { return !use || !LocalFighter.Instance.InArena; }
    }

    // ================================================================ menus and camera

    [HarmonyPatch(typeof(OtherInput), "IsAnyMenuOpen")]
    internal static class Patch_MenuOpen
    {
        private static void Postfix(ref bool __result)
        {
            if (Ui.Instance.TakesInput) __result = true;
        }
    }

    [HarmonyPatch(typeof(OtherInput), "Update")]
    internal static class Patch_MenuKeys
    {
        private static bool Prefix() { return !Ui.Instance.SwallowsKeys; }
    }

    /// <summary>The game only cycles through ids counted from zero; bots have higher ones.</summary>
    [HarmonyPatch(typeof(MoveCamera), "SpectateToggle")]
    internal static class Patch_Spectate
    {
        private static readonly AccessTools.FieldRef<MoveCamera, Transform> target = AccessTools.FieldRefAccess<MoveCamera, Transform>("playerTarget");
        private static readonly AccessTools.FieldRef<MoveCamera, int> current = AccessTools.FieldRefAccess<MoveCamera, int>("spectatingId");

        private static bool Prefix(MoveCamera __instance, int dir)
        {
            Match m = Match.Instance;
            if (!m.Running) return true;
            List<int> ids = m.Players.Where(f => f.Alive && f.Id != Game.MyId && Game.Player(f.Id) != null).Select(f => f.Id).OrderBy(i => i).ToList();
            if (ids.Count == 0) return false;
            int at = ids.IndexOf(current(__instance));
            int id = ids[((at < 0 ? 0 : at + dir) + ids.Count) % ids.Count];
            current(__instance) = id;
            target(__instance) = Game.Player(id).transform;
            return false;
        }
    }

    // ================================================================ together with MuckTD

    /// <summary>The Core display would lie on top of the match score.</summary>
    [HarmonyPatch]
    internal static class Patch_MuckTDDisplay
    {
        private static MethodBase Draw
        {
            get
            {
                Type t = AccessTools.TypeByName("MuckTD.UIManager");
                return t != null ? AccessTools.Method(t, "OnGUI") : null;
            }
        }

        private static bool Prepare() { return Draw != null; }
        private static MethodBase TargetMethod() { return Draw; }
        private static bool Prefix() { return !LocalFighter.Instance.InArena; }
    }

    /// <summary>MuckTD brings dead players back to its Core. A knocked-out duellist must stay out until the round ends.</summary>
    [HarmonyPatch]
    internal static class Patch_MuckTDRespawn
    {
        private static MethodBase Getter
        {
            get
            {
                Type t = AccessTools.TypeByName("MuckTD.RespawnManager");
                return t != null ? AccessTools.PropertyGetter(t, "CoreRespawnAvailable") : null;
            }
        }

        private static bool Prepare() { return Getter != null; }
        private static MethodBase TargetMethod() { return Getter; }

        private static void Postfix(ref bool __result)
        {
            if (Match.Instance.Running) __result = false;
        }
    }
}
