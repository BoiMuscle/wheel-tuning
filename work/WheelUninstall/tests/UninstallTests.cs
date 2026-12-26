using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

// Match production startup before any fixture path resolution. The legacy
// mode leaves Framework defaults unchanged to test older host processes.
internal static class TestProgram
{
    static int Main(string[] args)
    {
        if (args.Length == 4 && args[3] == "production")
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        }
        return UninstallTests.Run(args);
    }
}

// Exercise the actual packaged implementations. Never call their UI entry points,
// Steam detection, or any automatic path selection.
internal static class UninstallTests
{
    const string Mod = @"Mods\WheelTuning.dll";
    const string Loader = @"MelonLoader\net6\MelonLoader.dll";
    const string Dotnet = @"MelonLoader\Dependencies\dotnet";
    const string Generator = @"MelonLoader\Dependencies\Il2CppAssemblyGenerator\";
    const string Data = @"UserData\WheelTuning\";
    const string Backups = "WheelTuning Backups";
    const string Backup = Backups + @"\WheelTuning-20260510-104530-deadbeef.dll.bak";
    const string Copy = @"Mods\type1\Changed Name.dll";
    const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly string Self = Assembly.GetExecutingAssembly().Location;
    static readonly string Root = Path.GetDirectoryName(Self);
    static readonly string Profile = "presets-v3-" + new string('A', 64) + ".json";
    static readonly string Temp = "." + new string('1', 32) + ".tmp";
    static readonly string[] Settings = {
        "presets.json", "presets-v3-legacy-owner.txt", "traction-percent.txt", "traction-percent.txt" + Temp, Profile,
        Profile + ".pending", Profile + Temp, Profile + ".pending" + Temp,
        "presets-v3-" + new string('b', 64) + ".json"
    };
    static Assembly Setup, Package;
    static string LibraryGame;
    static byte[] Current, Shop, Older;
    static int Checks;

    static UninstallTests() { }

    internal static int Run(string[] args)
    {
        if (args.Length == 1 && args[0] == "--fixture-process")
        {
            Console.WriteLine("ready");
            Console.ReadLine();
            return 0;
        }
        try
        {
            string parent = Path.GetFileName(Path.GetDirectoryName(Root));
            Check(Path.GetFileName(Root).StartsWith("run-") && (parent == "obj" || parent == "work"),
                  "run this using TestUninstall.ps1");
            Console.WriteLine("Framework host: " + args[3]);
            Package = Load(args[0]);
            Setup = Load(args[1]);
            Check(Package.GetName().ProcessorArchitecture == ProcessorArchitecture.Amd64, "expected x64 uninstaller");
            Check(Setup.GetName().Version == new Version(1, 5, 0, 0), "expected 1.5.0 setup");
            Current = Read(Setup.GetManifestResourceStream("WheelTuning.dll"));
            Shop = File.ReadAllBytes(Path.Combine(Root, "TireShop.dll"));
            string previous = Path.Combine(Path.GetDirectoryName(args[1]), "Wheel-Tuning-1.3.0.zip");
            if (File.Exists(previous))
            {
                using (var zip = new ZipArchive(File.OpenRead(previous)))
                    Older = Read(zip.GetEntry("Mods/WheelTuning.dll").Open());
            }
            LongPaths();
            if (args[2] != "long")
            {
                Safety();
                Links();
                DataAndRenames();
                Shared();
                RoundTrip();
            }
            Console.WriteLine("PASS - {0} uninstall checks", Checks);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL after {0} checks: {1}", Checks, ex);
            return 1;
        }
    }

    static byte[] Read(Stream input)
    {
        using (input)
        using (var output = new MemoryStream()) { input.CopyTo(output); return output.ToArray(); }
    }

    static string Hash(Stream data)
    {
        using (data)
        using (var sha = new SHA256CryptoServiceProvider())
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
    }

    static Assembly Load(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Console.WriteLine("{0} SHA-256 {1}", Path.GetFileName(path), Hash(new MemoryStream(bytes)));
        return Assembly.Load(bytes);
    }

    static object Invoke(Assembly package, string type, string method, params object[] args)
    {
        string game = Path.GetFullPath((string)args[0]);
        if (!game.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase) ||
            (Path.GetDirectoryName(game) != Root && game != LibraryGame) ||
            (File.GetAttributes(game) & FileAttributes.ReparsePoint) != 0)
            throw new Exception("Paths passed to packages must be disposable test game folders.");
        MethodInfo target = package.GetType("WheelSetup." + type, true).GetMethods(Static)
            .Single(m => m.Name == method && m.GetParameters().Length == args.Length);
        try { return target.Invoke(null, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }

    static object Preview(string game, bool data, bool loader)
    {
        return Invoke(Package, "UninstallCore", "Inspect", game, data, loader);
    }

    static T Get<T>(object preview, string property)
    {
        return (T)preview.GetType().GetProperty(property, Instance).GetValue(preview, null);
    }

    static void Count(object preview, string property, int expected)
    {
        int actual = Get<int>(preview, property);
        Check(actual == expected, property + " expected " + expected + ", got " + actual);
    }

    static void Remove(string game, bool data, bool loader, Action<string> progress = null)
    {
        Invoke(Package, "UninstallCore", "Remove", game, data, loader, progress ?? (s => {}));
    }

    static void Check(bool result, string message)
    {
        if (!result) throw new Exception(message);
        Checks++;
    }

    static string Put(string dir, string name, byte[] contents)
    {
        var path = Path.Combine(dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, contents);
        return path;
    }

    static string Text(string dir, string name, string text)
    {
        return Put(dir, name, Encoding.UTF8.GetBytes(text));
    }

    static string Game(string name)
    {
        string game = Path.Combine(Root, name);
        var exe = File.ReadAllBytes(Self);
        foreach (var binary in new[] { "over the hill.exe", "UnityPlayer.dll", "GameAssembly.dll" })
            Put(game, binary, exe);
        Text(game, @"over the hill_Data\app.info", "Funselektor\nover the hill\n");
        Text(game, @"over the hill_Data\globalgamemanagers", "fixture");
        Text(game, @"over the hill_Data\il2cpp_data\Metadata\global-metadata.dat", "fixture");
        Text(game, @"over the hill_Data\SaveGames\slot0", "original game data");
        Text(game, "readme.txt", "player notes");
        return game;
    }

    static void Install(string game, bool portable)
    {
        var progress = new Action<string>(s => {});
        if (portable)
            Invoke(Setup, "InstallCore", "InstallWithRuntimeRoots", game, progress, new string[0]);
        else Invoke(Setup, "InstallCore", "Install", game, progress);
        Check(File.ReadAllBytes(Path.Combine(game, Mod)).SequenceEqual(Current), "wrong installed wheel DLL");
        Check(File.Exists(Path.Combine(game, Loader)) && File.Exists(Path.Combine(game, "version.dll")), "missing loader");
    }

    static IEnumerable<string> Files(string dir)
    {
        foreach (var path in Directory.GetFileSystemEntries(dir))
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
            if ((attrs & FileAttributes.Directory) == 0) yield return path;
            else foreach (var child in Files(path)) yield return child;
        }
    }

    static string Snapshot(string dir)
    {
        return string.Join("\n", Files(dir).OrderBy(p => p).Select(p => p.Substring(dir.Length) + " " + Hash(File.OpenRead(p))));
    }

    static void Refuse(string game, string reason, bool loader = false, bool data = true)
    {
        string before = Snapshot(game);
        Exception rejected = null;
        try { Remove(game, data, loader); }
        catch (InvalidOperationException ex) { rejected = ex; }
        catch (IOException ex) { rejected = ex; }
        catch (UnauthorizedAccessException ex) { rejected = ex; }
        Check(rejected != null, "unexpected success: " + reason);
        Check(before == Snapshot(game), "files changed during refusal: " + reason);
        Console.WriteLine("PASS - refused {0} without changing files", reason);
    }

    static void Safety()
    {
        string wrong = Game("wrong");
        Put(wrong, Mod, Current);
        Text(wrong, @"over the hill_Data\app.info", "another studio\nanother game");
        Refuse(wrong, "different game");
        string missing = Game("incomplete");
        Put(missing, Mod, Current);
        File.Delete(Path.Combine(missing, "UnityPlayer.dll"));
        Refuse(missing, "incomplete game");
        string busy = Game("busy");
        string idle = Game("idle");
        Put(busy, Mod, Current);
        string installed = Put(idle, Mod, Current);
        var start = new ProcessStartInfo(Path.Combine(busy, "over the hill.exe"), "--fixture-process") {
            WorkingDirectory = busy, UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true, RedirectStandardOutput = true
        };
        using (var child = Process.Start(start))
        {
            try
            {
                Check(child.StandardOutput.ReadLine() == "ready", "test helper did not start");
                Refuse(busy, "running same-folder game");
                Remove(idle, false, false);
                Check(!File.Exists(installed), "unrelated same-named process blocked a different folder");
            }
            finally
            {
                child.StandardInput.Close();
                if (!child.WaitForExit(3000)) { child.Kill(); child.WaitForExit(); }
            }
        }
        string dll = Path.Combine(busy, Mod);
        File.SetAttributes(dll, FileAttributes.ReadOnly);
        try { Refuse(busy, "read-only wheel DLL"); }
        finally { if (File.Exists(dll)) File.SetAttributes(dll, FileAttributes.Normal); }
        using (File.Open(dll, FileMode.Open, FileAccess.Read, FileShare.Read))
            Refuse(busy, "locked wheel DLL");
        Remove(busy, true, false);
        Check(!File.Exists(dll), "unlocked wheel DLL not removed");
    }

    static void Links()
    {
        string outside = Path.Combine(Root, "sentinel");
        Put(outside, "WheelTuning.dll", Current);
        Put(outside, @"net6\MelonLoader.dll", Current);
        Text(outside, "presets.json", "must not be followed");
        string stable = Snapshot(outside);
        foreach (var pair in new[] { new[] { "linkMods", "Mods" }, new[] { "linkData", @"UserData\WheelTuning" },
                                     new[] { "linkLoader", "MelonLoader" } })
        {
            string game = Game(pair[0]);
            string link = Path.Combine(game, pair[1]);
            Check((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0, "missing test junction");
            if (pair[0] != "linkMods") Put(game, Mod, Current);
            Refuse(game, "junction in " + pair[1], pair[0] == "linkLoader");
            Check((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0, "junction itself was removed");
            Check(stable == Snapshot(outside), "outside files touched via " + pair[1]);
        }
    }

    static void AddSettings(string game)
    {
        foreach (var path in Settings) Text(game, Data + path, "test " + path);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint GetFileAttributesW(string path);

    static void LongPaths()
    {
        // The original setup does not need to support long paths. Install at
        // a short path, then move the whole game as a Steam library move would.
        const string managed = "System.Runtime.InteropServices.RuntimeInformation.dll";
        const string clr = Dotnet + @"\shared\Microsoft.NETCore.App\6.0.36\" + managed;
        const string cpp = Generator + @"Cpp2IL\cpp2il_out\" + managed;
        string local = Game("move");
        string before = Snapshot(local);
        Install(local, true);
        AddSettings(local);
        Text(local, Generator + "Config.cfg", "[Il2CppAssemblyGenerator]\nOldFiles = [\"" + managed + "\"]\n");
        Put(local, cpp, File.ReadAllBytes(Path.Combine(local, clr)));
        Check(AssemblyName.GetAssemblyName(Path.Combine(local, cpp)).Name + ".dll" == managed, "managed assembly identity");
        int total = Files(local).Count();
        string library = Path.Combine(Root, "Games on SSD");
        const string suffix = @"SteamLibrary\steamapps\common\over the hill";
        while (Path.Combine(library, suffix).Length < 145) library = Path.Combine(library, "Games");
        LibraryGame = Path.Combine(library, suffix);
        Directory.CreateDirectory(Path.GetDirectoryName(LibraryGame));
        Console.WriteLine("Windows LongPathsEnabled={0}, game root {1} characters",
            Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\FileSystem",
                                             "LongPathsEnabled", "unset"), LibraryGame.Length);
        Directory.Move(local, LibraryGame);
        try
        {
            var paths = new[] { clr, cpp, Data + Profile + ".pending" + Temp };
            foreach (string relative in paths)
            {
                string path = Path.Combine(LibraryGame, relative);
                Check(path.Length > 260 && GetFileAttributesW(@"\\?\" + path) != uint.MaxValue, "long fixture: " + relative);
                Console.WriteLine("Verified fixture target at {0} characters: {1}", path.Length, relative);
            }
            // The ordinary, unprefixed game path goes into the real uninstaller.
            var plan = Preview(LibraryGame, true, true);
            Check(Get<bool>(plan, "CanRemoveLoader"), "long loader path failure: " + Get<string>(plan, "LoaderNote"));
            Count(plan, "LoaderCount", 164);
            Count(plan, "RuntimeCount", 228);
            Count(plan, "GeneratedCount", 2);
            Count(plan, "DataCount", Settings.Length);
            Count(plan, "ModCount", 1);
            Count(plan, "FileCount", 392 + 3 + Settings.Length);
            Remove(LibraryGame, true, true);
            foreach (string relative in paths)
                Check(GetFileAttributesW(@"\\?\" + Path.Combine(LibraryGame, relative)) == uint.MaxValue, "left long file: " + relative);
        }
        finally { Directory.Move(LibraryGame, local); }
        Check(before == Snapshot(local), "long-path uninstall did not restore the original game folder");
        Check(!Directory.Exists(Path.Combine(local, "MelonLoader")), "empty long loader tree left behind");
        Console.WriteLine("PASS - long Steam library paths, {0} owned files removed", total - Files(local).Count());
    }

    static void DataAndRenames()
    {
        string game = Game("renamed");
        Put(game, Mod, Shop);
        Put(game, Backups + @"\WheelTuning-20260203-100300-cafebabe.dll.bak", Shop);
        Put(game, Backups + @"\keep-this.dll.bak", Current);
        Text(game, Data + "presets-v3-personal.json", "not ours");
        Text(game, Data + "notes.txt", "notes");
        Text(game, "UserData\\MelonPreferences.cfg", "shared");
        string unrelated = Snapshot(game);
        AddSettings(game);
        string retained = Snapshot(game);
        Put(game, Copy, Current);
        Put(game, @"Mods\another name.dll", Older ?? Current);
        Put(game, Backup, Older ?? Current);
        var preview = Preview(game, false, false);
        Count(preview, "ModCount", 2);
        Count(preview, "DataCount", 0);
        Count(preview, "BackupCount", 1);
        Count(preview, "FileCount", 3);
        Remove(game, false, false);
        Check(retained == Snapshot(game), "keep-settings choice or non-WheelTuning assembly was lost");
        var dataOnly = Preview(game, true, false);
        Count(dataOnly, "DataCount", Settings.Length);
        Count(dataOnly, "ModCount", 0);
        Remove(game, true, false);
        Check(unrelated == Snapshot(game), "settings-only removal touched unrelated files");
        Count(Preview(game, true, false), "FileCount", 0);
        Remove(game, true, false);
        Check(unrelated == Snapshot(game), "repeat removal changed unrelated files");
        Console.WriteLine("PASS - renamed copies, installer backup, retained presets, receipts, temp files, data-only cleanup, repeat");
    }

    static void BlockedLoader(string game, string label)
    {
        var preview = Preview(game, true, true);
        Check(!Get<bool>(preview, "CanRemoveLoader"), "loader should be protected: " + label);
        Check(!string.IsNullOrWhiteSpace(Get<string>(preview, "LoaderNote")), "missing loader protection reason");
        Refuse(game, label, true);
    }

    static void Shared()
    {
        string game = Game("shared");
        Install(game, true);
        var loader = Path.Combine(game, "MelonLoader");
        var runtime = Path.Combine(game, Dotnet);
        string bootstrap = Path.Combine(game, "version.dll");
        string harmony = Path.Combine(game, @"MelonLoader\net6\0Harmony.dll");
        byte[] originalProxy = File.ReadAllBytes(bootstrap), originalHarmony = File.ReadAllBytes(harmony);
        File.WriteAllText(bootstrap, "foreign native proxy");
        BlockedLoader(game, "foreign bootstrap");
        File.WriteAllBytes(bootstrap, originalProxy);
        File.WriteAllText(harmony, "modified loader library");
        BlockedLoader(game, "modified loader dependency");
        File.WriteAllBytes(harmony, originalHarmony);
        foreach (var path in new[] { @"Plugins\Other.dll", @"UserLibs\Dependency.dll" })
        {
            var file = Put(game, path, Shop);
            BlockedLoader(game, "shared dependency in " + path);
            File.Delete(file);
        }
        string tire = Put(game, @"Mods\TireShop.dll", Shop);
        Text(game, @"UserData\TireShop.cfg", "keep these options");
        Text(game, @"UserData\MelonPreferences.cfg", "shared options");
        Text(game, @"UserData\Loader.cfg", "[loader]\n");
        string preservedLoader = Snapshot(loader);
        AddSettings(game);
        BlockedLoader(game, "TireShop still installed");
        Remove(game, true, false);
        Check(!File.Exists(Path.Combine(game, Mod)), "mod-only removal failed");
        Check(!Directory.Exists(Path.Combine(game, Data)), "empty settings folder was left behind");
        Check(File.ReadAllBytes(tire).SequenceEqual(Shop), "TireShop changed");
        Check(File.ReadAllBytes(bootstrap).SequenceEqual(originalProxy), "shared bootstrap changed");
        Check(Snapshot(loader) == preservedLoader, "shared loader or runtime changed");
        Check(File.ReadAllText(Path.Combine(game, @"UserData\TireShop.cfg")) == "keep these options", "TireShop setting changed");
        Check(File.ReadAllText(Path.Combine(game, @"UserData\Loader.cfg")) == "[loader]\n", "shared loader setting changed");
        Console.WriteLine("PASS - Wheel Tuning removed while preserving shared loader, runtime, TireShop and settings");

        // With no remaining mods the exact official loader is removable.
        // A modified runtime must survive intact, including other original files.
        File.Delete(tire);
        Put(game, Mod, Current);
        string notes = Text(game, @"MelonLoader\Logs\26-5-10_1-2-3.log", "not a loader log");
        string custom = Put(game, Generator + @"UnityDependencies\UnityEngine.Custom.dll", Shop);
        Text(game, Generator + "Config.cfg", "[Il2CppAssemblyGenerator]\n");
        Text(runtime, @"host\fxr\6.0.36\hostfxr.dll", "custom runtime component");
        string changed = Snapshot(runtime);
        var preview = Preview(game, true, true);
        Check(Get<bool>(preview, "CanRemoveLoader"), "verified loader unavailable with modified runtime");
        Count(preview, "RuntimeCount", 0);
        Remove(game, true, true);
        Check(Snapshot(runtime) == changed, "custom runtime changed during loader cleanup");
        Check(!File.Exists(bootstrap) && !File.Exists(Path.Combine(game, Loader)), "verified loader not removed");
        Check(File.ReadAllText(Path.Combine(game, @"UserData\MelonPreferences.cfg")) == "shared options", "lost shared preferences");
        Check(File.ReadAllText(notes) == "not a loader log" && File.ReadAllBytes(custom).SequenceEqual(Shop),
              "unknown log or mismatched cache assembly was removed");
        Console.WriteLine("PASS - altered portable runtime retained intact");
    }

    static void RoundTrip()
    {
        string game = Game("fresh game");
        Text(game, @"UserData\MelonPreferences.cfg", "unrelated preferences");
        Text(game, @"UserData\other.txt", "keep");
        string pristine = Snapshot(game);
        var originalPaths = new HashSet<string>(Files(game), StringComparer.OrdinalIgnoreCase);
        long originalBytes = Files(game).Sum(f => new FileInfo(f).Length);
        if (Older != null) Put(game, Mod, Older);
        Install(game, true);
        if (Older == null) Put(game, Backup, Current);
        string backup = Directory.GetFiles(Path.Combine(game, Backups)).Single();
        Check(File.ReadAllBytes(backup).SequenceEqual(Older ?? Current), "setup did not back up previous version");
        AddSettings(game);
        Put(game, Copy, Current);
        Text(game, @"UserData\Loader.cfg", "[loader]\n");
        Text(game, @"MelonLoader\Latest.log", "[MelonLoader.Bootstrap] fixture");
        Text(game, @"MelonLoader\Logs\26-5-10_1-2-3.log", "MelonLoader v0.7.3");
        Text(game, Generator + "Config.cfg",
             "[Il2CppAssemblyGenerator]\nOldFiles = [\"TireShop.dll\", \"MethodXrefScanCache.db\"]\n");
        Put(game, @"MelonLoader\Il2CppAssemblies\TireShop.dll", Shop);
        Text(game, @"MelonLoader\Il2CppAssemblies\MethodXrefScanCache.db", "synthetic cache");
        Put(game, Generator + @"Cpp2IL\cpp2il_out\TireShop.dll", Shop);
        string full = Snapshot(game);
        var plan = Preview(game, true, true);
        Check(Snapshot(game) == full, "inspection was not read-only");
        Check(Get<bool>(plan, "CanRemoveLoader"), "loader not offered on clean setup");
        Check(!string.IsNullOrWhiteSpace(Get<string>(plan, "Summary")), "empty preview");
        Count(plan, "ModCount", 2);
        Count(plan, "DataCount", Settings.Length);
        Count(plan, "BackupCount", 1);
        Count(plan, "LoaderCount", 164);
        Count(plan, "RuntimeCount", 228);
        Count(plan, "GeneratedCount", 7);
        Count(plan, "FileCount", 164 + 228 + 2 + 1 + Settings.Length + 7);
        long expectedBytes = Files(game).Sum(f => new FileInfo(f).Length) - originalBytes;
        Check(Get<long>(plan, "TotalBytes") == expectedBytes, "preview byte count mismatch");
        bool interrupted = false;
        try
        {
            Remove(game, true, true, s => {
                if (s.Contains("Committing removal"))
                {
                    Check(!File.Exists(Path.Combine(game, Mod)), "rollback did not reach staging");
                    throw new IOException("synthetic interruption");
                }
            });
        }
        catch (IOException ex)
        {
            if (ex.Message != "synthetic interruption") throw;
            interrupted = true;
        }
        Check(interrupted, "rollback hook was not reached");
        Check(Snapshot(game) == full, "rollback did not restore every file");
        Console.WriteLine("PASS - interruption after staging restored every original file");
        string[] owned = Files(game).Where(f => !originalPaths.Contains(f)).ToArray();
        Remove(game, true, true);
        foreach (var file in owned) Check(!File.Exists(file), "left behind " + file);
        Check(Snapshot(game) == pristine, "round-trip changed original game files or left untracked files");
        foreach (var folder in new[] { Backups, Data, "MelonLoader" })
            Check(!Directory.Exists(Path.Combine(game, folder)), "empty folder left behind " + folder);
        Count(Preview(game, true, false), "FileCount", 0);
        Remove(game, true, false);
        Check(Snapshot(game) == pristine, "second removal changed the clean game");
        Console.WriteLine("PASS - real setup, preview, uninstaller, {0} owned files removed, original game byte-identical", owned.Length);
    }
}
