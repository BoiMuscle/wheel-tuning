using System;
using System.Collections.Generic;

namespace WheelTuning;

internal static class WireTests
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("Wheel protocol: " + label);
            ++checks;
        }
        var stock = WheelSettings.Default;
        var a = new WheelSettings(1.2f, 1.035f, 1.07f, .123f, 1.8f);
        var b = new WheelSettings(1f, 1.6f, 1.076f, .001f, 1.301f);
        var h = new WheelSettings(1.4f, 1.45f, 1f, .30f, 2f);
        Check(stock == new WheelSettings(1, 1, 1) && stock.Lift == 0 && stock.Track == 1f, "defaults");
        foreach (var tune in new [] { a, b, h, stock, stock with { Track = 1.3f },
            new WheelSettings(1.4f, 1.6f, 1.15f, .3f, 2f), stock with { Lift = .15f } })
            Check(WheelWire.Decode(WheelWire.Pack(tune), out var result) && result == tune, "scale round trip");
        for (int percent = 100; percent <= 200; ++percent)
        {
            var tune = a with { Track = percent / 100f };
            Check(WheelWire.Decode(WheelWire.Pack(tune), out var result) && result == tune, "track range");
        }
        ulong Replace(ulong n, int shift, ulong field) => (n & ~(0xfffUL << shift)) | (field << shift);
        foreach (var (shift, bad) in new [] { (0, 999), (0, 1401), (12, 999), (12, 1601),
            (24, 999), (24, 1151), (36, 301), (48, 999), (48, 2001), (60, 1) })
            Check(!WheelWire.Decode(Replace(WheelWire.Pack(h), shift, (ulong)bad), out _), "invalid field");
        Check(!WheelWire.Decode(0, out _), "missing fields");
        Check(!WheelWire.Decode(ulong.MaxValue, out _), "invalid settings");
        Check(!new WheelSettings(float.NaN, 1, 1).IsValid, "NaN rejected");
        foreach (var invalid in new [] { stock with { Lift = -.0001f }, stock with { Lift = .3001f },
            stock with { Lift = float.PositiveInfinity }, stock with { Lift = float.NaN },
            stock with { Diameter = .9999f }, stock with { Width = .9999f }, stock with { Wheelbase = .9999f },
            stock with { Track = .9999f }, stock with { Track = 2.0001f }, stock with { Track = float.NaN } })
        {
            bool rejected = false;
            try { WheelWire.Pack(invalid); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "invalid input rejected before rounding");
        }

        var seatH = new WheelSeat(8,1,90);
        var seatA = new WheelSeat(5,9,95);
        var seatB = new WheelSeat(3,7,96);
        var vanilla = new WheelSeat(4,6,97);
        var host = new WheelWire(seatH,8,1,123);
        var guest = new WheelWire(seatA,8,1,456);
        var other = new WheelWire(seatB,8,1,789);
        var roster = new List<(WheelSeat Seat, string Value)> { (vanilla, null) };
        string start = host.Publish(h, roster);
        Check(WheelWire.Property == "wheelTuning.v4" && start.StartsWith("H4"), "separate v4 channel");
        string V1(string message) => message[0] + "1" + message[2..^16] + "00000000";
        string V2(string message) => message[0] + "2" + message[2..^16] + "000000000000";
        string BadField(string message, int shift, ulong bad) =>
            message[..^16] + Replace(WheelWire.Pack(h), shift, bad).ToString("X16");
        Check(host.CanApplyLocal && host.PeerCount == 0, "hosting with vanilla peers");
        Check(guest.Subscribe(a, null) == null && !guest.CanApplyLocal, "no offer to unmodded host");
        Check(guest.Subscribe(a, V1(start)) == null && !guest.CanApplyLocal, "no offer to v1 host");
        Check(guest.Subscribe(a, V2(start)) == null && !guest.CanApplyLocal, "no offer to v2 host");
        Check(guest.Subscribe(a, "H2" + start[2..]) == null, "host must speak v4");
        Check(guest.Subscribe(a, "H3" + BadField(start,48,1300)[2..]) == null && !guest.CanApplyLocal,
            "v3 hosts never receive an incompatible offer");
        Check(guest.Subscribe(a, BadField(start,36,301)) == null, "reject host lift of 301 mm");
        Check(guest.Subscribe(a, BadField(start,48,999)) == null, "reject below-stock track");
        Check(guest.Subscribe(a, BadField(start,48,2001)) == null, "reject over-limit track");
        Check(guest.Subscribe(a, start[..^1]) == null, "truncated snapshot");
        Check(guest.Subscribe(a, new string('a', 5000)) == null, "size bound");
        Check(guest.Subscribe(a, start[..^8] + "FFFFFFFF") == null, "malformed scales");
        string offer = guest.Subscribe(a, start);
        Check(offer != null && offer.StartsWith("C4") && !guest.CanApplyLocal && guest.HasHost, "wait for approval");
        foreach (var spoof in new [] {seatB, seatA with { Actor = 7 }, seatA with { Owner = 3 },
            seatA with { Car = 96 }})
        {
            roster.Add((spoof, offer));
            Check(host.Publish(h, roster) == start, "mismatched identity ignored");
            roster.RemoveAt(1);
        }
        foreach (var malformed in new [] { offer[..^1], offer + offer, start, offer[..^8] + "FFFFFFFF",
            "C400000000" + offer[10..], offer[..^8] + "NoNumber", V1(offer), V2(offer), "C2" + offer[2..],
            "C3" + BadField(offer,48,1300)[2..], BadField(offer,36,301), BadField(offer,48,2001),
            BadField(offer,48,999), BadField(offer,0,999),
            offer[..^1] + "\0" })
        {
            roster.Add((seatA, malformed));
            Check(host.Publish(h, roster) == start, "malformed offer ignored");
            roster.RemoveAt(1);
        }
        roster.Add((seatA, offer));
        string ack = host.Publish(h, roster);
        Check(host.TryGet(5,95,out var received) && received == a, "host applies guest values");
        Check(!host.TryGet(4,97,out _) && !host.TryGet(5,97,out _), "stock and wrong car");
        Check(guest.Subscribe(a,ack) == offer && guest.CanApplyLocal, "positive acknowledgement");
        Check(guest.TryGet(8,90,out received) && received == h, "client receives host");
        Check(!guest.TryGet(5,95,out _), "no self overwrite");
        Check(host.Publish(h, roster) == ack, "unchanged payload stable");
        var newCar = new WheelWire(seatA with { Car = 111 }, 8,1,456);
        Check(newCar.Subscribe(a,ack) != null && !newCar.CanApplyLocal, "ack scoped to current network object");
        var newActor = new WheelWire(seatA with { Actor = 11 }, 8,1,456);
        Check(newActor.Subscribe(a,ack) != null && !newActor.CanApplyLocal, "ack scoped to current actor");
        var otherAuthority = new WheelWire(seatA, 8,2,456);
        Check(otherAuthority.Subscribe(a,ack) == null && !otherAuthority.CanApplyLocal, "wrong room master");
        var otherOwner = new WheelWire(seatA, 7,1,456);
        Check(otherOwner.Subscribe(a,ack) == null && !otherOwner.CanApplyLocal, "wrong Fusion host");
        foreach (var invalid in new [] { ack + ack[^48..], "H3" + ack[2..], ack[..^1] + "X" })
        {
            Check(guest.Subscribe(a,invalid) == null && !guest.CanApplyLocal && !guest.HasHost &&
                !guest.TryGet(8,90,out _), "failed validation clears prior server authorization");
            Check(guest.Subscribe(a,ack) == offer && guest.CanApplyLocal, "valid full state restores auth");
        }
        var fresh = new WheelWire(seatA,8,1,111);
        Check(fresh.Subscribe(a,ack) != null && !fresh.CanApplyLocal, "old ack cannot approve new generation");
        roster.Add((seatB, other.Subscribe(b, ack)));
        string both = host.Publish(h, roster);
        guest.Subscribe(a,both);
        other.Subscribe(b,both);
        Check(guest.TryGet(3,96,out received) && received == b, "guest sees late joiner");
        Check(other.TryGet(5,95,out received) && received == a, "late joiner sees guest");
        Check(host.PeerCount == 2 && guest.PeerCount == 2 && other.PeerCount == 2, "mixed lobby count");
        var noHostLift = h with { Lift = 0 };
        string lowered = host.Publish(noHostLift, roster);
        guest.Subscribe(a, lowered);
        Check(guest.TryGet(8,90,out received) && received == noHostLift, "host lift reset keeps scales");
        Check(guest.TryGet(3,96,out received) && received == b, "host reset leaves guest lift unchanged");
        var noGuestLift = a with { Lift = 0 };
        roster[1] = (seatA, guest.Subscribe(noGuestLift,lowered));
        both = host.Publish(h, roster);
        other.Subscribe(b, both);
        Check(host.TryGet(5,95,out received) && received == noGuestLift, "guest resets only lift");
        Check(other.TryGet(5,95,out received) && received == noGuestLift, "guest lift reset relayed");
        Check(other.TryGet(8,90,out received) && received == h, "host lift restored independently");
        var noGuestTrack = a with { Track = 1f };
        roster[1] = (seatA, guest.Subscribe(noGuestTrack,both));
        both = host.Publish(h with { Track = 1.2f }, roster);
        other.Subscribe(b, both);
        Check(host.TryGet(5,95,out received) && received == noGuestTrack, "track reset on guest purchase");
        Check(other.TryGet(5,95,out received) && received == noGuestTrack, "purchase relayed as one snapshot");
        Check(other.TryGet(8,90,out received) && received == (h with { Track = 1.2f }), "independent host track");
        guest.Subscribe(h,both); // this intermediate write is deliberately skipped
        roster[1] = (seatA, guest.Subscribe(stock,both));
        other.Subscribe(b, host.Publish(h, roster));
        Check(other.TryGet(5,95,out received) && received == stock, "latest reset propagated");
        roster.RemoveAt(1);
        string remaining = host.Publish(h, roster);
        other.Subscribe(b, remaining);
        Check(!host.TryGet(5,95,out _) && !other.TryGet(5,95,out _), "departed guest removed");
        guest.Subscribe(stock, remaining);
        Check(!guest.CanApplyLocal, "lost acknowledgement");
        other.Subscribe(b,null);
        Check(!other.CanApplyLocal && other.PeerCount == 0, "lost host");
        var replacement = new WheelWire(seatH,8,1,234);
        replacement.Publish(h, roster);
        Check(replacement.PeerCount == 0, "prior session ignored");
        var migrated = new WheelWire(seatB,5,9,898);
        Check(migrated.Subscribe(b, both) == null, "old host ignored on migration");
        return checks;
    }
}
