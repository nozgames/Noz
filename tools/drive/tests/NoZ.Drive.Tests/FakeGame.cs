//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace NoZ.Drive.Tests;

// Stands in for the game's --diag pipe server: accepts any number of connections one after another,
// reads JSON lines, and answers each request from `handler` on its own task, so slow commands can be
// answered after fast ones (out of order). The handler returns the whole response object without id,
// or null to send no answer at all.
public sealed class FakeGame : IAsyncDisposable
{
    public delegate Task<JsonObject?> Handler(string cmd, JsonObject? args);

    readonly string _pipeName;
    readonly Handler _handler;
    readonly CancellationTokenSource _stop = new();
    readonly Task _acceptLoop;
    readonly List<string> _requests = [];

    public IReadOnlyList<string> Requests { get { lock (_requests) return _requests.ToList(); } }
    public int Connections;

    public FakeGame(string pipeName, Handler handler)
    {
        _pipeName = pipeName;
        _handler = handler;
        _acceptLoop = Task.Run(AcceptLoop);
    }

    public static JsonObject Ok(JsonNode? result) => new() { ["ok"] = true, ["result"] = result };
    public static JsonObject Fail(string error) => new() { ["ok"] = false, ["error"] = error };

    async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            var server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await server.WaitForConnectionAsync(_stop.Token);
            }
            catch
            {
                await server.DisposeAsync();
                return;
            }
            Interlocked.Increment(ref Connections);
            _ = Task.Run(() => Serve(server));
        }
    }

    async Task Serve(NamedPipeServerStream server)
    {
        var utf8 = new UTF8Encoding(false);
        await using var _ = server;
        using var reader = new StreamReader(server, utf8, false, 4096, leaveOpen: true);
        await using var writer = new StreamWriter(server, utf8, 4096, leaveOpen: true) { NewLine = "\n" };
        var writeLock = new SemaphoreSlim(1, 1);
        var inFlight = new List<Task>();
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(_stop.Token);
                if (line == null) break;
                lock (_requests) _requests.Add(line);
                var req = JsonNode.Parse(line)!.AsObject();
                var id = req["id"]!.GetValue<int>();
                var cmd = req["cmd"]!.GetValue<string>();
                var args = req["args"] as JsonObject;
                inFlight.Add(Task.Run(async () =>
                {
                    var resp = await _handler(cmd, args);
                    if (resp == null) return;
                    var obj = new JsonObject { ["id"] = id };
                    foreach (var (k, v) in resp) obj[k] = v?.DeepClone();
                    await writeLock.WaitAsync();
                    try
                    {
                        await writer.WriteAsync(obj.ToJsonString() + "\n");
                        await writer.FlushAsync();
                    }
                    catch (IOException) { }
                    finally { writeLock.Release(); }
                }));
            }
            await Task.WhenAll(inFlight);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        try { await _acceptLoop; } catch { }
    }
}
