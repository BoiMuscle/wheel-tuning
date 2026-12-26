using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using System.Linq;

namespace WheelReleases
{
    // HEAD names no executable path or URL. Derive all paths from a strict
    // three-part version, and verify the exact bytes before invoking Setup.
    internal sealed class Channel
    {
        internal const string Head = "HEAD.txt";
        internal const string Latest = "Wheel-Tuning-Latest.zip";
        internal const string Updater = "Wheel-Tuning-Update.exe";
        internal const string Publisher = "Wheel-Tuning-Publish.exe";
        internal const string Prefix = "Wheel-Tuning-";
        internal const string Setup = "-Setup.exe";
        internal const string Remove = "-Uninstall.exe";
        private const string Format = "Wheel Tuning stable v1";
        private const int Limit = 128 * 1024 * 1024;
        private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
        internal readonly Version Version;
        internal readonly byte[] Manifest;
        internal byte[] Installer, Removal;
        private readonly string[] records;
        private string Name(string suffix) { return Prefix + Version + suffix; }

        internal static void Require(bool passed, string message)
        {
            if (!passed) throw new InvalidDataException(message);
        }

        internal static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
        }

        private static string Describe(string title, byte[] data)
        {
            return title + " " + data.Length.ToString(Culture) + " " + Hash(data);
        }

        private static Version Number(string text)
        {
            Version version;
            Require(System.Version.TryParse(text, out version) && version.Build >= 0 && version.Revision == -1 &&
                    version.ToString() == text && version.Major <= 65534 && version.Minor <= 65534 && version.Build <= 65534,
                    "Expected a release version such as 1.4.0.");
            return version;
        }

        private Channel(byte[] bytes, RSACryptoServiceProvider key)
        {
            Require(bytes.Length < 4096 && bytes.All(c => c == 10 || c >= 32 && c <= 126), "Malformed release record.");
            records = Encoding.ASCII.GetString(bytes).Split('\n');
            Require(records.Length == 6 && records[0] == Format && records[5] == "", "Unsupported release format.");
            byte[] payload = Encoding.ASCII.GetBytes(string.Join("\n", records, 0, 4) + "\n");
            byte[] signature = Convert.FromBase64String(records[4]);
            Require(Convert.ToBase64String(signature) == records[4] && key.VerifyData(payload, "SHA256", signature),
                    "Publisher signature check failed. Check the shared folder and your updater.");
            Version = Number(records[1]);
            Manifest = bytes;
        }

        private static byte[] ReadBytes(Stream source, long length, int maximum)
        {
            Require(length > 0 && length <= maximum, "The update is empty or exceeds its size limit.");
            var bytes = new byte[(int)length];
            int position = 0;
            while (position < bytes.Length)
            {
                int count = source.Read(bytes, position, bytes.Length - position);
                Require(count > 0, "Incomplete update. Download the release again.");
                position += count;
            }
            Require(source.ReadByte() == -1, "The update changed while it was being read. Try again.");
            return bytes;
        }

        private static byte[] Read(string path, int max)
        {
            using (var stream = File.OpenRead(path)) return ReadBytes(stream, stream.Length, max);
        }

        private static byte[] Entry(ZipArchive archive, string name, int max)
        {
            var member = archive.GetEntry(name);
            Require(member != null && member.FullName == name, "Missing " + name + " in update.");
            using (var stream = member.Open()) return ReadBytes(stream, member.Length, max);
        }

        private static Channel ReadBundle(string file, RSACryptoServiceProvider trusted)
        {
            using (var stream = File.OpenRead(file))
            {
                Require(stream.Length > 0 && stream.Length < Limit + 16 * 1024 * 1024, "Invalid release archive size.");
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    Require(archive.Entries.Count == 3, "Unexpected release contents.");
                    var release = new Channel(Entry(archive, Head, 4096), trusted);
                    release.Installer = Entry(archive, release.Name(Setup), Limit);
                    release.Removal = Entry(archive, release.Name(Remove), 8 * 1024 * 1024);
                    Require(release.records[2] == Describe("Setup", release.Installer) &&
                            release.records[3] == Describe("Uninstall", release.Removal),
                            "Signed size or SHA-256 mismatch. Download the release again.");
                    return release;
                }
            }
        }

        private void AllowAfter(Channel last)
        {
            Require(last == null || Version > last.Version || Manifest.SequenceEqual(last.Manifest),
                    "An older or conflicting release was found. Wait for the current version or publish a higher version.");
        }

        internal static Channel Pull(string source, RSACryptoServiceProvider trusted, string lastReceipt)
        {
            Channel release;
            if (Directory.Exists(source))
            {
                string path = Path.Combine(source, Head);
                Require(File.Exists(path), "The signed HEAD.txt is missing from this release.");
                var expected = new Channel(Read(path, 4096), trusted);
                string file = Path.Combine(source, Latest);
                Require(File.Exists(file), "Version " + expected.Version + " has no release ZIP yet. Try again in a moment.");
                release = ReadBundle(file, trusted);
                Require(expected.Manifest.SequenceEqual(release.Manifest) && Read(path, 4096).SequenceEqual(expected.Manifest),
                        "The update changed while it was being downloaded. Try again.");
            }
            else release = ReadBundle(source, trusted);
            if (File.Exists(lastReceipt)) release.AllowAfter(new Channel(Read(lastReceipt, 4096), trusted));
            return release;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern bool MoveFileExW(string from, string to, uint options);

        internal static void Save(string path, byte[] bytes, bool replace)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = Path.Combine(Path.GetDirectoryName(path), ".wt-" + Guid.NewGuid().ToString("N") + ".tmp");
            bool created = false;
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    output.Write(bytes, 0, bytes.Length);
                    output.Flush();
                }
                Require(Read(temporary, bytes.Length).SequenceEqual(bytes), "Staged file verification failed.");
                if (!MoveFileExW(temporary, path, replace ? 1u : 0u))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Cannot commit " + path +
                        ". Check write access and close any open copies.");
                created = false;
            }
            finally { if (created) File.Delete(temporary); }
        }

#if PUBLISHER || FIXTURE
        internal static Version Newest(string folder)
        {
            Version best = null;
            foreach (string path in Directory.GetFiles(folder, Prefix + "*" + Setup))
            {
                string name = Path.GetFileName(path);
                if (name.Length <= Prefix.Length + Setup.Length) continue;
                Version version;
                try { version = Number(name.Substring(Prefix.Length, name.Length - Prefix.Length - Setup.Length)); }
                catch (InvalidDataException) { continue; }
                if (best == null || version > best) best = version;
            }
            Require(best != null, "Choose a local outputs folder containing a versioned Wheel Tuning Setup EXE.");
            return best;
        }

        private static byte[] Product(string folder, Version version, string suffix, int limit)
        {
            string path = Path.Combine(folder, Prefix + version + suffix);
            Require(File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0,
                    "Missing local release file " + Path.GetFileName(path));
            using (var stream = File.OpenRead(path))
            {
                var name = AssemblyName.GetAssemblyName(path);
                Require(name.Name == Path.GetFileNameWithoutExtension(path) && name.Version.ToString() == version + ".0" &&
                        name.ProcessorArchitecture == ProcessorArchitecture.Amd64, "Unexpected release name or version in " + path);
                return ReadBytes(stream, stream.Length, limit);
            }
        }

        private static void Pack(ZipArchive archive, string name, byte[] bytes)
        {
            var member = archive.CreateEntry(name, CompressionLevel.NoCompression);
            member.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using (var output = member.Open()) output.Write(bytes, 0, bytes.Length);
        }

        private byte[] Pack()
        {
            using (var stream = new MemoryStream())
            {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
                {
                    Pack(archive, Head, Manifest);
                    Pack(archive, Name(Setup), Installer);
                    Pack(archive, Name(Remove), Removal);
                }
                return stream.ToArray();
            }
        }

        internal static Channel Publish(string folder, string root, Version version, RSACryptoServiceProvider signer,
                                        byte[] trustedUpdater, Action<string> report)
        {
            Require(Directory.Exists(root), "Select an existing private release folder.");
            Require(!String.Equals(Path.GetFullPath(root).TrimEnd('\\'), Path.GetFullPath(folder).TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase), "Keep your private outputs separate from the release folder.");
            report("Checking the two local release files...");
            byte[] setup = Product(folder, version, Setup, Limit);
            byte[] remove = Product(folder, version, Remove, 8 * 1024 * 1024);
            string text = Format + "\n" + version + "\n" + Describe("Setup", setup) + "\n" + Describe("Uninstall", remove) + "\n";
            byte[] signature = signer.SignData(Encoding.ASCII.GetBytes(text), "SHA256");
            var release = new Channel(Encoding.ASCII.GetBytes(text + Convert.ToBase64String(signature) + "\n"), signer);
            release.Installer = setup;
            release.Removal = remove;
            string head = Path.Combine(root, Head), latest = Path.Combine(root, Latest);
            string updater = Path.Combine(root, Updater);
            var previous = File.Exists(head) ? new Channel(Read(head, 4096), signer) : null;
            release.AllowAfter(previous);
            if (File.Exists(updater)) Require(Read(updater, 8 * 1024 * 1024).SequenceEqual(trustedUpdater),
                "The existing updater differs. Use the original trusted updater or a new channel.");
            if (File.Exists(latest)) release.AllowAfter(ReadBundle(latest, signer));
            report("Writing and verifying version " + version + "...");
            if (!File.Exists(updater)) Save(updater, trustedUpdater, false);
            if (!File.Exists(latest) || !ReadBundle(latest, signer).Manifest.SequenceEqual(release.Manifest))
                Save(latest, release.Pack(), true);
            Require(ReadBundle(latest, signer).Manifest.SequenceEqual(release.Manifest), "Latest ZIP verification failed.");
            report("Committing HEAD last...");
            if (previous != null)
                Require(Read(head, 4096).SequenceEqual(previous.Manifest), "HEAD changed concurrently. Try again.");
            if (previous == null || !previous.Manifest.SequenceEqual(release.Manifest))
                Save(head, release.Manifest, previous != null);
            Require(Read(head, 4096).SequenceEqual(release.Manifest), "HEAD verification failed.");
            return release;
        }
#endif

#if !PUBLISHER || FIXTURE
        internal void Install(string game, string lastReceipt, Action<string> report)
        {
            Require(!String.IsNullOrWhiteSpace(game) && Path.IsPathRooted(game), "Choose the over the hill game folder.");
            string path = Path.Combine(game, "Mods", "WheelTuning.dll");
            if (File.Exists(path))
            {
                var old = AssemblyName.GetAssemblyName(path);
                Require(old.Name == "WheelTuning" && old.Version <= new Version(Version + ".0"),
                        "A newer or different mod is installed. The updater will leave it alone.");
            }
            // Only the pinned publisher's authenticated, in-memory bytes reach
            // this point. No extracted executable is launched from disk.
            var setup = Assembly.Load(Installer);
            Require(setup.GetName().Name == Prefix + Version + "-Setup" && setup.GetName().Version.ToString() == Version + ".0",
                    "The signed setup does not match the requested version.");
            var core = setup.GetType("WheelSetup.InstallCore", true);
            var install = core.GetMethod("Install", BindingFlags.NonPublic | BindingFlags.Static, null,
                                         new[] { typeof(string), typeof(Action<string>) }, null);
            Require(install != null, "This release needs a newer updater from the publisher.");
            byte[] expected;
            using (var stream = setup.GetManifestResourceStream("WheelTuning.dll"))
                expected = ReadBytes(stream, stream.Length, 8 * 1024 * 1024);
            try { install.Invoke(null, new object[] { game, report }); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
            Require(Read(path, 8 * 1024 * 1024).SequenceEqual(expected), "The installed mod did not pass verification.");
            try
            {
                Save(lastReceipt, Manifest, true);
                Save(Path.Combine(Path.GetDirectoryName(lastReceipt), Prefix + "Uninstall.exe"), Removal, true);
            }
            catch (Exception ex)
            {
                throw new IOException("Installed " + Version + ", but could not cache its receipt or uninstaller. " + ex.Message, ex);
            }
        }
#endif
    }
}
