global using static Reactor.Utilities.Logger<CrewmeleonRedrawn.CrewmeleonRedrawnPlugin>;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using CrewmeleonRedrawn.Buttons.Hider;
using CrewmeleonRedrawn.Networking;
using CrewmeleonRedrawn.States;
using CrewmeleonRedrawn.UI;
using CrewmeleonRedrawn.Utilities;
using HarmonyLib;
using Reactor;
using Reactor.Networking;
using Reactor.Networking.Attributes;
using Reactor.Utilities;
using ReactUI.Plugin;
using MiraAPI;
using MiraAPI.PluginLoading;
using MiraAPI.Utilities.Assets;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace CrewmeleonRedrawn;

[BepInAutoPlugin("dev.allofus.crewmeleon", "Crewmeleon: Redrawn")]
[BepInProcess("Among Us.exe")]
[BepInDependency(ReactorPlugin.Id)]
[BepInDependency(MiraApiPlugin.Id)]
[ReactorModFlags(ModFlags.RequireOnAllClients)]
public partial class CrewmeleonRedrawnPlugin : BasePlugin, IMiraPlugin
{
    public Harmony Harmony { get; } = new(Id);

    public bool DisplayOnOptionsMenu => false;
    public string OptionsTitleText => Name;

    public static bool IsMobile;
    private UnityAction<Scene, Scene>? _sceneChangedHandler;

    public override void Load()
    {
        LogDumpUtility.Initialize();
        Harmony.PatchAll();
        IsMobile = MiraApiPlugin.IsMobile || OperatingSystem.IsAndroid() || OperatingSystem.IsIOS(); //iOS :heh:
        ReactorCredits.Register<CrewmeleonRedrawnPlugin>(ReactorCredits.AlwaysShow);

        ReactUIBootstrap.Initialize();
        CrewmeleonStyles.Register();
        BrushPanel.Mount();
        ReactUIBehaviour.OnUpdate += BrushPanel.Tick;
        
        _sceneChangedHandler = (UnityAction<Scene, Scene>) new Action<Scene, Scene>((s1, s2) =>
        {
            Log.LogInfo($"Scene changed from {s1.name} to {s2.name}, Resetting cursor...");
            Cursor.SetCursor(null, CursorMode.Auto);
            PickColorButton.CleanupOnSceneChange();
            ShotgunRpc.ResetShotCooldowns();
            StateManager.ClearAll();
        });
        SceneManager.activeSceneChanged += _sceneChangedHandler;
    }

    public override bool Unload()
    {
        ReactUIBehaviour.OnUpdate -= BrushPanel.Tick;
        if (_sceneChangedHandler != null)
        {
            SceneManager.activeSceneChanged -= _sceneChangedHandler;
            _sceneChangedHandler = null;
        }

        Harmony.UnpatchSelf();

        return base.Unload();
    }

    public ConfigFile GetConfigFile()
    {
        return Config;
    }
}
