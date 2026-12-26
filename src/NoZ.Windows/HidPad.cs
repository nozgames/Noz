//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A PlayStation pad (SonyPad's), which XInput doesn't know: opened through Windows' HID, shared with
//  whoever else reads it. A thread of its own waits for each report as it comes, so asking for the
//  last one costs nothing and is never a frame old. Pulled out, asleep or out of reach the reading
//  fails and it is Gone; one that only falls silent has let go of everything after SilentMs.
//  Found, opened, told its motors and closed by the pads' thread (WindowsPlatform.Gamepad.cs).
//

using System.Runtime.InteropServices;
using static NoZ.Platform.Windows.Win32;

namespace NoZ.Platform.Windows;

internal sealed unsafe class HidPad
{
    private const int SilentMs = 300;
    private const int WriteMs = 100;
    private const int BufferSize = 1024;

    public readonly string Path;
    public readonly SonyPadModel Model;
    public readonly bool Bluetooth;
    private readonly nint _file;
    private readonly bool _writes;
    private readonly int _inputLength, _outputLength;
    private readonly AutoResetEvent _wake;
    private readonly Lock _reportLock = new(), _writeLock = new();
    private readonly Thread _thread;
    private GamepadReport _report;
    private long _reportAt;
    private bool _comesAlways;
    private int _written;
    private volatile bool _stop, _gone;

    public bool Gone => _gone;

    // The paths of all HID devices there now, one after the other (Find, on the pads' thread alone).
    private static char[] s_list = [];

    // The paths of Sony's HID devices there now. Asked every two seconds: one that was in paths before keeps its
    // string, so nothing is allocated while nothing changes.
    public static void Find(List<string> paths)
    {
        var hid = HidInterface;
        uint length;
        if (CM_Get_Device_Interface_List_SizeW(&length, &hid, null, 0) != 0 || length < 2)
        {
            paths.Clear();
            return;
        }
        if (s_list.Length < length) s_list = new char[length + 1024];
        fixed (char* list = s_list)
            if (CM_Get_Device_Interface_ListW(&hid, null, list, length, 0) != 0)
            {
                paths.Clear();
                return;
            }
        KeepSonys(s_list.AsSpan(0, (int)length), paths);
    }

    internal static void KeepSonys(ReadOnlySpan<char> list, List<string> paths)
    {
        var found = 0;
        while (list.Length > 0)
        {
            var end = list.IndexOf('\0');
            var path = end < 0 ? list : list[..end];
            list = end < 0 ? default : list[(end + 1)..];
            if (!path.Contains("054c", StringComparison.OrdinalIgnoreCase)) continue;
            var at = found;
            while (at < paths.Count && !path.SequenceEqual(paths[at])) at++;
            if (at == paths.Count) paths.Add(path.ToString());
            (paths[found], paths[at]) = (paths[at], paths[found]);
            found++;
        }
        paths.RemoveRange(found, paths.Count - found);
    }

    // null: not one of these, or somebody has it for themselves.
    public static HidPad? Open(string path, AutoResetEvent wake)
    {
        const uint read = 0x80000000, write = 0x40000000, shared = 3, openExisting = 3, overlapped = 0x40000000;
        var writes = true;
        nint file;
        fixed (char* name = path)
        {
            file = CreateFileW(name, read | write, shared, null, openExisting, overlapped, 0);
            if (file == InvalidHandle)
            {
                writes = false;
                file = CreateFileW(name, read, shared, null, openExisting, overlapped, 0);
            }
        }
        if (file == InvalidHandle) return null;

        var attributes = new HidAttributes { Size = sizeof(HidAttributes) };
        var caps = stackalloc ushort[32];           // HIDP_CAPS: usage, usage page, input, output and feature length
        nint parsed;
        if (HidD_GetAttributes(file, &attributes) != 0 && HidD_GetPreparsedData(file, &parsed) != 0)
        {
            var known = HidP_GetCaps(parsed, caps) == HidpSuccess;
            HidD_FreePreparsedData(parsed);
            var model = SonyPad.ModelOf(attributes.Vendor, attributes.Product);
            if (known && model != SonyPadModel.None && caps[1] == 1 && caps[0] is 4 or 5 && caps[2] is > 9 and <= BufferSize && caps[3] <= BufferSize)
                return new HidPad(path, file, model, writes, caps[2], caps[3], caps[4], wake);
        }
        CloseHandle(file);
        return null;
    }

    private HidPad(string path, nint file, SonyPadModel model, bool writes, int input, int output, int feature, AutoResetEvent wake)
    {
        Path = path;
        Model = model;
        Bluetooth = input != 64;
        _file = file;
        _writes = writes;
        _inputLength = input;
        _outputLength = output;
        _wake = wake;
        // Asked once, it sends the long reports, the ones that come all the time.
        if (Bluetooth)
        {
            var ask = stackalloc byte[BufferSize];
            ask[0] = SonyPad.FeatureFor;
            HidD_GetFeature(file, ask, (uint)Math.Clamp(feature, 1, BufferSize));
        }
        _reportAt = Environment.TickCount64;
        _thread = new Thread(ReadAll) { IsBackground = true, Name = "gamepad reports", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public bool Read(out GamepadReport report)
    {
        lock (_reportLock)
            report = _comesAlways && Environment.TickCount64 - _reportAt > SilentMs ? default : _report;
        return !_gone;
    }

    private void ReadAll()
    {
        var buffer = (byte*)NativeMemory.AllocZeroed(BufferSize);
        var wait = (IoWait*)NativeMemory.AllocZeroed((nuint)sizeof(IoWait));
        var done = CreateEventW(null, 1, 0, null);
        while (!_stop)
        {
            *wait = new IoWait { Event = done };
            uint got;
            if (ReadFile(_file, buffer, (uint)_inputLength, null, wait) == 0 && Marshal.GetLastSystemError() != ErrorIoPending) break;
            if (GetOverlappedResult(_file, wait, &got, 1) == 0) break;
            var bytes = new ReadOnlySpan<byte>(buffer, (int)got);
            if (!SonyPad.Read(Model, Bluetooth, bytes, out var report)) continue;
            lock (_reportLock)
            {
                _report = report;
                _reportAt = Environment.TickCount64;
                _comesAlways = SonyPad.IsLong(Bluetooth, bytes);
            }
        }
        CloseHandle(done);
        NativeMemory.Free(wait);
        NativeMemory.Free(buffer);
        _gone = true;
        if (!_stop) _wake.Set();
    }

    public void Rumble(int low, int high)
    {
        if (!_writes || _gone || !_writeLock.TryEnter(WriteMs)) return;
        try
        {
            var bytes = stackalloc byte[BufferSize];
            new Span<byte>(bytes, BufferSize).Clear();
            var size = SonyPad.Rumble(Model, Bluetooth, _written++, (byte)low, (byte)high, new Span<byte>(bytes, SonyPad.MaxOutput));
            var wait = new IoWait { Event = CreateEventW(null, 1, 0, null) };
            // (Windows wants every report as long as the longest.)
            if (WriteFile(_file, bytes, (uint)Math.Max(size, _outputLength), null, &wait) == 0 && Marshal.GetLastSystemError() == ErrorIoPending)
            {
                uint sent;
                if (WaitForSingleObject(wait.Event, WriteMs) != 0) CancelIoEx(_file, &wait);
                GetOverlappedResult(_file, &wait, &sent, 1);       // over either way: the bytes are this stack's
            }
            CloseHandle(wait.Event);
        }
        finally
        {
            _writeLock.Exit();
        }
    }

    public void Close()
    {
        _stop = true;
        CancelIoEx(_file, null);
        _thread.Join(500);
        CloseHandle(_file);
    }
}
