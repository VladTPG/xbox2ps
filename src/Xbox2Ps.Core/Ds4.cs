using HidSharp;

namespace Xbox2Ps.Core;

/// <summary>
/// Reads a real DualShock 4 (Bluetooth or USB) over HID and presents it as an XInput gamepad,
/// so profiles, the mapper and the UI work with it unchanged.
/// </summary>
public static class Ds4
{
    /// <summary>XInput has no touchpad click; this uses its one unused button bit.</summary>
    public const ushort TOUCHPAD = 0x0800;

    private const int SonyVendor = 0x054C;
    private static readonly int[] Products = [0x09CC, 0x05C4]; // v2, v1

    private static readonly object Gate = new();
    private static XInput.XINPUT_STATE _state;
    private static volatile bool _connected;
    private static Thread? _reader;

    public static bool TryGetState(out XInput.XINPUT_STATE state)
    {
        lock (Gate)
        {
            if (_reader is null)
            {
                _reader = new Thread(ReadLoop) { IsBackground = true, Name = "ds4 reader" };
                _reader.Start();
            }
            state = _state;
            return _connected;
        }
    }

    private static void ReadLoop()
    {
        while (true)
        {
            try
            {
                var device = Products.SelectMany(p => DeviceList.Local.GetHidDevices(SonyVendor, p)).FirstOrDefault();
                if (device is not null && device.TryOpen(out HidStream stream))
                {
                    using (stream)
                    {
                        stream.ReadTimeout = 3000; // a live DS4 reports constantly
                        var buf = new byte[device.GetMaxInputReportLength()];
                        while (true)
                        {
                            int n = stream.Read(buf, 0, buf.Length);
                            if (!TryParse(buf.AsSpan(0, n), out var pad)) continue;
                            lock (Gate)
                            {
                                if (!_connected || !pad.Equals(_state.Gamepad))
                                {
                                    _state.Gamepad = pad;
                                    _state.dwPacketNumber++;
                                }
                                _connected = true;
                            }
                        }
                    }
                }
            }
            catch { /* unplugged, switched off or busy: look again */ }
            _connected = false;
            Thread.Sleep(500);
        }
    }

    /// <summary>
    /// Input report 0x01 (USB, and Bluetooth's basic mode) or 0x11 (Bluetooth full mode, which
    /// has the same fields two bytes further in).
    /// </summary>
    internal static bool TryParse(ReadOnlySpan<byte> report, out XInput.XINPUT_GAMEPAD pad)
    {
        pad = default;
        if (report.Length < 1) return false;
        int at = report[0] switch { 0x01 => 1, 0x11 => 3, _ => -1 };
        if (at < 0 || report.Length < at + 9) return false;
        var r = report[at..];

        // DS4 sticks: 0..255, 128 centred, +Y = down. XInput: signed 16-bit, +Y = up.
        pad.sThumbLX = (short)((r[0] - 128) << 8);
        pad.sThumbLY = (short)((127 - r[1]) << 8);
        pad.sThumbRX = (short)((r[2] - 128) << 8);
        pad.sThumbRY = (short)((127 - r[3]) << 8);

        int b = (r[4] & 0x0F) switch // d-pad hat, clockwise from up; 8 = released
        {
            0 => XInput.DPAD_UP,
            1 => XInput.DPAD_UP | XInput.DPAD_RIGHT,
            2 => XInput.DPAD_RIGHT,
            3 => XInput.DPAD_DOWN | XInput.DPAD_RIGHT,
            4 => XInput.DPAD_DOWN,
            5 => XInput.DPAD_DOWN | XInput.DPAD_LEFT,
            6 => XInput.DPAD_LEFT,
            7 => XInput.DPAD_UP | XInput.DPAD_LEFT,
            _ => 0,
        };
        if ((r[4] & 0x10) != 0) b |= XInput.X;     // Square
        if ((r[4] & 0x20) != 0) b |= XInput.A;     // Cross
        if ((r[4] & 0x40) != 0) b |= XInput.B;     // Circle
        if ((r[4] & 0x80) != 0) b |= XInput.Y;     // Triangle
        if ((r[5] & 0x01) != 0) b |= XInput.LB;    // L1
        if ((r[5] & 0x02) != 0) b |= XInput.RB;    // R1
        if ((r[5] & 0x10) != 0) b |= XInput.BACK;  // Share
        if ((r[5] & 0x20) != 0) b |= XInput.START; // Options
        if ((r[5] & 0x40) != 0) b |= XInput.LS;    // L3
        if ((r[5] & 0x80) != 0) b |= XInput.RS;    // R3
        if ((r[6] & 0x01) != 0) b |= XInput.GUIDE; // PS
        if ((r[6] & 0x02) != 0) b |= TOUCHPAD;
        pad.wButtons = (ushort)b;
        pad.bLeftTrigger = r[7];
        pad.bRightTrigger = r[8];
        return true;
    }
}
