using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace WheelTuning;

internal readonly record struct WheelPoseCorner(float Height, float Radius, float Inertia);
internal readonly record struct WheelPoseCar(int Owner, uint Car, WheelPoseCorner[] Corners);
internal readonly record struct WheelPoseSample(uint Sequence, int HostTick, double ReceivedAt, WheelPoseCorner[] Corners);

// One host-owned actor property. Seats are identified by both input owner and network car ID.
// The wheel order is the game's wheelState order; all heights are in chassis-local metres.
internal sealed class WheelPoseWire
{
    internal const int MaxCars = 4, MaxWheels = 8;
    internal const double Interval = 1d / 12, Heartbeat = .5, Expiry = 1.25;
    internal const string Property = "wt.pose.v1";
    private const int Header = 14, CarHeader = 9, CornerBytes = 8;
    private const int Capacity = Header + MaxCars * (CarHeader + MaxWheels * CornerBytes);
    internal const int MaxText = 4 * ((Capacity + 2) / 3);
    private readonly byte[] lastBody = new byte[Capacity - Header];
    private readonly Dictionary<int, (uint Car, WheelPoseSample Sample)> received = new();
    private uint epoch, sequence;
    private int previousLength = -1;
    private double sentAt, nextWrite;
    private string previousRead;

    internal void Reset(uint hostEpoch = 0)
    {
        epoch = hostEpoch;
        sequence = 0;
        received.Clear();
        previousLength = -1;
        sentAt = nextWrite = 0;
        previousRead = null;
    }

    internal void Select(uint hostEpoch) { if (hostEpoch != epoch) Reset(hostEpoch); }
    internal bool IsDue(double now) => epoch != 0 && now >= nextWrite;
    internal void RetryWrite() => previousLength = -1;

    internal string Publish(IReadOnlyList<WheelPoseCar> cars, int hostTick, double now)
    {
        if (!IsDue(now)) return null;
        nextWrite = now + Interval;
        if (cars == null || cars.Count > MaxCars) return null;
        Span<byte> bytes = stackalloc byte[Capacity];
        bytes[0] = 1;
        bytes[1] = (byte)cars.Count;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[2..], epoch);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[10..], hostTick);
        int p = Header;
        Span<int> order = stackalloc int[MaxCars];
        for (int i = 0; i < cars.Count; i++)
        {
            var c = cars[i];
            if (c.Owner <= 0 || c.Car == 0 || c.Corners == null || c.Corners.Length is < 4 or > MaxWheels) return null;
            for (int k = 0; k < i; k++)
                if (cars[k].Owner == c.Owner || cars[k].Car == c.Car) return null;
            int j = i;
            while (j > 0 && cars[order[j-1]].Owner > c.Owner) { order[j] = order[j-1]; j--; }
            order[j] = i;
        }
        for (int i = 0; i < cars.Count; i++)
        {
            var c = cars[order[i]];
            BinaryPrimitives.WriteInt32LittleEndian(bytes[p..], c.Owner);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[(p+4)..], c.Car);
            bytes[p+8] = (byte)c.Corners.Length;
            p += CarHeader;
            foreach (var w in c.Corners)
            {
                if (!ValidCorner(w)) return null;
                BinaryPrimitives.WriteInt16LittleEndian(bytes[p..], (short)MathF.Round(w.Height * 1000));
                BinaryPrimitives.WriteUInt16LittleEndian(bytes[(p+2)..], (ushort)MathF.Round(w.Radius * 1000));
                BinaryPrimitives.WriteUInt32LittleEndian(bytes[(p+4)..], (uint)MathF.Max(1,MathF.Round(w.Inertia * 100)));
                p += CornerBytes;
            }
        }
        var body = bytes[Header..p];
        if (previousLength == body.Length && body.SequenceEqual(lastBody.AsSpan(0,previousLength)) &&
            now - sentAt < Heartbeat) return null;
        if (++sequence == 0) sequence = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[6..], sequence);
        sentAt = now;
        previousLength = body.Length;
        body.CopyTo(lastBody);
        return Convert.ToBase64String(bytes[..p]);
    }

    internal static bool ValidCorner(WheelPoseCorner w) => float.IsFinite(w.Height) && MathF.Abs(w.Height) <= 16 &&
        float.IsFinite(w.Radius) && w.Radius is >= .05f and <= 9f && float.IsFinite(w.Inertia) && w.Inertia is > 0 and <= 100000f;

    internal bool Receive(string text, double now, int localTick = 0, float tickSeconds = 0)
    {
        if (epoch == 0 || string.IsNullOrEmpty(text) || text.Length > MaxText || text == previousRead) return false;
        previousRead = text;
        Span<byte> bytes = stackalloc byte[Capacity];
        if (!Convert.TryFromBase64String(text,bytes,out int length) || length < Header || bytes[0] != 1 ||
            bytes[1] > MaxCars || BinaryPrimitives.ReadUInt32LittleEndian(bytes[2..]) != epoch) return false;
        uint n = BinaryPrimitives.ReadUInt32LittleEndian(bytes[6..]);
        if (n == 0 || (sequence != 0 && unchecked((int)(n-sequence)) <= 0)) return false;
        int hostTick = BinaryPrimitives.ReadInt32LittleEndian(bytes[10..]);
        // The cached property can survive an idle peer or a delayed reliable delivery.
        // A newly read value still needs to be recent on the shared Fusion simulation clock.
        if (tickSeconds > 0 && float.IsFinite(tickSeconds))
        {
            double age = unchecked(localTick - hostTick) * (double)tickSeconds;
            if (age > Expiry || age < -.5) return false;
        }
        int count = bytes[1], p = Header;
        Span<int> owners = stackalloc int[MaxCars];
        Span<uint> ids = stackalloc uint[MaxCars];
        // Reject the entire update before changing any of the last accepted cars.
        for (int i=0; i<count; i++)
        {
            if (p + CarHeader > length) return false;
            int owner = BinaryPrimitives.ReadInt32LittleEndian(bytes[p..]);
            uint car = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(p+4)..]);
            int wheels = bytes[p+8];
            if (owner <= 0 || car == 0 || wheels is < 4 or > MaxWheels ||
                owners[..i].Contains(owner) || ids[..i].Contains(car) || p + CarHeader + wheels * CornerBytes > length) return false;
            owners[i] = owner; ids[i] = car; p += CarHeader;
            for (int j=0;j<wheels;j++,p+=CornerBytes)
                if (!ValidCorner(ReadCorner(bytes[p..]))) return false;
        }
        if (p != length) return false;
        received.Clear(); p = Header;
        for (int i=0;i<count;i++)
        {
            var wheels = new WheelPoseCorner[bytes[p+8]];
            p += CarHeader;
            for (int j=0;j<wheels.Length;j++,p+=CornerBytes) wheels[j] = ReadCorner(bytes[p..]);
            received[owners[i]] = (ids[i], new WheelPoseSample(n,hostTick,now,wheels));
        }
        sequence = n;
        return true;
    }

    private static WheelPoseCorner ReadCorner(ReadOnlySpan<byte> source) => new(
        BinaryPrimitives.ReadInt16LittleEndian(source) / 1000f,
        BinaryPrimitives.ReadUInt16LittleEndian(source[2..]) / 1000f,
        BinaryPrimitives.ReadUInt32LittleEndian(source[4..]) / 100f);

    internal bool TryGet(int owner, uint car, double now, out WheelPoseSample sample)
    {
        sample = default;
        if (!received.TryGetValue(owner,out var row) || row.Car != car || now - row.Sample.ReceivedAt > Expiry) return false;
        sample = row.Sample;
        return true;
    }
}
