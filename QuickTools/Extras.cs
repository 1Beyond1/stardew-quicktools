using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;

namespace QuickTools;

/// <summary>随身商店、远程开箱、整理和出货。</summary>
internal sealed class Extras
{
    public static readonly (string Key, string Name, int[] Categories)[] ShipKinds =
    {
        ("fish", "鱼", new[] { -4 }),
        ("crop", "蔬果花", new[] { -75, -79, -80 }),
        ("forage", "采集物", new[] { -81, -23, -27 }),
        ("mineral", "矿石宝石", new[] { -2, -12, -15 }),
        ("animal", "动物产品", new[] { -5, -6, -14, -18 }),
        ("artisan", "工匠制品", new[] { -26 }),
        ("cooking", "料理", new[] { -7 }),
        ("monster", "怪物战利品和垃圾", new[] { -28, -20 })
    };

    private static readonly (string Id, string Name, string? Owner)[] ShopList =
    {
        ("SeedShop", "皮埃尔杂货", "Pierre"), ("Joja", "Joja 超市", null), ("Blacksmith", "铁匠铺", "Clint"),
        ("ClintUpgrade", "工具升级", "Clint"), ("AnimalShop", "玛妮牧场", "Marnie"), ("Carpenter", "木匠铺材料", "Robin"),
        ("FishShop", "渔具店", "Willy"), ("Saloon", "餐吧", "Gus"), ("Hospital", "诊所", "Harvey"),
        ("AdventureShop", "冒险家公会", "Marlon"), ("Sandy", "沙漠绿洲", "Sandy"), ("ShadowShop", "科罗布斯", "Krobus"),
        ("Dwarf", "矮人", "Dwarf"), ("Traveler", "旅行货车", null), ("VolcanoShop", "火山矮人", null),
        ("QiGemShop", "齐钻商店", null), ("Casino", "赌场", null), ("HatMouse", "帽子鼠", null),
        ("IceCreamStand", "冰淇淋摊", null), ("Bookseller", "书商", null)
    };

    private readonly Config config;
    private List<(string Name, Chest Chest, GameLocation Location)> chests = new();
    private (Chest Chest, GameLocation Location, bool Locked)? open;
    /// <summary>背包进了新东西，空下来时整理。</summary>
    public bool InventoryDirty;

    public Extras(Config config) => this.config = config;

    public void Forget()
    {
        chests.Clear();
        open = null;
        InventoryDirty = false;
    }

    // ---------------- 商店 ----------------

    public static List<(string Id, string Name, string? Owner)> Shops()
    {
        if (!Context.IsWorldReady)
            return new();
        var data = DataLoader.Shops(Game1.content);
        return ShopList.Where(shop => data.ContainsKey(shop.Id)).ToList();
    }

    public static void OpenShop(int index)
    {
        var shops = Shops();
        if (index < 0 || index >= shops.Count)
            return;
        Game1.activeClickableMenu?.exitThisMenuNoSound();
        if (!Utility.TryOpenShopMenu(shops[index].Id, shops[index].Owner))
            Runner.Say("这家店现在打不开");
    }

    // ---------------- 箱子 ----------------

    private static List<GameLocation> Reachable()
    {
        var all = new List<GameLocation>();
        Utility.ForEachLocation(location =>
        {
            // 客人只有自己所在和常驻同步的地图（农场及其建筑）数据是准的
            if (Context.IsMainPlayer || location == Game1.currentLocation
                || location.isAlwaysActive.Value || location.Root?.Value.isAlwaysActive.Value == true)
                all.Add(location);
            return true;
        });
        return all;
    }

    private static string Peek(Chest chest)
    {
        var names = chest.GetItemsForPlayer().Where(item => item != null).Select(item => item.DisplayName).Take(2).ToList();
        return names.Count == 0 ? "空" : string.Join("、", names);
    }

    public void ScanChests()
    {
        chests = new();
        if (!Context.IsWorldReady)
            return;
        foreach (var location in Reachable())
        {
            foreach (var pair in location.objects.Pairs)
            {
                if (pair.Value is Chest { playerChest.Value: true } chest && chest.SpecialChestType != Chest.SpecialChestTypes.JunimoChest)
                    chests.Add(($"{location.DisplayName}：{Peek(chest)} ({(int)pair.Key.X},{(int)pair.Key.Y})", chest, location));
            }
            if (location is FarmHouse house && house.fridgePosition != Point.Zero)
                chests.Add(($"{location.DisplayName}：冰箱 {Peek(house.fridge.Value)}", house.fridge.Value, location));
        }
    }

    public IReadOnlyList<string> ChestNames() => chests.Select(entry => entry.Name).ToList();

    public void OpenChest(int index)
    {
        if (index < 0 || index >= chests.Count)
        {
            Runner.Say("没有箱子");
            return;
        }
        var (_, chest, location) = chests[index];
        // 列表是上次扫的：箱子被搬走后，往旧对象里放东西会丢
        bool still = location.objects.Values.Contains(chest) || (location is FarmHouse house && house.fridge.Value == chest);
        if (!still)
        {
            ScanChests();
            Runner.Say("箱子挪过了，列表刷新了，再选一次");
            return;
        }
        var mutex = chest.GetMutex();
        if (mutex.IsLocked() && !mutex.IsLockHeld())
        {
            Runner.Say("这个箱子对方正开着");
            return;
        }
        bool here = location == Game1.currentLocation;
        // 人在别处时拿不到锁，所以对方在那张地图就不开，免得两边同时动
        if (!here && location.farmers.Any(farmer => farmer != Game1.player))
        {
            Runner.Say("对方在那边，这个箱子现在不能远程开");
            return;
        }
        Game1.activeClickableMenu?.exitThisMenuNoSound();
        if (here)
        {
            mutex.RequestLock(() =>
            {
                open = (chest, location, true);
                chest.ShowMenu();
            }, () => Runner.Say("这个箱子对方正开着"));
        }
        else
        {
            open = (chest, location, false);
            chest.ShowMenu();
        }
    }

    public void Update()
    {
        if (open is { } current)
        {
            if (Game1.activeClickableMenu is not ItemGrabMenu)
            {
                if (current.Locked && current.Chest.GetMutex().IsLockHeld())
                    current.Chest.GetMutex().ReleaseLock();
                open = null;
            }
            else if (!current.Locked && current.Location.farmers.Any(farmer => farmer != Game1.player))
            {
                Game1.activeClickableMenu.emergencyShutDown();
                Game1.exitActiveMenu();
                open = null;
                Game1.addHUDMessage(new HUDMessage("对方过来了，箱子先关了", HUDMessage.error_type));
            }
        }

        if (Runner.On("autotidy") && InventoryDirty && Context.IsPlayerFree && !Game1.player.UsingTool)
        {
            InventoryDirty = false;
            Tidy();
        }
    }

    // ---------------- 整理和出货 ----------------

    /// <summary>第一行（快捷栏）不动，后面的合并堆叠并排序。</summary>
    private static bool Tidy()
    {
        var items = Game1.player.Items;
        if (items.Count <= 12)
            return false;
        var rest = items.Skip(12).ToList();
        var before = rest.ToList();
        ItemGrabMenu.organizeItemsInList(rest);
        for (int i = 0; i < rest.Count; i++)
        {
            if (!ReferenceEquals(before[i], rest[i]))
                items[12 + i] = rest[i];
        }
        return true;
    }

    public static void TidyBackpack() => Runner.Say(Tidy() ? "背包整理好了（第一行没动）" : "背包只有一行，没什么可整理的");

    public static void TidyChests()
    {
        int count = 0;
        var location = Game1.currentLocation;
        var here = location.objects.Values.OfType<Chest>().Where(chest => chest.playerChest.Value).ToList();
        if (location is FarmHouse house && house.fridgePosition != Point.Zero)
            here.Add(house.fridge.Value);
        foreach (var chest in here)
        {
            if (chest.GetMutex().IsLocked())
                continue;
            ItemGrabMenu.organizeItemsInList(chest.GetItemsForPlayer());
            chest.clearNulls();
            count++;
        }
        Runner.Say($"整理了 {count} 个箱子");
    }

    private IEnumerable<Item> ToShip()
    {
        var categories = ShipKinds.Where(kind => config.ShipCategories.Contains(kind.Key)).SelectMany(kind => kind.Categories).ToHashSet();
        return Game1.player.Items
            .Where(item => item is StardewValley.Object { bigCraftable.Value: false } thing && thing.canBeShipped()
                && categories.Contains(item.Category) && !config.Favorites.Contains(item.QualifiedItemId))
            .ToList();
    }

    public string ShipPreview()
    {
        if (!Context.IsWorldReady)
            return "";
        var list = ToShip().ToList();
        return list.Count == 0 ? "按上面的类别没有可出货的" : $"会出货 {list.Count} 组，约 {list.Sum(item => item.sellToStorePrice() * item.Stack)} 金";
    }

    public void Ship()
    {
        var farm = Game1.getFarm();
        var player = Game1.player;
        int count = 0;
        foreach (var item in ToShip())
        {
            // 不走 Farm.shipItem：那会在农场上播放出货动画
            player.removeItemFromInventory(item);
            farm.getShippingBin(player).Add(item);
            farm.lastItemShipped = item;
            count++;
        }
        Runner.Say(count > 0 ? $"放进出货箱 {count} 组" : "没有可出货的");
    }
}
