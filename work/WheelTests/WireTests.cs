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
        foreach (var (shift, bad) in new [] { (0, 999), (0, 2801), (12, 999), (12, 1601),
            (24, 999), (24, 1726), (36, 301), (48, 999), (48, 2001), (60, 1) })
            Check(!WheelWire.Decode(Replace(WheelWire.Pack(h), shift, (ulong)bad), out _), "invalid field");
        Check(!WheelWire.Decode(0, out _), "missing fields");
        Check(!WheelWire.Decode(ulong.MaxValue, out _), "invalid settings");
        Check(!new WheelSettings(float.NaN, 1, 1).IsValid, "NaN rejected");
        foreach (var invalid in new [] { stock with { Lift = -.0001f }, stock with { Lift = .3001f },
            stock with { Lift = float.PositiveInfinity }, stock with { Lift = float.NaN },
            stock with { Diameter = .9999f }, stock with { Width = .9999f }, stock with { Wheelbase = .9999f },
            stock with { Diameter = 2.8001f }, stock with { Wheelbase = 1.7251f },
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
        Check(guest.Subscribe(a, BadField(start,0,1401)) == null, "oversized diameter cannot enter H4");
        Check(guest.Subscribe(a, BadField(start,24,1151)) == null, "oversized wheelbase cannot enter H4");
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
            BadField(offer,48,999), BadField(offer,0,999), BadField(offer,0,1401), BadField(offer,24,1151),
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

        // Exercise the optional live channel independently of paid geometry.
        // Include 100% on a completely stock car, which is still an opt-in.
        roster.Clear();
        var amounts = new Dictionary<WheelSeat, string>();
        string solo = host.Publish(stock, roster);
        string traction = host.PublishTraction(170, amounts);
        Check(WheelWire.TractionProperty == "wheelTuning.traction.v1" && host.CanAdjustTraction
            && traction.StartsWith("T1") && traction.Length == 44, "traction discovery");
        string left = guest.Subscribe(stock, solo);
        Check(guest.SubscribeTraction(100, null) == null && !guest.CanAdjustTraction, "legacy host");
        string own = guest.SubscribeTraction(100, traction);
        Check(own != null && own.StartsWith("G1") && !guest.CanAdjustTraction
            && !guest.TryGetTraction(8,90,out _), "traction needs acknowledgement");
        roster.Add((seatA, left));
        string approved = host.Publish(stock, roster);
        string legacy = host.PublishTraction(170, amounts);
        Check(host.TryGet(5,95,out received) && received == stock && !host.TryGetTraction(5,95,out _),
            "geometry-only legacy guest not tuned");
        Check(guest.Subscribe(stock, approved) == left && guest.CanApplyLocal
            && guest.SubscribeTraction(150, null) == null && !guest.CanAdjustTraction,
            "approved v4 client with legacy host stays at 100%");
        Check(guest.SubscribeTraction(100, legacy) == own && !guest.CanAdjustTraction,
            "traction offer without matching traction acknowledgement");
        amounts[seatA] = own;
        string signed = host.PublishTraction(170, amounts);
        Check(host.TryGetTraction(5,95,out int amount) && amount == 100
            && !host.TryGetTraction(5,96,out _) && !host.TryGetTraction(8,90,out _),
            "explicit 100% differs from an unauthorized car");
        Check(guest.SubscribeTraction(100, signed) == own && guest.CanAdjustTraction
            && guest.TryGetTraction(8,90,out amount) && amount == 170
            && !guest.TryGetTraction(5,95,out _), "authorized host percentage without self overwrite");
        for (int percent = 100; percent <= 200; ++percent)
        {
            amounts[seatA] = guest.SubscribeTraction(percent, signed);
            Check(host.Publish(stock, roster) == approved && !host.TryGetTraction(5,95,out _),
                "changing grip does not change geometry and requires fresh permission");
            signed = host.PublishTraction(300 - percent, amounts);
            Check(host.TryGetTraction(5,95,out amount) && amount == percent,
                "exact guest traction step " + percent);
            Check(guest.Subscribe(stock, approved) == left && !guest.CanAdjustTraction
                && guest.SubscribeTraction(percent, signed) == amounts[seatA] && guest.CanAdjustTraction
                && guest.TryGetTraction(8,90,out amount) && amount == 300 - percent,
                "independent host traction step " + percent);
        }
        foreach (int bad in new[] { int.MinValue, 99, 201, int.MaxValue })
        {
            bool rejected = false;
            try { host.PublishTraction(bad, amounts); } catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "invalid local host traction");
            rejected = false;
            try { guest.SubscribeTraction(bad, signed); } catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "invalid local guest traction");
        }
        string Alter(string value, int index) => value[..index] + "00000000" + value[(index + 8)..];
        foreach (string bad in new[] { null, own[..^1], own + own, own[..^2] + "63", own[..^2] + "C9",
            own[..^2] + "FF", own[..^2] + "ZZ", own[..^1] + "\0", "G2" + own[2..], traction,
            Alter(own,2), Alter(own,10), Alter(own,18), Alter(own,26), Alter(own,34),
            own[..34] + "0000007B" + own[42..] })
        {
            amounts[seatA] = bad;
            Check(host.PublishTraction(170, amounts) == traction && !host.TryGetTraction(5,95,out _)
                && host.TryGet(5,95,out _), "invalid traction cannot displace valid geometry");
        }
        foreach (string bad in new[] { null, signed + signed[^34..], signed[..^1], signed + "x",
            signed[..^2] + "63", signed[..^2] + "C9", signed[..^1] + "\0", "T2" + signed[2..],
            Alter(signed,2), Alter(signed,10), Alter(signed,18), Alter(signed,26), Alter(signed,34),
            Alter(signed,44), Alter(signed,52), Alter(signed,60), Alter(signed,68), new string('T',5000),
            signed[..10] + signed[44..] + signed[10..44] })
        {
            Check(guest.SubscribeTraction(100,bad) == null && !guest.CanAdjustTraction
                && !guest.TryGetTraction(8,90,out _) && guest.CanApplyLocal, "bad traction acknowledgement revoked");
            Check(guest.SubscribeTraction(100,signed) == own && guest.CanAdjustTraction, "fresh approval restored");
        }
        roster.Add((seatB,other.Subscribe(b,approved)));
        amounts[seatB] = other.SubscribeTraction(150,signed);
        amounts[seatA] = amounts[seatB];
        string two = host.Publish(stock, roster);
        string one = host.PublishTraction(120,amounts);
        Check(!host.TryGetTraction(5,95,out _) && host.TryGetTraction(3,96,out amount) && amount == 150,
            "valid offer copied from another actor cannot set guest traction");
        guest.Subscribe(stock,two);
        amounts[seatA] = guest.SubscribeTraction(190,one);
        string three = host.PublishTraction(120,amounts);
        other.Subscribe(b,two);
        other.SubscribeTraction(150,three);
        Check(other.CanAdjustTraction && other.TryGetTraction(5,95,out amount) && amount == 190
            && other.TryGetTraction(8,90,out amount) && amount == 120, "late join sees independent percentages");
        roster.RemoveAt(0);
        guest.Subscribe(stock,host.Publish(stock,roster));
        guest.SubscribeTraction(190,host.PublishTraction(120,amounts));
        Check(!host.TryGetTraction(5,95,out _) && !guest.CanAdjustTraction
            && host.TryGetTraction(3,96,out amount) && amount == 150, "departure revokes only that guest");
        roster.Add((seatA, fresh.Subscribe(stock,two)));
        Check(fresh.SubscribeTraction(160,three) == null && !fresh.CanAdjustTraction,
            "new nonce rejects cached traction acknowledgement");
        string returned = host.Publish(stock,roster);
        string awaiting = host.PublishTraction(120,amounts);
        Check(!host.TryGetTraction(5,95,out _), "stale nonce cannot tune returned player");
        fresh.Subscribe(stock,returned);
        amounts[seatA] = fresh.SubscribeTraction(160,awaiting);
        fresh.SubscribeTraction(160,host.PublishTraction(120,amounts));
        Check(fresh.CanAdjustTraction && host.TryGetTraction(5,95,out amount) && amount == 160,
            "new nonce after rejoin");
        string renewed = replacement.Publish(stock,roster);
        fresh.Subscribe(stock,renewed);
        Check(replacement.PublishTraction(100,amounts).Length == 44 && !replacement.TryGetTraction(5,95,out _)
            && fresh.SubscribeTraction(160,three) == null && !fresh.CanAdjustTraction,
            "new host session rejects prior offers and acknowledgements");
        Check(migrated.SubscribeTraction(100,three) == null && !migrated.CanAdjustTraction,
            "old host cannot authorize traction after migration");
        ExtendedFitment(Check);
        SuspensionTravel(Check);
        EnginePower(Check);
        RockLights(Check);
        return checks;
    }

    private static void RockLights(Action<bool, string> check)
    {
        var h = new WheelSeat(8, 1, 90);
        var a = new WheelSeat(5, 9, 95);
        var b = new WheelSeat(3, 7, 96);
        var host = new WheelWire(h, h.Owner, h.Actor, 123);
        var guest = new WheelWire(a, h.Owner, h.Actor, 456);
        var older = new WheelWire(b, h.Owner, h.Actor, 789);
        var roster = new List<(WheelSeat Seat, string Value)>();
        var toggles = new Dictionary<WheelSeat, string>();
        var stock = WheelSettings.Default;
        string first = host.Publish(stock, roster);
        string lights = host.PublishRockLights(true, toggles);
        check(lights == "L10000007B00000008000000010000005A0000007B01", "on fits in one byte with seat and session");
        roster.Add((a, guest.Subscribe(stock, first)));
        roster.Add((b, older.Subscribe(stock, first)));
        check(guest.SubscribeRockLights(true, null) == null, "an old host needs no light offer");
        string on = guest.SubscribeRockLights(true, lights);
        check(on == "R10000007B00000005000000090000005F000001C801" && !guest.TryGetRockLights(h.Owner, h.Car),
            "guest waits for owner and light acknowledgement");
        toggles[a] = on;
        string geometry = host.Publish(stock, roster);
        string ack = host.PublishRockLights(true, toggles);
        check(ack == lights + on[10..] && host.TryGetRockLights(a.Owner, a.Car) &&
            !host.TryGetRockLights(a.Owner, b.Car) && !host.TryGetRockLights(b.Owner, b.Car), "per-seat visibility");
        guest.Subscribe(stock, geometry);
        check(guest.SubscribeRockLights(true, ack) == on && guest.TryGetRockLights(h.Owner, h.Car) &&
            !guest.TryGetRockLights(a.Owner, a.Car) && !guest.TryGetRockLights(b.Owner, b.Car), "mixed-version roster");
        check(ReferenceEquals(ack, host.PublishRockLights(true, toggles)), "idle lights reuse last snapshot");

        string offOffer = guest.SubscribeRockLights(false, ack);
        toggles[a] = offOffer;
        string dark = host.PublishRockLights(false, toggles);
        guest.SubscribeRockLights(false, dark);
        check(!guest.TryGetRockLights(h.Owner, h.Car) && !host.TryGetRockLights(a.Owner, a.Car) &&
            host.Publish(stock, roster) == geometry, "off is explicit without any change in fitment");

        foreach (var bad in new[] { null, on[..^1], on + on[10..], "E1" + on[2..], on[..^2] + "02",
            on[..^2] + "64", on[..^2] + "FF", on[..^2] + "ZZ", on[..^1] + "\0",
            on[..2] + "00000009" + on[10..], on[..34] + "00000099" + on[42..] })
        {
            toggles[a] = bad;
            check(host.PublishRockLights(true, toggles) == lights && !host.TryGetRockLights(a.Owner, a.Car) &&
                host.TryGet(a.Owner, a.Car, out _), "unsupported or invalid light offer falls back to off");
        }
        toggles.Remove(a);
        toggles[b] = on;
        check(host.PublishRockLights(true, toggles) == lights, "a light offer cannot switch on someone else's wheels");
        foreach (var bad in new[] { null, ack[..^1], ack + ack[44..], ack[..^2] + "02", "P1" + ack[2..],
            ack[..10] + ack[44..] + ack[10..44], ack[..34] + "00000000" + ack[42..] })
        {
            check(guest.SubscribeRockLights(true, bad) == null && !guest.TryGetRockLights(h.Owner, h.Car) &&
                guest.TryGet(h.Owner, h.Car, out _), "invalid lights cannot revoke wheel geometry");
            check(guest.SubscribeRockLights(true, ack) == on && guest.TryGetRockLights(h.Owner, h.Car),
                "valid light snapshot restores visibility");
        }
        foreach (var seat in new[] { a, a with { Car = 250 }, a with { Actor = 11 } })
        {
            var renewed = new WheelWire(seat, h.Owner, h.Actor, 999);
            roster[0] = (seat, renewed.Subscribe(stock, geometry));
            check(renewed.SubscribeRockLights(true, ack) == null && !renewed.TryGetRockLights(h.Owner, h.Car),
                "rejoined guest cannot reuse the old acknowledgement");
            string newRoster = host.Publish(stock, roster);
            toggles[seat] = on;
            check(host.PublishRockLights(true, toggles) == lights && !host.TryGetRockLights(seat.Owner, seat.Car),
                "rejoined driver requires a new light state");
            renewed.Subscribe(stock, newRoster);
            toggles[seat] = renewed.SubscribeRockLights(true, lights);
            renewed.SubscribeRockLights(true, host.PublishRockLights(true, toggles));
            check(host.TryGetRockLights(seat.Owner, seat.Car) && renewed.TryGetRockLights(h.Owner, h.Car),
                "new driver's light state is acknowledged");
            toggles.Remove(seat);
        }
        roster.RemoveAt(0);
        host.Publish(stock, roster);
        check(host.PublishRockLights(false, toggles).Length == 44 && !host.TryGetRockLights(a.Owner, a.Car),
            "departed vehicle's lights removed from the room");
    }

    private static void EnginePower(Action<bool, string> check)
    {
        var h = new WheelSeat(8,1,90);
        var a = new WheelSeat(5,9,95);
        var b = new WheelSeat(3,7,96);
        var host = new WheelWire(h,8,1,123);
        var guest = new WheelWire(a,8,1,456);
        var old = new WheelWire(b,8,1,789); // deliberately speaks only 1.7 channels
        var baseHost = new WheelSettings(2.8f,1.6f,1.725f,.3f,2f,1.44f);
        var baseGuest = new WheelSettings(2.11f,1.2f,1.36f,.06f,1.24f,1.79f);
        var leader = baseHost with { Power = 1.75f };
        var driver = baseGuest with { Power = 2f };
        var stock = WheelSettings.Default;
        var roster = new List<(WheelSeat Seat, string Value)>();
        var exact = new Dictionary<WheelSeat,string>();
        var grip = new Dictionary<WheelSeat,string>();
        var travel = new Dictionary<WheelSeat,string>();
        var engine = new Dictionary<WheelSeat,string>();
        string h4 = host.Publish(leader,roster);
        string h5 = host.PublishFitment(leader,exact);
        string t1 = host.PublishTraction(116,grip);
        string s1 = host.PublishTravel(leader,travel);
        string p1 = host.PublishPower(leader,engine);
        check(WheelWire.PowerProperty == "wheelTuning.power.v1" && p1.StartsWith("P1") && p1.Length == 44
            && host.CanAdjustPower && WheelWire.Pack(leader) == WheelWire.Pack(baseHost), "separate power channel");
        string c4 = guest.Subscribe(driver,h4);
        roster.Add((a,c4));
        exact[a] = guest.SubscribeFitment(driver,h5);
        grip[a] = guest.SubscribeTraction(188,t1);
        travel[a] = guest.SubscribeTravel(driver,s1);
        string e1 = guest.SubscribePower(driver,p1);
        check(e1.StartsWith("E1") && e1.Length == 44 && !guest.CanAdjustPower
            && !guest.TryGet(8,90,out _), "power waits for approval");
        roster.Add((b,old.Subscribe(baseHost,h4)));
        exact[b] = old.SubscribeFitment(baseHost,h5);
        grip[b] = old.SubscribeTraction(107,t1);
        travel[b] = old.SubscribeTravel(baseHost,s1);
        h4 = host.Publish(leader,roster);
        h5 = host.PublishFitment(leader,exact);
        t1 = host.PublishTraction(116,grip);
        s1 = host.PublishTravel(leader,travel);
        void Receive(WheelWire client, WheelSettings local)
        {
            client.Subscribe(local,h4);
            client.SubscribeFitment(local,h5);
            client.SubscribeTraction(188,t1);
            client.SubscribeTravel(local,s1);
        }
        Receive(guest,driver);
        Receive(old,baseHost);
        check(guest.SubscribePower(driver,null) == null && !guest.CanAdjustPower
            && guest.TryGet(8,90,out var seen) && seen == baseHost && guest.CanAdjustTraction
            && guest.CanAdjustTravel && guest.CanExtendFitment, "1.7 host keeps stock power, full travel and grip");
        check(guest.SubscribePower(driver,p1) == e1 && !guest.CanAdjustPower,
            "privileges do not cross channels");
        engine[a] = e1;
        string ack = host.PublishPower(leader,engine);
        check(ack == p1 + e1[10..] && guest.SubscribePower(driver,ack) == e1 && guest.CanAdjustPower
            && guest.TryGet(8,90,out seen) && seen == leader && host.TryGet(5,95,out seen) && seen == driver
            && guest.TryGet(3,96,out seen) && seen == baseHost, "mixed room keeps independent applied settings");
        check(!old.CanAdjustPower && old.TryGet(5,95,out seen) && seen == baseGuest && old.CanAdjustTravel
            && old.TryGetTraction(5,95,out var amount) && amount == 188, "old guest only sees supported values");
        foreach (float bad in new[] { .999f, 2.001f, float.NaN, float.PositiveInfinity })
        {
            bool rejected = false;
            try { guest.SubscribePower(driver with { Power = bad },ack); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            check(rejected, "invalid local power rejected before rounding");
        }
        for (int i = 100; i <= 200; ++i)
        {
            var left = baseHost with { Power = (300 - i) / 100f };
            var right = baseGuest with { Power = i / 100f };
            engine[a] = guest.SubscribePower(right,ack);
            check(host.Publish(left,roster) == h4 && host.PublishFitment(left,exact) == h5
                && host.PublishTraction(116,grip) == t1 && host.PublishTravel(left,travel) == s1,
                "changing power alone keeps all legacy bytes");
            ack = host.PublishPower(left,engine);
            check(host.TryGet(5,95,out seen) && seen == right && host.TryGetTraction(5,95,out int pct)
                && pct == 188 && host.TryGet(3,96,out seen) && seen == baseHost, "driver power " + i);
            Receive(guest,right);
            check(!guest.CanAdjustPower && guest.SubscribePower(right,ack) == engine[a] && guest.CanAdjustPower
                && guest.TryGet(8,90,out seen) && seen == left, "host power " + (300 - i));
        }

        // Malformed properties must not invalidate other negotiated channels.
        string Change(string s, int pos) => s[..pos] + "00000007" + s[(pos + 8)..];
        foreach (var bad in new[] { null, grip[a], travel[a], e1[..^1], e1 + e1, e1[..^1] + "\0",
            e1[..^2] + "63", e1[..^2] + "C9", e1[..^2] + "ZZ", Change(e1,2), Change(e1,10),
            Change(e1,18), Change(e1,26), Change(e1,34), new string('x',5000) })
        {
            engine[a] = bad;
            check(host.PublishPower(leader,engine) == p1 && host.TryGet(5,95,out seen) && seen == baseGuest
                && host.TryGetTraction(5,95,out int pct) && pct == 188, "invalid power offer ignored");
        }
        engine.Remove(a);
        engine[b] = e1;
        check(host.PublishPower(leader,engine) == p1, "offer cannot set a different car's power");
        engine[a] = e1;
        ack = host.PublishPower(leader,engine);
        foreach (var bad in new[] { null, t1, s1, ack[..^1], ack + ack[^34..], ack[..^1] + "\0",
            ack[..^2] + "63", ack[..^2] + "C9", Change(ack,2), Change(ack,10), Change(ack,18),
            Change(ack,26), Change(ack,34), Change(ack,44), Change(ack,52), Change(ack,60), Change(ack,68),
            ack[..10] + ack[44..] + ack[10..44], new string('0',5000) })
        {
            check(guest.SubscribePower(driver,bad) == null && !guest.CanAdjustPower && guest.CanAdjustTravel
                && guest.TryGet(8,90,out seen) && seen == baseHost && guest.CanAdjustTraction
                && guest.PeerCount == 2, "bad power snapshot leaves 1.7 features active");
            check(guest.SubscribePower(driver,ack) == e1 && guest.CanAdjustPower, "fresh power ack restored");
        }
        foreach (var replacement in new[] { a, a with { Car = 1234 }, a with { Actor = 16 } })
        {
            var next = new WheelWire(replacement,8,1,replacement == a ? 457u : 456u);
            roster[0] = (replacement,next.Subscribe(stock,h4));
            check(next.SubscribePower(stock,ack) == null && !next.CanAdjustPower, "old power ack on replacement");
            string renewed = host.Publish(leader,roster);
            engine.Clear();
            engine[replacement] = e1;
            check(host.PublishPower(leader,engine) == p1 && host.TryGet(a.Owner,replacement.Car,out seen)
                && seen == stock, "replacement cannot inherit power offer");
            next.Subscribe(stock,renewed);
            engine[replacement] = next.SubscribePower(stock,p1);
            next.SubscribePower(stock,host.PublishPower(leader,engine));
            check(next.CanAdjustPower && host.TryGet(a.Owner,replacement.Car,out seen) && seen.Power == 1f,
                "stock engine gets fresh acknowledgement");
        }
        roster.RemoveAt(0);
        guest.Subscribe(stock,host.Publish(stock,roster));
        guest.SubscribePower(stock,host.PublishPower(stock,engine));
        check(!guest.CanAdjustPower && !host.TryGet(5,95,out _), "departed engine seat removed");
    }

    private static void SuspensionTravel(Action<bool, string> check)
    {
        var h = new WheelSeat(8,1,90);
        var a = new WheelSeat(5,9,95);
        var b = new WheelSeat(3,7,96);
        var host = new WheelWire(h,8,1,123);
        var guest = new WheelWire(a,8,1,456);
        var legacy = new WheelWire(b,8,1,789); // v4 + v5 + traction, no travel
        var stock = WheelSettings.Default;
        var max = new WheelSettings(2.8f,1.6f,1.725f,.3f,2f,2f);
        var oldMax = max with { Travel = 1f };
        var tall = new WheelSettings(2.21f,1.3f,1.2f,.14f,1.25f,1.55f);
        var oldTall = tall with { Travel = 1f };
        check(WheelWire.Pack(max) == WheelWire.Pack(oldMax)
            && WheelWire.Decode(WheelWire.Pack(max),out var seen) && seen == oldMax,
            "v4/v5 remain five dimensions with neutral travel");
        var roster = new List<(WheelSeat Seat, string Value)>();
        var full = new Dictionary<WheelSeat,string>();
        var grip = new Dictionary<WheelSeat,string>();
        var travel = new Dictionary<WheelSeat,string>();
        string h4 = host.Publish(max,roster);
        string h5 = host.PublishFitment(max,full);
        string t1 = host.PublishTraction(153,grip);
        string s1 = host.PublishTravel(max,travel);
        check(host.CanAdjustTravel && WheelWire.TravelProperty == "wheelTuning.travel.v1"
            && s1.Length == 44 && s1.StartsWith("S1"), "independent travel property");
        string c4 = guest.Subscribe(tall,h4);
        full[a] = guest.SubscribeFitment(tall,h5);
        grip[a] = guest.SubscribeTraction(184,t1);
        string w1 = guest.SubscribeTravel(tall,s1);
        check(w1.Length == 44 && w1.StartsWith("W1") && !guest.CanAdjustTravel
            && !guest.TryGet(8,90,out _), "travel offer needs host approval");
        roster.Add((a,c4));
        roster.Add((b,legacy.Subscribe(oldMax,h4)));
        full[b] = legacy.SubscribeFitment(oldMax,h5);
        grip[b] = legacy.SubscribeTraction(114,t1);
        h4 = host.Publish(max,roster);
        h5 = host.PublishFitment(max,full);
        t1 = host.PublishTraction(153,grip);
        guest.Subscribe(tall,h4);
        guest.SubscribeFitment(tall,h5);
        guest.SubscribeTraction(184,t1);
        check(guest.SubscribeTravel(tall,null) == null && !guest.CanAdjustTravel && guest.CanExtendFitment
            && guest.CanAdjustTraction && guest.TryGet(8,90,out seen) && seen == oldMax
            && host.TryGet(5,95,out seen) && seen == oldTall, "old host keeps all previous features");
        check(guest.SubscribeTravel(tall,s1) == w1 && !guest.CanAdjustTravel,
            "geometry acknowledgement alone cannot approve travel");
        legacy.Subscribe(oldMax,h4);
        legacy.SubscribeFitment(oldMax,h5);
        legacy.SubscribeTraction(114,t1);
        travel[a] = w1;
        string ack = host.PublishTravel(max,travel);
        check(ack == s1 + w1[10..] && guest.SubscribeTravel(tall,ack) == w1
            && guest.CanAdjustTravel && guest.TryGet(8,90,out seen) && seen == max
            && host.TryGet(5,95,out seen) && seen == tall && guest.TryGet(3,96,out seen) && seen == oldMax,
            "mixed lobby isolates per-car travel");
        check(legacy.TryGet(8,90,out seen) && seen == oldMax && legacy.TryGet(5,95,out seen)
            && seen == oldTall && legacy.CanAdjustTraction && !legacy.CanAdjustTravel,
            "older guest still receives v5 and traction");

        // A parked observer may read the same Photon properties for many
        // physics frames. A light toggle or a delayed echo must never revert
        // an already acknowledged wheel setup in that interval.
        var lights = new Dictionary<WheelSeat, string>();
        for (int poll = 0; poll < 24; ++poll)
        {
            string geometry = host.Publish(max, roster);
            string traction = host.PublishTraction(153, grip);
            string fitment = host.PublishFitment(max, full);
            string suspension = host.PublishTravel(max, travel);
            string illumination = host.PublishRockLights(poll % 2 == 0, lights);
            check(geometry == h4 && fitment == h5 && suspension == ack,
                "parked wheels produce stable host snapshot");
            check(guest.Subscribe(tall, geometry) == c4 && guest.SubscribeTraction(184,traction) == grip[a]
                && guest.SubscribeFitment(tall, fitment) == full[a]
                && guest.SubscribeTravel(tall, suspension) == w1, "parked driver repeats the same offers");
            string request = guest.SubscribeRockLights(poll % 3 == 0, illumination);
            if (poll % 4 == 0) lights[a] = request; // Hold the previous light offer between deliveries.
            check(guest.CanApplyLocal && guest.CanExtendFitment && guest.CanAdjustTravel &&
                guest.TryGet(h.Owner,h.Car,out seen) && seen == max &&
                guest.TryGet(b.Owner,b.Car,out seen) && seen == oldMax &&
                host.TryGet(a.Owner,a.Car,out seen) && seen == tall,
                "duplicate polls and independent light updates preserve fitted heights");
        }
        foreach (float invalid in new[] { .99f, 2.01f, float.NaN, float.PositiveInfinity })
        {
            bool rejected = false;
            try { host.PublishTravel(max with { Travel = invalid },travel); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            check(rejected, "invalid local travel rejected");
        }
        for (int p = 100; p <= 200; p++)
        {
            var drive = tall with { Travel = p / 100f };
            var lead = max with { Travel = (300 - p) / 100f };
            travel[a] = guest.SubscribeTravel(drive,ack);
            check(host.Publish(lead,roster) == h4 && host.PublishFitment(lead,full) == h5
                && host.PublishTraction(153,grip) == t1, "travel cannot change v4/v5 or grip");
            ack = host.PublishTravel(lead,travel);
            check(host.TryGet(5,95,out seen) && seen == drive && host.TryGetTraction(5,95,out var pct)
                && pct == 184 && host.TryGet(3,96,out seen) && seen == oldMax, "guest travel step " + p);
            check(guest.Subscribe(drive,h4) == c4 && !guest.CanAdjustTravel
                && guest.SubscribeFitment(drive,h5) == full[a] && guest.SubscribeTraction(184,t1) == grip[a]
                && guest.SubscribeTravel(drive,ack) == travel[a] && guest.CanAdjustTravel
                && guest.TryGet(8,90,out seen) && seen == lead, "host travel step " + (300 - p));
        }

        // Corrupting or dropping the travel property must leave H4, H5 and T1 usable.
        string Change(string s, int pos) => s[..pos] + "00000007" + s[(pos + 8)..];
        foreach (var bad in new[] { null, grip[a], w1[..^1], w1 + w1, w1[..^1] + "\0", w1[..^2] + "63",
            w1[..^2] + "C9", w1[..^2] + "ZZ", Change(w1,2), Change(w1,10), Change(w1,18), Change(w1,26),
            Change(w1,34), new string('x',5000) })
        {
            travel[a] = bad;
            check(host.PublishTravel(max,travel) == s1 && host.TryGet(5,95,out seen) && seen == oldTall
                && host.TryGetTraction(5,95,out int pct) && pct == 184, "bad travel offer ignored");
        }
        travel.Remove(a);
        travel[b] = w1;
        check(host.PublishTravel(max,travel) == s1, "valid travel copied to wrong actor rejected");
        travel[a] = w1;
        ack = host.PublishTravel(max,travel);
        foreach (var bad in new[] { null, t1, ack[..^1], ack + ack[^34..], ack[..^1] + "\0", ack[..^2] + "63",
            ack[..^2] + "C9", Change(ack,2), Change(ack,10), Change(ack,18), Change(ack,26),
            Change(ack,34), Change(ack,44), Change(ack,52), Change(ack,60), Change(ack,68),
            ack[..10] + ack[44..] + ack[10..44], new string('0',5000) })
        {
            check(guest.SubscribeTravel(tall,bad) == null && !guest.CanAdjustTravel
                && guest.TryGet(8,90,out seen) && seen == oldMax && guest.CanAdjustTraction
                && guest.PeerCount == 2, "invalid travel snapshot revoked independently");
            check(guest.SubscribeTravel(tall,ack) == w1 && guest.CanAdjustTravel,
                "travel restores after valid snapshot");
        }
        var fresh = new WheelWire(a,8,1,457);
        roster[0] = (a,fresh.Subscribe(tall,h4));
        check(fresh.SubscribeTravel(tall,ack) == null && !fresh.CanAdjustTravel,
            "replaced seat cannot reuse previous travel acknowledgement");
        string renewed = host.Publish(max,roster);
        check(host.PublishTravel(max,travel) == s1 && !host.TryGet(5,96,out _),
            "replaced seat cannot reuse old travel offer");
        fresh.Subscribe(tall,renewed);
        travel[a] = fresh.SubscribeTravel(tall,s1);
        fresh.SubscribeTravel(tall,host.PublishTravel(max,travel));
        check(fresh.CanAdjustTravel && !fresh.CanAdjustTraction && !fresh.CanExtendFitment
            && fresh.TryGet(8,90,out seen) && seen == WheelWire.LegacyFitment(max),
            "travel can negotiate independently of v5 and grip");
        roster.RemoveAt(0);
        fresh.Subscribe(stock,host.Publish(stock,roster));
        fresh.SubscribeTravel(stock,host.PublishTravel(stock,travel));
        check(!fresh.CanAdjustTravel && !host.TryGet(5,95,out _), "departed travel removed");
    }

    private static void ExtendedFitment(Action<bool, string> check)
    {
        var h = new WheelSeat(8,1,90);
        var a = new WheelSeat(5,9,95);
        var b = new WheelSeat(3,7,96);
        var host = new WheelWire(h,8,1,123);
        var guest = new WheelWire(a,8,1,456);
        var old = new WheelWire(b,8,1,789); // deliberately limited to v4 + grip
        var stock = WheelSettings.Default;
        var max = new WheelSettings(2.8f, 1.6f, 1.725f, .3f, 2f);
        var capped = max with { Diameter = 1.4f, Wheelbase = 1.15f };
        var tall = new WheelSettings(2.15f, 1.25f, 1.47f, .13f, 1.4f);
        var shortView = tall with { Diameter = 1.4f, Wheelbase = 1.15f };
        var oldTune = new WheelSettings(1.35f, 1.2f, 1.10f);
        foreach (var value in new[] { max, stock with { Diameter = 1.401f },
            stock with { Wheelbase = 1.151f }, max with { Wheelbase = 1.724f, Diameter = 2.799f } })
            check(WheelWire.Decode(WheelWire.Pack(value), out var actual) && actual == value,
                "extended settings round trip in thousandths");
        check(WheelWire.LegacyFitment(max) == capped && WheelWire.LegacyFitment(oldTune) == oldTune,
            "only oversized dimensions projected");

        var roster = new List<(WheelSeat Seat, string Value)>();
        var full = new Dictionary<WheelSeat,string>();
        var grip = new Dictionary<WheelSeat,string>();
        string baseHost = host.Publish(max,roster);
        string exactHost = host.PublishFitment(max,full);
        string gripHost = host.PublishTraction(154,grip);
        check(WheelWire.FitmentProperty == "wheelTuning.v5" && exactHost.StartsWith("H5")
            && exactHost.Length == 58 && host.CanExtendFitment && baseHost.EndsWith(WheelWire.Pack(capped).ToString("X16")),
            "host announces exact fitment without an oversized H4");
        string c4 = guest.Subscribe(tall,baseHost);
        check(guest.SubscribeFitment(tall,null) == null && !guest.CanExtendFitment
            && c4.EndsWith(WheelWire.Pack(shortView).ToString("X16")), "legacy host receives safe guest setup");
        string c5 = guest.SubscribeFitment(tall,exactHost);
        check(c5.StartsWith("C5") && c5.Length == 58 && !guest.CanExtendFitment, "wait for exact approval");
        grip[a] = guest.SubscribeTraction(142,gripHost);
        roster.Add((a,c4));
        roster.Add((b,old.Subscribe(oldTune,baseHost)));
        grip[b] = old.SubscribeTraction(170,gripHost);

        string mixed = host.Publish(max,roster);
        string mixedGrip = host.PublishTraction(154,grip);
        check(host.TryGet(a.Owner,a.Car,out var seen) && seen == shortView, "old host applies legacy guest limits");
        guest.Subscribe(tall,mixed);
        guest.SubscribeTraction(142,mixedGrip);
        check(guest.SubscribeFitment(tall,null) == null && guest.CanApplyLocal && guest.CanAdjustTraction
            && !guest.CanExtendFitment && guest.TryGet(h.Owner,h.Car,out seen) && seen == capped,
            "old host keeps legacy geometry and traction");
        old.Subscribe(oldTune,mixed);
        old.SubscribeTraction(170,mixedGrip);
        check(old.CanApplyLocal && old.CanAdjustTraction && !old.CanExtendFitment
            && old.TryGet(h.Owner,h.Car,out seen) && seen == capped
            && old.TryGet(a.Owner,a.Car,out seen) && seen == shortView
            && old.TryGetTraction(a.Owner,a.Car,out int percent) && percent == 142,
            "v4 guest retains the entire mixed roster and grip");

        full[a] = c5;
        string mixedFull = host.PublishFitment(max,full);
        check(mixedFull == exactHost + c5[10..] && host.TryGet(a.Owner,a.Car,out seen) && seen == tall
            && host.TryGet(b.Owner,b.Car,out seen) && seen == oldTune, "host uses exact and legacy in one roster");
        check(guest.SubscribeFitment(tall,mixedFull) == c5 && guest.CanExtendFitment
            && guest.TryGet(h.Owner,h.Car,out seen) && seen == max
            && guest.TryGet(b.Owner,b.Car,out seen) && seen == oldTune
            && guest.TryGetTraction(b.Owner,b.Car,out percent) && percent == 170,
            "new guest receives full host and legacy guest independently");
        string Modify(string packet, int offset, string value) =>
            packet[..offset] + value + packet[(offset + value.Length)..];
        foreach (string invalid in new[] { null, c5[..^1], c5 + c5, "C4" + c5[2..], c5[..^1] + "\0",
            Modify(c5,2,"0000007C"), Modify(c5,10,"00000003"), Modify(c5,18,"00000001"),
            Modify(c5,26,"00000060"), Modify(c5,34,"000000AA"),
            Modify(c5,42,WheelWire.Pack(tall with { Width = 1.4f }).ToString("X16")),
            Modify(c5,42,WheelWire.Pack(tall with { Diameter = 1.39f }).ToString("X16")),
            Modify(c5,55,"AF1"), Modify(c5,49,"6BE"), Modify(c5,42,"F") })
        {
            full[a] = invalid;
            check(host.PublishFitment(max,full) == exactHost
                && host.TryGet(a.Owner,a.Car,out seen) && seen == shortView
                && host.TryGetTraction(a.Owner,a.Car,out percent) && percent == 142,
                "invalid companion cannot alter the authorized v4 seat or grip");
        }
        foreach (string invalid in new[] { null, mixedFull[..^1], mixedFull + mixedFull[^48..],
            Modify(mixedFull,2,"0000007C"), Modify(mixedFull,18,"00000003"),
            Modify(mixedFull,82,"00000005"), Modify(mixedFull,55,"AF1"), Modify(mixedFull,49,"6BE"),
            mixedFull[..10] + mixedFull[58..] + mixedFull[10..58], mixedFull[..^1] + "\0", new string('9',5000) })
        {
            check(guest.SubscribeFitment(tall,invalid) == null && !guest.CanExtendFitment
                && guest.TryGet(h.Owner,h.Car,out seen) && seen == capped
                && guest.CanAdjustTraction && guest.PeerCount == 2, "bad H5 leaves H4 and T1 intact");
            check(guest.SubscribeFitment(tall,mixedFull) == c5 && guest.CanExtendFitment, "corrected H5 restores exact");
        }

        // Replacing only values above both caps leaves every v4 byte stable.
        roster[0] = (a,guest.Subscribe(max with { Width = tall.Width, Lift = tall.Lift, Track = tall.Track },mixed));
        var changed = tall with { Diameter = 2.8f, Wheelbase = 1.725f };
        full[a] = guest.SubscribeFitment(changed,mixedFull);
        check(host.Publish(max,roster) == mixed && host.PublishFitment(max,full) != mixedFull
            && host.TryGet(a.Owner,a.Car,out seen) && seen == changed,
            "extended-only changes propagate with unchanged C4 and H4");
        roster[0] = (a,guest.Subscribe(stock,mixed));
        string reset = host.Publish(stock,roster);
        string resetFull = host.PublishFitment(stock,full);
        check(host.TryGet(a.Owner,a.Car,out seen) && seen == stock && resetFull.Length == 58,
            "stale companion cannot override stock reset");
        guest.Subscribe(stock,reset);
        full[a] = guest.SubscribeFitment(stock,resetFull);
        guest.SubscribeFitment(stock,host.PublishFitment(stock,full));
        check(guest.CanExtendFitment && guest.TryGet(h.Owner,h.Car,out seen) && seen == stock,
            "stock reset still acknowledges v5");
        roster.RemoveAt(0);
        guest.Subscribe(stock,host.Publish(stock,roster));
        guest.SubscribeFitment(stock,host.PublishFitment(stock,full));
        check(!guest.CanExtendFitment && !host.TryGet(a.Owner,a.Car,out _), "departed seat revoked");
        var fresh = new WheelWire(a,8,1,457);
        fresh.Subscribe(tall,mixed);
        check(fresh.SubscribeFitment(tall,mixedFull) == null && !fresh.CanExtendFitment,
            "new session rejects previous fitment approval");
    }
}
