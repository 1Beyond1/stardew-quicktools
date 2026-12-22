using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;

namespace QuickTools;

/// <summary>
/// 按范围做的一键操作。只动当前地图：游戏把掉落、经验、声音都算在玩家所在地图，
/// 客人也只能可靠地改自己站的这张。
/// </summary>
internal sealed class FarmOps
{
    private readonly Config config;

    public FarmOps(Config config) => this.config = config;

    private static IEnumerable<(Vector2 Tile, HoeDirt Dirt)> Dirt(GameLocation location)
    {
        foreach (var pair in location.terrainFeatures.Pairs.ToList())
        {
            if (pair.Value is HoeDirt dirt)
                yield return (pair.Key, dirt);
        }
        foreach (var pair in location.objects.Pairs.ToList())
        {
            if (pair.Value is IndoorPot pot && pot.hoeDirt.Value != null)
                yield return (pair.Key, pot.hoeDirt.Value);
        }
    }

    public void Grow()
    {
        if (!Reach.TryUse(config, out var inside))
            return;
        int count = 0;
        foreach (var (tile, dirt) in Dirt(Game1.currentLocation))
        {
            if (inside(tile) && dirt.crop is { } crop && !crop.dead.Value)
            {
                crop.growCompletely();
                count++;
            }
        }
        Runner.Say($"催熟了 {count} 株");
    }

    public void Water()
    {
        if (!Reach.TryUse(config, out var inside))
            return;
        int count = 0;
        foreach (var (tile, dirt) in Dirt(Game1.currentLocation))
        {
            if (inside(tile) && dirt.state.Value == 0)
            {
                dirt.state.Value = 1;
                count++;
            }
        }
        Runner.Say($"浇了 {count} 格");
    }

    public void Harvest()
    {
        if (!Reach.TryUse(config, out var inside))
            return;
        int count = 0;
        foreach (var (tile, dirt) in Dirt(Game1.currentLocation))
        {
            if (!inside(tile) || dirt.crop is not { } crop || !dirt.readyForHarvest())
                continue;
            int phaseDay = crop.dayOfCurrentPhase.Value;
            if (crop.harvest((int)tile.X, (int)tile.Y, dirt))
            {
                dirt.destroyCrop(false);
                count++;
            }
            else if (crop.dayOfCurrentPhase.Value != phaseDay)
                count++; // 可再生作物收完返回 false
        }
        Runner.Say($"收了 {count} 株");
    }

    /// <summary>把手上的种子或肥料铺到范围内的空耕地，从近到远。</summary>
    public void Plant()
    {
        var player = Game1.player;
        var held = player.ActiveObject;
        if (held == null || (held.Category != -74 && held.Category != -19))
        {
            Runner.Say("手上先拿种子或肥料");
            return;
        }
        if (!Reach.TryUse(config, out var inside))
            return;

        bool fertilizer = held.Category == -19;
        string id = held.ItemId;
        string name = held.DisplayName;
        int used = 0;
        var targets = Dirt(Game1.currentLocation)
            .Where(spot => inside(spot.Tile))
            .OrderBy(spot => Vector2.DistanceSquared(spot.Tile, player.Tile))
            .ToList();
        foreach (var (_, dirt) in targets)
        {
            if (player.ActiveObject != held)
                break; // 用完了
            if ((!fertilizer && dirt.crop != null) || !dirt.canPlantThisSeedHere(id, fertilizer))
                continue;
            if (!dirt.plant(id, player, fertilizer))
                continue;
            used++;
            player.reduceActiveItemByOne();
        }
        Runner.Say(used > 0 ? $"用了 {used} 个{name}" : "范围里没有能种的耕地（要先锄好、季节对得上）");
    }

    /// <summary>清掉杂草、树枝、石头和矿石，掉落物直接进背包。</summary>
    public void Clear()
    {
        if (!Reach.TryUse(config, out var inside))
            return;
        var location = Game1.currentLocation;
        var player = Game1.player;
        var before = location.debris.ToHashSet();
        int count = 0;
        foreach (var pair in location.objects.Pairs.ToList())
        {
            var (tile, thing) = (pair.Key, pair.Value);
            if (!inside(tile))
                continue;
            if (thing.IsWeeds())
            {
                thing.cutWeed(player);
                location.objects.Remove(tile);
            }
            else if (thing.IsTwig())
            {
                location.debris.Add(new Debris(ItemRegistry.Create("(O)388"), tile * 64f));
                player.gainExperience(2, 1);
                location.objects.Remove(tile);
            }
            else if (thing.IsBreakableStone())
                location.destroyObject(tile, player); // 掉落、经验、矿洞梯子都按正常敲碎算
            else
                continue;
            count++;
        }
        PickUp(location, before);
        Runner.Say($"清掉了 {count} 个");
    }

    /// <summary>把这次新掉出来的东西收进背包；放不下的留在地上。</summary>
    private static void PickUp(GameLocation location, HashSet<Debris> before)
    {
        foreach (var debris in location.debris.ToList())
        {
            if (before.Contains(debris) || (debris.item == null && string.IsNullOrEmpty(debris.itemId.Value)))
                continue;
            if (debris.collect(Game1.player))
                location.debris.Remove(debris);
        }
    }

    /// <summary>果树、浆果丛、野外采集物（鸡蛋松露这些也算）。</summary>
    public void Gather()
    {
        if (!Reach.TryUse(config, out var inside))
            return;
        var location = Game1.currentLocation;
        var player = Game1.player;
        int count = 0;
        bool full = false;

        foreach (var pair in location.objects.Pairs.ToList())
        {
            var (tile, thing) = (pair.Key, pair.Value);
            if (!inside(tile) || !thing.IsSpawnedObject || thing is Chest || thing.questItem.Value)
                continue;
            // 和亲手捡一样算品质和经验
            var random = Utility.CreateDaySaveRandom(tile.X, tile.Y * 777f);
            int quality = thing.Quality;
            if (thing.isForage())
                thing.Quality = location.GetHarvestSpawnedObjectQuality(player, true, thing.TileLocation, random);
            if (!player.couldInventoryAcceptThisItem(thing))
            {
                thing.Quality = quality;
                full = true;
                continue;
            }
            bool indoors = location.isFarmBuildingInterior();
            if (indoors)
                player.gainExperience(0, 5);
            else if (thing.isForage())
                location.OnHarvestedForage(player, thing);
            player.addItemToInventoryBool(thing.getOne());
            Game1.stats.ItemsForaged++;
            if (player.professions.Contains(13) && random.NextDouble() < 0.2 && !indoors && player.couldInventoryAcceptThisItem(thing))
            {
                player.addItemToInventoryBool(thing.getOne());
                player.gainExperience(2, 7);
            }
            location.objects.Remove(tile);
            count++;
        }

        foreach (var pair in location.terrainFeatures.Pairs.ToList())
        {
            if (!inside(pair.Key) || pair.Value is not FruitTree tree)
                continue;
            while (tree.fruit.Count > 0)
            {
                // 被雷劈过的果树结的是煤
                var fruit = tree.struckByLightningCountdown.Value > 0
                    ? ItemRegistry.Create("(O)382")
                    : ItemRegistry.Create(tree.fruit[0].QualifiedItemId, 1, tree.GetQuality());
                if (!player.addItemToInventoryBool(fruit))
                {
                    full = true;
                    break;
                }
                tree.fruit.RemoveAt(0);
                count++;
            }
        }

        var bushes = location.terrainFeatures.Values.OfType<Bush>()
            .Concat(location.largeTerrainFeatures.OfType<Bush>())
            .Concat(location.objects.Values.OfType<IndoorPot>().Select(pot => pot.bush.Value).Where(bush => bush != null))
            .ToList();
        foreach (var bush in bushes)
        {
            // 4 号是金核桃树丛（全队进度，会广播），不碰
            if (!inside(bush.Tile) || bush.size.Value == 4 || bush.townBush.Value || !bush.readyForHarvest() || !bush.inBloom())
                continue;
            string? id = bush.GetShakeOffItem();
            if (id == null)
                continue;
            bool tea = bush.size.Value == 3;
            int amount = tea ? 1 : 1 + player.ForagingLevel / 4;
            var item = ItemRegistry.Create(id, amount, !tea && player.professions.Contains(16) ? 4 : 0);
            if (!player.addItemToInventoryBool(item))
            {
                full = true;
                continue;
            }
            if (!tea)
                player.gainExperience(2, amount);
            bush.tileSheetOffset.Value = 0;
            bush.setUpSourceRect();
            count += amount;
        }

        Runner.Say(full ? $"收了 {count} 个，背包放不下了" : $"收了 {count} 个");
    }

    public void FinishMachines()
    {
        if (!Reach.TryUse(config, out var inside))
            return;
        int count = 0;
        foreach (var pair in Game1.currentLocation.objects.Pairs.ToList())
        {
            var machine = pair.Value;
            // 木桶按天陈酿，不走这套计时，跳过
            if (!inside(pair.Key) || machine is Cask || machine.GetMachineData() is not { } data)
                continue;
            if (machine.heldObject.Value == null || machine.readyForHarvest.Value || machine.MinutesUntilReady <= 0)
                continue;
            // 直接改字段：走游戏的计时函数会播放别人也听得到的提示音
            machine.MinutesUntilReady = 0;
            machine.readyForHarvest.Value = true;
            machine.showNextIndex.Value = data.ShowNextIndexWhenReady;
            count++;
        }
        Runner.Say($"完成了 {count} 台机器");
    }

    public void CollectMachines()
    {
        if (!Reach.TryUse(config, out var inside))
            return;
        int count = 0;
        foreach (var pair in Game1.currentLocation.objects.Pairs.ToList())
        {
            var machine = pair.Value;
            if (!inside(pair.Key) || !machine.readyForHarvest.Value || machine.heldObject.Value == null)
                continue;
            machine.checkForAction(Game1.player);
            if (machine.readyForHarvest.Value && machine.heldObject.Value != null)
            {
                Runner.Say($"收了 {count} 个，背包放不下了");
                return;
            }
            count++;
        }
        Runner.Say($"收了 {count} 个");
    }

    public void PetAnimals()
    {
        if (Game1.timeOfDay >= 1900)
        {
            Runner.Say("晚上 7 点后动物睡了");
            return;
        }
        // 手上拿着金饼干时抚摸会把它喂掉
        if (Game1.player.ActiveObject?.QualifiedItemId == "(O)GoldenAnimalCracker")
        {
            Runner.Say("先把手上的金饼干收起来");
            return;
        }
        if (!Reach.TryUse(config, out var inside))
            return;
        int count = 0;
        foreach (var animal in Game1.currentLocation.animals.Values.ToList())
        {
            if (animal.wasPet.Value || !inside(animal.Tile))
                continue;
            animal.pet(Game1.player);
            if (animal.wasPet.Value)
                count++;
        }
        Runner.Say($"摸了 {count} 只");
    }
}
