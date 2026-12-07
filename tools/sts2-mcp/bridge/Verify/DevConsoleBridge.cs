using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Runs;
using Sts2McpBridge.Runtime;
using Sts2DevConsole = MegaCrit.Sts2.Core.DevConsole.DevConsole;

namespace Sts2McpBridge.Verify;

public sealed record ConsoleExecResult(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("command")] string Command,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("task_completed")] bool TaskCompleted,
    [property: JsonPropertyName("timed_out")] bool TimedOut);

public sealed record ConsoleCommandInfo(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("args")] string Args,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("debug_only")] bool DebugOnly,
    [property: JsonPropertyName("is_networked")] bool IsNetworked);

public sealed record ConsoleCompleteResult(
    [property: JsonPropertyName("candidates")] IReadOnlyList<string> Candidates,
    [property: JsonPropertyName("common_prefix")] string CommonPrefix,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("command_prefix")] string CommandPrefix,
    [property: JsonPropertyName("argument_index")] int ArgumentIndex,
    [property: JsonPropertyName("argument_context")] string ArgumentContext);

public static class DevConsoleBridge
{
    private static readonly FieldInfo? CommandsField =
        typeof(Sts2DevConsole).GetField("_commands", BindingFlags.Instance | BindingFlags.NonPublic);

    private static Sts2DevConsole? _console;

    public static void Shutdown()
    {
        _console = null;
    }

    public static async Task<ConsoleExecResult> ExecAsync(
        MainThreadPump pump,
        string command,
        bool awaitTask,
        int timeoutMs,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            throw new ArgumentException("Parameter 'command' is required.", nameof(command));
        }

        string trimmed = command.Trim();
        int clampedTimeout = Math.Clamp(timeoutMs <= 0 ? 10000 : timeoutMs, 1000, 60000);

        CmdResult cmdResult = await pump.InvokeAsync(() =>
        {
            MarkDebugUsedIfInRun();
            Sts2DevConsole console = EnsureConsole();
            CmdResult res = console.ProcessCommand(trimmed);
            MarkDebugUsedIfInRun();
            return res;
        }, ct).ConfigureAwait(false);

        bool taskCompleted = true;
        bool timedOut = false;

        if (awaitTask && cmdResult.task != null)
        {
            taskCompleted = false;
            try
            {
                await cmdResult.task.WaitAsync(TimeSpan.FromMilliseconds(clampedTimeout), ct).ConfigureAwait(false);
                taskCompleted = true;
            }
            catch (TimeoutException)
            {
                timedOut = true;
            }
        }
        else if (cmdResult.task != null && !cmdResult.task.IsCompleted)
        {
            taskCompleted = false;
        }

        return new ConsoleExecResult(
            Success: cmdResult.success,
            Command: trimmed,
            Message: cmdResult.msg ?? string.Empty,
            TaskCompleted: taskCompleted,
            TimedOut: timedOut);
    }

    public static IReadOnlyList<ConsoleCommandInfo> ListCommands()
    {
        var entries = new List<ConsoleCommandInfo>();

        Sts2DevConsole console = EnsureConsole();
        if (CommandsField?.GetValue(console) is Dictionary<string, AbstractConsoleCmd> map)
        {
            foreach (AbstractConsoleCmd cmd in map.Values)
            {
                entries.Add(new ConsoleCommandInfo(
                    Name: cmd.CmdName,
                    Args: cmd.Args,
                    Description: cmd.Description,
                    DebugOnly: cmd.DebugOnly,
                    IsNetworked: cmd.IsNetworked));
            }
        }
        else
        {
            foreach (Type type in AbstractConsoleCmdSubtypes.All.Concat(ReflectionHelper.GetSubtypesInMods<AbstractConsoleCmd>()))
            {
                if (Activator.CreateInstance(type) is AbstractConsoleCmd cmd)
                {
                    entries.Add(new ConsoleCommandInfo(
                        Name: cmd.CmdName,
                        Args: cmd.Args,
                        Description: cmd.Description,
                        DebugOnly: cmd.DebugOnly,
                        IsNetworked: cmd.IsNetworked));
                }
            }
        }

        return entries
            .OrderBy(static c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static ConsoleCompleteResult Complete(string partialInput)
    {
        Sts2DevConsole console = EnsureConsole();
        CompletionResult res = console.GetCompletionResults(partialInput ?? string.Empty);
        return new ConsoleCompleteResult(
            Candidates: res.Candidates.ToArray(),
            CommonPrefix: res.CommonPrefix ?? string.Empty,
            Type: res.Type.ToString(),
            CommandPrefix: res.CommandPrefix ?? string.Empty,
            ArgumentIndex: res.ArgumentIndex,
            ArgumentContext: res.ArgumentContext ?? string.Empty);
    }

    private static Sts2DevConsole EnsureConsole()
    {
        return _console ??= new Sts2DevConsole(shouldAllowDebugCommands: true);
    }

    private static void MarkDebugUsedIfInRun()
    {
        RunState? runState = RunManager.Instance?.DebugOnlyGetState();
        runState?.ExtraFields.MarkDebugToolUsed();
    }
}
