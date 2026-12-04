using System.Buffers.Binary;
using Xbox2Ps.Core;

namespace Xbox2Ps.Tests;

public class Ds4Tests
{
    // LX, LY, RX, RY, hat+face, shoulders/menu, PS+touchpad, L2, R2
    private static readonly byte[] Data = [0, 0, 255, 255, 0x21, 0x01, 0x02, 10, 200];

    [Theory]
    [InlineData((byte)0x01, 1)]
    [InlineData((byte)0x11, 3)]
    public void Report_reaches_the_DualSense_packet(byte id, int offset)
    {
        var report = new byte[78];
        report[0] = id;
        Data.CopyTo(report, offset);

        Assert.True(Ds4.TryParse(report, out var pad));
        var p = new byte[Mapper.PacketSize];
        var profile = Profile.CreateDefault();
        profile.LeftStick.Deadzone = profile.RightStick.Deadzone = 0;
        Mapper.Build(p, pad, CompiledProfile.From(profile));

        Assert.Equal(new[] { -128, -128, 127, 127 }, p.Take(4).Select(b => (int)(sbyte)b).ToArray());
        // Cross, L1, touchpad click; R2 past the press point.
        uint b = BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(4));
        Assert.Equal(Mapper.Cross | Mapper.L1 | Mapper.Touchpad | Mapper.R2, b);
        Assert.Equal(Mapper.DpadUp | Mapper.DpadRight, p[8]);
        Assert.Equal(10, p[9]);
        Assert.Equal(200, p[10]);
    }

    [Fact]
    public void Other_reports_are_ignored() => Assert.False(Ds4.TryParse(new byte[] { 0x05, 1, 2 }, out _));
}
