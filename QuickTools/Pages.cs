using StardewModdingAPI;
using StardewValley;

namespace QuickTools;

internal enum PageKind { Rows, Items, Backpack }

internal sealed class Page
{
    public string Title = "";
    public List<Row> Rows = new();
    /// <summary>物品页和背包页单独画。</summary>
    public PageKind Kind;
    /// <summary>停在这一页时在地上画出范围。</summary>
    public bool ShowsRange;
}

/// <summary>所有菜单页和功能行。</summary>
internal sealed class Pages
{
    private static readonly string[] SkillNames = { "耕种", "钓鱼", "觅食", "采矿", "战斗" };
    private static readonly string[] Weathers = { "晴", "雨", "雷雨", "雪" };
    private static readonly string[] WeatherIds = { "Sun", "Rain", "Storm", "Snow" };
    private static readonly string[] Lucks = { "很好", "一般", "很差" };
    private static readonly double[] LuckValues = { 0.1, 0, -0.1 };

    private static readonly (string Id, string Name)[] Places =
    {
        ("FarmHouse", "自己家"), ("Farm", "农场"), ("Town", "鹈鹕镇"), ("SeedShop", "皮埃尔杂货店"),
        ("ScienceHouse", "罗宾木匠铺"), ("Blacksmith", "铁匠铺"), ("AnimalShop", "玛妮牧场"),
        ("Saloon", "星之果实餐吧"), ("Hospital", "诊所"), ("ArchaeologyHouse", "博物馆"),
        ("Beach", "海滩"), ("Forest", "煤矿森林"), ("Mountain", "山区"), ("Mine", "矿井入口"),
        ("Desert", "沙漠"), ("WizardHouse", "法师塔"), ("IslandSouth", "姜岛")
    };

    public List<Page> All { get; } = new();
    public Row? MenuKeyRow;
    public Row? PadKeyRow;

    private readonly Config config;
    private readonly Action save;
    private readonly Dictionary<string, double> picks = new();
    private readonly Page travel = new() { Title = "传送" };
    private readonly ChoiceParam visitChoice = new() { Options = () => Cheats.Villagers().Select(npc => npc.displayName).ToList() };

    private readonly FarmOps ops;
    public Extras Extras { get; }

    private readonly Page lookup = new() { Title = "查询" };
    private readonly Page carry = new() { Title = "随身" };
    private readonly ChoiceParam rangeChoice = new() { Options = () => Reach.Modes };
    private readonly ChoiceParam giftChoice = new() { Options = () => Cheats.Villagers().Select(npc => npc.displayName).ToList() };
    private readonly ChoiceParam shopChoice = new() { Options = () => Extras.Shops().Select(shop => shop.Name).ToList() };
    private readonly ChoiceParam chestChoice = new();
    /// <summary>进入框选前要先把小窗让开。</summary>
    public Action PickRange = () => { };

    public Pages(Config config, Action save)
    {
        this.config = config;
        this.save = save;
        ops = new FarmOps(config);
        Extras = new Extras(config);
        chestChoice.Options = Extras.ChestNames;
        Build();
    }

    /// <summary>内容会变的页：打开小窗和换页时重排。</summary>
    public void Refresh()
    {
        rangeChoice.Index = config.RangeMode;
        RebuildTravel();
        RebuildLookup();
        Extras.ScanChests();
    }

    /// <summary>开关式的设置项（会保存）。</summary>
    private Row Setting(string id, string label, Func<bool> get, Action<bool> set, string hint) => new()
    {
        Id = id,
        Label = () => label + "：" + (get() ? "是" : "否"),
        Hint = hint,
        Run = () => { set(!get()); save(); }
    };

    private static Row Line(string id, string text, string? icon = null) =>
        new() { Id = id, Label = () => text, Info = true, Icon = icon };

    public Row? Find(string id) => All.SelectMany(page => page.Rows).FirstOrDefault(row => row.Id == id);

    private static bool SharedWallet() => Context.IsWorldReady && !Game1.player.team.useSeparateWallets.Value;

    private static Row Toggle(string id, string label, string hint) =>
        new() { Id = id, Label = () => label, Hint = hint, IsToggle = true };

    private static Row Do(string id, string label, Action run, string hint = "") =>
        new() { Id = id, Label = () => label, Run = run, Hint = hint };

    /// <summary>保存在设置里的倍率。</summary>
    private NumberParam Multiplier(string key, double initial, double min, double max, double step) => new()
    {
        Get = () => config.Numbers.GetValueOrDefault(key, initial),
        Set = value => { config.Numbers[key] = value; save(); },
        Min = min,
        Max = max,
        Step = step,
        Format = value => value.ToString("0.##") + " 倍"
    };

    /// <summary>只在本次游戏里记着的待应用数值。</summary>
    private NumberParam Pick(string key, Func<double> current, double min, double max, double step, Func<double, string>? format = null) => new()
    {
        Get = () => picks.TryGetValue(key, out double value) ? value : current(),
        Set = value => picks[key] = value,
        Min = min,
        Max = max,
        Step = step,
        Format = format ?? (value => value.ToString("0"))
    };

    private static NumberParam TimePick(Pages pages)
    {
        static double ToStep(double time) => (int)time / 100 * 6 + (int)time % 100 / 10;
        static int ToClock(double step) => (int)step / 6 * 100 + (int)step % 6 * 10;
        var param = pages.Pick("time", () => ToStep(Game1.timeOfDay), 36, 155, 1,
            step => $"{ToClock(step) / 100}:{ToClock(step) % 100:00}");
        param.FromTyped = ToStep; // 输入 1430 表示 14:30
        return param;
    }

    private void Build()
    {
        var body = new Page { Title = "角色" };
        body.Rows.Add(Toggle("stamina", "无限体力", "只在你这边生效"));
        body.Rows.Add(Toggle("health", "无限生命", "怪物打不掉血"));
        var speed = Toggle("speed", "移速倍率", "倍率只算在你身上；对方会看到你跑得快");
        speed.Number = Multiplier("speed", 1.5, 0.5, 5, 0.1);
        speed.Visible = true;
        body.Rows.Add(speed);
        var noclip = Toggle("noclip", "穿墙", "对方会看到你穿过墙；关掉前别停在墙里");
        noclip.Visible = true;
        body.Rows.Add(noclip);
        var onehit = Toggle("onehit", "一击清怪", "在同一层时对方会看到怪一下就没");
        onehit.Visible = true;
        body.Rows.Add(onehit);
        body.Rows.Add(Toggle("can", "水壶不见底", "手上的水壶一直是满的"));
        var magnet = Toggle("magnet", "拾取范围变大", "同一地图时，对方身边对方够不着的掉落物也会飞向你");
        magnet.Number = Multiplier("magnet", 4, 2, 20, 1);
        magnet.Shared = () => true;
        body.Rows.Add(magnet);
        var chop = Toggle("onehit_tool", "工具一下搞定", "砍树、敲石头和树桩一下就好；工具等级照旧。对方在旁边看得出来");
        chop.Visible = true;
        body.Rows.Add(chop);
        All.Add(body);

        var money = new Page { Title = "钱" };
        var gold = Do("money", "把金钱设为", () => { }, "不计入“累计收入”，不触发里程碑和成就。共享钱包时对方看得到数字变化");
        gold.Number = Pick("money", () => Game1.player.Money, 0, 99999999, 1000);
        gold.Run = () => Game1.player._money = (int)gold.Number.Get();
        gold.Shared = SharedWallet;
        money.Rows.Add(gold);
        var coins = Do("coins", "把赌场币设为", () => { });
        coins.Number = Pick("coins", () => Game1.player.clubCoins, 0, 9999999, 100);
        coins.Run = () => Game1.player.clubCoins = (int)coins.Number.Get();
        money.Rows.Add(coins);
        var gems = Do("gems", "把齐钻设为", () => { });
        gems.Number = Pick("gems", () => Game1.player.QiGems, 0, 99999, 10);
        gems.Run = () => Game1.player.QiGems = (int)gems.Number.Get();
        money.Rows.Add(gems);
        All.Add(money);

        All.Add(new Page { Title = "物品", Kind = PageKind.Items });
        All.Add(new Page { Title = "背包", Kind = PageKind.Backpack });

        var skills = new Page { Title = "技能" };
        var exp = Toggle("exp", "经验倍率", "只影响你自己获得的经验");
        exp.Number = Multiplier("exp", 2, 1, 20, 0.5);
        skills.Rows.Add(exp);
        for (int i = 0; i < SkillNames.Length; i++)
        {
            int skill = i;
            var row = Do("level" + skill, "", () => Cheats.LevelUp(skill), "升级界面和职业选择只在你睡觉时出现");
            row.Label = () => $"{SkillNames[skill]}升一级（现在 {(Context.IsWorldReady ? Game1.player.GetUnmodifiedSkillLevel(skill) : 0)} 级）";
            skills.Rows.Add(row);
        }
        skills.Rows.Add(Do("recipes", "解锁全部配方", Cheats.UnlockRecipes, "只解锁你自己的"));
        skills.Rows.Add(Do("backpack", "背包扩到 36 格", Cheats.ExpandBackpack));
        var villagers = new ChoiceParam { Options = () => Cheats.Villagers().Select(npc => npc.displayName).ToList() };
        NPC? Chosen()
        {
            var list = Cheats.Villagers();
            return list.Count == 0 ? null : list[Math.Clamp(villagers.Index, 0, list.Count - 1)];
        }
        var heart = Do("heart", "给这位村民加 1 心", () => { if (Chosen() is { } npc) Cheats.AddHeart(npc); }, "左右选村民。好感度是各人各的");
        heart.Choice = villagers;
        skills.Rows.Add(heart);
        skills.Rows.Add(Do("hearts", "全部村民好感拉满", () =>
        {
            foreach (var npc in Cheats.Villagers())
                Cheats.MaxFriendship(npc);
        }, "只改你和村民的好感。没分手花、没结婚的单身角色到 8 心为止"));
        skills.Rows.Add(Toggle("gifts", "送礼不限次数", "只影响你自己"));
        All.Add(skills);

        var work = new Page { Title = "钓矿" };
        work.Rows.Add(Toggle("fish_bite", "鱼秒上钩", "不想手动提竿就把“自动提竿”也开上"));
        work.Rows.Add(Toggle("autohook", "自动提竿", "鱼一咬钩就提起来"));
        work.Rows.Add(Toggle("fish_win", "钓鱼必成功", "进度条直接拉满"));
        work.Rows.Add(Toggle("fish_treasure", "必出宝箱", "并且自动拿到"));
        var ladder = Toggle("ladder", "敲石头必出梯子", "梯子是这一层所有人共用的");
        ladder.Shared = () => true;
        work.Rows.Add(ladder);
        var mine = Do("mine", "跳到矿井层数", () => { }, "会把电梯解锁到这一层，对方的电梯也一样。121 以上是沙漠骷髅洞");
        mine.Number = Pick("mine", () => 40, 1, 500, 5, value => value.ToString("0") + " 层");
        mine.Run = () =>
        {
            int level = (int)mine.Number.Get();
            Cheats.RememberHere();
            Game1.activeClickableMenu?.exitThisMenuNoSound();
            Game1.enterMine(level);
        };
        mine.Shared = () => true;
        work.Rows.Add(mine);
        var next = Do("minenext", "矿洞下一层", Cheats.NextMineLevel, "人在矿洞里时用。绑个快捷键最顺手");
        next.Shared = () => true;
        work.Rows.Add(next);
        All.Add(work);

        All.Add(travel);
        RebuildTravel();

        var time = new Page { Title = "时间" };
        var freeze = Toggle("freeze", "冻结时间", "两个人的时间一起停");
        var clock = Do("time", "把时间改到", () => { }, "点箭头调好再点这一行；点数字直接输入，写成 1430 这样");
        clock.Number = TimePick(this);
        clock.Run = () =>
        {
            int step = (int)clock.Number.Get();
            Cheats.SetTime(step / 6 * 100 + step % 6 * 10);
        };
        var weather = Do("weather", "明天天气设为", () => { }, "节日当天游戏会强制晴天");
        weather.Choice = new ChoiceParam { Options = () => Weathers };
        weather.Run = () =>
        {
            string id = WeatherIds[weather.Choice.Index];
            Game1.weatherForTomorrow = id;
            Game1.netWorldState.Value.WeatherForTomorrow = id;
            Game1.netWorldState.Value.GetWeatherForLocation("Default").WeatherForTomorrow = id;
        };
        var luck = Do("luck", "今日运气设为", () => { }, "两人共享，电视占卜里看得出来");
        luck.Choice = new ChoiceParam { Options = () => Lucks };
        luck.Run = () => Game1.player.team.sharedDailyLuck.Value = LuckValues[luck.Choice.Index];
        var day = Do("day", "睡醒后是几号", () => { }, "现在的日期会先变成前一天，睡觉时照常结算");
        day.Number = Pick("day", () => Math.Clamp(Game1.dayOfMonth + 1, 2, 28), 2, 28, 1, value => value.ToString("0") + " 号");
        day.Run = () => Game1.dayOfMonth = (int)day.Number.Get() - 1;
        var season = Do("season", "睡醒后换季", () => Game1.dayOfMonth = 28, "把今天改成 28 号，睡觉时游戏自己换季");
        foreach (var row in new[] { freeze, clock, weather, luck, day, season })
        {
            row.Shared = () => true;
            row.HostOnly = true;
            time.Rows.Add(row);
        }
        All.Add(time);

        var farm = new Page { Title = "农场", ShowsRange = true };
        var mode = Do("range_mode", "范围", () => { }, "下面的一键操作只作用在当前地图的这个范围里。绿框只有你看得到");
        mode.Choice = rangeChoice;
        mode.Info = true;
        mode.Changed = () => { config.RangeMode = rangeChoice.Index; save(); };
        farm.Rows.Add(mode);
        farm.Rows.Add(SizeRow("range_w", "范围宽", () => config.RangeWidth, v => config.RangeWidth = v));
        farm.Rows.Add(SizeRow("range_h", "范围高（面朝时是多远）", () => config.RangeHeight, v => config.RangeHeight = v));
        farm.Rows.Add(Do("range_pick", "用鼠标框选范围", () => PickRange(), "在地上按住左键拖一个框，右键取消"));
        farm.Rows.Add(Setting("range_always", "范围框一直显示", () => config.RangeAlways, v => config.RangeAlways = v, "按住 Ctrl 滚滚轮可以直接放大缩小"));

        var shared = new[]
        {
            Do("plant", "播种/施肥（手上的）", ops.Plant, "铺到范围里锄好的空地，按数量扣"),
            Do("clear", "清场：草、树枝、石头", ops.Clear, "含矿石；掉落和经验照常，东西进背包"),
            Do("gather", "收果树和采集物", ops.Gather, "果树、浆果丛、野菜、鸡蛋松露"),
            Do("water", "浇水", ops.Water),
            Do("harvest", "收庄稼", ops.Harvest, "按正常收割结算"),
            Do("grow", "作物立即成熟", ops.Grow),
            Do("collect", "收走机器产物", ops.CollectMachines, "做好的进背包，经验照常"),
            Do("machines", "机器立即完成", ops.FinishMachines, "木桶除外"),
            Do("pet", "摸动物", ops.PetAnimals, "和亲手摸一样"),
            Do("animals", "动物好感拉满（不限范围）", Cheats.MaxAnimals, "房主：所有动物；客人：当前地图里的"),
            Do("build", "建筑立即完工（不限范围）", Cheats.FinishBuildings, "房主：所有地图；客人：当前地图")
        };
        foreach (var row in shared)
        {
            row.Shared = () => true;
            farm.Rows.Add(row);
        }
        All.Add(farm);

        lookup.Rows.Clear();
        All.Add(lookup);
        All.Add(carry);
        BuildCarry();

        var settings = new Page { Title = "设置" };
        settings.Rows.Add(new Row
        {
            Id = "broadcast",
            Label = () => "不给对方发我的系统消息：" + (config.BlockMyBroadcasts ? "开" : "关"),
            Hint = "成就、赚钱里程碑、传说鱼、建房这类广播。只拦你发出去的，对方自己的照常",
            Run = () => { config.BlockMyBroadcasts = !config.BlockMyBroadcasts; save(); }
        });
        MenuKeyRow = new Row
        {
            Id = "menukey",
            Label = () => "呼出菜单的键：" + config.MenuKey,
            Hint = "点一下，再按想用的键"
        };
        settings.Rows.Add(MenuKeyRow);
        settings.Rows.Add(new Row
        {
            Id = "showactive",
            Label = () => "左上角显示开着的功能：" + (config.ShowActive ? "开" : "关"),
            Hint = "只画在你自己的屏幕上",
            Run = () => { config.ShowActive = !config.ShowActive; save(); }
        });
        settings.Rows.Add(Do("window", "小窗位置和大小复原", () =>
        {
            (config.WindowX, config.WindowY, config.WindowWidth, config.WindowHeight) = (-1, -1, 680, 620);
            save();
        }, "拖标题栏移动，拖右下角改大小"));
        PadKeyRow = new Row
        {
            Id = "padkey",
            Label = () => "手柄开小窗的键：" + config.PadKey,
            Hint = "点一下，再按手柄上的键"
        };
        settings.Rows.Add(PadKeyRow);
        settings.Rows.Add(Do("alloff", "关闭所有开关", Runner.Reset, "开关本来就不保存，下次进游戏全是关的"));
        All.Add(settings);
    }

    private Row SizeRow(string id, string label, Func<int> get, Action<int> set)
    {
        var row = Do(id, label, () => { }, "左右调，或点数字直接输入。按住 Ctrl 滚滚轮同时改宽高");
        row.Info = true;
        row.Number = new NumberParam { Get = () => get(), Set = v => { set((int)v); save(); }, Min = 1, Max = Reach.MaxSize, Format = v => v + " 格" };
        return row;
    }

    private void RebuildLookup()
    {
        lookup.Rows.Clear();
        if (!Context.IsWorldReady)
            return;
        lookup.Rows.Add(Line("info_luck", Info.Luck()));
        lookup.Rows.Add(Line("info_weather", Info.Weather()));
        int index = 0;
        foreach (string birthday in Info.Birthdays())
            lookup.Rows.Add(Line("info_birthday" + index++, birthday));
        if (Game1.player.toolBeingUpgraded.Value is { } tool)
            lookup.Rows.Add(Line("info_tool", $"铁匠：{tool.DisplayName} 还要 {Game1.player.daysLeftForToolUpgrade.Value} 天"));
        lookup.Rows.Add(Toggle("countdown", "鼠标指着看倒计时", "作物、果树、机器还要多久"));
        lookup.Rows.Add(Toggle("xray", "矿洞透视", "矿石、桶、宝箱、梯子、怪物；★梯=现在敲这块出梯子"));

        var gift = Do("gift", "送礼查询", () => { }, "左右选村民，下面列出最爱和喜欢的东西");
        gift.Choice = giftChoice;
        gift.Info = true;
        gift.Changed = RebuildLookup;
        lookup.Rows.Add(gift);
        var villagers = Cheats.Villagers();
        if (villagers.Count == 0)
            return;
        var npc = villagers[Math.Clamp(giftChoice.Index, 0, villagers.Count - 1)];
        var owned = Game1.player.Items.Where(item => item != null)
            .GroupBy(item => item.QualifiedItemId).ToDictionary(group => group.Key, group => group.Sum(item => item.Stack));
        // 背包里有的排前面
        foreach (var entry in Info.GiftsFor(npc).OrderByDescending(entry => owned.ContainsKey(entry.Id)).ThenBy(entry => entry.Taste))
        {
            string text = (entry.Taste == NPC.gift_taste_love ? "最爱  " : "喜欢  ") + entry.Name
                + (owned.TryGetValue(entry.Id, out int have) ? $"（背包有 {have}）" : "");
            lookup.Rows.Add(Line("gift_" + entry.Id, text, entry.Id));
        }
    }

    private void BuildCarry()
    {
        carry.Rows.Clear();
        var shop = Do("shop", "打开商店", () => Extras.OpenShop(shopChoice.Index), "不看营业时间。限量商品两人共用库存");
        shop.Choice = shopChoice;
        carry.Rows.Add(shop);
        var chest = Do("chest", "开箱子", () => Extras.OpenChest(chestChoice.Index), "左右选。对方在那张地图时不能远程开");
        chest.Choice = chestChoice;
        carry.Rows.Add(chest);
        carry.Rows.Add(Do("tidy", "整理背包", Extras.TidyBackpack, "第一行不动"));
        carry.Rows.Add(Toggle("autotidy", "自动整理背包", "进了新东西就整理，第一行不动"));
        var tidyChests = Do("tidychests", "整理本地图的箱子", Extras.TidyChests, "对方打开能看到顺序变了");
        tidyChests.Shared = () => true;
        carry.Rows.Add(tidyChests);
        var ship = Do("ship", "一键出货", Extras.Ship, "收藏过的物品不会出货。共享钱包时对方的结算单里也会列出");
        ship.Label = () => "一键出货　" + Extras.ShipPreview();
        ship.Shared = SharedWallet;
        carry.Rows.Add(ship);
        foreach (var (key, name, _) in Extras.ShipKinds)
        {
            carry.Rows.Add(Setting("ship_" + key, "　出货包含" + name, () => config.ShipCategories.Contains(key),
                on => { if (on) config.ShipCategories.Add(key); else config.ShipCategories.Remove(key); }, "点一下切换"));
        }
    }

    private string SaveKey => Game1.uniqueIDForThisGame.ToString();

    public void RebuildTravel()
    {
        travel.Rows.Clear();
        var back = Do("back", "返回传送前的位置", Cheats.GoBack, "再按一次能跳回去。绑个快捷键最顺手");
        back.Visible = true;
        travel.Rows.Add(back);
        travel.Rows.Add(Do("remember", "记下当前位置", () =>
        {
            if (!config.Points.TryGetValue(SaveKey, out var list))
                config.Points[SaveKey] = list = new List<SavedPoint>();
            list.Add(new SavedPoint
            {
                Location = Game1.currentLocation.NameOrUniqueName,
                Label = Game1.currentLocation.DisplayName,
                X = Game1.player.TilePoint.X,
                Y = Game1.player.TilePoint.Y
            });
            save();
            RebuildTravel();
        }, "记录点在下面，点右边的 × 删除"));

        if (Context.IsWorldReady && config.Points.TryGetValue(SaveKey, out var points))
        {
            for (int i = 0; i < points.Count; i++)
            {
                var point = points[i];
                var row = Do($"point_{point.Location}_{point.X}_{point.Y}", $"记录点：{point.Label} ({point.X}, {point.Y})",
                    () => Cheats.Warp(point.Location, point.X, point.Y), "点右边的 × 删除");
                row.Visible = true;
                row.Remove = () =>
                {
                    points.Remove(point);
                    save();
                    RebuildTravel();
                };
                travel.Rows.Add(row);
            }
        }

        var visit = Do("visit", "去村民身边", () =>
        {
            var list = Cheats.Villagers();
            if (list.Count > 0)
                Cheats.WarpToVillager(list[Math.Clamp(visitChoice.Index, 0, list.Count - 1)]);
        }, "左右选村民。只有房主拿得到他们的实时位置");
        visit.Choice = visitChoice;
        visit.HostOnly = true;
        visit.Visible = true;
        travel.Rows.Add(visit);

        foreach (var (id, name) in Places)
        {
            var row = Do("go_" + id, name, () => Cheats.WarpTo(id), "对方在地图页上能看到你在哪");
            row.Visible = true;
            travel.Rows.Add(row);
        }
    }
}
