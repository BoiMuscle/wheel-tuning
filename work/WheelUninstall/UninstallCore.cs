using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace WheelSetup
{
    internal static class UninstallCore
    {
        private const string CatalogHash = "0901C2EDA2C10265BDB1F8BC3CF7CA42143399FC98B8CC524E8ACC42D14C2978";
        private const string Loader = @"MelonLoader\net6\MelonLoader.dll";
        private const string Native = "version.dll";
        private const string Runtime = @"MelonLoader\Dependencies\dotnet";
        private const string Generator = @"MelonLoader\Dependencies\Il2CppAssemblyGenerator";
        private const string Preferences = @"UserData\WheelTuning";
        private const string Backups = "WheelTuning Backups";
        private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        private const RegexOptions Pattern = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex BackupName = new Regex(@"^WheelTuning-\d{8}-\d{6}-[a-f0-9]{8}\.dll\.bak$", Pattern);
        private static readonly Regex DataName = new Regex(
            @"^(?:(?:presets|presets-v3-[a-f0-9]{64})\.json(?:\.pending)?|(?:presets-v3-legacy-owner|traction-percent)\.txt)(?:\.[a-f0-9]{32}\.tmp)?$", Pattern);
        private static readonly Regex LogName = new Regex(@"^\d{2}-\d{1,2}-\d{1,2}_\d{1,2}-\d{1,2}-\d{1,2}\.log$", Pattern);
        private static readonly Lazy<Dictionary<string, string>> Catalog =
            new Lazy<Dictionary<string, string>>(ReadCatalog);

        static UninstallCore()
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        }

        // Long Steam library names can push the deepest generated assemblies
        // beyond MAX_PATH even though the game root itself is fairly short.
        private static string Disk(string path)
        {
            if (path.Length < 240 || path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            return path.StartsWith(@"\\", StringComparison.Ordinal) ?
                @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;
        }

        // Older Framework hosts can cache their MAX_PATH policy before
        // Main runs. Pass long file paths directly to the Unicode APIs.
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, uint share,
            IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern bool MoveFileW(string source, string target);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern bool RemoveDirectoryW(string path);

        private static FileStream OpenRead(string path)
        {
            if (path.Length < 240) return File.OpenRead(path);
            var handle = CreateFileW(Disk(path), 0x80000000, 1, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new IOException("Cannot read " + path + ". " + new Win32Exception(error).Message);
            }
            try { return new FileStream(handle, FileAccess.Read); }
            catch { handle.Dispose(); throw; }
        }

        private static void Move(string source, string destination)
        {
            if (!MoveFileW(Disk(source), Disk(destination)))
                throw new IOException("Cannot move " + source + ". " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
        }

        internal sealed class Preview
        {
            public int FileCount { get; internal set; }
            public int ModCount { get; internal set; }
            public int BackupCount { get; internal set; }
            public int DataCount { get; internal set; }
            public int LoaderCount { get; internal set; }
            public int RuntimeCount { get; internal set; }
            public int GeneratedCount { get; internal set; }
            public long TotalBytes { get; internal set; }
            public string Summary { get; internal set; }
            public bool CanRemoveLoader { get; internal set; }
            public string LoaderNote { get; internal set; }
        }

        private enum Kind { Mod, Backup, Data, Loader, Runtime, Generated }
        private sealed class Candidate
        {
            internal string Relative, Hash;
            internal long Length;
            internal Kind Kind;
        }

        private sealed class Plan
        {
            internal readonly List<Candidate> Files = new List<Candidate>();
            internal readonly Preview Result = new Preview();
            internal string Root;
            internal bool LoaderBlocked;
            internal void Add(string relative, Kind kind, string digest)
            {
                string path = Path.Combine(Root, relative);
                using (var stream = OpenRead(path))
                    Files.Add(new Candidate { Relative = relative, Hash = digest ?? Hash(stream),
                        Kind = kind, Length = stream.Length });
            }
        }

        private static string Hash(Stream stream)
        {
            using (var sha = new SHA256CryptoServiceProvider())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        private static string Hash(string path)
        {
            using (var stream = OpenRead(path)) return Hash(stream);
        }

        private static Dictionary<string, string> ReadCatalog()
        {
            var result = new Dictionary<string,string>(Names);
            int localRuntime = 0;
            using (var stream = typeof(UninstallCore).Assembly.GetManifestResourceStream("WheelPayload.tsv"))
            {
                if (stream == null || Hash(stream) != CatalogHash)
                    throw new InvalidDataException("The uninstaller file list failed its integrity check.");
                stream.Position = 0;
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string[] pair = line.Split('\t');
                        if (pair.Length != 2 || !Regex.IsMatch(pair[0], "^[A-F0-9]{64}$") ||
                            !(pair[1] == Native || pair[1].StartsWith(@"MelonLoader\", StringComparison.Ordinal)) ||
                            pair[1].Contains("..") || pair[1].IndexOfAny(new[] { ':', '/' }) >= 0)
                            throw new InvalidDataException("Invalid uninstaller file list.");
                        if (IsRuntime(pair[1])) localRuntime++;
                        result.Add(pair[1], pair[0]);
                    }
                }
            }
            if (result.Count != 392 || localRuntime != 228 || !result.ContainsKey(Loader) || !result.ContainsKey(Native))
                throw new InvalidDataException("Incomplete uninstaller file list.");
            return result;
        }

        private static bool IsRuntime(string relative)
        {
            return relative.StartsWith(Runtime + "\\", StringComparison.OrdinalIgnoreCase);
        }

        // Read the attributes of the link itself, including dangling Windows
        // links. File.Exists / Directory.Exists alone can hide these cases.
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern uint GetFileAttributesW(string fileName);

        private static FileAttributes? Attributes(string path)
        {
            uint flags = GetFileAttributesW(Disk(path));
            if (flags == UInt32.MaxValue)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == 2 || error == 3) return null;
                throw new IOException("Cannot inspect " + path + ". " + new Win32Exception(error).Message);
            }
            if ((flags & (uint)FileAttributes.ReparsePoint) != 0)
                throw new IOException("A link or redirected folder blocks safe removal. Check " + path + ".");
            return (FileAttributes)flags;
        }

        private static void CheckRoot(string path)
        {
            var parent = Directory.GetParent(path);
            if (parent != null) CheckRoot(parent.FullName);
            var attr = Attributes(path);
            if (!attr.HasValue || (attr.Value & FileAttributes.Directory) == 0)
                throw new DirectoryNotFoundException("Choose the folder containing over the hill.exe.");
        }

        // This helper is only called with a constant, a pinned catalog name,
        // or a name from a checked, direct-child directory enumeration.
        private static bool Exists(string root, string relative, bool directory)
        {
            string path = root;
            string[] parts = relative.Split('\\');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part.Length == 0 || part == "." || part == ".." || part.EndsWith(".") || part.EndsWith(" ") ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new IOException("Unsafe installation path.");
                path = Path.Combine(path, part);
                var attr = Attributes(path);
                if (!attr.HasValue) return false;
                if (((attr.Value & FileAttributes.Directory) != 0) != (directory || i < parts.Length - 1))
                    throw new IOException("Unexpected file or directory at " + path + ".");
            }
            return true;
        }

        private static IEnumerable<string> Files(string root, string directory, bool nested)
        {
            if (!Exists(root, directory, true)) yield break;
            var pending = new Stack<string>();
            pending.Push(directory);
            while (pending.Count != 0)
            {
                string parent = pending.Pop();
                foreach (string path in Directory.EnumerateFileSystemEntries(Path.Combine(root, parent)))
                {
                    string relative = Path.Combine(parent, Path.GetFileName(path));
                    var attr = Attributes(path);
                    if (!attr.HasValue) throw new IOException("A file changed during the scan. Try again.");
                    if ((attr.Value & FileAttributes.Directory) == 0) yield return relative;
                    else if (nested) pending.Push(relative);
                }
            }
        }

        // The desktop CLR's AssemblyName API rejects extended filenames.
        // Give it a fresh, short-lived path when needed. Only the manifest
        // is read. No assembly gets loaded into the current application.
        private static string AssemblyId(string path)
        {
            try
            {
                if (path.Length >= 240 && Environment.Version.Major == 4)
                {
                    string temp = Path.Combine(Path.GetTempPath(), "wt-" + Guid.NewGuid().ToString("N") + ".tmp");
                    bool created = false;
                    try
                    {
                        using (var source = OpenRead(path))
                        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            created = true;
                            source.CopyTo(output);
                        }
                        return AssemblyName.GetAssemblyName(temp).Name;
                    }
                    finally { if (created) File.Delete(temp); }
                }
                return AssemblyName.GetAssemblyName(path).Name;
            }
            catch (BadImageFormatException) { return null; }
            catch (FileLoadException) { return null; }
        }

        private static string FindMods(Plan plan, string directory)
        {
            string shared = null;
            foreach (string relative in Files(plan.Root, directory, true))
            {
                string ext = Path.GetExtension(relative);
                if (!Names.Equals(ext, ".dll") && !Names.Equals(ext, ".exe") && !Names.Equals(ext, ".asi")) continue;
                if (Names.Equals(ext, ".dll") && Names.Equals(AssemblyId(Path.Combine(plan.Root, relative)), "WheelTuning"))
                    plan.Add(relative, Kind.Mod, null);
                else if (shared == null) shared = relative;
            }
            return shared;
        }

        private static Plan Build(string game, bool removeData, bool removeLoader)
        {
            if (String.IsNullOrWhiteSpace(game) || !Path.IsPathRooted(game))
                throw new ArgumentException("Choose the over the hill game folder.");
            string root = Path.GetFullPath(game).TrimEnd('\\', '/');
            CheckRoot(root);
            foreach (string file in new[] { "over the hill.exe", "UnityPlayer.dll", "GameAssembly.dll",
                @"over the hill_Data\app.info", @"over the hill_Data\globalgamemanagers",
                @"over the hill_Data\il2cpp_data\Metadata\global-metadata.dat" })
                Exists(root, file, false);
            string reason = InstallCore.ValidateGame(root);
            if (reason != null) throw new InvalidOperationException(reason);
            Closed(root);
            var plan = new Plan { Root = root };
            string shared = null;
            foreach (string dir in new[] { "Mods", "Plugins", "UserLibs" })
            {
                string other = FindMods(plan, dir);
                if (shared == null) shared = other;
            }
            foreach (string path in Files(root, Backups, false))
                if (BackupName.IsMatch(Path.GetFileName(path)) && Names.Equals(AssemblyId(Path.Combine(root, path)), "WheelTuning"))
                    plan.Add(path, Kind.Backup, null);
            if (removeData)
                foreach (string path in Files(root, Preferences, false))
                    if (DataName.IsMatch(Path.GetFileName(path))) plan.Add(path, Kind.Data, null);

            // A blocked loader option must not prevent a mod-only removal.
            int ownCount = plan.Files.Count;
            try { LoaderFiles(plan, shared, removeLoader); }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)) throw;
                plan.Files.RemoveRange(ownCount, plan.Files.Count - ownCount);
                plan.LoaderBlocked = true;
                plan.Result.CanRemoveLoader = false;
                plan.Result.LoaderNote = ex.Message;
            }
            Preview view = plan.Result;
            foreach (var file in plan.Files)
            {
                view.TotalBytes += file.Length;
                switch (file.Kind)
                {
                    case Kind.Mod: view.ModCount++; break;
                    case Kind.Backup: view.BackupCount++; break;
                    case Kind.Data: view.DataCount++; break;
                    case Kind.Loader: view.LoaderCount++; break;
                    case Kind.Runtime: view.RuntimeCount++; break;
                    case Kind.Generated: view.GeneratedCount++; break;
                }
            }
            view.FileCount = plan.Files.Count;
            var parts = new List<string>();
            Count(parts, view.ModCount, "mod DLL");
            Count(parts, view.BackupCount, "backup");
            Count(parts, view.DataCount, "preset file");
            Count(parts, view.LoaderCount, "loader file");
            Count(parts, view.GeneratedCount, "loader cache, log or configuration file");
            Count(parts, view.RuntimeCount, "local runtime file");
            view.Summary = parts.Count == 0 ? "No matching files to remove." : String.Join(", ", parts.ToArray()) + ".";
            return plan;
        }

        private static void Count(List<string> parts, int count, string label)
        {
            if (count > 0) parts.Add(count + " " + label + (count == 1 ? "" : "s"));
        }

        private static void LoaderFiles(Plan plan, string shared, bool include)
        {
            string root = plan.Root;
            bool native = Exists(root, Native, false);
            bool managed = Exists(root, Loader, false);
            if (!native && !managed && !Exists(root, "MelonLoader", true))
            {
                plan.Result.LoaderNote = "MelonLoader was not found.";
                return;
            }
            if (shared != null)
                throw new IOException("Keep MelonLoader for " + shared + " and any other installed mods.");
            if (!native || !managed)
                throw new IOException("The standard MelonLoader files are missing. The loader will be kept.");
            foreach (string proxy in new[] { "winhttp.dll", "dinput8.dll", "winmm.dll", "dxgi.dll", "doorstop_config.ini", "BepInEx" })
                if (Attributes(Path.Combine(root, proxy)).HasValue)
                    throw new IOException("Another loader or overlay may use " + proxy + ". Keep MelonLoader.");
            var catalog = Catalog.Value;
            foreach (var row in catalog)
            {
                if (IsRuntime(row.Key) || !Exists(root, row.Key, false)) continue;
                if (Hash(Path.Combine(root, row.Key)) != row.Value)
                    throw new IOException("The installed " + row.Key + " differs from MelonLoader 0.7.3. Keep the loader.");
                if (include) plan.Add(row.Key, Kind.Loader, row.Value);
            }
            // Only an exact self-contained copy qualifies. Never take shared
            // files from a locally upgraded, mixed or independently used runtime.
            bool present = false, exact = true;
            var portable = new List<string>();
            foreach (string file in Files(root, Runtime, true))
            {
                present = true;
                string digest;
                if (!catalog.TryGetValue(file, out digest) || Hash(Path.Combine(root, file)) != digest)
                { exact = false; break; }
                portable.Add(file);
            }
            exact &= portable.Count == 228;
            if (include)
            {
                if (exact) foreach (string path in portable) plan.Add(path, Kind.Runtime, catalog[path]);
                GeneratedFiles(plan);
            }
            plan.Result.CanRemoveLoader = true;
            plan.Result.LoaderNote = "Verified MelonLoader 0.7.3." + (exact ? " Includes the bundled local .NET 6 runtime." :
                present ? " The unrecognized local runtime will be kept." : "");
        }

        private static string Prefix(string path, int limit)
        {
            using (var reader = new StreamReader(OpenRead(path), Encoding.UTF8, true))
            {
                var text = new char[limit];
                return new string(text, 0, reader.ReadBlock(text, 0, text.Length));
            }
        }

        private static void GeneratedFiles(Plan plan)
        {
            string root = plan.Root;
            const string settings = @"UserData\Loader.cfg";
            if (Exists(root, settings, false) && Prefix(Path.Combine(root, settings), 256).TrimStart().StartsWith("[loader]", StringComparison.OrdinalIgnoreCase))
                plan.Add(settings, Kind.Generated, null);
            const string latest = @"MelonLoader\Latest.log";
            if (Exists(root, latest, false)) LogFile(plan, latest);
            foreach (string file in Files(root, @"MelonLoader\Logs", false))
                if (LogName.IsMatch(Path.GetFileName(file))) LogFile(plan, file);

            const string config = Generator + @"\Config.cfg";
            if (!Exists(root, config, false)) return;
            string metadata = Prefix(Path.Combine(root, config), 131072);
            if (!metadata.TrimStart().StartsWith("[Il2CppAssemblyGenerator]", StringComparison.Ordinal)) return;
            plan.Add(config, Kind.Generated, null);
            // The generator's OldFiles list records its exact output names.
            // Match only files enumerated inside the two designated caches.
            // No path read from this configuration is ever opened directly.
            var names = new HashSet<string>(Names);
            var old = Regex.Match(metadata, @"(?m)^OldFiles\s*=\s*\[([^\]]*)\]");
            foreach (Match m in Regex.Matches(old.Groups[1].Value, "\"([A-Za-z0-9_.()-]+\\.(?:dll|db))\""))
                names.Add(m.Groups[1].Value);
            foreach (string file in Files(root, @"MelonLoader\Il2CppAssemblies", false))
            {
                string name = Path.GetFileName(file);
                if (names.Contains(name) && (name == "MethodAddressToToken.db" || name == "MethodXrefScanCache.db" || MatchingDll(root, file)))
                    plan.Add(file, Kind.Generated, null);
            }
            foreach (string file in Files(root, Generator + @"\Cpp2IL\cpp2il_out", false))
            {
                string name = Path.GetFileName(file);
                if ((names.Contains(name) || names.Contains("Il2Cpp" + name)) && MatchingDll(root, file))
                    plan.Add(file, Kind.Generated, null);
            }
            foreach (string file in Files(root, Generator + @"\UnityDependencies", false))
                if (Path.GetFileName(file).StartsWith("UnityEngine.", StringComparison.Ordinal) && MatchingDll(root, file))
                    plan.Add(file, Kind.Generated, null);
            VerifiedTool(plan, Generator + @"\Cpp2IL\Cpp2IL.exe", "663FB432433B4371FD1EE0EBC321A8FFF2A9AAC5AC4230C843F9E03DDEE4E04C");
            VerifiedTool(plan, Generator + @"\Cpp2IL\Plugins\Cpp2IL.Plugin.StrippedCodeRegSupport.dll",
                "2CC4F8C66541F18B4DAED5410149EE7859C3190454D30BDA5CCD0895D2989EE6");
        }

        private static bool MatchingDll(string root, string file)
        {
            return Names.Equals(Path.GetExtension(file), ".dll") &&
                Names.Equals(AssemblyId(Path.Combine(root, file)), Path.GetFileNameWithoutExtension(file));
        }

        private static void VerifiedTool(Plan plan, string file, string hash)
        {
            if (Exists(plan.Root, file, false) && Hash(Path.Combine(plan.Root, file)) == hash)
                plan.Add(file, Kind.Generated, hash);
        }

        private static void LogFile(Plan plan, string file)
        {
            string header = Prefix(Path.Combine(plan.Root, file), 4096);
            if (header.Contains("MelonLoader v0.7.3") || header.Contains("[MelonLoader.Bootstrap]"))
                plan.Add(file, Kind.Generated, null);
        }

        internal static Preview Inspect(string game, bool removeData, bool removeLoader)
        {
            return Build(game, removeData, removeLoader).Result;
        }

        private static void Closed(string root)
        {
            if (InstallCore.IsGameRunning(root)) throw new InvalidOperationException("Close over the hill before uninstalling.");
        }

        internal static void Remove(string game, bool removeData, bool removeLoader, Action<string> progress)
        {
            if (progress == null) progress = delegate { };
            string key = Path.GetFullPath(game).TrimEnd('\\','/').ToUpperInvariant();
            using (var name = new MemoryStream(Encoding.Unicode.GetBytes(key), false))
            using (var mutex = new Mutex(false, @"Local\WheelSetup.Install." + Hash(name)))
            {
                bool locked;
                try { locked = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { locked = true; }
                if (!locked) throw new InvalidOperationException("Another Wheel Tuning setup is already running.");
                try
                {
                    progress("Checking files and installed mods...");
                    Plan plan = Build(game, removeData, removeLoader);
                    if (removeLoader && plan.LoaderBlocked) throw new InvalidOperationException(plan.Result.LoaderNote);
                    if (plan.Files.Count == 0) { progress("No matching files to remove."); return; }
                    Execute(plan, progress);
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private static string Staged(string folder, int index)
        {
            return Path.Combine(folder, index.ToString("D4", CultureInfo.InvariantCulture) + ".tmp");
        }

        private static void Execute(Plan plan, Action<string> progress)
        {
            string root = plan.Root;
            string stage = Path.Combine(root, ".wheel-remove-" + Guid.NewGuid().ToString("N"));
            string inventory = Path.Combine(stage, "files.tsv");
            int moved = 0;
            // Ensure the bootstrap leaves first and returns last on rollback.
            int bootstrap = plan.Files.FindIndex(delegate(Candidate file) { return Names.Equals(file.Relative, Native); });
            if (bootstrap > 0)
            {
                var first = plan.Files[bootstrap];
                plan.Files.RemoveAt(bootstrap);
                plan.Files.Insert(0, first);
            }
            progress("Preparing " + plan.Files.Count + " files for removal...");
            CheckRoot(root);
            Closed(root);
            if (Attributes(stage).HasValue) throw new IOException("The temporary folder already exists.");
            Directory.CreateDirectory(stage);
            try
            {
                CheckRoot(stage);
                // Keep a human-readable index in case Windows exits unexpectedly
                // or another process blocks a move back to the original path.
                using (var output = new FileStream(inventory, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(output, new UTF8Encoding(false)))
                {
                    for (int i = 0; i < plan.Files.Count; i++)
                        writer.WriteLine(Path.GetFileName(Staged(stage, i)) + "\t" + plan.Files[i].Relative);
                }
                foreach (var file in plan.Files)
                {
                    string path = Path.Combine(root, file.Relative);
                    if (!Exists(root, file.Relative, false) || Hash(path) != file.Hash)
                        throw new IOException("A file changed during removal. Check " + file.Relative + " and try again.");
                    if ((Attributes(path).Value & FileAttributes.ReadOnly) != 0)
                        throw new IOException(file.Relative + " is read-only.");
                    if (!Attributes(stage).HasValue) throw new IOException("The temporary folder was removed.");
                    Move(path, Staged(stage, moved));
                    moved++;
                }
                // No deletes until every candidate has been moved successfully.
                progress("Committing removal...");
                CheckRoot(stage);
                Closed(root);
                for (int i = 0; i < moved; i++)
                {
                    string path = Staged(stage, i);
                    if (!Attributes(path).HasValue || Hash(path) != plan.Files[i].Hash)
                        throw new IOException("The temporary file set changed during removal.");
                }
            }
            catch (Exception error)
            {
                bool restored = true;
                for (int i = moved - 1; i >= 0; --i)
                {
                    try
                    {
                        CheckRoot(stage);
                        string source = Staged(stage, i);
                        var file = plan.Files[i];
                        if (!Attributes(source).HasValue || Hash(source) != file.Hash || Exists(root, file.Relative, false))
                        { restored = false; continue; }
                        Move(source, Path.Combine(root, file.Relative));
                    }
                    catch { restored = false; }
                }
                if (!restored)
                    throw new IOException("Some files could not be restored. The remaining originals and their index are in " + stage + ".", error);
                CleanStage(stage, inventory);
                throw;
            }

            // The installation is now detached. Only our own indexed files
            // are deleted. Never recursively erase any installation folder.
            try
            {
                for (int i = 0; i < moved; i++)
                {
                    string path = Staged(stage, i);
                    if (Attributes(path).HasValue) File.Delete(path);
                }
                CleanStage(stage, inventory);
            }
            catch (Exception error)
            {
                throw new IOException("Removal finished, but Windows could not clear the temporary copies in " + stage + ".", error);
            }
            PruneEmptyFolders(plan);
        }

        private static void CleanStage(string stage, string inventory)
        {
            CheckRoot(stage);
            if (Attributes(inventory).HasValue) File.Delete(inventory);
            Directory.Delete(stage, false);
        }

        private static void PruneEmptyFolders(Plan plan)
        {
            var dirs = new HashSet<string>(Names);
            foreach (var file in plan.Files)
            {
                string folder = Path.GetDirectoryName(file.Relative);
                while (!String.IsNullOrEmpty(folder))
                {
                    if (Names.Equals(folder, Preferences) || Names.Equals(folder, Backups) ||
                        Names.Equals(folder, "MelonLoader") || folder.StartsWith(@"MelonLoader\", StringComparison.OrdinalIgnoreCase))
                        dirs.Add(folder);
                    folder = Path.GetDirectoryName(folder);
                }
            }
            if (plan.Result.GeneratedCount > 0) dirs.Add(Generator + @"\Il2CppInterop");
            var ordered = new List<string>(dirs);
            ordered.Sort(delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
            foreach (string folder in ordered)
            {
                try
                {
                    if (Exists(plan.Root, folder, true)) RemoveDirectoryW(Disk(Path.Combine(plan.Root, folder)));
                }
                catch (IOException) { } // Unrelated files and non-empty folders stay.
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
