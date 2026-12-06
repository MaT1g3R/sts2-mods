using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Saves;
using Sts2McpBridge.Config;
using Sts2McpBridge.Ipc;
using Sts2McpBridge.Verify;

namespace Sts2McpBridge.Runtime;

internal static class BridgeGameStatus
{
    private const int OneTimeInitStateDone = 3;

    private static readonly FieldInfo? OneTimeInitStateField =
        typeof(OneTimeInitialization).GetField("_state", BindingFlags.Static | BindingFlags.NonPublic);

    public static StatusResult Capture(BridgeConfig config, bool pumpAttached)
    {
        NGame? game = NGame.Instance;
        bool gameValid = game != null && GodotObject.IsInstanceValid(game);
        bool mainMenuReady = gameValid && game!.MainMenu != null && GodotObject.IsInstanceValid(game.MainMenu);

        bool profileInitialized = false;
        int? profileId = null;
        try
        {
            SaveManager saveManager = SaveManager.Instance;
            profileInitialized = saveManager.IsProfileInitialized;
            if (profileInitialized)
            {
                profileId = saveManager.CurrentProfileId;
            }
        }
        catch
        {
            // SaveManager may not be ready during very early startup.
        }

        string? gameVersion = null;
        try
        {
            ReleaseInfoManager releaseInfo = ReleaseInfoManager.Instance;
            gameVersion = releaseInfo.SemVer?.ToString() ?? releaseInfo.ReleaseInfo?.Version;
        }
        catch
        {
            // ReleaseInfoManager may not be available in unit test hosts.
        }

        var mods = new List<ModStatusInfo>();
        try
        {
            foreach (Mod mod in ModManager.Mods)
            {
                mods.Add(new ModStatusInfo
                {
                    Id = mod.manifest?.id ?? Path.GetFileName(mod.path),
                    Name = mod.manifest?.name,
                    Version = mod.version?.ToString() ?? mod.manifest?.version,
                    State = mod.state.ToString(),
                    AffectsGameplay = mod.manifest?.affectsGameplay ?? true,
                    Source = mod.modSource.ToString()
                });
            }
        }
        catch
        {
            // Mod list unavailable during teardown/tests.
        }

        return new StatusResult
        {
            Connected = true,
            ProtocolVersion = BridgeConfig.ProtocolVersion,
            BridgeVersion = BridgeConfig.BridgeVersion,
            Mode = config.Mode.ToWireString(),
            Pid = config.Pid,
            GameVersion = gameVersion,
            ModManagerState = ModManager.State.ToString(),
            GameReady = gameValid && pumpAttached,
            MainMenuReady = mainMenuReady,
            DeferredStartupComplete = IsDeferredStartupComplete(),
            ProfileInitialized = profileInitialized,
            ProfileId = profileId,
            HudBadgeAttached = VerifyHudBadge.IsAttached,
            Mods = mods
        };
    }

    internal static bool IsDeferredStartupComplete()
    {
        try
        {
            object? stateValue = OneTimeInitStateField?.GetValue(null);
            return stateValue != null && Convert.ToInt32(stateValue) >= OneTimeInitStateDone;
        }
        catch
        {
            return false;
        }
    }
}
