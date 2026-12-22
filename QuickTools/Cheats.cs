using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buffs;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Tools;

namespace QuickTools;

internal static class Cheats
{
    /// <summary>为真时经验倍率不生效（“升一级”要给准确的经验量）。</summary>
    public static bool ExactExperience;

    private const string MagnetBuff = "local.QuickTools.magnet";
    private static double magnetApplied;
    /// <summary>上一次传送前的位置。</summary>
    private static (string Location, int X, int Y)? previous;

    public static void Forget() => previous = null;

    public static void Update(uint ticks, Config config)
    {
        var player = Game1.player;

        if (Runner.On("can") && player.CurrentTool is WateringCan can)
            can.WaterLeft = can.waterCanMax;

        // 拾取范围用游戏自带的增益机制加，增益图标只有自己看得到
        double magnet = Runner.On("magnet") ? config.Numbers.GetValueOrDefault("magnet", 4) : 0;
        if (player.hasBuff(MagnetBuff) && magnet != magnetApplied)
            player.buffs.Remove(MagnetBuff);
        if (magnet > 0 && !player.hasBuff(MagnetBuff))
        {
            var effects = new BuffEffects();
            effects.MagneticRadius.Value = (float)(player.BaseMagneticRadius * (magnet - 1));
            player.applyBuff(new Buff(MagnetBuff, displayName: "拾取范围", duration: Buff.ENDLESS,
                iconTexture: Game1.buffsIcons, iconSheetIndex: 0, effects: effects));
            magnetApplied = magnet;
        }

        // 和“自动上钩”附魔做的事一样
        if (Runner.On("autohook") && player.CurrentTool is FishingRod
            {
                isFishing: true, isNibbling: true, hit: false, isReeling: false,
                pullingOutOfWater: false, fishCaught: false, showingTreasure: false
            } hooked)
        {
            hooked.timePerBobberBob = 1f;
            hooked.timeUntilFishingNibbleDone = FishingRod.maxTimeToNibble;
            hooked.DoFunction(player.currentLocation, (int)hooked.bobber.X, (int)hooked.bobber.Y, 1, player);
        }

        if (Runner.On("stamina"))
            player.stamina = player.MaxStamina;
        if (Runner.On("health"))
            player.health = player.maxHealth;
        if (Runner.On("noclip"))
            player.ignoreCollisions = true;
        if (Runner.On("freeze") && Context.IsMainPlayer)
            Game1.gameTimeInterval = 0;

        if (Runner.On("gifts") && ticks % 30 == 0)
        {
            foreach (var friendship in player.friendshipData.Values)
            {
                friendship.GiftsToday = 0;
                friendship.GiftsThisWeek = 0;
            }
        }

        if (Runner.On("fish_bite") && player.CurrentTool is FishingRod { isFishing: true } rod && rod.timeUntilFishingBite > 0)
            rod.fishingBiteAccumulator = rod.timeUntilFishingBite;

        if (Game1.activeClickableMenu is BobberBar bar && !bar.fadeOut)
        {
            if (Runner.On("fish_treasure"))
            {
                bar.treasure = true;
                bar.treasureCaught = true;
            }
            // 设得比 1 大：下一帧扣完进度再截断到 1，仍然算钓上
            if (Runner.On("fish_win"))
                bar.distanceFromCatching = 2f;
        }
    }

    /// <summary>房主改所有地图；客人只改当前所在的地图。</summary>
    private static List<GameLocation> Locations()
    {
        if (!Context.IsMainPlayer)
            return new List<GameLocation> { Game1.currentLocation };
        var all = new List<GameLocation>();
        Utility.ForEachLocation(location =>
        {
            all.Add(location);
            return true;
        });
        return all;
    }

    public static void MaxAnimals()
    {
        int count = 0;
        foreach (var location in Locations())
        {
            foreach (var animal in location.animals.Values)
            {
                animal.friendshipTowardFarmer.Value = 1000;
                animal.happiness.Value = 255;
                count++;
            }
        }
        Runner.Say($"改了 {count} 只动物");
    }

    public static void FinishBuildings()
    {
        int count = 0;
        foreach (var location in Locations())
        {
            foreach (var building in location.buildings)
            {
                if (building.daysOfConstructionLeft.Value <= 0 && building.daysUntilUpgrade.Value <= 0)
                    continue;
                building.FinishConstruction();
                count++;
            }
        }
        Runner.Say($"完工 {count} 座建筑");
    }

    public static IReadOnlyList<NPC> Villagers()
    {
        var list = new List<NPC>();
        if (!Context.IsWorldReady)
            return list;
        Utility.ForEachVillager(npc =>
        {
            if (npc.CanSocialize)
                list.Add(npc);
            return true;
        });
        return list.GroupBy(npc => npc.Name).Select(group => group.First()).OrderBy(npc => npc.displayName).ToList();
    }

    private static int MaxPoints(NPC npc, Friendship friendship)
    {
        if (friendship.IsMarried())
            return 3500;
        return npc.datable.Value && !friendship.IsDating() ? 2000 : 2500;
    }

    public static void MaxFriendship(NPC npc)
    {
        if (!Game1.player.friendshipData.TryGetValue(npc.Name, out var friendship))
            Game1.player.friendshipData.Add(npc.Name, friendship = new Friendship());
        friendship.Points = Math.Max(friendship.Points, MaxPoints(npc, friendship));
    }

    public static void AddHeart(NPC npc)
    {
        if (!Game1.player.friendshipData.TryGetValue(npc.Name, out var friendship))
            Game1.player.friendshipData.Add(npc.Name, friendship = new Friendship());
        friendship.Points = Math.Min(friendship.Points + 250, MaxPoints(npc, friendship));
        Runner.Say($"{npc.displayName}：{friendship.Points / 250} 心");
    }

    public static void LevelUp(int skill)
    {
        var player = Game1.player;
        int level = player.GetUnmodifiedSkillLevel(skill);
        if (level >= 10)
        {
            Runner.Say("已经 10 级");
            return;
        }
        ExactExperience = true;
        try
        {
            player.gainExperience(skill, Farmer.getBaseExperienceForLevel(level + 1) - player.experiencePoints[skill]);
        }
        finally
        {
            ExactExperience = false;
        }
        Runner.Say($"升到 {level + 1} 级（职业选择在睡觉时弹出）");
    }

    public static void UnlockRecipes()
    {
        var player = Game1.player;
        int count = 0;
        foreach (string name in CraftingRecipe.craftingRecipes.Keys)
        {
            if (player.craftingRecipes.TryAdd(name, 0))
                count++;
        }
        foreach (string name in CraftingRecipe.cookingRecipes.Keys)
        {
            if (player.cookingRecipes.TryAdd(name, 0))
                count++;
        }
        Runner.Say($"解锁了 {count} 个配方");
    }

    public static void ExpandBackpack()
    {
        var player = Game1.player;
        player.MaxItems = Math.Max(player.MaxItems, 36);
        while (player.Items.Count < player.MaxItems)
            player.Items.Add(null);
        Runner.Say("背包 36 格");
    }

    /// <summary>直接给物品，不让游戏当成“捡到的”（不推进任务、全队订单和成就）。</summary>
    public static bool Give(string qualifiedId, int amount, int quality)
    {
        while (amount > 0)
        {
            var item = ItemRegistry.Create(qualifiedId, 1, quality, allowNull: true);
            if (item == null)
                return false;
            item.Stack = Math.Clamp(amount, 1, Math.Max(1, item.maximumStackSize()));
            int stack = item.Stack;
            item.HasBeenInInventory = true;
            if (!Game1.player.addItemToInventoryBool(item))
                return false;
            amount -= stack;
        }
        return true;
    }

    public static void SetTime(int target)
    {
        if (target > Game1.timeOfDay)
        {
            while (Game1.timeOfDay < target)
                Game1.performTenMinuteClockUpdate();
        }
        else if (target < Game1.timeOfDay)
        {
            // 先退到目标的前 10 分钟，再让游戏走一格，好刷新光线和村民
            Game1.timeOfDay = target % 100 == 0 ? target - 50 : target - 10;
            Game1.performTenMinuteClockUpdate();
        }
    }

    public static void RememberHere() =>
        previous = (Game1.currentLocation.NameOrUniqueName, Game1.player.TilePoint.X, Game1.player.TilePoint.Y);

    public static void GoBack()
    {
        if (previous is { } place)
            Warp(place.Location, place.X, place.Y);
        else
            Runner.Say("还没有传送过");
    }

    public static void NextMineLevel()
    {
        if (Game1.currentLocation is not MineShaft mine)
        {
            Runner.Say("在矿井或骷髅洞里才能用");
            return;
        }
        if (mine.mineLevel is 120 or 77377)
        {
            Runner.Say("这里没有下一层");
            return;
        }
        int level = mine.mineLevel + 1;
        Game1.activeClickableMenu?.exitThisMenuNoSound();
        Game1.enterMine(level);
    }

    public static void WarpToVillager(NPC npc)
    {
        if (npc.currentLocation is not { } location)
        {
            Runner.Say($"找不到{npc.displayName}");
            return;
        }
        Vector2 tile = Utility.getRandomAdjacentOpenTile(npc.Tile, location);
        if (tile == Vector2.Zero)
            tile = npc.Tile;
        Warp(location.NameOrUniqueName, (int)tile.X, (int)tile.Y);
    }

    public static void Warp(string location, int x, int y)
    {
        RememberHere();
        Game1.activeClickableMenu?.exitThisMenuNoSound();
        Game1.warpFarmer(location, x, y, false);
    }

    public static void WarpTo(string location)
    {
        if (location == "FarmHouse")
        {
            var home = Utility.getHomeOfFarmer(Game1.player);
            Point entry = home.getEntryLocation();
            Warp(home.NameOrUniqueName, entry.X, entry.Y);
            return;
        }
        int x = 0, y = 0;
        Utility.getDefaultWarpLocation(location, ref x, ref y);
        if (x == 0 && y == 0)
        {
            Runner.Say("游戏没给这个地点的落点");
            return;
        }
        Warp(location, x, y);
    }
}
