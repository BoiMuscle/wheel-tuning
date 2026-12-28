#nullable enable
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using WheelHostEcho;
using WheelTuning;

// Windows-local QA only. This is an independent process using the same
// complete-snapshot protocol as the mod. No Steam, Photon, or account APIs.
internal static class Program
{
    private static readonly WheelSettings Stock = WheelSettings.Default;
    private static readonly WheelSettings Max = new(1.4f, 1.6f, 1.15f, .30f, 2f);
    private static readonly WheelSettings Other = new(1.2f, 1.35f, 1.1f, .12f, 1.8f);
    private static readonly WheelSettings Extended = new(2.8f, 1.6f, 1.725f, .30f, 2f, 2f, 2f);
    private static readonly WheelSettings LateSetup = new(2.33f, 1.35f, 1.627f, .12f, 1.8f, 1.67f, 1.54f);
    private static readonly WheelSeat Host = new(8, 1, 90), Guest = new(5, 9, 95), Late = new(3, 7, 96);
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    private static void Require(bool flag, string message)
    {
        if (!flag) throw new InvalidDataException(message);
    }

    private static string ReadEcho(string path)
    {
        var file = new FileInfo(path);
        Require(file.Name == "wheel-host-echo.txt" && file.Exists && file.Length is > 0 and <= 65536 &&
            File.Exists(Path.Combine(file.DirectoryName!, "sandbox.json")), "Expected a private sandbox capture");
        var line = File.ReadLines(file.FullName).LastOrDefault(text => !string.IsNullOrWhiteSpace(text));
        Require(HostSnapshot.TryRead(line!, out var seat, out var tune), "Invalid single-host H4 capture");
        Require(tune.Track == 2f, "Last private host snapshot must show 200% track");
        Console.WriteLine($"CAPTURE owner={seat.Owner} actor={seat.Actor} car={seat.Car} track={tune.Track:F3}");
        return line!;
    }

    // A local fixture only. This seat is deliberately distinct from the live
    // host. Neither its guest identity nor the replay ACK exists in Photon.
    private static WheelSeat ReplayGuest(WheelSeat observed) => new(
        observed.Owner == 5 ? 6 : 5, observed.Actor == 9 ? 10 : 9, observed.Car == 95 ? 96u : 95u);

    private static async Task Replay(string capture, StreamReader input, StreamWriter output)
    {
        Require(HostSnapshot.TryRead(capture, out var observed, out var tune) && tune.Track == 2f,
            "Captured record must contain a valid 200% host");
        uint generation = uint.Parse(capture.AsSpan(2, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        var host = new WheelWire(observed, observed.Owner, observed.Actor, generation);
        string solo = host.Publish(tune, new());
        Require(solo == capture && host.PeerCount == 0, "Production host did not recreate the captured H4 exactly");
        Console.WriteLine("REPLAY exact private host H4 reproduced. Waiting for local fixture guest");
        await output.WriteLineAsync(capture).WaitAsync(Timeout);
        string? reply = await input.ReadLineAsync().WaitAsync(Timeout);
        Require(reply is { Length: 58 } && reply.StartsWith("C4", StringComparison.Ordinal), "Expected C4 response");
        var guest = ReplayGuest(observed);
        var expectedClient = new WheelWire(guest, observed.Owner, observed.Actor, 456);
        Require(expectedClient.Subscribe(Stock, capture) == reply && !expectedClient.CanApplyLocal,
            "Guest offer did not match the expected local fixture");
        string approval = host.Publish(tune, new() { (guest, reply!) });
        Require(approval == capture + reply![10..] && host.PeerCount == 1 &&
            host.TryGet(guest.Owner, guest.Car, out var setup) && setup == Stock,
            "Host did not approve the local fixture without changing its own record");
        Console.WriteLine("REPLAY local C4 validated. Sending production H4 acknowledgement with synthetic guest");
        await output.WriteLineAsync(approval).WaitAsync(Timeout);
        Require(await input.ReadLineAsync().WaitAsync(Timeout) == "ECHO_OK", "Host replay failed");
        Console.WriteLine("REPLAY local guest confirmed 200% via Subscribe and TryGet");
    }

    // The command-line observer also exercises independent setups. Unity
    // stays on stock in its own seat so that the detached mesh test can remain
    // a strictly read-only operation on the local player's vehicle.
    private static WheelSettings ConsoleSetup(int step) => step switch
    {
        1 => Other with { Diameter = 2.51f, Track = 2f, Travel = 1.25f, Power = 1.01f },
        2 => Extended with { Track = 1.7f, Travel = 1.82f, Power = 1.49f },
        3 => Stock with { Travel = 2f, Power = 2f },
        _ => Stock
    };

    private static WheelSettings HostSetup(int step) => step switch
    {
        1 => Stock with { Travel = 1.37f, Power = 1.72f },
        2 => Extended,
        3 => Extended with { Travel = 1.01f, Power = 1f },
        _ => Stock
    };

    // The console-only path sends the Photon properties on adjacent
    // lines. Preserve single-line H4/C4 for existing Unity mesh observers.
    private static readonly int[] HostGrip = { 100, 128, 200, 143, 100 };
    private static readonly int[] GuestGrip = { 160, 200, 100, 177, 100 };
    private static readonly bool[] HostLights = { false, true, true, false, false };
    private static readonly bool[] GuestLights = { false, false, true, true, false };

    private static async Task Serve(string pipe, string? echo, bool matrix = false)
    {
        using var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(300));
        Console.WriteLine("READY " + pipe);
        await server.WaitForConnectionAsync(deadline.Token);
        using var input = new StreamReader(server, Utf8, false, 1024, true);
        using var output = new StreamWriter(server, Utf8, 1024, true) { AutoFlush = true, NewLine = "\n" };
        var host = new WheelWire(Host, Host.Owner, Host.Actor, 123);
        var late = new WheelWire(Late, Host.Owner, Host.Actor, 789);
        var roster = new List<(WheelSeat Seat, string Value)>();
        var offers = new Dictionary<WheelSeat, string>();
        var fitments = new Dictionary<WheelSeat, string>();
        var travelOffers = new Dictionary<WheelSeat, string>();
        var powerOffers = new Dictionary<WheelSeat, string>();
        var lightOffers = new Dictionary<WheelSeat, string>();
        string snapshot = host.Publish(Stock, roster);
        string grip = host.PublishTraction(HostGrip[0], offers);
        string full = host.PublishFitment(Stock, fitments);
        string travel = host.PublishTravel(Stock, travelOffers);
        string power = host.PublishPower(Stock, powerOffers);
        string lights = host.PublishRockLights(false, lightOffers);
        for (int step = 0; step < 5; ++step)
        {
            WheelSettings setup = matrix ? HostSetup(step) : step is 2 or 3 ? Max : Stock;
            WheelSettings lateSetup = matrix ? LateSetup : Other;
            if (step == 3)
            {
                string offer = late.Subscribe(lateSetup, snapshot);
                Require(offer != null && !late.CanApplyLocal, "Late guest must wait for approval");
                roster.Add((Late, offer!));
                if (matrix)
                {
                    offers[Late] = late.SubscribeTraction(166, grip);
                    fitments[Late] = late.SubscribeFitment(lateSetup, full);
                    travelOffers[Late] = late.SubscribeTravel(lateSetup, travel);
                    powerOffers[Late] = late.SubscribePower(lateSetup, power);
                    lightOffers[Late] = late.SubscribeRockLights(true, lights);
                    Require(!late.TryGetRockLights(Guest.Owner, Guest.Car), "Unconfirmed guest showed other lights");
                    Require(!late.CanAdjustTraction && !late.CanExtendFitment && !late.CanAdjustTravel && !late.CanAdjustPower,
                        "Late offer bypassed approval");
                }
            }
            if (step == 4)
            {
                roster.RemoveAt(1);
                offers.Remove(Late);
                fitments.Remove(Late);
                travelOffers.Remove(Late);
                powerOffers.Remove(Late);
                lightOffers.Remove(Late);
            }
            snapshot = host.Publish(setup, roster);
            if (matrix)
            {
                grip = host.PublishTraction(HostGrip[step], offers);
                full = host.PublishFitment(setup, fitments);
                travel = host.PublishTravel(setup, travelOffers);
                power = host.PublishPower(setup, powerOffers);
                lights = host.PublishRockLights(HostLights[step], lightOffers);
            }
            if (step == 3)
            {
                late.Subscribe(lateSetup, snapshot);
                if (matrix)
                {
                    late.SubscribeFitment(lateSetup, full);
                    late.SubscribeTravel(lateSetup, travel);
                    late.SubscribePower(lateSetup, power);
                    late.SubscribeRockLights(true, lights);
                    Require(late.TryGetRockLights(Guest.Owner, Guest.Car) == GuestLights[step - 1] &&
                        late.TryGetRockLights(Host.Owner, Host.Car) == HostLights[step], "Late guest missed lights");
                    Require(late.CanAdjustTravel && late.CanAdjustPower, "Late setup missing approval");
                }
                Require(late.TryGet(Guest.Owner, Guest.Car, out var observer) &&
                        observer == (matrix ? ConsoleSetup(step - 1) : Stock) &&
                        late.TryGet(Host.Owner, Host.Car, out var serverTune) && serverTune == setup,
                    "Late guest did not receive active settings");
                if (matrix)
                {
                    late.SubscribeTraction(166, grip);
                    Require(late.CanAdjustTraction &&
                        late.TryGetTraction(Guest.Owner, Guest.Car, out var seen) && seen == GuestGrip[step - 1] &&
                        late.TryGetTraction(Host.Owner, Host.Car, out seen) && seen == HostGrip[step],
                        "Late client did not receive independent percentages");
                }
            }
            await output.WriteLineAsync(snapshot).WaitAsync(Timeout);
            if (matrix)
            {
                await output.WriteLineAsync(grip).WaitAsync(Timeout);
                await output.WriteLineAsync(full).WaitAsync(Timeout);
                await output.WriteLineAsync(travel).WaitAsync(Timeout);
                await output.WriteLineAsync(power).WaitAsync(Timeout);
                await output.WriteLineAsync(lights).WaitAsync(Timeout);
            }
            string? reply = await input.ReadLineAsync().WaitAsync(Timeout);
            Require(reply != null && reply.StartsWith("C4") && reply.Length == 58, $"Bad reply at step {step}");
            if (step == 0) roster.Add((Guest, reply!));
            else roster[0] = (Guest, reply!);
            host.Publish(setup, roster);
            if (matrix)
            {
                var live = await input.ReadLineAsync().WaitAsync(Timeout);
                Require(live is { Length: 44 }, "Missing G1 companion");
                offers[Guest] = live!;
                host.PublishTraction(HostGrip[step], offers);
                var exact = await input.ReadLineAsync().WaitAsync(Timeout);
                Require(exact is { Length: 58 }, "Missing C5 companion");
                fitments[Guest] = exact!;
                host.PublishFitment(setup, fitments);
                var length = await input.ReadLineAsync().WaitAsync(Timeout);
                Require(length is { Length: 44 } && length.StartsWith("W1", StringComparison.Ordinal),
                    "Missing W1 travel offer");
                travelOffers[Guest] = length!;
                host.PublishTravel(setup, travelOffers);
                var engine = await input.ReadLineAsync().WaitAsync(Timeout);
                Require(engine is { Length: 44 } && engine.StartsWith("E1", StringComparison.Ordinal),
                    "Missing E1 engine offer");
                powerOffers[Guest] = engine!;
                host.PublishPower(setup, powerOffers);
                var toggle = await input.ReadLineAsync().WaitAsync(Timeout);
                Require(toggle is { Length: 44 } && toggle.StartsWith("R1", StringComparison.Ordinal), "Missing light toggle");
                lightOffers[Guest] = toggle!;
                host.PublishRockLights(HostLights[step], lightOffers);
                Require(host.TryGetRockLights(Guest.Owner, Guest.Car) == GuestLights[step] &&
                    host.TryGetRockLights(Late.Owner, Late.Car) == (step == 3), "Host saw wrong driver's lights");
                Require(host.TryGet(Late.Owner, Late.Car, out var extra) == (step == 3) &&
                    extra == (step == 3 ? LateSetup : Stock), "Late join/reset fitment mismatch");
                Require(host.TryGetTraction(Guest.Owner, Guest.Car, out var amount) && amount == GuestGrip[step] &&
                    host.TryGetTraction(Late.Owner, Late.Car, out _) == (step == 3) &&
                    !host.TryGetTraction(Guest.Owner, Late.Car, out _), "Wrong traction owner or percentage");
                Console.WriteLine($"GRIP {step} OK host={HostGrip[step]}% guest={amount}%");
            }
            Require(host.TryGet(Guest.Owner, Guest.Car, out var remote) &&
                    remote == (matrix ? ConsoleSetup(step) : Stock),
                $"Observer identity or tune mismatch at step {step}");
            Require(host.PeerCount == (step == 3 ? 2 : 1), "Unexpected roster");
            Console.WriteLine($"STEP {step} OK diameter/base host={setup.Diameter:F3}/{setup.Wheelbase:F3} " +
                $"guest={remote.Diameter:F3}/{remote.Wheelbase:F3} travel={setup.Travel:P0}/{remote.Travel:P0} " +
                $"power={setup.Power:P0}/{remote.Power:P0} lights={HostLights[step]}/{GuestLights[step]} peers={host.PeerCount}");
        }
        if (matrix)
        {
            // Exercise migration with a different authority and generations
            // inside the same two processes. The original host now subscribes.
            var follower = new WheelWire(Host, Guest.Owner, Guest.Actor, 901);
            Require(follower.Subscribe(Extended, snapshot) == null && follower.SubscribeTraction(134, grip) == null &&
                follower.SubscribeFitment(Extended, full) == null && follower.SubscribeTravel(Extended, travel) == null &&
                follower.SubscribePower(Extended, power) == null && follower.SubscribeRockLights(false, lights) == null,
                "Old authority survived migration");
            var next = await input.ReadLineAsync().WaitAsync(Timeout);
            var nextGrip = await input.ReadLineAsync().WaitAsync(Timeout);
            var offer = follower.Subscribe(Extended, next);
            var adjust = follower.SubscribeTraction(134, nextGrip);
            var exact = follower.SubscribeFitment(Extended, await input.ReadLineAsync().WaitAsync(Timeout));
            var length = follower.SubscribeTravel(Extended, await input.ReadLineAsync().WaitAsync(Timeout));
            var engine = follower.SubscribePower(Extended, await input.ReadLineAsync().WaitAsync(Timeout));
            var toggle = follower.SubscribeRockLights(false, await input.ReadLineAsync().WaitAsync(Timeout));
            Require(offer != null && adjust != null && exact != null && length != null && engine != null && toggle != null &&
                !follower.CanApplyLocal && !follower.CanAdjustTraction && !follower.CanExtendFitment &&
                !follower.CanAdjustTravel && !follower.CanAdjustPower,
                "New authority did not require fresh acknowledgement");
            await output.WriteLineAsync(offer).WaitAsync(Timeout);
            await output.WriteLineAsync(adjust).WaitAsync(Timeout);
            await output.WriteLineAsync(exact).WaitAsync(Timeout);
            await output.WriteLineAsync(length).WaitAsync(Timeout);
            await output.WriteLineAsync(engine).WaitAsync(Timeout);
            await output.WriteLineAsync(toggle).WaitAsync(Timeout);
            follower.Subscribe(Extended, await input.ReadLineAsync().WaitAsync(Timeout));
            follower.SubscribeTraction(134, await input.ReadLineAsync().WaitAsync(Timeout));
            follower.SubscribeFitment(Extended, await input.ReadLineAsync().WaitAsync(Timeout));
            follower.SubscribeTravel(Extended, await input.ReadLineAsync().WaitAsync(Timeout));
            follower.SubscribePower(Extended, await input.ReadLineAsync().WaitAsync(Timeout));
            follower.SubscribeRockLights(false, await input.ReadLineAsync().WaitAsync(Timeout));
            Require(follower.TryGetRockLights(Guest.Owner, Guest.Car), "Missing migrated host lights");
            Require(follower.CanExtendFitment && follower.CanAdjustTravel && follower.CanAdjustPower &&
                follower.TryGet(Guest.Owner, Guest.Car, out var after)
                && after == LateSetup, "New host fitment missing after transfer");
            Require(follower.CanAdjustTraction &&
                follower.TryGetTraction(Guest.Owner, Guest.Car, out var percent) && percent == 186,
                "New host grip missing after transfer");
            Console.WriteLine("HANDOFF OK grip=186%/134% travel=167%/200% power=154%/200%");
        }
        if (echo != null) await Replay(echo, input, output);
        await output.WriteLineAsync("DONE").WaitAsync(Timeout);
        Console.WriteLine("PASS local transport, two independent endpoints");
    }

    private static async Task ConsoleGuest(string pipe)
    {
        using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(15000);
        using var input = new StreamReader(client, Utf8, false, 1024, true);
        using var output = new StreamWriter(client, Utf8, 1024, true) { AutoFlush = true, NewLine = "\n" };
        var guest = new WheelWire(Guest, Host.Owner, Host.Actor, 456);
        for (int step = 0; step < 5; ++step)
        {
            string? snapshot = await input.ReadLineAsync().WaitAsync(Timeout);
            var offer = guest.Subscribe(ConsoleSetup(step), snapshot);
            var adjustment = guest.SubscribeTraction(GuestGrip[step], await input.ReadLineAsync().WaitAsync(Timeout));
            var extension = guest.SubscribeFitment(ConsoleSetup(step), await input.ReadLineAsync().WaitAsync(Timeout));
            var suspension = guest.SubscribeTravel(ConsoleSetup(step), await input.ReadLineAsync().WaitAsync(Timeout));
            var power = guest.SubscribePower(ConsoleSetup(step), await input.ReadLineAsync().WaitAsync(Timeout));
            var lights = guest.SubscribeRockLights(GuestLights[step], await input.ReadLineAsync().WaitAsync(Timeout));
            Require(lights != null && guest.TryGetRockLights(Host.Owner, Host.Car) == HostLights[step] &&
                guest.TryGetRockLights(Late.Owner, Late.Car) == (step == 3), "Guest saw wrong driver's lights");
            Require(power != null && guest.CanAdjustPower == (step > 0), "Power approval gate mismatch");
            Require(suspension != null && guest.CanAdjustTravel == (step > 0), "Travel approval gate mismatch");
            Require(extension != null && guest.CanExtendFitment == (step > 0), "Fitment approval gate mismatch");
            Require(adjustment != null && guest.CanAdjustTraction == (step > 0), "Grip approval gate mismatch");
            Require(guest.TryGetTraction(Host.Owner, Host.Car, out var amount) == (step > 0)
                && amount == HostGrip[step], "Host grip differs");
            Require(guest.TryGetTraction(Late.Owner, Late.Car, out amount) == (step == 3)
                && amount == (step == 3 ? 166 : 100), "Late guest grip differs");
            Require(offer != null && guest.HasHost, "Guest rejected host snapshot");
            Require(guest.CanApplyLocal == (step > 0), "Approval gate mismatch");
            Require(guest.TryGet(Host.Owner, Host.Car, out var received) == (step > 0), "Host visibility");
            Require(received == HostSetup(step), "Observed host tune differs");
            Require(guest.TryGet(Late.Owner, Late.Car, out var other) == (step == 3), "Late-join visibility");
            Require(other == (step == 3 ? LateSetup : Stock), "Late-join setup differs");
            Require(!guest.TryGet(Host.Owner, 1234, out _), "Wrong car accepted");
            await output.WriteLineAsync(offer).WaitAsync(Timeout);
            await output.WriteLineAsync(adjustment).WaitAsync(Timeout);
            await output.WriteLineAsync(extension).WaitAsync(Timeout);
            await output.WriteLineAsync(suspension).WaitAsync(Timeout);
            await output.WriteLineAsync(power).WaitAsync(Timeout);
            await output.WriteLineAsync(lights).WaitAsync(Timeout);
        }
        var leader = new WheelWire(Guest, Guest.Owner, Guest.Actor, 902);
        await output.WriteLineAsync(leader.Publish(LateSetup, new())).WaitAsync(Timeout);
        await output.WriteLineAsync(leader.PublishTraction(186, new Dictionary<WheelSeat,string>())).WaitAsync(Timeout);
        await output.WriteLineAsync(leader.PublishFitment(LateSetup, new Dictionary<WheelSeat,string>())).WaitAsync(Timeout);
        await output.WriteLineAsync(leader.PublishTravel(LateSetup, new Dictionary<WheelSeat,string>())).WaitAsync(Timeout);
        await output.WriteLineAsync(leader.PublishPower(LateSetup, new Dictionary<WheelSeat,string>())).WaitAsync(Timeout);
        await output.WriteLineAsync(leader.PublishRockLights(true, new Dictionary<WheelSeat,string>())).WaitAsync(Timeout);
        var candidate = await input.ReadLineAsync().WaitAsync(Timeout);
        var grip = await input.ReadLineAsync().WaitAsync(Timeout);
        var exact = await input.ReadLineAsync().WaitAsync(Timeout);
        var length = await input.ReadLineAsync().WaitAsync(Timeout);
        var engine = await input.ReadLineAsync().WaitAsync(Timeout);
        var toggle = await input.ReadLineAsync().WaitAsync(Timeout);
        string approvedSetup = leader.Publish(LateSetup, new() { (Host, candidate!) });
        string approvedGrip = leader.PublishTraction(186, new Dictionary<WheelSeat,string> { [Host] = grip! });
        string approvedFull = leader.PublishFitment(LateSetup, new Dictionary<WheelSeat,string> { [Host] = exact! });
        string approvedTravel = leader.PublishTravel(LateSetup, new Dictionary<WheelSeat,string> { [Host] = length! });
        string approvedPower = leader.PublishPower(LateSetup, new Dictionary<WheelSeat,string> { [Host] = engine! });
        string approvedLights = leader.PublishRockLights(true, new Dictionary<WheelSeat,string> { [Host] = toggle! });
        Require(!leader.TryGetRockLights(Host.Owner, Host.Car), "Former host lights should be off");
        Require(leader.TryGet(Host.Owner, Host.Car, out var after) && after == Extended,
            "Former host extended settings missing after transfer");
        Require(leader.TryGetTraction(Host.Owner, Host.Car, out var migrated) && migrated == 134,
            "Former host did not receive a new seat");
        await output.WriteLineAsync(approvedSetup).WaitAsync(Timeout);
        await output.WriteLineAsync(approvedGrip).WaitAsync(Timeout);
        await output.WriteLineAsync(approvedFull).WaitAsync(Timeout);
        await output.WriteLineAsync(approvedTravel).WaitAsync(Timeout);
        await output.WriteLineAsync(approvedPower).WaitAsync(Timeout);
        await output.WriteLineAsync(approvedLights).WaitAsync(Timeout);
        string? extra = await input.ReadLineAsync().WaitAsync(Timeout);
        if (extra != "DONE")
        {
            Require(HostSnapshot.TryRead(extra!, out var seat, out var profile) && profile.Track == 2f,
                "Replay rejected by guest");
            var observer = new WheelWire(ReplayGuest(seat), seat.Owner, seat.Actor, 456);
            string offer = observer.Subscribe(Stock, extra);
            Require(offer != null && observer.HasHost && !observer.CanApplyLocal &&
                !observer.TryGet(seat.Owner, seat.Car, out _), "Unexpected approval on host-only capture");
            await output.WriteLineAsync(offer).WaitAsync(Timeout);
            string? approved = await input.ReadLineAsync().WaitAsync(Timeout);
            Require(observer.Subscribe(Stock, approved) == offer && observer.CanApplyLocal &&
                observer.PeerCount == 1, "Missing guest approval");
            Require(observer.TryGet(seat.Owner, seat.Car, out var received) && received == profile,
                "Approved host value differs from original capture");
            Console.WriteLine($"GUEST approved replay owner={seat.Owner} car={seat.Car} track={received.Track:F2}");
            await output.WriteLineAsync("ECHO_OK").WaitAsync(Timeout);
            extra = await input.ReadLineAsync().WaitAsync(Timeout);
        }
        Require(extra == "DONE", "Missing completion marker");
        Console.WriteLine("GUEST PASS approval, dimensions, host, late join, departure and restore");
    }

    private static async Task<int> Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "--console-guest" && args[1].StartsWith("wheel-proxy-offline-"))
            {
                await ConsoleGuest(args[1]);
                return 0;
            }
            Require(args.Length is 1 or 3, "Usage: WheelProxyHost <sandbox-root>|--selftest [--echo <file>]");
            string? echo = args.Length == 3 && args[1] == "--echo" ? ReadEcho(args[2]) : null;
            Require(args.Length == 1 || echo != null, "Unrecognized option");
            if (args[0] == "--selftest")
            {
                var name = "wheel-proxy-offline-" + Guid.NewGuid().ToString("N");
                var start = new ProcessStartInfo(Environment.ProcessPath!)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
                    start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
                start.ArgumentList.Add("--console-guest");
                start.ArgumentList.Add(name);
                using var child = Process.Start(start) ?? throw new IOException("Guest could not start");
                await Serve(name, echo, matrix: true);
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                Console.Write(await child.StandardOutput.ReadToEndAsync());
                Require(child.ExitCode == 0, "Console guest failed " + await child.StandardError.ReadToEndAsync());
            }
            else
            {
                string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[0]));
                Require(Path.GetFileName(root).StartsWith("run-") && File.Exists(Path.Combine(root, "sandbox.json")),
                    "Provide cloned sandbox root");
                await Serve("wheel-proxy-" + Path.GetFileName(root), echo);
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL " + ex.GetType().Name + " " + ex.Message);
            return 1;
        }
    }
}
