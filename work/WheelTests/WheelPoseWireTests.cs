using System;
using System.Buffers.Binary;
using System.Linq;
using WheelTuning;

internal static class WheelPoseWireTests
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition,string name) { checks++; if (!condition) throw new Exception("Wheel pose: " + name); }
        static WheelPoseCar Car(int owner, int wheels = 4) => new(owner,(uint)(owner + 100),
            Enumerable.Range(0,wheels).Select(i => new WheelPoseCorner(-.1677f + i * .087f, .63112f, 5.555f)).ToArray());
        var send = new WheelPoseWire();
        var read = new WheelPoseWire();
        send.Reset(25); read.Reset(25);
        var group = new[]{Car(2), Car(3,6), Car(4,8), Car(5)};
        var first=send.Publish(group,101,1);
        Check(first != null && first.Length <= WheelPoseWire.MaxText && read.Receive(first,2), "first complete update");
        foreach (var c in group)
        {
            Check(read.TryGet(c.Owner,c.Car,2,out var v) && v.HostTick == 101 && v.ReceivedAt == 2 &&
                v.Corners.Length == c.Corners.Length && v.Sequence == 1, "seat and metadata roundtrip");
            for (int i=0;i<c.Corners.Length;i++)
                Check(Math.Abs(v.Corners[i].Height-c.Corners[i].Height) <= .00051 &&
                    Math.Abs(v.Corners[i].Radius-.63112f) <= .00051 && Math.Abs(v.Corners[i].Inertia-5.555f) <= .0051,
                    "per-corner height, radius and inertia quantization");
        }
        var reordered=group.Reverse().ToArray();
        Check(send.Publish(reordered,104,1.11)==null,"reordering seats alone does not transmit");
        Check(!read.Receive(first,2.5),"polling a cached property does not refresh sample age");
        Check(!read.TryGet(2,102,3.5,out _) && !read.TryGet(2,106,2,out _),"expired and mismatched car");
        var heartbeat=send.Publish(reordered,120,1.61);
        Check(heartbeat != null && read.Receive(heartbeat,3.6) && read.TryGet(2,102,3.6,out _),"parked heartbeat");
        Check(!read.Receive(first,3.7),"reordered older sequence rejected");
        var delayed = new WheelPoseWire(); delayed.Reset(25);
        Check(!delayed.Receive(first,2,220,.02f),"old retained room property is stale even on first local read");
        delayed.Reset(25);
        Check(!delayed.Receive(first,2,60,.02f),"invalid future timestamp rejected");
        delayed.Reset(25);
        Check(delayed.Receive(first,2,109,.02f),"latency and prediction lead within shared tick window");
        var frame=Car(2);
        frame.Corners[0]=new WheelPoseCorner(.222f,1.262f,9.4f);
        Check(send.Publish(new[]{frame},121,1.62)==null,"12 Hz emission limit");
        var changed=send.Publish(new[]{frame},132,1.73);
        Check(read.Receive(changed,4) && !read.TryGet(3,103,4,out _) &&
            read.TryGet(2,102,4,out var current) && current.Corners[0]==frame.Corners[0],"changed fit and departed peer");
        Check(!read.Receive(new string('x',WheelPoseWire.MaxText+1),4) && !read.Receive("%%",4),"bad encoded properties");

        string Bad(Action<byte[]> edit)
        {
            var b = Convert.FromBase64String(first);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(6),99);
            edit(b);
            return Convert.ToBase64String(b);
        }
        foreach (var bad in new[]{Bad(b=>b[0]++),Bad(b=>b[1]=15),Bad(b=>b[2]++),Bad(b=>b[22]=2),
            Bad(b=>b[22]=9),Bad(b=>b[14]=0),Bad(b=>b[18]=0),Bad(b=>Array.Clear(b,25,2)),
            Bad(b=>Array.Fill(b,(byte)255,27,4)),Bad(b=>Array.Copy(b,14,b,55,4)),Bad(b=>Array.Copy(b,18,b,59,4)),
            Convert.ToBase64String(Convert.FromBase64String(first)[..20])})
            Check(!read.Receive(bad,4.1) && read.TryGet(2,102,4.1,out var accepted) && accepted.Sequence==3,
                "invalid update leaves the last good pose intact");
        read.Select(26);
        Check(!read.TryGet(2,102,4.2,out _) && !read.Receive(changed,4.2),"new host epoch discards prior snapshot");
        send.Select(26);
        var maximum=Enumerable.Range(1,4).Select(i=>Car(i,8)).ToArray();
        string full=send.Publish(maximum,170,5);
        Check(full.Length==WheelPoseWire.MaxText && full.Length<=420 && read.Receive(full,5),"bounded maximum room");
        Check(send.Publish(new[]{Car(1),Car(1)},180,5.1)==null,"duplicate seat");
        Check(send.Publish(new[]{Car(1),Car(2) with { Car=101 }},190,5.2)==null,"duplicate car");
        Check(send.Publish(new[]{Car(1,3)},200,5.3)==null,"minimum supported wheel count");
        Check(send.Publish(maximum.Append(Car(5)).ToArray(),210,5.4)==null,"maximum supported car count");
        var invalid=Car(1); invalid.Corners[0]=new(float.NaN,.5f,2f);
        Check(send.Publish(new[]{invalid},220,5.5)==null,"nonfinite local measurement");
        var empty=send.Publish(Array.Empty<WheelPoseCar>(),230,5.6);
        Check(empty!=null && read.Receive(empty,6) && !read.TryGet(1,101,6,out _),"host removes last known car");
        return checks;
    }
}
