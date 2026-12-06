using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace Sts2McpBridge.Runtime;

public sealed class ModeForbiddenException : Exception
{
    public ModeForbiddenException(string message) : base(message)
    {
    }
}

public sealed class InvalidActionException : Exception
{
    public InvalidActionException(string message) : base(message)
    {
    }
}

public static class AsyncMainThread
{
    /// <summary>
    /// Starts an asynchronous Godot main-thread operation on <paramref name="pump"/> and awaits its completion.
    /// Starting inside InvokeAsync attaches STS2 Task continuations to Godot's main-thread SynchronizationContext.
    /// </summary>
    public static async Task<T> RunAsync<T>(MainThreadPump pump, Func<Task<T>> work, CancellationToken ct)
    {
        Task<T> task = await pump.InvokeAsync(work, ct).ConfigureAwait(false);
        return await task.WaitAsync(ct).ConfigureAwait(false);
    }

    public static async Task RunAsync(MainThreadPump pump, Func<Task> work, CancellationToken ct)
    {
        Task task = await pump.InvokeAsync(work, ct).ConfigureAwait(false);
        await task.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Awaits <paramref name="frameCount"/> Godot ProcessFrame cycles via <see cref="MainThreadPump"/>.
    /// Each InvokeAsync round-trip resolves in DrainQueue during ProcessFrame.
    /// </summary>
    public static async Task AwaitFramesAsync(MainThreadPump pump, int frameCount, CancellationToken ct)
    {
        int count = Math.Max(1, frameCount);
        for (int i = 0; i < count; i++)
        {
            await pump.InvokeAsync(static () => true, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Traverses the Godot tree recursively collecting descendants of type <typeparamref name="T"/>.
    /// </summary>
    public static void FindAll<T>(Node root, System.Collections.Generic.List<T> results) where T : class
    {
        foreach (Node child in root.GetChildren())
        {
            if (child is T match)
            {
                results.Add(match);
            }
            FindAll(child, results);
        }
    }
}
