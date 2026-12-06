using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Daily;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using Sts2McpBridge.Runtime;
using Xunit;

namespace Sts2McpBridge.Tests;

public sealed class Sts2ReflectionTests
{
    [Fact]
    public void ManifestMatchesModConventions()
    {
        string manifestPath = Path.Combine(TestPaths.RepoRoot, "tools", "sts2-mcp", "bridge", "Sts2McpBridge.json");
        Assert.True(File.Exists(manifestPath), $"Missing manifest at {manifestPath}");

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
        JsonElement root = doc.RootElement;
        Assert.Equal("Sts2McpBridge", root.GetProperty("id").GetString());
        Assert.Equal("vmService", root.GetProperty("author").GetString());
        Assert.False(root.GetProperty("affects_gameplay").GetBoolean());
        Assert.True(root.GetProperty("has_dll").GetBoolean());
        Assert.False(root.GetProperty("has_pck").GetBoolean());
    }

    [Fact]
    public void BridgeEntryAndAssemblyHaveZeroNuGetDepsAndCleanShutdown()
    {
        Assembly bridgeAssembly = typeof(Sts2McpBridgeEntry).Assembly;
        ModInitializerAttribute? attr = typeof(Sts2McpBridgeEntry).GetCustomAttribute<ModInitializerAttribute>();
        Assert.NotNull(attr);
        Assert.Equal("Initialize", attr!.initializerMethod);

        MethodInfo? init = typeof(Sts2McpBridgeEntry).GetMethod("Initialize", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes);
        MethodInfo? shutdown = typeof(Sts2McpBridgeEntry).GetMethod("Shutdown", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes);
        Assert.NotNull(init);
        Assert.NotNull(shutdown);

        string[] allowedRefs = ["System.", "netstandard", "mscorlib", "sts2", "GodotSharp", "0Harmony"];
        foreach (AssemblyName reference in bridgeAssembly.GetReferencedAssemblies())
        {
            string name = reference.Name ?? string.Empty;
            Assert.True(
                allowedRefs.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)),
                $"Unexpected external dependency '{name}' in Sts2McpBridge.");
        }
    }

    [Fact]
    public void PlayModePatchAllCoversOnlyLifecyclePatches()
    {
        Type[] harmonyPatchTypes = typeof(Sts2McpBridgeEntry).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttributes<HarmonyPatch>(inherit: false).Any())
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            [nameof(BridgeEssentialInitPatch), nameof(BridgeGameReadyPatch)],
            harmonyPatchTypes.Select(t => t.Name).ToArray());
    }

    [Fact]
    public void Sts2HarmonyTargetsAndRuntimeApisExistWithExpectedSignatures()
    {
        // Lifecycle targets
        MethodInfo? executeEssential = AccessTools.Method(typeof(OneTimeInitialization), nameof(OneTimeInitialization.ExecuteEssential), Type.EmptyTypes);
        Assert.NotNull(executeEssential);
        Assert.True(executeEssential!.IsStatic);

        FieldInfo? oneTimeState = typeof(OneTimeInitialization).GetField("_state", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(oneTimeState);
        Assert.Equal(3, Convert.ToInt32(Enum.Parse(oneTimeState!.FieldType, "Done")));

        MethodInfo? nGameReady = AccessTools.Method(typeof(NGame), nameof(NGame._Ready), Type.EmptyTypes);
        Assert.NotNull(nGameReady);

        MethodInfo? nGameQuit = AccessTools.Method(typeof(NGame), nameof(NGame.Quit), Type.EmptyTypes);
        Assert.NotNull(nGameQuit);
        Assert.Equal(typeof(void), nGameQuit!.ReturnType);

        Assert.NotNull(typeof(NGame).GetProperty(nameof(NGame.Instance), BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(typeof(NGame).GetProperty(nameof(NGame.MainMenu), BindingFlags.Public | BindingFlags.Instance));
        Assert.NotNull(typeof(NGame).GetProperty(nameof(NGame.GameStartupComplete), BindingFlags.Public | BindingFlags.Instance));

        // Verify-only Profile 3 & UploadScore targets
        MethodInfo? initProfile = VerifyProfileGuard.ResolveTargetMethod();
        Assert.NotNull(initProfile);
        Assert.Single(initProfile!.GetParameters());
        Assert.Equal(typeof(int?), initProfile.GetParameters()[0].ParameterType);

        Assert.NotNull(typeof(SaveManager).GetProperty(nameof(SaveManager.Instance), BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(typeof(SaveManager).GetProperty(nameof(SaveManager.IsProfileInitialized), BindingFlags.Public | BindingFlags.Instance));
        Assert.NotNull(typeof(SaveManager).GetProperty(nameof(SaveManager.CurrentProfileId), BindingFlags.Public | BindingFlags.Instance));
        Assert.NotNull(typeof(SaveManager).GetEvent(nameof(SaveManager.ProfileIdChanged), BindingFlags.Public | BindingFlags.Instance));
        Assert.NotNull(VerifyProfileGuard.CurrentProfileIdField);
        Assert.NotNull(VerifyProfileGuard.RunHistorySaveManagerField);
        Assert.NotNull(VerifyProfileGuard.CreateRunHistoryDirectoryMethod);
        Assert.NotNull(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.SwitchProfileId), [typeof(int)]));
        Assert.NotNull(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.InitPrefsData), Type.EmptyTypes));
        Assert.NotNull(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.InitProgressData), Type.EmptyTypes));

        // Unsaved quit cleanup APIs
        Assert.NotNull(AccessTools.Method(typeof(MegaLabel), nameof(MegaLabel.DisposeCachedParagraph), Type.EmptyTypes));
        Assert.NotNull(AccessTools.Method(typeof(MegaRichTextLabel), nameof(MegaRichTextLabel.DisposeCachedParagraph), Type.EmptyTypes));
        Assert.NotNull(AccessTools.Method(typeof(FontManager), nameof(FontManager.ClearCache), Type.EmptyTypes));

        MethodInfo? uploadScore = VerifyDailyUploadGuard.ResolveTargetMethod();
        Assert.NotNull(uploadScore);
        Assert.True(uploadScore!.IsStatic);
        Assert.Equal(typeof(Task), uploadScore.ReturnType);
        ParameterInfo[] uploadParams = uploadScore.GetParameters();
        Assert.Equal(3, uploadParams.Length);
        Assert.Equal(typeof(DateTimeOffset), uploadParams[0].ParameterType);
        Assert.Equal(typeof(int), uploadParams[1].ParameterType);
        Assert.Equal(typeof(List<SerializablePlayer>), uploadParams[2].ParameterType);

        // ModManager & ReleaseInfoManager metadata
        Assert.NotNull(typeof(ModManager).GetProperty(nameof(ModManager.State), BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(typeof(ModManager).GetProperty(nameof(ModManager.Mods), BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(typeof(ReleaseInfoManager).GetProperty(nameof(ReleaseInfoManager.Instance), BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(typeof(ReleaseInfoManager).GetProperty(nameof(ReleaseInfoManager.SemVer), BindingFlags.Public | BindingFlags.Instance));
    }
}
