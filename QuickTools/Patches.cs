using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;

namespace QuickTools;

internal static class Patches
{
    private static Config config = new();

    public static void Apply(Harmony harmony, Config current)
    {
        config = current;

        harmony.Patch(AccessTools.Method(typeof(Farmer), nameof(Farmer.getMovementSpeed)),
            postfix: new HarmonyMethod(typeof(Patches), nameof(Speed)));
        harmony.Patch(AccessTools.Method(typeof(Farmer), nameof(Farmer.takeDamage)),
            prefix: new HarmonyMethod(typeof(Patches), nameof(TakeDamage)));
        harmony.Patch(AccessTools.Method(typeof(Farmer), nameof(Farmer.gainExperience)),
            prefix: new HarmonyMethod(typeof(Patches), nameof(Experience)));
        harmony.Patch(AccessTools.Method(typeof(GameLocation), nameof(GameLocation.damageMonster), new[]
            {
                typeof(Rectangle), typeof(int), typeof(int), typeof(bool), typeof(float), typeof(int),
                typeof(float), typeof(float), typeof(bool), typeof(Farmer), typeof(bool)
            }),
            prefix: new HarmonyMethod(typeof(Patches), nameof(Damage)));
        harmony.Patch(AccessTools.Method(typeof(MineShaft), nameof(MineShaft.checkStoneForItems)),
            postfix: new HarmonyMethod(typeof(Patches), nameof(Ladder)));
        // 游戏给别人发系统消息（成就、里程碑、传说鱼…）都走这一个函数
        harmony.Patch(AccessTools.Method(typeof(Multiplayer), "sendChatInfoMessage"),
            prefix: new HarmonyMethod(typeof(Patches), nameof(Broadcast)));
        // 工具一下搞定：打之前把目标血量压到一下就倒
        harmony.Patch(AccessTools.Method(typeof(Tree), nameof(Tree.performToolAction)),
            prefix: new HarmonyMethod(typeof(Patches), nameof(Chop)));
        harmony.Patch(AccessTools.Method(typeof(FruitTree), nameof(FruitTree.performToolAction)),
            prefix: new HarmonyMethod(typeof(Patches), nameof(ChopFruit)));
        harmony.Patch(AccessTools.Method(typeof(ResourceClump), nameof(ResourceClump.performToolAction)),
            prefix: new HarmonyMethod(typeof(Patches), nameof(BreakClump)));
        harmony.Patch(AccessTools.Method(typeof(Pickaxe), nameof(Pickaxe.DoFunction)),
            prefix: new HarmonyMethod(typeof(Patches), nameof(Mine)));
    }

    private static void Speed(Farmer __instance, ref float __result)
    {
        if (Runner.On("speed") && __instance == Game1.player && Game1.CurrentEvent == null)
            __result *= (float)config.Numbers.GetValueOrDefault("speed", 1.5);
    }

    private static bool TakeDamage(Farmer __instance)
    {
        return !(Runner.On("health") && __instance == Game1.player);
    }

    private static void Experience(Farmer __instance, ref int howMuch)
    {
        if (Runner.On("exp") && !Cheats.ExactExperience && __instance == Game1.player)
            howMuch = (int)Math.Round(howMuch * config.Numbers.GetValueOrDefault("exp", 2));
    }

    private static void Damage(ref int minDamage, ref int maxDamage, Farmer who)
    {
        if (Runner.On("onehit") && who == Game1.player)
            minDamage = maxDamage = 100000;
    }

    private static void Ladder(MineShaft __instance, int x, int y, Farmer who)
    {
        if (!Runner.On("ladder") || who != Game1.player || __instance.ladderHasSpawned || __instance.mustKillAllMonstersToAdvance())
            return;
        if (AccessTools.Method(typeof(MineShaft), "shouldCreateLadderOnThisLevel").Invoke(__instance, null) is true)
            __instance.createLadderDown(x, y);
    }

    private static bool Own(Tool t) => Runner.On("onehit_tool") && t.getLastFarmerToUse() == Game1.player;

    private static void Chop(Tree __instance, Tool t)
    {
        if (t is Axe && Own(t) && __instance.health.Value > 0.1f)
            __instance.health.Value = 0.1f;
    }

    private static void ChopFruit(FruitTree __instance, Tool t)
    {
        if (t is Axe && Own(t) && __instance.health.Value > 0.1f)
            __instance.health.Value = 0.1f;
    }

    private static void BreakClump(ResourceClump __instance, Tool t)
    {
        if (t is not (Axe or Pickaxe) || !Own(t) || __instance.health.Value <= 0.1f)
            return;
        // 工具等级不够时游戏本来就不掉血，这里也别动
        int need = __instance.parentSheetIndex.Value switch { 600 => 1, 602 or 672 => 2, 148 or 622 => 3, _ => 0 };
        if (t.upgradeLevel.Value >= need)
            __instance.health.Value = 0.1f;
    }

    private static void Mine(GameLocation location, int x, int y, Farmer who)
    {
        if (Runner.On("onehit_tool") && who == Game1.player
            && location.objects.TryGetValue(new Vector2(x / 64, y / 64), out var rock)
            && rock.IsBreakableStone() && rock.MinutesUntilReady > 1)
            rock.MinutesUntilReady = 1;
    }

    private static bool Broadcast()
    {
        return !config.BlockMyBroadcasts;
    }
}
