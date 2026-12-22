using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Monsters;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;

namespace QuickTools;

/// <summary>只看不改：速览、送礼、矿洞透视、倒计时。全部只画在本机屏幕上。</summary>
internal static class Info
{
    private static readonly string[] Seasons = { "spring", "summer", "fall", "winter" };
    private static readonly Dictionary<string, List<(string Id, string Name, int Taste)>> Tastes = new();

    private static readonly Dictionary<string, (string Name, Color Color)> Ores = new()
    {
        ["751"] = ("铜", Color.Orange), ["849"] = ("铜", Color.Orange),
        ["290"] = ("铁", Color.Silver), ["850"] = ("铁", Color.Silver),
        ["764"] = ("金", Color.Gold), ["VolcanoGoldNode"] = ("金", Color.Gold),
        ["765"] = ("铱", Color.Violet), ["95"] = ("放射", Color.Lime),
        ["843"] = ("火山晶", Color.OrangeRed), ["844"] = ("火山晶", Color.OrangeRed),
        ["2"] = ("钻石", Color.Cyan), ["4"] = ("红宝石", Color.Red), ["6"] = ("翡翠", Color.LimeGreen),
        ["8"] = ("紫水晶", Color.Magenta), ["10"] = ("黄玉", Color.Yellow), ["12"] = ("绿宝石", Color.Green),
        ["14"] = ("海蓝宝石", Color.DeepSkyBlue), ["44"] = ("宝石", Color.Pink), ["46"] = ("神秘石", Color.White),
        ["75"] = ("晶球", Color.Tan), ["76"] = ("晶球", Color.Tan), ["77"] = ("晶球", Color.Tan), ["819"] = ("晶球", Color.Tan)
    };

    private static List<(Vector2 Tile, string Text, Color Color)> marks = new();
    private static long marksAt;
    private static GameLocation? marksIn;

    public static void Forget()
    {
        Tastes.Clear();
        marks.Clear();
        marksIn = null;
    }

    // ---------------- 今日速览 ----------------

    public static string Luck()
    {
        double luck = Game1.player.team.sharedDailyLuck.Value;
        string word = luck > 0.07 ? "很好" : luck > 0.02 ? "好" : luck >= -0.02 ? "普通" : luck >= -0.07 ? "差" : "很差";
        return $"今天运气：{word}（{luck:+0.000;-0.000;0}）";
    }

    private static string WeatherName(string? id) => id switch
    {
        "Sun" => "晴", "Rain" => "雨", "Storm" => "雷雨", "Snow" => "雪", "Wind" => "大风",
        "GreenRain" => "绿雨", "Festival" => "晴（节日）", "Wedding" => "晴（婚礼）", _ => id ?? "?"
    };

    public static string Weather()
    {
        string today = Game1.isGreenRain ? "绿雨" : Game1.isLightning ? "雷雨" : Game1.isRaining ? "雨"
            : Game1.isSnowing ? "雪" : Game1.isDebrisWeather ? "大风" : "晴";
        string tomorrow = WeatherName(Game1.netWorldState.Value.GetWeatherForLocation("Default").WeatherForTomorrow);
        return $"天气：今天{today}，明天{tomorrow}";
    }

    public static IEnumerable<string> Birthdays()
    {
        var villagers = Cheats.Villagers();
        int season = Array.IndexOf(Seasons, Game1.currentSeason);
        var found = new List<string>();
        for (int ahead = 0; ahead <= 7; ahead++)
        {
            int day = Game1.dayOfMonth + ahead;
            string when = Seasons[(season + (day > 28 ? 1 : 0)) % 4];
            day = day > 28 ? day - 28 : day;
            foreach (var npc in villagers)
            {
                if (npc.Birthday_Day == day && npc.Birthday_Season == when)
                    found.Add(ahead == 0 ? $"今天生日：{npc.displayName}" : $"{ahead} 天后生日：{npc.displayName}（{day} 号）");
            }
        }
        if (found.Count == 0)
            found.Add("一周内没人过生日");
        return found;
    }

    // ---------------- 送礼 ----------------

    /// <summary>用游戏自己的判定把所有物品过一遍，留下最爱和喜欢的。</summary>
    public static List<(string Id, string Name, int Taste)> GiftsFor(NPC npc)
    {
        if (Tastes.TryGetValue(npc.Name, out var known))
            return known;
        var list = new List<(string, string, int)>();
        if (npc.CanReceiveGifts())
        {
            var objects = ItemRegistry.ItemTypes.First(type => type.Identifier == "(O)");
            foreach (string id in objects.GetAllIds())
            {
                if (ItemRegistry.Create("(O)" + id, 1, 0, allowNull: true) is not StardewValley.Object item || !item.canBeGivenAsGift())
                    continue;
                int taste = npc.getGiftTasteForThisItem(item);
                if (taste is NPC.gift_taste_love or NPC.gift_taste_like)
                    list.Add((item.QualifiedItemId, item.DisplayName, taste));
            }
        }
        return Tastes[npc.Name] = list.OrderBy(entry => entry.Item3).ThenBy(entry => entry.Item2).ToList();
    }

    // ---------------- 倒计时 ----------------

    private static string? Describe(Vector2 tile)
    {
        var location = Game1.currentLocation;
        location.objects.TryGetValue(tile, out var thing);
        location.terrainFeatures.TryGetValue(tile, out var feature);

        var dirt = feature as HoeDirt ?? (thing as IndoorPot)?.hoeDirt.Value;
        if (dirt?.crop is { } crop && !crop.forageCrop.Value)
        {
            string name = ItemRegistry.GetData(crop.indexOfHarvest.Value)?.DisplayName ?? "作物";
            if (crop.dead.Value)
                return name + "：枯了";
            int days;
            if (crop.currentPhase.Value >= crop.phaseDays.Count - 1)
                days = crop.fullyGrown.Value ? Math.Max(0, crop.dayOfCurrentPhase.Value) : 0;
            else
                days = Enumerable.Range(crop.currentPhase.Value, crop.phaseDays.Count - 1 - crop.currentPhase.Value)
                    .Sum(i => crop.phaseDays[i]) - crop.dayOfCurrentPhase.Value;
            return days <= 0 ? name + "：可以收了" : $"{name}：还要 {days} 天（按天天浇水算）";
        }
        if (feature is FruitTree tree)
            return tree.daysUntilMature.Value > 0 ? $"果树：还要 {tree.daysUntilMature.Value} 天长成" : $"果树：结了 {tree.fruit.Count} 个果";
        if (thing != null && thing is not IndoorPot && thing.heldObject.Value is { } held && thing.GetMachineData() != null)
        {
            if (thing.readyForHarvest.Value)
                return $"{held.DisplayName}：做好了";
            if (thing is Cask cask)
                return $"{held.DisplayName}：离下一档品质约 {Math.Ceiling(cask.daysToMature.Value)} 天到铱星";
            int minutes = thing.MinutesUntilReady;
            string left = minutes >= 1600 ? $"约 {Math.Round(minutes / 1600.0, 1)} 天" : $"{minutes / 60} 小时 {minutes % 60} 分";
            return $"{held.DisplayName}：还要 {left}";
        }
        return null;
    }

    public static void DrawCountdown(SpriteBatch b, Vector2 cursorTile)
    {
        if (Describe(cursorTile) is { } text)
            IClickableMenu.drawHoverText(b, text, Game1.smallFont);
    }

    // ---------------- 矿洞透视 ----------------

    private static void Scan(GameLocation location)
    {
        var found = new List<(Vector2, string, Color)>();
        foreach (var pair in location.objects.Pairs)
        {
            if (pair.Value is BreakableContainer)
                found.Add((pair.Key, "桶", Color.SandyBrown));
            else if (pair.Value is Chest chest && !chest.playerChest.Value)
                found.Add((pair.Key, "宝箱", Color.Gold));
            else if (Ores.TryGetValue(pair.Value.ItemId, out var ore) && pair.Value.IsBreakableStone())
                found.Add((pair.Key, ore.Name, ore.Color));
        }

        var layer = location.map.GetLayer("Buildings");
        for (int x = 0; x < (layer?.LayerWidth ?? 0); x++)
        {
            for (int y = 0; y < layer!.LayerHeight; y++)
            {
                int index = location.getTileIndexAt(x, y, "Buildings", "mine");
                if (index == 173)
                    found.Add((new Vector2(x, y), "梯子", Color.White));
                else if (index == 174)
                    found.Add((new Vector2(x, y), "竖井", Color.White));
            }
        }

        if (location is MineShaft mine && !mine.ladderHasSpawned && !mine.mustKillAllMonstersToAdvance()
            && AccessTools.Method(typeof(MineShaft), "shouldCreateLadderOnThisLevel").Invoke(mine, null) is true)
        {
            // 和 MineShaft.checkStoneForItems 用同一个随机种子和同一个概率算
            var player = Game1.player;
            int left = mine.stonesLeftOnThisLevel - 1;
            double chance = 0.02 + 1.0 / Math.Max(1, left) + player.LuckLevel / 100.0 + player.DailyLuck / 5.0;
            if (mine.EnemyCount == 0)
                chance += 0.04;
            if (player.hasBuff("dwarfStatue_1"))
                chance *= 1.25;
            foreach (var pair in location.objects.Pairs)
            {
                if (!pair.Value.IsBreakableStone())
                    continue;
                var random = Utility.CreateDaySaveRandom((int)pair.Key.X * 1000, (int)pair.Key.Y, mine.mineLevel);
                random.NextDouble();
                if (left == 0 || random.NextDouble() < chance)
                    found.Add((pair.Key, "★梯", Color.Aqua));
            }
        }
        marks = found;
    }

    public static void DrawXray(SpriteBatch b)
    {
        var location = Game1.currentLocation;
        if (location is not (MineShaft or VolcanoDungeon))
            return;
        if (location != marksIn || Environment.TickCount64 - marksAt > 250)
        {
            Scan(location);
            marksIn = location;
            marksAt = Environment.TickCount64;
        }

        // 同一格有两个标记时（矿石同时出梯子）上下错开
        var stacked = new Dictionary<Vector2, int>();
        foreach (var (tile, text, color) in marks)
        {
            int level = stacked.GetValueOrDefault(tile);
            stacked[tile] = level + 1;
            Vector2 at = Game1.GlobalToLocal(Game1.viewport, tile * 64f);
            var size = Game1.smallFont.MeasureString(text);
            var position = new Vector2(at.X + 32 - size.X / 2, at.Y + 6 + level * 28);
            b.Draw(Game1.staminaRect, new Rectangle((int)position.X - 4, (int)position.Y, (int)size.X + 8, 26), Color.Black * 0.5f);
            b.DrawString(Game1.smallFont, text, position, color);
        }
        foreach (var monster in location.characters.OfType<Monster>())
        {
            Vector2 at = Game1.GlobalToLocal(Game1.viewport, monster.Position);
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X + 24, (int)at.Y - 40, 16, 16), Color.Red * 0.8f);
        }
    }
}
