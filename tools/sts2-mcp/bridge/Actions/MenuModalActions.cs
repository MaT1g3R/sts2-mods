using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Blitz;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Nodes.Screens.DailyRun;
using MegaCrit.Sts2.Core.Nodes.Screens.Dread;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using MegaCrit.Sts2.Core.Nodes.TopBar;
using MegaCrit.Sts2.Core.Runs;
using Sts2McpBridge.Config;
using Sts2McpBridge.Knowledge;
using Sts2McpBridge.Runtime;
using Sts2McpBridge.State;

namespace Sts2McpBridge.Actions;

public sealed record StartRunParams(
    string Mode,
    string? Character = null,
    bool? RotatingCharacter = null,
    int? Ascension = null,
    string? Seed = null,
    IReadOnlyList<string>? Modifiers = null,
    string? CustomBaseMode = null,
    bool WaitForIdle = true,
    int TimeoutMs = 15000,
    bool IncludeState = true);

public static class MenuModalActions
{
    public static Task<ActionOutcome> RespondModalAsync(
        MainThreadPump pump,
        BridgeMode mode,
        string action,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "respond_modal", waitForIdle, timeoutMs, includeState, () =>
        {
            Node? modal = PhaseClassifier.FindActiveModalNode(NGame.Instance, out string? modalName);
            if (modal == null)
            {
                throw new InvalidActionException("No active modal or mode disclaimer is currently open.");
            }

            string verb = (action ?? "confirm").Trim().ToLowerInvariant();
            bool wantNegative = verb is "no" or "cancel" or "decline" or "back" or "reject";

            // 1. Direct NVerticalPopup or wrapped _verticalPopup (NGenericPopup, NAbandonRunConfirmPopup, NConfirmModLoadingPopup, FeaturePopup)
            NVerticalPopup? vertical = modal as NVerticalPopup ??
                modal.GetType().GetField("_verticalPopup", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(modal) as NVerticalPopup ??
                FindFirstNode<NVerticalPopup>(modal);

            if (vertical != null)
            {
                string btnPath = wantNegative ? "NoButton" : "YesButton";
                NClickableControl? btn = vertical.GetNodeOrNull<NClickableControl>(btnPath)
                    ?? FindButtonByNames(vertical, wantNegative
                        ? new[] { "NoButton", "CancelButton", "BackButton" }
                        : new[] { "YesButton", "ConfirmButton", "AcceptButton", "OkButton" });
                if (btn != null && btn.IsEnabled)
                {
                    btn.ForceClick();
                    return $"Responded '{verb}' to modal {modalName}.";
                }
            }

            // 2. Mode disclaimers / NEarlyAccessDisclaimer / generic popups
            NClickableControl? targetBtn = wantNegative
                ? FindButtonByNames(modal, new[] { "NoButton", "CancelButton", "BackButton", "%NoButton", "%CancelButton" })
                : FindButtonByNames(modal, new[] { "%ConfirmButton", "ConfirmButton", "YesButton", "AcceptButton", "OkButton", "CloseButton" });

            if (targetBtn == null)
            {
                List<NClickableControl> allBtns = new List<NClickableControl>();
                AsyncMainThread.FindAll(modal, allBtns);
                List<NClickableControl> enabled = allBtns.Where(static b => b.IsVisibleInTree() && b.IsEnabled).ToList();
                targetBtn = wantNegative && enabled.Count > 1 ? enabled[^1] : enabled.FirstOrDefault();
            }

            if (targetBtn == null || !targetBtn.IsEnabled)
            {
                throw new InvalidActionException($"Could not locate an enabled button for '{verb}' on modal '{modalName}'.");
            }

            targetBtn.ForceClick();
            return $"Responded '{verb}' to modal {modalName}.";
        }, ct);
    }

    public static Task<ActionOutcome> NavigateMenuAsync(
        MainThreadPump pump,
        BridgeMode mode,
        string target,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "navigate_menu", waitForIdle, timeoutMs, includeState, () =>
        {
            string t = (target ?? throw new ArgumentException("Parameter 'target' is required.")).Trim().ToLowerInvariant();
            NGame game = NGame.Instance ?? throw new InvalidActionException("NGame is not ready.");

            switch (t)
            {
                case "back":
                {
                    NSubmenuStack? stack = game.MainMenu?.SubmenuStack;
                    if (stack != null && stack.Peek() != null)
                    {
                        stack.Pop();
                        return "Popped top main menu submenu.";
                    }
                    if (NCapstoneContainer.Instance is { InUse: true })
                    {
                        NCapstoneContainer.Instance.Close();
                        return "Closed active capstone screen.";
                    }
                    throw new InvalidActionException("No submenu or capstone active to go back from.");
                }
                case "main_menu":
                {
                    if (game.MainMenu == null)
                    {
                        throw new InvalidActionException("Not currently in the main menu.");
                    }
                    while (game.MainMenu.SubmenuStack.Peek() != null)
                    {
                        game.MainMenu.SubmenuStack.Pop();
                    }
                    return "Returned to main menu root.";
                }
                case "singleplayer":
                case "standard":
                case "daily":
                case "blitz":
                case "dread":
                case "custom":
                case "compendium":
                case "timeline":
                case "settings":
                case "profile":
                {
                    NavigateToMainMenuSubmenu(game, t);
                    return $"Navigated to '{t}'.";
                }
                case "pause":
                {
                    NTopBarPauseButton? pauseBtn = NRun.Instance?.GlobalUi?.TopBar?.Pause;
                    if (pauseBtn == null || !pauseBtn.IsEnabled)
                    {
                        throw new InvalidActionException("Top bar pause button is unavailable.");
                    }
                    pauseBtn.ForceClick();
                    return "Toggled pause menu.";
                }
                case "resume":
                {
                    if (NCapstoneContainer.Instance?.CurrentCapstoneScreen is NPauseMenu)
                    {
                        NCapstoneContainer.Instance.Close();
                        return "Resumed from pause menu.";
                    }
                    throw new InvalidActionException("Pause menu is not open.");
                }
                case "deck_view":
                {
                    NTopBarDeckButton? deckBtn = NRun.Instance?.GlobalUi?.TopBar?.Deck;
                    if (deckBtn == null || !deckBtn.IsEnabled)
                    {
                        throw new InvalidActionException("Deck view button is unavailable.");
                    }
                    deckBtn.ForceClick();
                    return "Opened deck view.";
                }
                case "map_toggle":
                {
                    NTopBarMapButton? mapBtn = NRun.Instance?.GlobalUi?.TopBar?.Map;
                    if (mapBtn == null || !mapBtn.IsEnabled)
                    {
                        throw new InvalidActionException("Top bar map button is unavailable.");
                    }
                    mapBtn.ForceClick();
                    return "Toggled map screen.";
                }
                case "draw_pile":
                case "discard_pile":
                case "exhaust_pile":
                {
                    NCombatUi? ui = NCombatRoom.Instance?.Ui;
                    if (ui == null)
                    {
                        throw new InvalidActionException("Not currently in combat UI.");
                    }
                    NClickableControl? pileBtn = t switch
                    {
                        "draw_pile" => ui.DrawPile,
                        "discard_pile" => ui.DiscardPile,
                        _ => ui.ExhaustPile,
                    };
                    if (pileBtn == null || !pileBtn.IsEnabled)
                    {
                        throw new InvalidActionException($"Combat '{t}' button is unavailable or disabled.");
                    }
                    pileBtn.ForceClick();
                    return $"Opened '{t}' viewer.";
                }
                default:
                    throw new ArgumentException($"Unsupported navigation target '{target}'.");
            }
        }, ct);
    }

    public static Task<ActionOutcome> CloseCapstoneAsync(
        MainThreadPump pump,
        BridgeMode mode,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "close_capstone", waitForIdle, timeoutMs, includeState, () =>
        {
            NCapstoneContainer? container = NCapstoneContainer.Instance;
            if (container == null || !container.InUse)
            {
                throw new InvalidActionException("No capstone screen is currently open.");
            }
            string name = container.CurrentCapstoneScreen?.GetType().Name ?? "Capstone";
            container.Close();
            return $"Closed capstone screen '{name}'.";
        }, ct);
    }

    public static Task<ActionOutcome> ContinueRunAsync(
        MainThreadPump pump,
        BridgeMode mode,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "continue_run", waitForIdle, timeoutMs, includeState, () =>
        {
            NMainMenu menu = RequireMainMenuRoot();
            NMainMenuTextButton? btn = typeof(NMainMenu).GetField("_continueButton", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(menu) as NMainMenuTextButton;
            if (btn == null || !btn.Visible || !btn.IsEnabled)
            {
                throw new InvalidActionException("Continue button is not available or enabled on the main menu.");
            }
            btn.ForceClick();
            return "Clicked Continue Run.";
        }, ct);
    }

    public static Task<ActionOutcome> AbandonRunAsync(
        MainThreadPump pump,
        BridgeMode mode,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteAsync(pump, mode, "abandon_run", waitForIdle, timeoutMs, includeState, async () =>
        {
            if (RunManager.Instance != null && RunManager.Instance.IsInProgress)
            {
                RunManager.Instance.Abandon();
                await AsyncMainThread.AwaitFramesAsync(pump, 3, ct).ConfigureAwait(false);
                return "Abandoned active run.";
            }

            NMainMenu menu = RequireMainMenuRoot();
            NMainMenuTextButton? btn = typeof(NMainMenu).GetField("_abandonRunButton", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(menu) as NMainMenuTextButton;
            if (btn == null || !btn.Visible || !btn.IsEnabled)
            {
                throw new InvalidActionException("No active run or main menu Abandon Run save exists.");
            }
            btn.ForceClick();
            return "Clicked Abandon Run on main menu (confirmation modal may now be open).";
        }, ct);
    }

    public static Task<ActionOutcome> StartRunAsync(
        MainThreadPump pump,
        BridgeMode mode,
        StartRunParams p,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteAsync(pump, mode, "start_run", p.WaitForIdle, p.TimeoutMs, p.IncludeState, async () =>
        {
            string runMode = (p.Mode ?? "standard").Trim().ToLowerInvariant();
            if (runMode is not ("standard" or "daily" or "blitz" or "dread" or "custom"))
            {
                throw new ArgumentException($"Unsupported run mode '{p.Mode}'. Expected standard, daily, blitz, dread, or custom.");
            }

            await pump.InvokeAsync(() =>
            {
                NGame game = NGame.Instance ?? throw new InvalidActionException("NGame is not ready.");
                NavigateToMainMenuSubmenu(game, runMode);
                return true;
            }, ct).ConfigureAwait(false);
            await AsyncMainThread.AwaitFramesAsync(pump, 3, ct).ConfigureAwait(false);

            // Auto-confirm Blitz/Dread info disclaimers if they appeared upon opening mode screen.
            bool dismissedDisclaimer = await pump.InvokeAsync(() =>
            {
                Node? disclaimer = PhaseClassifier.FindActiveModalNode(NGame.Instance, out string? modalName);
                if (disclaimer != null && modalName is "NBlitzInfoDisclaimer" or "NDreadInfoDisclaimer")
                {
                    NClickableControl? confirmDisclaimer = FindButtonByNames(disclaimer, new[] { "%ConfirmButton", "ConfirmButton" });
                    confirmDisclaimer?.ForceClick();
                    return true;
                }
                return false;
            }, ct).ConfigureAwait(false);
            if (dismissedDisclaimer)
            {
                await AsyncMainThread.AwaitFramesAsync(pump, 3, ct).ConfigureAwait(false);
            }

            bool configuredScreen = await pump.InvokeAsync(() =>
            {
                NSubmenu screen = NGame.Instance?.MainMenu?.SubmenuStack?.Peek()
                    ?? throw new InvalidActionException($"Failed to open '{runMode}' screen.");

                if (runMode == "custom" && screen is NCustomRunScreen customScreen)
                {
                    ConfigureCustomRunScreen(customScreen, p);
                    return true;
                }
                if (runMode == "dread" && screen is NDreadScreen dreadScreen)
                {
                    ConfigureDreadScreen(dreadScreen, p);
                    return true;
                }
                if (runMode == "daily" && screen is NDailyRunScreen)
                {
                    // Daily runs lock character/seed/modifiers on screen load.
                    return false;
                }

                SelectCharacterOnScreen(screen, p.Character);
                if (p.Ascension.HasValue)
                {
                    SetAscensionOnScreen(screen, p.Ascension.Value);
                }
                if (!string.IsNullOrWhiteSpace(p.Seed) && screen is NCharacterSelectScreen charScreen)
                {
                    LobbySetSeed(charScreen, p.Seed!);
                }
                return true;
            }, ct).ConfigureAwait(false);

            if (configuredScreen)
            {
                await AsyncMainThread.AwaitFramesAsync(pump, 2, ct).ConfigureAwait(false);
            }

            return await pump.InvokeAsync(() =>
            {
                NSubmenu screen = NGame.Instance?.MainMenu?.SubmenuStack?.Peek()
                    ?? throw new InvalidActionException($"Screen '{runMode}' closed unexpectedly before embark.");

                NConfirmButton? embark = screen.GetNodeOrNull<NConfirmButton>("ConfirmButton")
                    ?? screen.GetNodeOrNull<NConfirmButton>("%ConfirmButton");
                if (embark == null || !embark.IsEnabled)
                {
                    throw new InvalidActionException($"Embark/Confirm button on '{screen.GetType().Name}' is disabled or missing.");
                }

                embark.ForceClick();
                return $"Embarked on '{runMode}' run.";
            }, ct).ConfigureAwait(false);
        }, ct);
    }

    private static NMainMenu RequireMainMenuRoot()
    {
        NGame game = NGame.Instance ?? throw new InvalidActionException("NGame is not ready.");
        if (game.CurrentRunNode != null || game.MainMenu == null)
        {
            throw new InvalidActionException("Game is not currently in the main menu.");
        }
        return game.MainMenu;
    }

    private static void NavigateToMainMenuSubmenu(NGame game, string target)
    {
        NMainMenu menu = game.MainMenu ?? throw new InvalidActionException("Main menu is not available.");
        NSubmenuStack stack = menu.SubmenuStack;

        if (target == "compendium")
        {
            menu.OpenCompendiumSubmenu();
            return;
        }
        if (target == "timeline")
        {
            NClickableControl? btn = typeof(NMainMenu).GetField("_timelineButton", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(menu) as NClickableControl;
            if (btn == null || !btn.IsEnabled)
            {
                throw new InvalidActionException("Timeline button unavailable.");
            }
            btn.ForceClick();
            return;
        }
        if (target == "settings")
        {
            NClickableControl? btn = typeof(NMainMenu).GetField("_settingsButton", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(menu) as NClickableControl;
            if (btn == null || !btn.IsEnabled)
            {
                throw new InvalidActionException("Settings button unavailable.");
            }
            btn.ForceClick();
            return;
        }
        if (target == "profile")
        {
            NClickableControl? btn = typeof(NMainMenu).GetField("_openProfileScreenButton", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(menu) as NClickableControl;
            if (btn == null || !btn.IsEnabled)
            {
                throw new InvalidActionException("Profile button unavailable.");
            }
            btn.ForceClick();
            return;
        }

        while (stack.Peek() != null)
        {
            stack.Pop();
        }

        NSingleplayerSubmenu sp = menu.OpenSingleplayerSubmenu();
        if (target == "singleplayer")
        {
            return;
        }

        string fieldName = target switch
        {
            "standard" => "_standardButton",
            "daily" => "_dailyButton",
            "blitz" => "_blitzButton",
            "dread" => "_dreadButton",
            "custom" => "_customButton",
            _ => throw new ArgumentException($"Unknown submenu '{target}'."),
        };

        NSubmenuButton? subBtn = typeof(NSingleplayerSubmenu)
            .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(sp) as NSubmenuButton;

        if (subBtn == null || !subBtn.IsEnabled)
        {
            throw new InvalidActionException($"Singleplayer mode button '{target}' is locked or unavailable.");
        }

        subBtn.ForceClick();
    }

    private static void SelectCharacterOnScreen(Node screen, string? characterId)
    {
        if (string.IsNullOrWhiteSpace(characterId))
        {
            return;
        }

        List<NCharacterSelectButton> buttons = new List<NCharacterSelectButton>();
        AsyncMainThread.FindAll(screen, buttons);

        CharacterModel? targetChar = ModelLookupHelper.FindCharacter(characterId);
        NCharacterSelectButton? match = buttons.FirstOrDefault(b =>
            b.Visible &&
            !b.IsRandom &&
            b.Character != null &&
            ((targetChar != null && b.Character.Id == targetChar.Id) ||
             string.Equals(b.Character.Id.Entry, characterId.Trim(), StringComparison.OrdinalIgnoreCase)));

        if (match == null)
        {
            throw new InvalidActionException($"Character button '{characterId}' not found on {screen.GetType().Name}.");
        }
        if (match.IsLocked)
        {
            throw new InvalidActionException($"Character '{characterId}' is locked.");
        }

        match.Select();
    }

    private static void ConfigureDreadScreen(NDreadScreen screen, StartRunParams p)
    {
        if (p.RotatingCharacter == true)
        {
            NCharacterSelectButton? rotBtn = typeof(NDreadScreen)
                .GetField("_rotatingCharacterButton", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(screen) as NCharacterSelectButton;
            if (rotBtn != null && rotBtn.Visible)
            {
                rotBtn.Select();
            }
            else
            {
                NDreadBeginRotationTickbox? tick = screen.GetNodeOrNull<NDreadBeginRotationTickbox>("%RotatingTickbox");
                if (tick == null || !tick.Visible || !tick.IsEnabled)
                {
                    throw new InvalidActionException("Rotating character option is unavailable on Dread screen.");
                }
                if (!tick.IsTicked)
                {
                    tick.ForceClick();
                }
            }
            return;
        }

        SelectCharacterOnScreen(screen, p.Character);
    }

    private static void ConfigureCustomRunScreen(NCustomRunScreen screen, StartRunParams p)
    {
        if (!string.IsNullOrWhiteSpace(p.CustomBaseMode))
        {
            GameMode baseMode = p.CustomBaseMode.Trim().ToLowerInvariant() switch
            {
                "blitz" => GameMode.Blitz,
                "dread" => GameMode.Dread,
                _ => GameMode.Standard,
            };
            NCustomGameModeDropdown? dropdown = typeof(NCustomRunScreen)
                .GetField("_gameModeDropdown", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(screen) as NCustomGameModeDropdown;
            dropdown?.SetSelectedGameMode(baseMode);
        }

        SelectCharacterOnScreen(screen, p.Character);

        if (p.Ascension.HasValue)
        {
            SetAscensionOnScreen(screen, p.Ascension.Value);
            screen.Lobby?.SyncAscensionChange(p.Ascension.Value);
        }

        if (!string.IsNullOrWhiteSpace(p.Seed))
        {
            LineEdit? seedInput = screen.GetNodeOrNull<LineEdit>("%SeedInput");
            if (seedInput != null)
            {
                seedInput.Text = p.Seed!;
            }
            screen.Lobby?.SetSeed(p.Seed!);
        }

        if (p.Modifiers != null)
        {
            NCustomRunModifiersList? modList = typeof(NCustomRunScreen)
                .GetField("_modifiersList", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(screen) as NCustomRunModifiersList;

            List<ModifierModel> resolved = new List<ModifierModel>();
            foreach (string modId in p.Modifiers)
            {
                ModifierModel? mod = ModelLookupHelper.FindModifier(modId)
                    ?? throw new InvalidActionException($"Unknown modifier '{modId}'.");
                resolved.Add(mod);
            }
            modList?.SetTickedModifiers(resolved);
            screen.Lobby?.SetModifiers(resolved);
        }
    }

    private static void SetAscensionOnScreen(Node screen, int ascension)
    {
        NAscensionPanel? panel = screen.GetNodeOrNull<NAscensionPanel>("%AscensionPanel")
            ?? typeof(NCharacterSelectScreen).GetField("_ascensionPanel", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(screen) as NAscensionPanel;
        if (panel == null)
        {
            throw new InvalidActionException($"Screen '{screen.GetType().Name}' has no ascension panel.");
        }

        FieldInfo? maxField = typeof(NAscensionPanel).GetField("_maxAscension", BindingFlags.Instance | BindingFlags.NonPublic);
        if (maxField?.GetValue(panel) is int maxAscension && (ascension < 0 || ascension > maxAscension))
        {
            throw new InvalidActionException($"Ascension {ascension} is outside unlocked range (0..{maxAscension}).");
        }

        panel.SetAscensionLevel(ascension);
    }

    private static void LobbySetSeed(NCharacterSelectScreen screen, string seed)
    {
        object? lobby = typeof(NCharacterSelectScreen)
            .GetField("_lobby", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(screen);
        lobby?.GetType().GetMethod("SetSeed")?.Invoke(lobby, new object[] { seed });
    }

    private static T? FindFirstNode<T>(Node root) where T : class
    {
        List<T> found = new List<T>();
        AsyncMainThread.FindAll(root, found);
        return found.FirstOrDefault();
    }

    private static NClickableControl? FindButtonByNames(Node root, IReadOnlyList<string> candidateNames)
    {
        foreach (string candidate in candidateNames)
        {
            NClickableControl? direct = root.GetNodeOrNull<NClickableControl>(candidate);
            if (direct != null && direct.IsVisibleInTree())
            {
                return direct;
            }
        }

        List<NClickableControl> all = new List<NClickableControl>();
        AsyncMainThread.FindAll(root, all);
        foreach (string candidate in candidateNames)
        {
            string bare = candidate.TrimStart('%');
            NClickableControl? match = all.FirstOrDefault(b =>
                b.IsVisibleInTree() &&
                string.Equals(b.Name.ToString(), bare, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                return match;
            }
        }

        return null;
    }
}
