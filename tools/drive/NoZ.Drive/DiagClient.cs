//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Drive;

public sealed record DiagResponse(int Id, bool Ok, JsonNode? Result, string? Error, JsonArray? Errors);

// Client side of the game's --diag named pipe: UTF-8 JSON, one object per line.
// Request {"id","cmd","args"}; response {"id","ok","result"|"error","errors"?}. Several requests may be
// in flight on one connection and their answers may arrive in any order; they're matched by id.
// A pipe name that is a MacGame's address is a game on the Mac, reached through its ssh's forwarded port.
public sealed class DiagClient : IAsyncDisposable
{
    static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    readonly Stream _pipe;
    readonly MacGame? _mac;
    readonly StreamWriter _writer;
    readonly StreamReader _reader;
    readonly SemaphoreSlim _writeLock = new(1, 1);
    readonly ConcurrentDictionary<int, TaskCompletionSource<DiagResponse>> _pending = new();
    readonly CancellationTokenSource _closing = new();
    readonly Task _readLoop;
    int _nextId;
    JsonArray? _carried;    // warnings the greeting's answer brought, for the next one

    public string PipeName { get; }

    DiagClient(string pipeName, Stream pipe, MacGame? mac = null)
    {
        PipeName = pipeName;
        _pipe = pipe;
        _mac = mac;
        _writer = new StreamWriter(pipe, Utf8, 4096, leaveOpen: true) { NewLine = "\n", AutoFlush = false };
        _reader = new StreamReader(pipe, Utf8, false, 4096, leaveOpen: true);
        _readLoop = Task.Run(ReadLoop);
    }

    // Connects to \\.\pipe\<pipeName>, retrying until `timeout`. The game creates its pipe a moment
    // after launch, so "not there yet" is normal. `stillWorthTrying` lets the caller give up early
    // (the game process exited).
    public static async Task<DiagClient> ConnectAsync(string pipeName, TimeSpan timeout, Func<bool>? stillWorthTrying = null, CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        if (MacGame.Parse(pipeName) is { } mac) return await ConnectMacAsync(mac, timeout, deadline, stillWorthTrying, ct);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                var slice = (int)Math.Clamp((deadline - DateTime.UtcNow).TotalMilliseconds, 1, 250);
                await pipe.ConnectAsync(slice, ct);
                return new DiagClient(pipeName, pipe);
            }
            catch (Exception e) when (e is TimeoutException or IOException)
            {
                await pipe.DisposeAsync();
                if (stillWorthTrying != null && !stillWorthTrying())
                    throw new ProcessGoneException();
                if (DateTime.UtcNow >= deadline)
                    throw new ToolException($"Timed out after {timeout.TotalSeconds:0.#} s connecting to pipe '{pipeName}'.");
                if (e is IOException) await Task.Delay(100, ct);
            }
            catch
            {
                await pipe.DisposeAsync();
                throw;
            }
        }
    }

    // How long one try to reach a game on the Mac waits for its greeting: an answer lost on the way
    // costs one try, not all the time there is.
    static readonly TimeSpan HelloTime = TimeSpan.FromSeconds(1);

    // The same through the forwarded port. ssh accepts there whether or not the game has its pipe yet
    // (it then closes the connection again), so a connection counts once the game has answered on it: a
    // request with no command, which its pipe thread refuses at once, without waiting for a frame.
    static async Task<DiagClient> ConnectMacAsync(MacGame mac, TimeSpan timeout, DateTime deadline, Func<bool>? stillWorthTrying, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            DiagClient? client = null;
            try
            {
                await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, mac.Port), ct);
                client = new DiagClient(mac.Address, new NetworkStream(socket, ownsSocket: true), mac);
                var hello = await client.SendAsync("", null, HelloTime, ct);
                client._carried = hello.Errors;
                return client;
            }
            catch (Exception e) when (e is SocketException or IOException or ToolException)
            {
                if (client != null) await client.DisposeAsync();
                socket.Dispose();
                if (stillWorthTrying != null && !stillWorthTrying()) throw new ProcessGoneException();
                if (DateTime.UtcNow >= deadline)
                    throw new ToolException($"Timed out after {timeout.TotalSeconds:0.#} s connecting to the game on the Mac ({mac.Address}).");
                await Task.Delay(100, ct);
            }
            catch
            {
                if (client != null) await client.DisposeAsync();
                socket.Dispose();
                throw;
            }
        }
    }

    public async Task<DiagResponse> RequestAsync(string cmd, JsonNode? args, TimeSpan timeout, CancellationToken ct = default)
    {
        var files = _mac?.Reroute(cmd, args);
        var answer = await SendAsync(cmd, files?.Args ?? args, timeout, ct);
        if (Interlocked.Exchange(ref _carried, null) is { } carried)
        {
            foreach (var e in answer.Errors ?? []) carried.Add(e?.DeepClone());
            answer = answer with { Errors = carried };
        }
        if (files == null || !answer.Ok) return answer;
        await MacGame.Fetch(_mac!, files.There, files.Here, ct);
        if (answer.Result is JsonObject result && result[files.Key] != null) result[files.Key] = files.Path;
        return answer;
    }

    async Task<DiagResponse> SendAsync(string cmd, JsonNode? args, TimeSpan timeout, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<DiagResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        try
        {
            var req = new JsonObject { ["id"] = id, ["cmd"] = cmd };
            if (args != null) req["args"] = args.DeepClone();
            var line = req.ToJsonString();
            await _writeLock.WaitAsync(ct);
            try
            {
                await _writer.WriteAsync(line);
                await _writer.WriteAsync('\n');
                await _writer.FlushAsync(ct);
            }
            catch (IOException e)
            {
                throw new PipeNotSentException($"Pipe '{PipeName}' closed while sending '{cmd}': {e.Message}");
            }
            finally
            {
                _writeLock.Release();
            }
            try
            {
                return await tcs.Task.WaitAsync(timeout, ct);
            }
            catch (TimeoutException)
            {
                throw new ToolException($"'{cmd}' got no answer within {timeout.TotalSeconds:0.#} s.");
            }
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    async Task ReadLoop()
    {
        string? why = null;
        try
        {
            while (!_closing.IsCancellationRequested)
            {
                var line = await _reader.ReadLineAsync(_closing.Token);
                if (line == null) break;
                if (line.Length == 0) continue;
                var resp = Parse(line);
                if (resp != null && _pending.TryGetValue(resp.Id, out var tcs))
                    tcs.TrySetResult(resp);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            why = e.Message;
        }
        var ex = new ToolException($"Pipe '{PipeName}' closed{(why != null ? ": " + why : "")} before the game answered.");
        foreach (var tcs in _pending.Values) tcs.TrySetException(ex);
    }

    public static DiagResponse? Parse(string line)
    {
        JsonObject? obj;
        try { obj = JsonNode.Parse(line) as JsonObject; }
        catch (JsonException) { return null; }
        if (obj == null || obj["id"] is not JsonValue idv || !idv.TryGetValue<int>(out var id)) return null;
        var ok = obj["ok"] is JsonValue okv && okv.TryGetValue<bool>(out var b) && b;
        var error = obj["error"] is JsonValue ev && ev.TryGetValue<string>(out var s) ? s : obj["error"]?.ToJsonString();
        return new DiagResponse(id, ok, obj["result"]?.DeepClone(), error, obj["errors"]?.DeepClone() as JsonArray);
    }

    public async ValueTask DisposeAsync()
    {
        _closing.Cancel();
        try { await _pipe.DisposeAsync(); } catch { }
        try { await _readLoop; } catch { }
        _writeLock.Dispose();
        _closing.Dispose();
    }
}

public sealed class ProcessGoneException() : Exception("The game process exited.");

public class ToolException(string message) : Exception(message);

// The request never left: the other end was gone already, so nothing ran and asking again is safe.
public sealed class PipeNotSentException(string message) : ToolException(message);
