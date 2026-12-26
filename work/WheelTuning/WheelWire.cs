using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WheelTuning;

internal readonly record struct WheelSeat(int Owner, int Actor, uint Car)
{
    internal bool Valid => Owner > 0 && Actor > 0 && Car != 0;
}

// A property is a complete snapshot. Missing an intermediate value is harmless.
// Both host and guest use a fresh generation per car/session so cached properties
// are never interpreted as confirmation of a new guest's requested settings.
internal sealed class WheelWire
{
    // Network version is independent of the v3 profile file. An older host
    // cannot validate a track multiplier over 1.30. Only negotiate v4/v4.
    internal const string Property = "wheelTuning.v4";
    private const string Snapshot = "H4", Offer = "C4";
    private const int Header = 10, Size = 48, Limit = 32;
    private readonly record struct Entry(WheelSeat Seat, uint Generation, ulong Dimensions);
    private readonly Dictionary<int, Entry> active = new();
    private readonly StringBuilder buffer = new();
    private string cached;
    private readonly uint generation;
    private readonly WheelSeat self;
    private readonly int hostOwner, hostActor;
    internal bool IsHost => self.Owner == hostOwner;
    internal bool HasHost { get; private set; }
    internal bool CanApplyLocal => IsHost || (HasHost && active.ContainsKey(self.Owner));
    internal int PeerCount => active.Count - (active.ContainsKey(self.Owner) ? 1 : 0);

    internal WheelWire(WheelSeat local, int host, int actor, uint nonce)
    {
        if (!local.Valid || host <= 0 || actor <= 0 || nonce == 0 || (host == local.Owner) != (actor == local.Actor))
            throw new ArgumentException("Waiting for a mapped player and car.");
        self = local;
        hostOwner = host;
        hostActor = actor;
        generation = nonce;
    }

    // A whole purchase travels as one value. The five 12-bit fields store
    // multipliers in thousandths and lift in mm, leaving four reserved bits.
    internal static ulong Pack(WheelSettings value)
    {
        if (!value.IsValid) throw new ArgumentOutOfRangeException(nameof(value));
        static ulong Unit(float n) => (ulong)MathF.Round(n * 1000);
        return Unit(value.Diameter) | (Unit(value.Width) << 12) | (Unit(value.Wheelbase) << 24)
            | (Unit(value.Lift) << 36) | (Unit(value.Track) << 48);
    }

    internal static bool Decode(ulong bits, out WheelSettings value)
    {
        static float Unit(ulong n) => (n & 0xfff) / 1000f;
        value = new WheelSettings(Unit(bits), Unit(bits >> 12), Unit(bits >> 24),
            Unit(bits >> 36), Unit(bits >> 48));
        return (bits >> 60) == 0 && value.IsValid;
    }

    private static bool Hex(ReadOnlySpan<char> span, out uint n) =>
        uint.TryParse(span.Slice(0, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out n);

    private static bool ReadEntry(ReadOnlySpan<char> text, out Entry entry)
    {
        entry = default;
        if (!Hex(text, out var owner) || !Hex(text[8..], out var actor)
            || !Hex(text[16..], out var car) || !Hex(text[24..], out var nonce) || nonce == 0
            || !ulong.TryParse(text.Slice(32, 16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture,
                out var dimensions) || !Decode(dimensions, out _)) return false;
        entry = new Entry(new WheelSeat(unchecked((int)owner), unchecked((int)actor), car), nonce, dimensions);
        return entry.Seat.Valid;
    }

    private void Write(ulong n, string format = "X8")
    {
        Span<char> chars = stackalloc char[16];
        n.TryFormat(chars, out int length, format, CultureInfo.InvariantCulture);
        buffer.Append(chars[..length]);
    }

    private void WriteEntry(Entry e)
    {
        Write((uint)e.Seat.Owner);
        Write((uint)e.Seat.Actor);
        Write(e.Seat.Car);
        Write(e.Generation);
        Write(e.Dimensions, "X16");
    }

    private string Finish()
    {
        if (cached == null || !buffer.Equals(cached.AsSpan())) cached = buffer.ToString();
        return cached;
    }

    private bool Admit(Entry entry)
    {
        if (active.Count >= Limit) return false;
        foreach (var previous in active.Values)
            if (previous.Seat.Actor == entry.Seat.Actor || previous.Seat.Car == entry.Seat.Car) return false;
        return active.TryAdd(entry.Seat.Owner, entry);
    }

    // Each offer is fetched from the Photon actor that Fusion mapped to a live
    // car. Reject the complete offer if even one field identifies someone else.
    internal string Publish(WheelSettings local, List<(WheelSeat Seat, string Value)> guests)
    {
        if (!IsHost) throw new InvalidOperationException();
        active.Clear();
        var mine = new Entry(self, generation, Pack(local));
        active.Add(self.Owner, mine);
        buffer.Clear().Append(Snapshot);
        Write(generation);
        WriteEntry(mine);
        foreach (var guest in guests)
        {
            string value = guest.Value;
            if (value == null || value.Length != Header + Size || !value.StartsWith(Offer, StringComparison.Ordinal)
                || value.Contains('\0')
                || !Hex(value.AsSpan(2), out var nonce) || nonce != generation
                || !ReadEntry(value.AsSpan(Header), out var row) || row.Seat != guest.Seat
                || !Admit(row)) continue;
            WriteEntry(row);
        }
        HasHost = true;
        return Finish();
    }

    // The only property a guest consumes is that of the authoritative host.
    // A guest may offer its dimensions after discovery but stays on stock
    // wheels until it sees its own current car and generation acknowledged.
    internal string Subscribe(WheelSettings local, string snapshot)
    {
        if (IsHost) throw new InvalidOperationException();
        HasHost = false;
        active.Clear();
        if (snapshot == null || snapshot.Length < Header + Size || snapshot.Length > Header + Limit * Size
            || (snapshot.Length - Header) % Size != 0 || !snapshot.StartsWith(Snapshot, StringComparison.Ordinal)
            || snapshot.Contains('\0')
            || !Hex(snapshot.AsSpan(2), out var epoch) || epoch == 0) return null;
        for (int i = Header; i < snapshot.Length; i += Size)
        {
            if (!ReadEntry(snapshot.AsSpan(i), out var row)) return null;
            if (i == Header && (row.Seat.Owner != hostOwner || row.Seat.Actor != hostActor
                || row.Generation != epoch)) return null;
            if (row.Seat.Owner == self.Owner && (row.Seat != self || row.Generation != generation))
                continue; // A car swap may leave an old ack in the host's snapshot.
            if (!Admit(row)) return null;
        }
        HasHost = true;
        buffer.Clear().Append(Offer);
        Write(epoch);
        WriteEntry(new Entry(self, generation, Pack(local)));
        return Finish();
    }

    internal bool TryGet(int owner, uint car, out WheelSettings settings)
    {
        settings = WheelSettings.Default;
        return CanApplyLocal && owner != self.Owner && active.TryGetValue(owner, out var row)
            && row.Seat.Car == car && Decode(row.Dimensions, out settings);
    }
}
