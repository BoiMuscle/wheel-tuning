using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

// Separate process. No command line hooks, mocks or registry changes in setup itself.
internal static class SetupTests
{
    const string Mod = @"Mods\WheelTuning.dll";
    const string RuntimeRoot = @"MelonLoader\Dependencies\dotnet";
    const string Id = "2929250";
    static string Self = Assembly.GetExecutingAssembly().Location;
    static string Root, TireShop;
    static byte[] Old, Current;
    static Assembly Package;
    static int Checks;

    static int Main(string[] args)
    {
        // Only the disposable copy of this test program is run for the busy-game case.
        if (args.Length == 1 && args[0] == "--setup-fixture")
        {
            Console.WriteLine("Test process ready");
            Console.ReadLine();
            return 0;
        }
        string parent = Path.GetDirectoryName(Self);
        string id = "run-" + Guid.NewGuid().ToString("N").Substring(0, 12);
        Root = Path.GetFullPath(Path.Combine(parent, id));
        if (Path.GetDirectoryName(Root) != parent || Directory.Exists(Root)) return 2;
        Directory.CreateDirectory(Root);
        try
        {
            // Take a snapshot so a new build never replaces the package under test.
            var bytes = File.ReadAllBytes(Path.GetFullPath(args[0]));
            Package = Assembly.Load(bytes);
            using (var sha = new SHA256CryptoServiceProvider())
                Console.WriteLine("Installer SHA-256 " + BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", ""));
            Console.WriteLine("Testing " + Package.GetName().FullName);
            Check(Package.GetName().ProcessorArchitecture == ProcessorArchitecture.Amd64, "setup must be x64");
            TireShop = args[2];
            if (Path.GetExtension(args[1]) == ".zip")
            {
                using (var archive = ZipFile.OpenRead(args[1])) Old = Bytes(archive.GetEntry("Mods/WheelTuning.dll").Open());
            }
            else Old = File.ReadAllBytes(args[1]);
            Current = Bytes(Resource("WheelTuning.dll"));
            Check(!Current.SequenceEqual(Old), "legacy fixture must differ from the payload");
            TestDiscovery();
            TestSafety();
            TestInstall();
            TestUpgrade();
            TestRuntime();
            Console.WriteLine("PASS - {0} setup checks", Checks);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL after {0} checks: {1}", Checks, ex);
            return 1;
        }
        finally
        {
            if (Path.GetDirectoryName(Root) == parent && Path.GetFileName(Root) == id &&
                (File.GetAttributes(Root) & FileAttributes.ReparsePoint) == 0)
                Directory.Delete(Root, true);
        }
    }

    static object Invoke(string type, string method, params object[] args)
    {
        var flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        MethodInfo target = Package.GetType("WheelSetup." + type, true).GetMethods(flags)
            .Single(m => m.Name == method && m.GetParameters().Length == args.Length);
        try { return target.Invoke(null, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }

    static object Core(string method, params object[] args) { return Invoke("InstallCore", method, args); }
    static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException(label);
        Checks++;
    }

    static Stream Resource(string suffix)
    {
        string name = Package.GetManifestResourceNames().Single(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        return Package.GetManifestResourceStream(name);
    }

    static byte[] Bytes(Stream input)
    {
        using (input)
        using (var buffer = new MemoryStream()) { input.CopyTo(buffer); return buffer.ToArray(); }
    }

    static string Hash(Stream input)
    {
        using (input)
        using (var hash = new SHA256CryptoServiceProvider()) return Convert.ToBase64String(hash.ComputeHash(input));
    }

    static string Snapshot(string game)
    {
        // Catch overwrites, stray files, and temp or backup files left behind.
        return string.Join("\n", Directory.GetFiles(game, "*", SearchOption.AllDirectories)
            .OrderBy(p => p).Select(p => p + " " + Hash(File.OpenRead(p))));
    }

    static string Destination(string dir, string relative)
    {
        string file = Path.Combine(dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        return file;
    }

    static void Write(string dir, string name, string text)
    {
        File.WriteAllText(Destination(dir, name), text, Encoding.UTF8);
    }

    static string Game(string name)
    {
        string path = Path.Combine(Root, name);
        foreach (var file in new[] { "over the hill.exe", "UnityPlayer.dll", "GameAssembly.dll" })
            File.Copy(Self, Destination(path, file));
        Write(path, @"over the hill_Data\app.info", "Funselektor\nover the hill\n");
        Write(path, @"over the hill_Data\globalgamemanagers", "fixture");
        Write(path, @"over the hill_Data\il2cpp_data\Metadata\global-metadata.dat", "fixture");
        return path;
    }

    static string Find(params string[] roots)
    {
        return (string)Invoke("SteamGame", "FindInRoots", (object)roots);
    }

    static void Manifest(string library, string game, string id)
    {
        Write(library, @"steamapps\appmanifest_" + Id + ".acf",
              "\"AppState\" { \"appid\" \"" + id + "\" \"installdir\" \"" + game + "\" }");
    }

    static void TestDiscovery()
    {
        string actual = (string)Invoke("SteamGame", "Find");
        if (actual != null)
        {
            Check(Path.IsPathRooted(actual), "Steam auto-detection returned a relative path");
            Console.WriteLine("Steam lookup (read only): found game, running = " + Core("IsGameRunning", actual));
        }
        else Console.WriteLine("Steam lookup (read only): no local installation detected");
        // The real installation is never passed to any mutation API.
        string main = Path.Combine(Root, "primary");
        string other = Path.Combine(Root, "secondary \u00fc");
        string a = Game(Path.Combine(main, @"steamapps\common\over the hill"));
        string b = Game(Path.Combine(other, @"steamapps\common\renamed"));
        Check(Find(main) == a, "detect default primary folder");
        Manifest(main, "over the hill", Id);
        Check(Find(main.Replace('\\', '/')) == a, "primary manifest and SteamPath with forward slashes");
        Manifest(main, "over the hill", "0");
        Check(Find(main) == null, "reject wrong appid");
        Manifest(main, "../common/over the hill", Id);
        Check(Find(main) == null, "reject manifest traversal");
        Manifest(main, "missing", Id);
        Manifest(other, "renamed", Id);
        const string vdf = @"steamapps\libraryfolders.vdf";
        Write(main, vdf, "// comment\n\"LibraryFolders\" { \"1\" { \"path\" \"" +
            other.Replace("\\", "\\\\") + "\" \"apps\" { \"2929250\" \"12345\" } } }");
        Check(Find(main) == b, "modern VDF, nested apps, escaped paths, renamed folder");
        Write(main, vdf, "\"LibraryFolders\" { \"1\" \"" + other.Replace('\\', '/') + "\" }");
        Check(Find(main) == b, "legacy VDF");
        Write(main, vdf, "\"libraryfolders\" { \"invalid\"");
        Check(Find(main, other) == b, "malformed VDF must not stop other roots");
        Check(Find(main, "C:relative", null) == null, "invalid paths and malformed VDF");
        Write(main, @"config\libraryfolders.vdf", "\"libraryfolders\" { \"2\" \"" + other.Replace('\\', '/') + "\" }");
        Check(Find(main) == b, "config fallback");
        File.Delete(Path.Combine(b, "GameAssembly.dll"));
        Check(Find(main) == null, "incomplete game is not auto-selected");
        Console.WriteLine("PASS - primary, secondary, legacy, malformed and missing Steam metadata");
    }

    static void Install(string game)
    {
        Check(Path.GetFullPath(game).StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase), "fixture path");
        var progress = new List<string>();
        Core("Install", game, new Action<string>(s => progress.Add(s)));
        Check(progress.Count > 0, "empty install progress");
    }

    static void Rejected(string game, string label)
    {
        string before = Snapshot(game);
        Exception error = null;
        try { Core("Install", game, new Action<string>(s => {})); }
        catch (InvalidOperationException ex)
        {
            if (ex.Message.Contains("Another Wheel Tuning installation")) throw;
            error = ex;
        }
        catch (IOException ex) { error = ex; }
        Check(error != null, "must refuse " + label);
        Check(before == Snapshot(game), "changes on refusal: " + label);
        Console.WriteLine("PASS - refused " + label + " without changing files");
    }

    static void TestSafety()
    {
        string invalid = Game("bad");
        Write(invalid, @"over the hill_Data\app.info", "wrong studio\nother title");
        Check(Core("ValidateGame", invalid) != null, "reject other Unity game");
        Rejected(invalid, "wrong Unity game");
        string missing = Game("incomplete");
        File.Delete(Path.Combine(missing, @"over the hill_Data\il2cpp_data\Metadata\global-metadata.dat"));
        Rejected(missing, "missing metadata");
        string x86 = Game("x86");
        Write(x86, "GameAssembly.dll", "Not a PE");
        Rejected(x86, "invalid game binary");
        foreach (string file in new[] { "version.dll", "winhttp.dll", @"BepInEx\config\test.cfg", @"MelonLoader\unknown.dll", Mod })
        {
            string game = Game("conflict" + Checks);
            Write(game, file, "preserve this file");
            Rejected(game, file);
        }
        string duplicate = Game("duplicate");
        File.WriteAllBytes(Destination(duplicate, @"Mods\OtherName.dll"), Old);
        Rejected(duplicate, "duplicate mod");
        string busy = Game("busy");
        string idle = Game("idle");
        Check(Core("ValidateGame", idle) == null, "valid game: " + Core("ValidateGame", idle));
        var start = new ProcessStartInfo(Path.Combine(busy, "over the hill.exe"), "--setup-fixture") {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = busy, RedirectStandardInput = true, RedirectStandardOutput = true
        };
        using (var child = Process.Start(start))
        {
            try
            {
                Check(child.StandardOutput.ReadLine() == "Test process ready", "busy-game fixture start");
                Check((bool)Core("IsGameRunning", busy), "detect exact executable path");
                Check(!(bool)Core("IsGameRunning", idle), "unrelated game process must not block a different folder");
                Rejected(busy, "running game");
            }
            finally
            {
                child.StandardInput.Close();
                if (!child.WaitForExit(3000)) { child.Kill(); child.WaitForExit(); }
            }
        }
        Check(!(bool)Core("IsGameRunning", busy), "running check clears after exit");
    }

    static void VerifyArchive(string name, string destination, int total)
    {
        int count = 0;
        using (var zip = new ZipArchive(Resource(name), ZipArchiveMode.Read))
        foreach (var entry in zip.Entries)
        {
            if (entry.Name.Length == 0) continue;
            string file = Path.Combine(destination, entry.FullName);
            Check(Hash(File.OpenRead(file)) == Hash(entry.Open()), "package byte mismatch: " + entry.FullName);
            count++;
        }
        Check(count == total, "unexpected payload count " + count);
        Console.WriteLine("PASS - {0} {1} files match embedded bytes", count, name);
    }

    static void TestInstall()
    {
        string fresh = Game("new");
        bool system = (bool)Invoke("Dependencies", "HasRuntime", fresh);
        Console.WriteLine("Global runtime found = " + system);
        string before = Snapshot(fresh);
        Core("Preflight", fresh);
        Check(!string.IsNullOrWhiteSpace((string)Core("GetStatus", fresh)), "status for new game");
        Check(before == Snapshot(fresh), "preflight modified game files");
        Install(fresh);
        VerifyArchive("MelonLoader.x64.zip", fresh, 164);
        Check(File.ReadAllBytes(Path.Combine(fresh, Mod)).SequenceEqual(Current), "current mod bytes");
        Check(AssemblyName.GetAssemblyName(Path.Combine(fresh, Mod)).Version == new Version(1,8,0,0), "release 1.8.0");
        Check(Directory.Exists(Path.Combine(fresh, RuntimeRoot)) == !system, "local runtime decision");
        Check(!Directory.Exists(Path.Combine(fresh, "WheelTuning Backups")), "no backup on clean install");
        Check(!Directory.Exists(Path.Combine(fresh, "UserData")), "no user settings created");
        Check(Directory.GetDirectories(fresh, ".wheel-setup-*").Length == 0, "staging cleanup");
        string installed = Snapshot(fresh);
        DateTime modTime = File.GetLastWriteTimeUtc(Path.Combine(fresh, Mod));
        Install(fresh);
        Check(installed == Snapshot(fresh), "re-run must leave all files alone");
        Check(modTime == File.GetLastWriteTimeUtc(Path.Combine(fresh, Mod)), "re-run rewrote identical mod");
        string bootstrap = Path.Combine(fresh, "version.dll");
        File.Delete(bootstrap);
        Install(fresh);
        Check(installed == Snapshot(fresh), "repair missing loader file");
        File.Delete(bootstrap);
        File.Delete(Path.Combine(fresh, @"MelonLoader\net6\MelonLoader.dll"));
        Install(fresh);
        Check(installed == Snapshot(fresh), "repair partial loader without either anchor");
        Console.WriteLine("PASS - fresh install, repeat, repair missing proxy and both anchors");
        Write(fresh, "dxgi.dll", "existing overlay");
        string loader = Path.Combine(fresh, "MelonLoader");
        string intact = Snapshot(loader);
        File.WriteAllBytes(Path.Combine(fresh, Mod), Old);
        Install(fresh);
        Check(File.ReadAllBytes(Path.Combine(fresh, Mod)).SequenceEqual(Current), "upgrade with working loader");
        Check(File.ReadAllText(Path.Combine(fresh, "dxgi.dll")) == "existing overlay", "preserve existing overlay");
        Check(intact == Snapshot(loader), "existing loader changed during mod update");
        Console.WriteLine("PASS - existing loader and overlay preserved on update");
        Write(fresh, @"MelonLoader\net6\0Harmony.dll", "changed by someone else");
        Rejected(fresh, "modified MelonLoader");
    }

    static void TestUpgrade()
    {
        string game = Game("update");
        string mod = Destination(game, Mod);
        File.WriteAllBytes(mod, Old);
        string tire = Destination(game, @"Mods\TireShop.dll");
        File.Copy(TireShop, tire);
        string[] saved = { @"UserData\WheelTuning\presets.json", @"UserData\WheelTuning\presets-v3-example.json",
                            @"UserData\Loader.cfg", @"UserData\TireShop.cfg", @"UserData\MelonPreferences.cfg" };
        foreach (var path in saved) Write(game, path, "preserve " + path);
        string before = Snapshot(game);
        bool interrupted = false;
        try
        {
            // Interrupt after replacing the old DLL, before exposing the bootstrap.
            Core("Install", game, new Action<string>(s => {
                if (File.Exists(mod) && File.ReadAllBytes(mod).SequenceEqual(Current))
                    throw new IOException("test interruption");
            }));
        }
        catch (IOException ex) { if (ex.Message != "test interruption") throw; interrupted = true; }
        Check(interrupted, "rollback test did not interrupt an active transaction");
        Check(Snapshot(game) == before, "rollback did not restore original files");
        Check(!Directory.Exists(Path.Combine(game, "MelonLoader")), "rollback left new loader behind");
        Check(Directory.GetDirectories(game, ".wheel-setup-*").Length == 0, "rollback left temp folder");
        Console.WriteLine("PASS - interrupted upgrade restored the old DLL and removed partial installation");
        Install(game);
        Check(File.ReadAllBytes(mod).SequenceEqual(Current), "upgrade mod bytes");
        string backups = Path.Combine(game, "WheelTuning Backups");
        var backup = Directory.GetFiles(backups, "WheelTuning-*.dll.bak").Single();
        Check(File.ReadAllBytes(backup).SequenceEqual(Old), "backup of previous mod");
        Check(Hash(File.OpenRead(tire)) == Hash(File.OpenRead(TireShop)), "TireShop changed");
        foreach (var path in saved) Check(File.ReadAllText(Path.Combine(game, path)) == "preserve " + path, path);
        string stable = Snapshot(game);
        Install(game);
        Check(stable == Snapshot(game), "post-upgrade repeat changed files");
        Console.WriteLine("PASS - old mod backed up once, TireShop and all settings preserved");
    }

    static void TestRuntime()
    {
        string game = Game("portable");
        string[] none = new string[0];
        Check(!(bool)Invoke("Dependencies", "HasRuntime", game, none), "missing .NET 6 not detected");
        Core("InstallWithRuntimeRoots", game, new Action<string>(s => {}), none);
        string runtime = Path.Combine(game, RuntimeRoot);
        VerifyArchive("dotnet-runtime-win-x64.zip", runtime, 228);
        Check((bool)Invoke("Dependencies", "HasRuntime", game, none), "game-local runtime not detected");
        string dotnet = Path.Combine(runtime, "dotnet.exe");
        var start = new ProcessStartInfo(dotnet, "--list-runtimes") {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = runtime, RedirectStandardOutput = true
        };
        start.EnvironmentVariables["DOTNET_MULTILEVEL_LOOKUP"] = "0";
        start.EnvironmentVariables["DOTNET_CLI_HOME"] = Root;
        start.EnvironmentVariables["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        using (var child = Process.Start(start))
        {
            string output = child.StandardOutput.ReadToEnd();
            child.WaitForExit();
            Check(child.ExitCode == 0 && output.Contains("Microsoft.NETCore.App 6.0.36") &&
                output.IndexOf(runtime, StringComparison.OrdinalIgnoreCase) >= 0, "runtime enumeration: " + output);
        }
        string installed = Snapshot(game);
        Core("InstallWithRuntimeRoots", game, new Action<string>(s => {}), none);
        Check(installed == Snapshot(game), "repeat installation with only portable runtime");
        string second = Game("global");
        Core("InstallWithRuntimeRoots", second, new Action<string>(s => {}), new[] { runtime });
        Check(!Directory.Exists(Path.Combine(second, RuntimeRoot)), "second copy despite existing runtime");
        Check(File.ReadAllBytes(Path.Combine(second, Mod)).SequenceEqual(Current), "install with global runtime");
        Console.WriteLine("PASS - missing .NET 6, portable --list-runtimes, repeat, existing compatible runtime");
        const string fxr = @"host\fxr\6.0.36\hostfxr.dll";
        File.Delete(Path.Combine(runtime, fxr));
        Install(game);
        Check(installed == Snapshot(game), "repair partial official portable runtime");
        Console.WriteLine("PASS - repair missing portable hostfxr");
        Write(runtime, fxr, "foreign runtime");
        Rejected(game, "modified portable runtime");
        Write(second, @"UserData\Loader.cfg", "hostfxr_path_override = 'missing'\n");
        Rejected(second, "bad runtime override");
    }
}
