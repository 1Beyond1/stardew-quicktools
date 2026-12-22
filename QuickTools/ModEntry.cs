using HarmonyLib;
using StardewModdingAPI;
using StardewModdingAPI.Events;

namespace QuickTools;

internal sealed class ModEntry : Mod
{
    private Config config = new();
    private Pages pages = null!;
    private Host host = null!;

    public override void Entry(IModHelper helper)
    {
        config = helper.ReadConfig<Config>();
        pages = new Pages(config, Save);
        var harmony = new Harmony(ModManifest.UniqueID);
        Patches.Apply(harmony, config);
        host = new Host(helper, config, pages, Save, harmony);

        helper.Events.Input.ButtonPressed += host.OnButtonPressed;
        helper.Events.Input.MouseWheelScrolled += host.OnMouseWheelScrolled;
        helper.Events.Display.RenderedHud += host.OnRenderedHud;
        helper.Events.Display.RenderedWorld += host.OnRenderedWorld;
        helper.Events.Player.InventoryChanged += (_, e) =>
        {
            if (e.IsLocalPlayer && e.Added.Any())
                pages.Extras.InventoryDirty = true;
        };
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.DayStarted += (_, _) => host.Refresh();
        helper.Events.Player.Warped += (_, e) =>
        {
            if (e.IsLocalPlayer)
                host.Refresh();
        };
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => Reset();
        helper.Events.GameLoop.SaveLoaded += (_, _) =>
        {
            Reset();
            pages.Refresh();
        };
    }

    private void Save() => Helper.WriteConfig(config);

    private void Reset()
    {
        Runner.Reset();
        Cheats.Forget();
        host.Reset();
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (!Context.IsWorldReady)
            return;
        Cheats.Update(e.Ticks, config);
        host.OnUpdateTicked();
    }
}
