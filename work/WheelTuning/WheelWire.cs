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
    // Previous readers reject an entire H4 roster on any oversized row.
    // Always keep v4 in range. Opted-in seats carry exact sizes separately
    // using the same packed fields, actor identities and session generation.
    internal const string FitmentProperty = "wheelTuning.v5";
    private const string FullSnapshot = "H5", FullOffer = "C5";
    // Optional companion. Older clients still read and write unchanged H4/C4
    // geometry. Only a matching offer on this channel opts a vehicle into grip.
    internal const string TractionProperty = "wheelTuning.traction.v1";
    private readonly record struct ByteChannel(string Snapshot, string Offer, byte Min, byte Max);
    private static readonly ByteChannel Grip = new("T1", "G1", 100, 200);
    // v4/v5 and T1 require exact lengths, and older readers reject reserved
    // bits. Give travel its own opt-in, reusing the same percent codec.
    internal const string TravelProperty = "wheelTuning.travel.v1";
    private static readonly ByteChannel Travel = new("S1", "W1", 100, 200);
    internal const string PowerProperty = "wheelTuning.power.v1";
    private static readonly ByteChannel Power = new("P1", "E1", 100, 200);
    internal const string RockLightsProperty = "wheelTuning.rockLights.v1";
    private static readonly ByteChannel RockLights = new("L1", "R1", 0, 1);
    private const int ByteRowSize = 34; // owner, actor, car, nonce, 1-byte value
    private readonly record struct Entry(WheelSeat Seat, uint Generation, ulong Dimensions);
    private readonly Dictionary<int, Entry> active = new();
    private readonly Dictionary<int, ulong> fitments = new();
    private readonly Dictionary<int, int> grip = new();
    private readonly Dictionary<int, int> travel = new();
    private readonly Dictionary<int, int> power = new();
    private readonly Dictionary<int, int> rockLights = new();
    private readonly StringBuilder buffer = new();
    private string cached, cachedGrip, cachedFitment, cachedTravel, cachedPower, cachedRockLights;
    private readonly uint generation;
    private readonly WheelSeat self;
    private readonly int hostOwner, hostActor;
    internal bool IsHost => self.Owner == hostOwner;
    internal bool HasHost { get; private set; }
    internal bool CanApplyLocal => IsHost || (HasHost && active.ContainsKey(self.Owner));
    internal bool CanExtendFitment => IsHost || (CanApplyLocal && fitments.ContainsKey(self.Owner));
    internal bool CanAdjustTraction => IsHost || (CanApplyLocal && grip.ContainsKey(self.Owner));
    internal bool CanAdjustTravel => IsHost || (CanApplyLocal && travel.ContainsKey(self.Owner));
    internal bool CanAdjustPower => IsHost || (CanApplyLocal && power.ContainsKey(self.Owner));
    internal int PeerCount => active.Count - (active.ContainsKey(self.Owner) ? 1 : 0);
    internal uint HostEpoch => HasHost && active.TryGetValue(hostOwner, out var host) ? host.Generation : 0;
    internal bool HasSeat(int owner, uint car) => active.TryGetValue(owner, out var row) && row.Seat.Car == car;

    internal WheelWire(WheelSeat local, int host, int actor, uint nonce)
    {
        if (!local.Valid || host <= 0 || actor <= 0 || nonce == 0 || (host == local.Owner) != (actor == local.Actor))
            throw new ArgumentException("Waiting for a mapped player and car.");
        self = local;
        hostOwner = host;
        hostActor = actor;
        generation = nonce;
    }

    internal static WheelSettings LegacyFitment(WheelSettings value)
    {
        if (!value.IsValid) throw new ArgumentOutOfRangeException(nameof(value));
        return value with { Diameter = MathF.Min(value.Diameter, WheelSettings.LegacyMaxDiameter),
            Wheelbase = MathF.Min(value.Wheelbase, WheelSettings.LegacyMaxWheelbase) };
    }

    // Preserve the original five geometry fields exactly. Travel and power
    // are negotiated separately, so decoding these bytes gives 100% for both.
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

    private static bool ReadIdentity(ReadOnlySpan<char> text, out WheelSeat seat, out uint nonce)
    {
        seat = default;
        nonce = 0;
        if (!Hex(text, out var owner) || !Hex(text[8..], out var actor)
            || !Hex(text[16..], out var car) || !Hex(text[24..], out nonce) || nonce == 0) return false;
        seat = new WheelSeat(unchecked((int)owner), unchecked((int)actor), car);
        return seat.Valid;
    }

    private static bool ReadEntry(ReadOnlySpan<char> text, out Entry entry, bool extended = false)
    {
        entry = default;
        if (!ReadIdentity(text, out var seat, out var nonce)
            || !ulong.TryParse(text.Slice(32, 16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture,
                out var dimensions) || !Decode(dimensions, out var value)
            || (!extended && value != LegacyFitment(value))) return false;
        entry = new Entry(seat, nonce, dimensions);
        return true;
    }

    private void Write(ulong n, string format = "X8")
    {
        Span<char> chars = stackalloc char[16];
        n.TryFormat(chars, out int length, format, CultureInfo.InvariantCulture);
        buffer.Append(chars[..length]);
    }

    private void WriteIdentity(WheelSeat seat, uint nonce)
    {
        Write((uint)seat.Owner);
        Write((uint)seat.Actor);
        Write(seat.Car);
        Write(nonce);
    }

    private void WriteEntry(Entry e)
    {
        WriteIdentity(e.Seat, e.Generation);
        Write(e.Dimensions, "X16");
    }

    private string Finish(ref string previous)
    {
        if (previous == null || !buffer.Equals(previous.AsSpan())) previous = buffer.ToString();
        return previous;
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
        fitments.Clear();
        grip.Clear();
        travel.Clear();
        power.Clear();
        rockLights.Clear();
        var mine = new Entry(self, generation, Pack(LegacyFitment(local)));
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
        return Finish(ref cached);
    }

    // The only property a guest consumes is that of the authoritative host.
    // A guest may offer its dimensions after discovery but stays on stock
    // wheels until it sees its own current car and generation acknowledged.
    internal string Subscribe(WheelSettings local, string snapshot)
    {
        if (IsHost) throw new InvalidOperationException();
        HasHost = false;
        active.Clear();
        fitments.Clear();
        grip.Clear();
        travel.Clear();
        power.Clear();
        rockLights.Clear();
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
        WriteEntry(new Entry(self, generation, Pack(LegacyFitment(local))));
        return Finish(ref cached);
    }

    internal bool TryGet(int owner, uint car, out WheelSettings settings)
    {
        settings = WheelSettings.Default;
        if (!CanApplyLocal || owner == self.Owner || !active.TryGetValue(owner, out var row)
            || row.Seat.Car != car) return false;
        if (!Decode(CanExtendFitment && fitments.TryGetValue(owner, out ulong full)
            ? full : row.Dimensions, out settings)) return false;
        if (CanAdjustTravel && travel.TryGetValue(owner, out var percent))
            settings = settings with { Travel = percent / 100f };
        if (CanAdjustPower && power.TryGetValue(owner, out var engine))
            settings = settings with { Power = engine / 100f };
        return true;
    }

    private bool ReadFitment(ReadOnlySpan<char> text, out Entry full)
    {
        // No new identity, generation or other dimension may be introduced
        // by the extension. A stale or mismatched companion falls back to v4.
        return ReadEntry(text, out full, extended: true)
            && active.TryGetValue(full.Seat.Owner, out var legacy) && full.Seat == legacy.Seat
            && full.Generation == legacy.Generation && Decode(full.Dimensions, out var value)
            && Pack(LegacyFitment(value)) == legacy.Dimensions;
    }

    // Called after Publish. An old client contributes only its v4 row.
    internal string PublishFitment(WheelSettings local, IReadOnlyDictionary<WheelSeat, string> guests)
    {
        if (!IsHost || !HasHost || Pack(LegacyFitment(local)) != active[self.Owner].Dimensions)
            throw new InvalidOperationException();
        fitments.Clear();
        buffer.Clear().Append(FullSnapshot);
        Write(generation);
        WriteEntry(new Entry(self, generation, Pack(local)));
        foreach (var row in active.Values)
        {
            if (row.Seat == self || !guests.TryGetValue(row.Seat, out var value)
                || value == null || value.Length != Header + Size || value.Contains('\0')
                || !value.StartsWith(FullOffer, StringComparison.Ordinal)
                || !Hex(value.AsSpan(2), out var epoch) || epoch != generation
                || !ReadFitment(value.AsSpan(Header), out var full) || full.Seat != row.Seat) continue;
            fitments.Add(full.Seat.Owner, full.Dimensions);
            WriteEntry(full);
        }
        return Finish(ref cachedFitment);
    }

    internal string SubscribeFitment(WheelSettings local, string snapshot)
    {
        if (IsHost) throw new InvalidOperationException();
        fitments.Clear();
        if (!HasHost || snapshot == null || snapshot.Length < Header + Size
            || snapshot.Length > Header + Limit * Size || (snapshot.Length - Header) % Size != 0
            || !snapshot.StartsWith(FullSnapshot, StringComparison.Ordinal) || snapshot.Contains('\0')
            || !Hex(snapshot.AsSpan(2), out var epoch) || epoch != active[hostOwner].Generation) return null;
        for (int i = Header; i < snapshot.Length; i += Size)
        {
            if (!ReadFitment(snapshot.AsSpan(i, Size), out var full)
                || (i == Header && full.Seat.Owner != hostOwner)
                || !fitments.TryAdd(full.Seat.Owner, full.Dimensions))
            {
                fitments.Clear();
                return null;
            }
        }
        buffer.Clear().Append(FullOffer);
        Write(epoch);
        WriteEntry(new Entry(self, generation, Pack(local)));
        return Finish(ref cachedFitment);
    }

    private bool ReadByteValue(ReadOnlySpan<char> text, ByteChannel channel, out WheelSeat seat, out byte value)
    {
        value = 0;
        return ReadIdentity(text, out seat, out var nonce)
            && active.TryGetValue(seat.Owner, out var row) && row.Seat == seat && row.Generation == nonce
            && byte.TryParse(text[32..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)
            && value >= channel.Min && value <= channel.Max;
    }

    internal string PublishTraction(int percent, IReadOnlyDictionary<WheelSeat, string> guests) =>
        PublishByte(percent, guests, Grip, grip, ref cachedGrip);

    internal string SubscribeTraction(int percent, string snapshot) =>
        SubscribeByte(percent, snapshot, Grip, grip, ref cachedGrip);

    private static int SettingPercent(WheelSettings local, float multiplier)
    {
        if (!local.IsValid) throw new ArgumentOutOfRangeException(nameof(local));
        return (int)MathF.Round(multiplier * 100f);
    }

    internal string PublishTravel(WheelSettings local, IReadOnlyDictionary<WheelSeat, string> guests) =>
        PublishByte(SettingPercent(local, local.Travel), guests, Travel, travel, ref cachedTravel);

    internal string SubscribeTravel(WheelSettings local, string snapshot) =>
        SubscribeByte(SettingPercent(local, local.Travel), snapshot, Travel, travel, ref cachedTravel);

    internal string PublishPower(WheelSettings local, IReadOnlyDictionary<WheelSeat, string> guests) =>
        PublishByte(SettingPercent(local, local.Power), guests, Power, power, ref cachedPower);

    internal string SubscribePower(WheelSettings local, string snapshot) =>
        SubscribeByte(SettingPercent(local, local.Power), snapshot, Power, power, ref cachedPower);

    internal string PublishRockLights(bool on, IReadOnlyDictionary<WheelSeat, string> guests) =>
        PublishByte(on ? 1 : 0, guests, RockLights, rockLights, ref cachedRockLights);

    internal string SubscribeRockLights(bool on, string snapshot) =>
        SubscribeByte(on ? 1 : 0, snapshot, RockLights, rockLights, ref cachedRockLights);

    // Call after Publish. Each companion comes from the same actor as an
    // accepted geometry offer. A bad companion only affects its own channel.
    private string PublishByte(int localValue, IReadOnlyDictionary<WheelSeat, string> guests,
        ByteChannel channel, Dictionary<int, int> values, ref string cache)
    {
        if (!IsHost || !HasHost) throw new InvalidOperationException();
        if (localValue < channel.Min || localValue > channel.Max) throw new ArgumentOutOfRangeException(nameof(localValue));
        values.Clear();
        buffer.Clear().Append(channel.Snapshot);
        Write(generation);
        WriteIdentity(self, generation);
        Write((uint)localValue, "X2");
        foreach (var row in active.Values)
        {
            if (row.Seat == self || !guests.TryGetValue(row.Seat, out var value)
                || value == null || value.Length != Header + ByteRowSize || value.Contains('\0')
                || !value.StartsWith(channel.Offer, StringComparison.Ordinal)
                || !Hex(value.AsSpan(2), out var epoch) || epoch != generation
                || !ReadByteValue(value.AsSpan(Header), channel, out var seat, out var amount) || seat != row.Seat) continue;
            values.Add(seat.Owner, amount);
            WriteIdentity(row.Seat, row.Generation);
            Write(amount, "X2");
        }
        return Finish(ref cache);
    }

    // Require the same host, session and valid geometry roster. Missing,
    // malformed or unsupported companions never disable the base roster.
    private string SubscribeByte(int localValue, string snapshot, ByteChannel channel,
        Dictionary<int, int> values, ref string cache)
    {
        if (IsHost) throw new InvalidOperationException();
        if (localValue < channel.Min || localValue > channel.Max) throw new ArgumentOutOfRangeException(nameof(localValue));
        values.Clear();
        if (!HasHost || snapshot == null || snapshot.Length < Header + ByteRowSize
            || snapshot.Length > Header + Limit * ByteRowSize || (snapshot.Length - Header) % ByteRowSize != 0
            || !snapshot.StartsWith(channel.Snapshot, StringComparison.Ordinal) || snapshot.Contains('\0')
            || !Hex(snapshot.AsSpan(2), out var epoch) || epoch != active[hostOwner].Generation) return null;
        for (int i = Header; i < snapshot.Length; i += ByteRowSize)
        {
            if (!ReadByteValue(snapshot.AsSpan(i, ByteRowSize), channel, out var seat, out var amount)
                || (i == Header && seat.Owner != hostOwner) || !values.TryAdd(seat.Owner, amount))
            {
                values.Clear();
                return null;
            }
        }
        buffer.Clear().Append(channel.Offer);
        Write(epoch);
        WriteIdentity(self, generation);
        Write((uint)localValue, "X2");
        return Finish(ref cache);
    }

    internal bool TryGetTraction(int owner, uint car, out int percent)
    {
        percent = 100;
        if (!CanAdjustTraction || owner == self.Owner || !active.TryGetValue(owner, out var row)
            || row.Seat.Car != car || !grip.TryGetValue(owner, out var amount)) return false;
        percent = amount;
        return true;
    }

    internal bool TryGetRockLights(int owner, uint car) =>
        CanApplyLocal && (IsHost || rockLights.ContainsKey(self.Owner)) && owner != self.Owner &&
        active.TryGetValue(owner, out var row) && row.Seat.Car == car &&
        rockLights.TryGetValue(owner, out int on) && on == 1;
}
