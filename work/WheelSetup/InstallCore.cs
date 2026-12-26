using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;

namespace WheelSetup
{
    // This is also called from a headless test host. No UI, registry changes,
    // launching the game, or writes to the player's settings belong here.
    internal static class InstallCore
    {
        private const string GameExe = "over the hill.exe";
        private const string Loader = @"MelonLoader\net6\MelonLoader.dll";
        private const string Bootstrap = "version.dll";
        private const string Runtime = @"MelonLoader\Dependencies\dotnet";
        private const string Mod = @"Mods\WheelTuning.dll";
        private const string Backups = "WheelTuning Backups";
        private static readonly Version ExpectedLoader = new Version(0, 7, 3, 0);
        private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        private static readonly Assembly Resources = typeof(InstallCore).Assembly;

        private sealed class Payload
        {
            internal readonly string Path, Hash;
            internal readonly byte[] Bytes;
            internal Payload(string path, byte[] bytes)
            {
                Path = path;
                Bytes = bytes;
                using (var data = new MemoryStream(bytes, false)) Hash = Digest(data);
            }
        }

        private sealed class Plan
        {
            internal readonly List<Payload> Files = new List<Payload>();
            internal string Root, PreviousMod;
            internal bool NeedsRuntime, NewLoader, Repair;
        }

        // Verify each embedded archive once. Its immutable contents are used
        // both for file-by-file comparisons and for the staged installation.
        private static readonly Lazy<List<Payload>> Package = new Lazy<List<Payload>>(
            delegate { return Unpack(Dependencies.LoaderResource, Dependencies.LoaderSha256, ""); });
        private static readonly Lazy<List<Payload>> Portable = new Lazy<List<Payload>>(
            delegate { return Unpack(Dependencies.RuntimeResource, Dependencies.RuntimeSha256, Runtime); });
        private static readonly Lazy<Payload> Wheel = new Lazy<Payload>(delegate {
            using (var stream = Resource("WheelTuning.dll"))
            {
                var wheel = new Payload(Mod, Bytes(stream));
                if (wheel.Hash != "5161A562E68942365853B4167E613A9AFC32F27E7E951C3A912C8582683C9727")
                    throw new InvalidDataException("The Wheel Tuning integrity check failed. Obtain a fresh installer.");
                return wheel;
            }
        });

        private static Stream Resource(string name)
        {
            Stream stream = Resources.GetManifestResourceStream(name);
            if (stream == null) throw new InvalidDataException("Installer is missing " + name + ".");
            return stream;
        }

        private static string Digest(Stream input)
        {
            using (var sha = new SHA256CryptoServiceProvider())
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        }

        private static string Digest(string path)
        {
            using (var file = File.OpenRead(path)) return Digest(file);
        }

        private static byte[] Bytes(Stream input)
        {
            using (var output = new MemoryStream()) { input.CopyTo(output); return output.ToArray(); }
        }

        private static List<Payload> Unpack(string resource, string expected, string prefix)
        {
            var files = new List<Payload>();
            var paths = new HashSet<string>(Names);
            using (var input = Resource(resource))
            {
                if (!Names.Equals(Digest(input), expected))
                    throw new InvalidDataException("The integrity check failed for " + resource + ". Obtain a fresh installer.");
                input.Position = 0;
                using (var zip = new ZipArchive(input, ZipArchiveMode.Read))
                foreach (var entry in zip.Entries)
                {
                    if (entry.Name.Length == 0) continue;
                    string path = entry.FullName.Replace('/', '\\');
                    if (Path.IsPathRooted(path) || (prefix.Length == 0 && !Names.Equals(path, Bootstrap) &&
                        !path.StartsWith(@"MelonLoader\", StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("Unexpected file in " + resource + ".");
                    foreach (string segment in path.Split('\\'))
                        if (segment.Length == 0 || segment.EndsWith(".") || segment.EndsWith(" ") ||
                            segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                            throw new InvalidDataException("Invalid file name in " + resource + ".");
                    if (!paths.Add(path)) throw new InvalidDataException("Duplicate file in " + resource + ".");
                    using (var source = entry.Open()) files.Add(new Payload(Path.Combine(prefix, path), Bytes(source)));
                }
            }
            if (prefix.Length == 0 ? !paths.Contains(Loader) || !paths.Contains(Bootstrap) : !paths.Contains("dotnet.exe"))
                throw new InvalidDataException("Incomplete package in " + resource + ".");
            return files;
        }

        private static bool X64Image(string path)
        {
            if (!File.Exists(path)) return false;
            using (var file = File.OpenRead(path))
            using (var reader = new BinaryReader(file))
            {
                if (file.Length < 64 || reader.ReadUInt16() != 0x5a4d) return false;
                file.Position = 60;
                int offset = reader.ReadInt32();
                if (offset < 64 || offset > file.Length - 6) return false;
                file.Position = offset;
                return reader.ReadUInt32() == 0x4550 && reader.ReadUInt16() == 0x8664;
            }
        }

        internal static string ValidateGame(string game)
        {
            try
            {
                if (String.IsNullOrWhiteSpace(game) || !Path.IsPathRooted(game) || !Directory.Exists(game))
                    return "Select the folder containing over the hill.exe.";
                string root = Path.GetFullPath(game);
                if (!X64Image(Path.Combine(root, GameExe)) || !X64Image(Path.Combine(root, "UnityPlayer.dll")) ||
                    !X64Image(Path.Combine(root, "GameAssembly.dll")))
                    return "Select the Windows x64 game folder containing over the hill.exe, UnityPlayer.dll and GameAssembly.dll.";
                string data = Path.Combine(root, "over the hill_Data");
                foreach (var name in new[] { "app.info", "globalgamemanagers", @"il2cpp_data\Metadata\global-metadata.dat" })
                {
                    var file = new FileInfo(Path.Combine(data, name));
                    if (!file.Exists || file.Length == 0)
                        return "The game data is incomplete. Verify the game files in Steam and try again.";
                }
                using (var reader = File.OpenText(Path.Combine(data, "app.info")))
                    if (!Names.Equals(reader.ReadLine(), "Funselektor") || !Names.Equals(reader.ReadLine(), "over the hill"))
                        return "The selected folder belongs to a different game.";
                return null;
            }
            catch (Exception e) { return "Cannot verify the selected game folder. " + e.Message; }
        }

        internal static bool IsGameRunning(string game)
        {
            string target = Path.GetFullPath(Path.Combine(game, GameExe));
            bool found = false;
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(GameExe)))
            using (process)
            {
                try { if (!process.HasExited && Names.Equals(process.MainModule.FileName, target)) found = true; }
                catch (InvalidOperationException) { } // Process exited while enumerating.
                catch (Win32Exception) { found = true; } // Cannot inspect another user's game.
            }
            return found;
        }

        private static void RequireClosed(string root)
        {
            if (IsGameRunning(root)) throw new InvalidOperationException("Close over the hill before installing Wheel Tuning.");
        }

        private static void CheckDirectory(string path)
        {
            if (File.Exists(path)) throw new IOException("A file blocks the required folder " + path + ".");
            if (Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Choose a game folder without redirected installation paths. Check " + path + ".");
        }

        // Inspect every destination component before traversing it. Neither
        // junctions nor file symlinks should redirect writes out of the game.
        private static string Target(string root, string relative)
        {
            string path = root;
            string[] parts = relative.Split('\\');
            for (int i = 0; i < parts.Length - 1; ++i)
            {
                path = Path.Combine(path, parts[i]);
                CheckDirectory(path);
            }
            path = Path.Combine(path, parts[parts.Length-1]);
            if (Directory.Exists(path) || (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
                throw new IOException("An existing path conflicts with " + relative + ". No files were replaced.");
            return path;
        }

        private static AssemblyName Identity(string path)
        {
            try { return AssemblyName.GetAssemblyName(path); }
            catch (BadImageFormatException) { return null; }
            catch (FileLoadException) { return null; }
        }

        private static void Conflict(string path)
        {
            throw new InvalidOperationException("An existing loader or different file conflicts with " + path +
                ". Preserve your files and resolve the conflict before installing.");
        }

        // A power loss may leave only some of the official files in place.
        // Only resume an otherwise unidentified tree if every path and byte is
        // accounted for. Never recurse through links or silently merge unknowns.
        private static bool OfficialSubset(string root, string folder, List<Payload> files)
        {
            var allowed = new Dictionary<string, Payload>(Names);
            var dirs = new HashSet<string>(Names);
            foreach (var item in files)
            {
                string path = Path.Combine(root, item.Path);
                allowed.Add(path, item);
                for (string dir = Path.GetDirectoryName(path); !String.IsNullOrEmpty(dir) && !Names.Equals(dir, root);
                    dir = Path.GetDirectoryName(dir)) dirs.Add(dir);
            }
            var pending = new Stack<string>();
            pending.Push(folder);
            while (pending.Count != 0)
            {
                string dir = pending.Pop();
                CheckDirectory(dir);
                foreach (string entry in Directory.GetFileSystemEntries(dir))
                {
                    var attributes = File.GetAttributes(entry);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) return false;
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if (!dirs.Contains(entry)) return false;
                        pending.Push(entry);
                    }
                    else
                    {
                        Payload item;
                        if (!allowed.TryGetValue(entry, out item) || Digest(entry) != item.Hash) return false;
                    }
                }
            }
            return true;
        }

        private static Plan Inspect(string game, IEnumerable<string> globalRoots = null)
        {
            string error = ValidateGame(game);
            if (error != null) throw new InvalidOperationException(error);
            string root = Path.GetFullPath(game).TrimEnd('\\', '/');
            CheckDirectory(root);
            RequireClosed(root);
            string managed = Target(root, Loader);
            string bootstrap = Target(root, Bootstrap);
            string loaderFolder = Path.Combine(root, "MelonLoader");
            bool existing = File.Exists(managed) || File.Exists(bootstrap);
            // An existing working canonical pair can coexist with unrelated
            // overlays. Only block competing bootstraps on a fresh loader.
            if (!File.Exists(managed) || !File.Exists(bootstrap))
                foreach (string name in new[] { "winhttp.dll", "dinput8.dll", "winmm.dll", "dxgi.dll",
                                               "doorstop_config.ini", "BepInEx" })
                    if (File.Exists(Path.Combine(root,name)) || Directory.Exists(Path.Combine(root,name))) Conflict(name);
            if (File.Exists(managed))
            {
                AssemblyName id = Identity(managed);
                if (id == null || !Names.Equals(id.Name, "MelonLoader") || id.Version != ExpectedLoader)
                    throw new InvalidOperationException("This installer supports MelonLoader 0.7.3. Check the existing MelonLoader installation.");
            }
            string runtime = Path.GetDirectoryName(Target(root, Runtime + @"\dotnet.exe"));
            if (!existing && Directory.Exists(loaderFolder) && Directory.GetFileSystemEntries(loaderFolder).Length != 0)
            {
                var expected = new List<Payload>(Package.Value);
                if (Directory.Exists(runtime)) expected.AddRange(Portable.Value);
                if (!OfficialSubset(root, loaderFolder, expected)) Conflict("the unidentified MelonLoader folder");
                existing = true;
            }

            var plan = new Plan { Root = root, NewLoader = !existing };
            Payload native = null;
            foreach (var item in Package.Value)
            {
                string target = Target(root, item.Path);
                if (File.Exists(target))
                {
                    if (Digest(target) != item.Hash) Conflict(item.Path);
                    continue;
                }
                if (existing) plan.Repair = true;
                if (Names.Equals(item.Path, Bootstrap)) native = item;
                else plan.Files.Add(item);
            }
            string mod = Target(root, Mod);
            string mods = Path.GetDirectoryName(mod);
            if (Directory.Exists(mods))
            foreach (string other in Directory.GetFiles(mods, "*.dll"))
            {
                if (Names.Equals(mod, other)) continue;
                var id = Identity(other);
                if (id != null && Names.Equals(id.Name, "WheelTuning")) Conflict(Path.GetFileName(other));
            }
            if (File.Exists(mod) && Digest(mod) != Wheel.Value.Hash)
            {
                var id = Identity(mod);
                if (id == null || !Names.Equals(id.Name, "WheelTuning")) Conflict(Mod);
                if ((File.GetAttributes(mod) & FileAttributes.ReadOnly) != 0) throw new IOException(Mod + " is read-only.");
                using (var stream = File.Open(mod, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    plan.PreviousMod = Digest(stream);
                CheckDirectory(Path.Combine(root, Backups));
            }
            bool resume = Directory.Exists(runtime) && Directory.GetFileSystemEntries(runtime).Length > 0 &&
                Portable.Value.Exists(delegate(Payload item) { return !File.Exists(Path.Combine(root, item.Path)); }) &&
                OfficialSubset(root, runtime, Portable.Value);
            plan.NeedsRuntime = !Dependencies.HasRuntime(root, globalRoots, resume) || resume;
            if (plan.NeedsRuntime)
            {
                if (!resume && Directory.Exists(runtime) && Directory.GetFileSystemEntries(runtime).Length != 0)
                    Conflict(Runtime);
                foreach (var item in Portable.Value)
                {
                    string destination = Target(root, item.Path);
                    if (!File.Exists(destination)) plan.Files.Add(item);
                    else if (!resume || Digest(destination) != item.Hash) Conflict(item.Path);
                }
            }
            if (plan.PreviousMod != null || !File.Exists(mod)) plan.Files.Add(Wheel.Value);
            // Expose the native bootstrap last on a clean or repaired install.
            if (native != null) plan.Files.Add(native);
            return plan;
        }

        internal static void Preflight(string game) { Inspect(game); }

        internal static string GetStatus(string game)
        {
            try
            {
                Plan plan = Inspect(game);
                if (plan.Files.Count == 0) return "Wheel Tuning and MelonLoader 0.7.3 are already installed.";
                string loader = plan.NewLoader ? "Install MelonLoader 0.7.3" :
                    plan.Repair ? "Complete MelonLoader 0.7.3" : "Reuse MelonLoader 0.7.3";
                return loader + (plan.NeedsRuntime ? ", add a local .NET 6 runtime" : "") +
                    (plan.PreviousMod == null ? " and install Wheel Tuning." : " and update Wheel Tuning with a backup.");
            }
            catch (Exception e) { return e.Message; }
        }

        private static void EnsureDirectory(string folder, List<string> created)
        {
            CheckDirectory(folder);
            if (Directory.Exists(folder)) return;
            EnsureDirectory(Path.GetDirectoryName(folder), created);
            Directory.CreateDirectory(folder);
            created.Add(folder);
        }

        private static void Report(Action<string> progress, string message)
        {
            if (progress != null) progress(message);
        }

        internal static void Install(string game, Action<string> progress)
        {
            InstallWithRuntimeRoots(game, progress, null);
        }

        internal static void InstallWithRuntimeRoots(string game, Action<string> progress, IEnumerable<string> globalRoots)
        {
            string key = Path.GetFullPath(game).TrimEnd('\\', '/').ToUpperInvariant();
            using (var name = new MemoryStream(System.Text.Encoding.Unicode.GetBytes(key), false))
            using (var mutex = new Mutex(false, @"Local\WheelSetup.Install." + Digest(name)))
            {
                bool acquired;
                try { acquired = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) throw new InvalidOperationException("Another Wheel Tuning installation is already running.");
                try
                {
                    Report(progress, "Checking the game and existing mods...");
                    Plan plan = Inspect(game, globalRoots);
                    if (plan.Files.Count == 0) { Report(progress, "Wheel Tuning is already installed."); return; }
                    Apply(plan, progress, globalRoots);
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private static void Apply(Plan plan, Action<string> progress, IEnumerable<string> globalRoots)
        {
            string root = plan.Root;
            string stage = Path.Combine(root, ".wheel-setup-" + Guid.NewGuid().ToString("N"));
            string backup = null;
            var staged = new List<string>();
            var created = new List<string>();
            var installed = new List<Payload>();
            Report(progress, "Preparing and verifying installation files...");
            Directory.CreateDirectory(stage);
            try
            {
                foreach (var item in plan.Files)
                {
                    string temp = Path.Combine(stage, staged.Count.ToString(CultureInfo.InvariantCulture) + ".tmp");
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        staged.Add(temp);
                        output.Write(item.Bytes, 0, item.Bytes.Length);
                    }
                    if (Digest(temp) != item.Hash) throw new IOException("Verification failed for " + item.Path + ".");
                    if (item == Wheel.Value)
                    {
                        var id = Identity(temp);
                        if (id == null || !Names.Equals(id.Name, "WheelTuning")) throw new InvalidDataException("Invalid Wheel Tuning package.");
                        if (plan.PreviousMod != null && Identity(Target(root, Mod)).Version > id.Version)
                            throw new InvalidOperationException("A newer Wheel Tuning version is already installed.");
                    }
                }
                RequireClosed(root);
                string last = null;
                for (int i = 0; i < plan.Files.Count; i++)
                {
                    Payload item = plan.Files[i];
                    string message = item.Path == Mod ? "Installing Wheel Tuning..." :
                        item.Path.StartsWith(Runtime + "\\", StringComparison.OrdinalIgnoreCase) ? "Installing the game-local .NET 6 runtime..." :
                        item.Path == Bootstrap ? "Enabling MelonLoader..." : "Installing MelonLoader 0.7.3...";
                    if (last != message) { Report(progress, message); RequireClosed(root); last = message; }
                    string path = Target(root, item.Path);
                    EnsureDirectory(Path.GetDirectoryName(path), created);
                    if (item.Path == Mod && plan.PreviousMod != null)
                    {
                        if (Digest(path) != plan.PreviousMod) throw new IOException("Wheel Tuning changed during installation.");
                        string name = "WheelTuning-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
                            + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".dll.bak";
                        backup = Target(root, Path.Combine(Backups, name));
                        EnsureDirectory(Path.GetDirectoryName(backup), created);
                        if (File.Exists(backup)) throw new IOException("The backup file already exists.");
                        File.Replace(staged[i], path, backup);
                    }
                    else File.Move(staged[i], path); // Never overwrites another installer's changes.
                    installed.Add(item);
                }
                Report(progress, "Checking installed files...");
                foreach (var item in installed)
                    if (Digest(Target(root, item.Path)) != item.Hash) throw new IOException("Installed file mismatch for " + item.Path + ".");
                if (!Dependencies.HasRuntime(root, globalRoots)) throw new InvalidOperationException("The game-local .NET runtime could not be verified.");
                Report(progress, backup == null ? "Wheel Tuning is installed." : "Wheel Tuning is updated. The previous DLL is in WheelTuning Backups.");
            }
            catch (Exception failure)
            {
                bool rollbackFailed = false;
                for (int i = installed.Count - 1; i >= 0; --i)
                {
                    var item = installed[i];
                    try
                    {
                        string path = Target(root, item.Path);
                        bool exists = File.Exists(path);
                        if (exists && Digest(path) != item.Hash) { rollbackFailed = true; continue; }
                        if (item.Path == Mod && backup != null)
                        {
                            if (exists) File.Replace(backup, path, null);
                            else File.Move(backup, path);
                        }
                        else if (exists) File.Delete(path);
                    }
                    catch { rollbackFailed = true; }
                }
                for (int i = created.Count - 1; i >= 0; --i)
                    try { Directory.Delete(created[i], false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                if (rollbackFailed)
                    throw new IOException("Installation stopped and some files could not be restored. Inspect the game folder and WheelTuning Backups. " + failure.Message, failure);
                throw;
            }
            finally
            {
                foreach (string path in staged)
                    try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                try { Directory.Delete(stage, false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
