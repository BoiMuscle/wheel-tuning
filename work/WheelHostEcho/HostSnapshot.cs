using System;
using System.Globalization;
using WheelTuning;

namespace WheelHostEcho;

internal static class HostSnapshot
{
    // A single-host capture never contains another account's data. Check the
    // whole record by re-encoding it with the production implementation.
    internal static bool TryRead(string text, out WheelSeat seat, out WheelSettings value)
    {
        seat = default;
        value = WheelSettings.Default;
        if (text == null || text.Length != 58 || !text.StartsWith("H4", StringComparison.Ordinal)) return false;
        bool Field(int pos, out uint n) => uint.TryParse(text.AsSpan(pos, 8), NumberStyles.AllowHexSpecifier,
            CultureInfo.InvariantCulture, out n);
        if (!Field(2, out uint generation) || generation == 0 || !Field(10, out uint owner)
            || !Field(18, out uint actor) || !Field(26, out uint car)
            || !ulong.TryParse(text.AsSpan(42), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var bits)
            || !WheelWire.Decode(bits, out value)) return false;
        seat = new WheelSeat(unchecked((int)owner), unchecked((int)actor), car);
        if (!seat.Valid) return false;
        var expected = new WheelWire(seat, seat.Owner, seat.Actor, generation);
        return expected.Publish(value, new()) == text;
    }
}
