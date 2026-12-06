using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Sts2McpBridge.Config;

namespace Sts2McpBridge.Ipc;

public sealed class BridgeIpcServer : IDisposable
{
    private const int MaxLineBytes = 1024 * 1024;

    private readonly BridgeConfig _config;
    private readonly BridgeRouter _router;
    private readonly Action<string>? _warnLogger;
    private readonly Action<string>? _errorLogger;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<long, TcpClient> _activeTcpClients = new();
    private readonly ConcurrentDictionary<long, Socket> _activeSockets = new();
    private readonly List<Task> _acceptTasks = new();

    private Socket? _udsListener;
    private TcpListener? _tcpListener;
    private long _nextClientId;
    private int _disposed;

    public int? BoundTcpPort { get; private set; }
    public string? BoundSocketPath { get; private set; }

    public BridgeIpcServer(
        BridgeConfig config,
        BridgeRouter router,
        Action<string>? warnLogger = null,
        Action<string>? errorLogger = null)
    {
        _config = config;
        _router = router;
        _warnLogger = warnLogger;
        _errorLogger = errorLogger;
    }

    public void Start()
    {
        EnsureRuntimeDirectoryAndToken();

        if (_config.EnableUds)
        {
            StartUdsListener();
        }

        if (_config.TcpPort > 0)
        {
            StartTcpListener();
        }

        if (_udsListener == null && _tcpListener == null)
        {
            throw new InvalidOperationException("Failed to bind either UDS or loopback TCP IPC listener.");
        }
    }

    private void EnsureRuntimeDirectoryAndToken()
    {
        Directory.CreateDirectory(_config.RuntimeDir);
        if (!OperatingSystem.IsWindows())
        {
            TrySetUnixMode(
                _config.RuntimeDir,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        string tmpTokenPath = $"{_config.TokenPath}.tmp.{Guid.NewGuid():N}";
        File.WriteAllText(tmpTokenPath, _config.AuthToken + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        if (!OperatingSystem.IsWindows())
        {
            TrySetUnixMode(tmpTokenPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Move(tmpTokenPath, _config.TokenPath, overwrite: true);
        if (!OperatingSystem.IsWindows())
        {
            TrySetUnixMode(_config.TokenPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            UpdateSymlinkAtomic(_config.CurrentTokenPath, Path.GetFileName(_config.TokenPath));
        }
        else
        {
            File.Copy(_config.TokenPath, _config.CurrentTokenPath, overwrite: true);
        }
    }

    private void StartUdsListener()
    {
        try
        {
            if (File.Exists(_config.SocketPath))
            {
                File.Delete(_config.SocketPath);
            }

            var endpoint = new UnixDomainSocketEndPoint(_config.SocketPath);
            var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(endpoint);
            listener.Listen(32);

            if (!OperatingSystem.IsWindows())
            {
                TrySetUnixMode(_config.SocketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                UpdateSymlinkAtomic(_config.CurrentSocketPath, Path.GetFileName(_config.SocketPath));
            }

            _udsListener = listener;
            BoundSocketPath = _config.SocketPath;
            _acceptTasks.Add(Task.Run(() => AcceptUnixLoopAsync(listener, _cts.Token)));
        }
        catch (Exception ex)
        {
            _warnLogger?.Invoke($"[Sts2McpBridge] UDS listener failed on '{_config.SocketPath}': {ex.Message}");
        }
    }

    private void StartTcpListener()
    {
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, _config.TcpPort);
            listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            listener.Start(32);
            _tcpListener = listener;
            BoundTcpPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            _acceptTasks.Add(Task.Run(() => AcceptTcpLoopAsync(listener, _cts.Token)));
        }
        catch (SocketException ex)
        {
            // Expected when another STS2 instance already holds the default TCP fallback port.
            _warnLogger?.Invoke($"[Sts2McpBridge] Loopback TCP port {_config.TcpPort} unavailable ({ex.Message}); relying on UDS.");
        }
    }

    private async Task AcceptUnixLoopAsync(Socket listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await listener.AcceptAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested)
                {
                    _errorLogger?.Invoke($"[Sts2McpBridge] UDS accept error: {ex.Message}");
                }
                break;
            }

            long clientId = Interlocked.Increment(ref _nextClientId);
            _activeSockets[clientId] = client;
            _ = Task.Run(async () =>
            {
                try
                {
                    using (client)
                    await using (var stream = new NetworkStream(client, ownsSocket: false))
                    {
                        await HandleClientStreamAsync(stream, ct).ConfigureAwait(false);
                    }
                }
                finally
                {
                    _activeSockets.TryRemove(clientId, out _);
                }
            }, CancellationToken.None);
        }
    }

    private async Task AcceptTcpLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested)
                {
                    _errorLogger?.Invoke($"[Sts2McpBridge] TCP accept error: {ex.Message}");
                }
                break;
            }

            long clientId = Interlocked.Increment(ref _nextClientId);
            _activeTcpClients[clientId] = client;
            _ = Task.Run(async () =>
            {
                try
                {
                    using (client)
                    await using (NetworkStream stream = client.GetStream())
                    {
                        await HandleClientStreamAsync(stream, ct).ConfigureAwait(false);
                    }
                }
                finally
                {
                    _activeTcpClients.TryRemove(clientId, out _);
                }
            }, CancellationToken.None);
        }
    }

    private async Task HandleClientStreamAsync(Stream stream, CancellationToken ct)
    {
        var session = new ConnectionSession();
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, bufferSize: 8192, leaveOpen: true);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false), bufferSize: 8192, leaveOpen: true)
        {
            NewLine = "\n",
            AutoFlush = false
        };

        while (!ct.IsCancellationRequested)
        {
            string? line;
            try
            {
                line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
                break;
            }

            if (line == null)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            RpcResponse response;
            if (Encoding.UTF8.GetByteCount(line) > MaxLineBytes)
            {
                response = RpcResponse.Fail(null, RpcErrorCodes.InvalidRequest, "INVALID_REQUEST: Frame exceeds 1 MiB limit.");
            }
            else
            {
                response = await _router.HandleLineAsync(line, session, ct).ConfigureAwait(false);
            }

            string payload = JsonSerializer.Serialize(response, ProtocolJson.Options);
            await writer.WriteLineAsync(payload).ConfigureAwait(false);
            await writer.FlushAsync(ct).ConfigureAwait(false);
        }
    }

    private static void UpdateSymlinkAtomic(string linkPath, string targetRelative)
    {
        string tmpLink = $"{linkPath}.tmp.{Guid.NewGuid():N}";
        try
        {
            File.CreateSymbolicLink(tmpLink, targetRelative);
            File.Move(tmpLink, linkPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmpLink)) File.Delete(tmpLink); } catch { }
            throw;
        }
    }

    private static void TrySetUnixMode(string path, UnixFileMode mode)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, mode);
        }
        catch
        {
            // Ignore on filesystems that do not support POSIX chmod.
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();

        try { _udsListener?.Dispose(); } catch { }
        try { _tcpListener?.Stop(); } catch { }

        foreach (Socket socket in _activeSockets.Values)
        {
            try { socket.Dispose(); } catch { }
        }
        _activeSockets.Clear();

        foreach (TcpClient client in _activeTcpClients.Values)
        {
            try { client.Dispose(); } catch { }
        }
        _activeTcpClients.Clear();

        try
        {
            Task.WaitAll(_acceptTasks.ToArray(), TimeSpan.FromMilliseconds(500));
        }
        catch
        {
            // Listener loops exit on socket disposal/cancellation.
        }

        CleanupOwnedFiles();
        _cts.Dispose();
    }

    private void CleanupOwnedFiles()
    {
        RemoveSymlinkIfOwned(_config.CurrentSocketPath, Path.GetFileName(_config.SocketPath));
        RemoveSymlinkIfOwned(_config.CurrentTokenPath, Path.GetFileName(_config.TokenPath));

        try { if (File.Exists(_config.SocketPath)) File.Delete(_config.SocketPath); } catch { }
        try { if (File.Exists(_config.TokenPath)) File.Delete(_config.TokenPath); } catch { }
    }

    private static void RemoveSymlinkIfOwned(string linkPath, string expectedTarget)
    {
        try
        {
            var info = new FileInfo(linkPath);
            if (info.LinkTarget == expectedTarget)
            {
                File.Delete(linkPath);
            }
        }
        catch
        {
            // Ignore if already replaced or removed.
        }
    }
}
