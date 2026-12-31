using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Assets.Scripts.Actors.Player;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Steam;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;
using UnityEngine.SceneManagement;
using Assets.Scripts.Actors.Enemies;

namespace Megabonk.BonkWithFriends;

[BepInPlugin("com.BWFTeam.BonkWithFriends", "BonkWithFriends", "1.0.2")]
[BepInProcess("Megabonk.exe")]
internal sealed class BonkWithFriendsMod : BasePlugin {
    internal static BonkWithFriendsMod Instance { get; private set; }

    private GameObject _managersGameObject;
    private BWFSteamManager _steamManager;

    internal SynchronizationContext MainThreadSyncContext { get; private set; }

    public static bool IsSteamApiDllMissing { get; private set; } = false;

    // Makes BepInEx's console setting follow Preferences.BepInExConsole. Every line written to the
    // console blocks the main thread, and it's on by default. The setting is shared by all plugins
    // and only applies on the next launch.
    private static void ApplyBepInExConsolePreference() {
        try {
            bool wanted = Preferences.BepInExConsole.Value;
            if (!BepInEx.Configuration.ConfigFile.CoreConfig.TryGetEntry<bool>("Logging.Console", "Enabled", out var enabled)
                || enabled.Value == wanted)
                return;

            enabled.Value = wanted;
            BepInEx.Configuration.ConfigFile.CoreConfig.Save();
            ModLogger.Diag($"[Startup] BepInEx console turned {(wanted ? "on" : "off")} from the next launch. Change it with BepInExConsole under [Logging] in this mod's config.");
        } catch (Exception ex) {
            ModLogger.Warning("[Startup] Could not update the BepInEx console setting.", ex);
        }
    }

    private static void OnBepInExConsoleChanged(object sender, EventArgs args) =>
        ApplyBepInExConsolePreference();

    public override void Load() {
        if (Instance != null) {
            throw new InvalidOperationException(nameof(Instance));
        }

        Instance = this;

        // Has to run before ModLogger.Init, which caches VerboseLogging.
        Preferences.Init(Config);
        ModLogger.Init(Log);
        ModLogger.Diag($"[Startup] BonkWithFriends v{typeof(BonkWithFriendsMod).GetCustomAttribute<BepInPlugin>()?.Version}; Unity={Application.unityVersion}, verbose={ModLogger.IsVerboseEnabled}, pauseSync={Preferences.PauseSync.Value}, levelSync={Preferences.LevelSync.Value}, maxPlayers={Preferences.MaxPlayers.Value}.");

        ApplyBepInExConsolePreference();
        Preferences.BepInExConsole.SettingChanged += OnBepInExConsoleChanged;

        MainThreadSyncContext = SynchronizationContext.Current;

        SetCustomDllImportResolver();
        HarmonyPatches.Enemies.EnemyPatches.EnemyManager_GetNumMaxEnemies_Patch.RaisePoolLimit();
        RegisterIl2CppTypes();
        SetupManagers();

        var harmony = new Harmony("com.BWFTeam.BonkWithFriends");
        harmony.PatchAll();
        HarmonyPatches.ModeGatedPatches.Init(harmony);
        HarmonyPatches.Unity.ComponentTransformRetargetPatches.Install();
        HarmonyPatches.Combat.TransformRemotePlayerContextDetours.Install();
        HarmonyPatches.Game.TeamDifficultyPatches.Install();

        ModLogger.HookUnityLogs();

        RunAllStaticConstructors();

        UI.MultiplayerUIManager.Initialize();

        // Never unsubscribed, plugins live as long as the process.
        SceneManager.sceneLoaded += (UnityEngine.Events.UnityAction<Scene, LoadSceneMode>)OnSceneLoaded;
        SceneManager.sceneUnloaded += (UnityEngine.Events.UnityAction<Scene>)OnSceneUnloaded;
    }

    private void SetCustomDllImportResolver() {
        System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(System.Reflection.Assembly.GetExecutingAssembly(), DllImportResolver);

        var steamworksNetAssembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => !a.FullName.Contains("il2cpp", StringComparison.OrdinalIgnoreCase) && a.FullName.Contains("Steamworks.NET", StringComparison.OrdinalIgnoreCase));
        if (steamworksNetAssembly != null)
            System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(steamworksNetAssembly, DllImportResolver);
    }

    private static IntPtr DllImportResolver(string libraryName, Assembly assembly, DllImportSearchPath? searchPath) {
        if (string.IsNullOrWhiteSpace(libraryName))
            return IntPtr.Zero;

        var steamApiLibraryNameWithoutExtension = "steam_api";
        if (!libraryName.Contains(steamApiLibraryNameWithoutExtension))
            return IntPtr.Zero;

        var currentDirectory = Directory.GetCurrentDirectory();
        if (!string.IsNullOrWhiteSpace(currentDirectory) && Directory.Exists(currentDirectory)) {
            string[] libraryFileExtensions = { ".dll", ".so", ".dylib" };

            var rootFiles = Directory.EnumerateFiles(currentDirectory, "*.*", SearchOption.TopDirectoryOnly);
            foreach (var file in rootFiles) {
                var fileName = Path.GetFileName(file);
                if (string.IsNullOrWhiteSpace(fileName))
                    continue;

                if (fileName.Contains(steamApiLibraryNameWithoutExtension) && libraryFileExtensions.Any(fileName.EndsWith)) {
                    return System.Runtime.InteropServices.NativeLibrary.Load(file);
                }
            }

            var pluginsDirectory = Path.Combine(currentDirectory, "Plugins");
            if (Directory.Exists(pluginsDirectory)) {
                var pluginFiles = Directory.EnumerateFiles(pluginsDirectory, "*.*", SearchOption.TopDirectoryOnly);
                foreach (var file in pluginFiles) {
                    var fileName = Path.GetFileName(file);
                    if (string.IsNullOrWhiteSpace(fileName))
                        continue;

                    if (fileName.Contains(steamApiLibraryNameWithoutExtension) && libraryFileExtensions.Any(fileName.EndsWith)) {
                        return System.Runtime.InteropServices.NativeLibrary.Load(file);
                    }
                }
            }
        }

        IsSteamApiDllMissing = true;
        return IntPtr.Zero;
    }

    private static void RegisterIl2CppTypes() {
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var type in assembly.GetTypes()) {
            if (type.GetCustomAttribute<RegisterTypeInIl2CppAttribute>() != null) {
                try
                {
                    Il2CppInterop.Runtime.Injection.ClassInjector.RegisterTypeInIl2Cpp(type);
                }
                catch (Exception ex)
                {
                    ModLogger.Error($"[Startup] Failed to register IL2CPP component {type.FullName}; plugin initialization cannot continue.", ex);
                    throw;
                }
                ModLogger.Msg($"Registered Il2Cpp type: {type.FullName}");
            }
        }
    }

    private void SetupManagers() {
        _managersGameObject = new GameObject($"{nameof(BonkWithFriendsMod)}_Managers");
        UnityEngine.Object.DontDestroyOnLoad(_managersGameObject);

        CoroutineRunner.Init(_managersGameObject);
        _steamManager = _managersGameObject.AddComponent<BWFSteamManager>();

        // Lives for the lobby and the match. Safe before SteamAPI init.
        Managers.Voice.VoiceChatManager.Init(_managersGameObject);
    }

    private static void RunAllStaticConstructors() {
        var currentAssembly = Assembly.GetExecutingAssembly();
        var allTypes = currentAssembly.GetTypes();
        foreach (var type in allTypes) {
            RuntimeHelpers.RunClassConstructor(type.TypeHandle);
            ModLogger.Msg($"Ran .cctor for {type.FullName}");
        }
    }

    internal delegate void OnSceneWasLoadedDelegate(int buildIndex, string sceneName);
    internal static OnSceneWasLoadedDelegate SceneWasLoaded;

    // A run is played in "GeneratedMap" and then "FinalBossMap" for the last arena (IDA,
    // LoadingScreen).
    private static bool IsRunGameplayScene(string sceneName) =>
        sceneName == "GeneratedMap" || sceneName == "FinalBossMap";

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) {
        SceneWasLoaded?.Invoke(scene.buildIndex, scene.name);
        SceneWasInitialized?.Invoke(scene.buildIndex, scene.name);

        if (IsRunGameplayScene(scene.name))
        {
           PlayerSceneManager.OnSceneLoaded(scene.name);
        }
    }

    internal delegate void OnSceneWasInitializedDelegate(int buildIndex, string sceneName);
    internal static OnSceneWasInitializedDelegate SceneWasInitialized;

    internal delegate void OnSceneWasUnloadedDelegate(int buildIndex, string sceneName);
    internal static OnSceneWasUnloadedDelegate SceneWasUnloaded;

    private void OnSceneUnloaded(Scene scene) {
        SceneWasUnloaded?.Invoke(scene.buildIndex, scene.name);
        if (IsRunGameplayScene(scene.name))
        {
            PlayerSceneManager.OnSceneUnloaded(scene.name);
        }
    }

    // Disabled, no [HarmonyPatch] attribute.
    private static class DataManagerLoadPatch1 {
        private static void Postfix(DataManager __instance) {
            var skinData = __instance.skinData;
            if (skinData == null)
                return;

            foreach (var skinDataKvp in skinData) {
                if (skinDataKvp == null)
                    continue;

                var eCharacter = skinDataKvp.Key;
                var skinDataList = skinDataKvp.Value;

                foreach (var skin in skinDataList) {
                    if (skin == null)
                        continue;
                }
            }
        }
    }

    // Disabled, no [HarmonyPatch] attribute.
    private static class MyPlayerStartPatch1 {
        private static void Postfix(MyPlayer __instance) {
            var myPlayerGameObject = __instance.gameObject;
            if (myPlayerGameObject == null)
                return;
        }
    }

    // Disabled, no [HarmonyPatch] attribute.
    private static class EnemyAwakePatch1 {
        private static void Postfix(Enemy __instance) {
            var enemyGameObject = __instance.gameObject;
            if (enemyGameObject == null)
                return;
        }
    }
}
