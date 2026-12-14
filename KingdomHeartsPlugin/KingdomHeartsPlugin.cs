using System.Collections.Generic;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using KingdomHeartsPlugin.Configuration;
using KingdomHeartsPlugin.UIElements.Experience;
using Lumina.Excel.Sheets;
using Dalamud.Plugin.Services;
using Newtonsoft.Json;

namespace KingdomHeartsPlugin
{
    public sealed class KingdomHeartsPlugin : IDalamudPlugin
    {
        public string Name => "Kingdom Hearts Party Edition";

        private const string SettingsCommand = "/khpartyconfig";
        private const string ToggleCommand = "/khparty";

        public static string TemplateLocation = "";

        public KingdomHeartsPlugin(
            IDalamudPluginInterface pluginInterface,
            IFramework framework,
            ICommandManager commandManager,
            IClientState clientState,
            IGameGui gameGui,
            IDataManager dataManager,
            ITextureProvider textureProvider,
            IPluginLog pluginLog,
            IObjectTable objectTable,
            IPartyList partyList,
            IPlayerState playerState,
            IContextMenu contextMenu,
            ITargetManager targetManager,
            ICondition condition,
            ITextureReadbackProvider textureReadback,
            IGameInteropProvider interop
            )
        {
            Pi = pluginInterface;
            Fw = framework;
            Cm = commandManager;
            Cs = clientState;
            Gui = gameGui;
            Dm = dataManager;
            Tp = textureProvider;
            Pl = pluginLog;
            Ot = objectTable;
            PartyList = partyList;
            PlayerState = playerState;
            ContextMenu = contextMenu;
            TargetManager = targetManager;
            Conditions = condition;
            TextureReadback = textureReadback;
            Interop = interop;

            Timer = Stopwatch.StartNew();

            TemplateLocation = Path.GetDirectoryName(pluginInterface.AssemblyLocation.FullName!) ?? "";

            var savedConfiguration = Pi.GetPluginConfig() as Settings;
            var configuration = savedConfiguration ?? ImportOriginalSettings();
            configuration.Initialize(Pi);
            if (savedConfiguration == null)
            {
                configuration.Enabled = true;
                configuration.LocalPlayerHudEnabled = false;
                configuration.Save();
            }

            Ui = new PluginUI(configuration);
            ContextMenu.OnMenuOpened += Ui.OnContextMenuOpened;

            Portrait.SetAllPortraits();

            Fw.Update += OnUpdate;


            Cm.AddHandler(SettingsCommand, new CommandInfo(OnSettingsCommand)
            {
                HelpMessage = "Opens settings for the independent local Kingdom Hearts Party Edition."
            });

            Cm.AddHandler(ToggleCommand, new CommandInfo(OnToggleCommand)
            {
                HelpMessage = "Toggles the local KH Party Edition. The original plugin is unaffected."
            });

            Pi.UiBuilder.Draw += DrawUi;
            Pi.UiBuilder.OpenMainUi += ToggleMainVisibility;
            Pi.UiBuilder.OpenConfigUi += DrawConfigUi;
            Cs.TerritoryChanged += OnTerritoryChange;
            Cs.Logout += OnLogout;
        }

        public void Dispose()
        {
            Cs.Logout -= OnLogout;
            Cs.TerritoryChanged -= OnTerritoryChange;
            Fw.Update -= OnUpdate;
            ContextMenu.OnMenuOpened -= Ui.OnContextMenuOpened;
            Ui?.Dispose();

            Cm.RemoveHandler(SettingsCommand);
            Cm.RemoveHandler(ToggleCommand);

            Pi.UiBuilder.Draw -= DrawUi;
            Pi.UiBuilder.OpenMainUi -= ToggleMainVisibility;
            Pi.UiBuilder.OpenConfigUi -= DrawConfigUi;

            Timer = null;
        }

        private static Settings ImportOriginalSettings()
        {
            // Read the maintained plugin's configuration once. All saves go through this
            // plugin's own IDalamudPluginInterface and therefore its separate config file.
            var original = Path.Combine(Pi.ConfigFile.DirectoryName!, "KingdomHeartsPlugin.json");
            try
            {
                if (File.Exists(original))
                    return JsonConvert.DeserializeObject<Settings>(File.ReadAllText(original),
                        new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.None }) ?? new Settings();
            }
            catch (System.Exception ex)
            {
                Pl.Warning(ex, "Could not import original KH settings; using local defaults.");
            }
            return new Settings();
        }

        private void OnUpdate(IFramework framework)
        {
            if (Timer is null) return;

            UiSpeed = Timer.ElapsedMilliseconds / 1000f;
            Timer.Restart();
            Ui.OnUpdate();
        }

        private void ToggleMainVisibility()
        {
            Ui.Configuration.Enabled = !Ui.Configuration.Enabled;
        }

        private void OnSettingsCommand(string command, string args)
        {
            DrawConfigUi();
        }
        private void OnToggleCommand(string command, string args)
        {
            Ui.Configuration.Enabled = !Ui.Configuration.Enabled;
            Ui.Configuration.Save();
        }

        private void OnTerritoryChange(uint e)
        {
            Ui.OnPartyTerritoryChange();
            IsInPvp = GetTerritoryPvP(e);
        }

        private void OnLogout(int type, int code) => Ui.OnPartyLogout();

        private void DrawUi()
        {
            Ui.Draw();
        }

        private void DrawConfigUi()
        {
            Ui.SettingsVisible = true;
        }

        private bool GetTerritoryPvP(uint territoryType)
        {
            try
            {
                var territory = Dm.GetExcelSheet<TerritoryType>().GetRow(territoryType);
                return territory.IsPvpZone;
            }
            catch (KeyNotFoundException)
            {
                Pl.Warning("Could not get territory for current zone");
                return false;
            }
        }
        public static CultureInfo GetCulture()
        {
            try
            {
                return CultureInfo.GetCultureInfo(Ui.Configuration.TextFormatCulture);
            }
            catch
            {
                return CultureInfo.GetCultureInfo("en-US");
            }
        }

        public static IDalamudPluginInterface Pi { get; private set; } = null!;
        public static IFramework Fw { get; private set; } = null!;
        public static ICommandManager Cm { get; private set; } = null!;
        public static IClientState Cs { get; private set; } = null!;
        public static IGameGui Gui { get; private set; } = null!;
        public static IDataManager Dm { get; private set; } = null!;
        public static IPluginLog Pl { get; private set; } = null!;
        public static ITextureProvider Tp { get; private set; } = null!;
        public static IObjectTable Ot { get; private set; } = null!;
        public static IPartyList PartyList { get; private set; } = null!;
        public static IPlayerState PlayerState { get; private set; } = null!;
        public static IContextMenu ContextMenu { get; private set; } = null!;
        public static ITargetManager TargetManager { get; private set; } = null!;
        public static ICondition Conditions { get; private set; } = null!;
        public static ITextureReadbackProvider TextureReadback { get; private set; } = null!;
        public static IGameInteropProvider Interop { get; private set; } = null!;
        public static PluginUI Ui { get; private set; } = null!;

        public static Stopwatch? Timer { get; private set; }
        public static float UiSpeed { get; set; }
        public static bool IsInPvp { get; private set; }

    }
}
