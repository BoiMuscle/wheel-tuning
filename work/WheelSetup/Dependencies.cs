using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace WheelSetup
{
    internal static class Dependencies
    {
        internal const string LoaderResource = "MelonLoader.x64.zip";
        internal const string LoaderVersion = "0.7.3";
        internal const string LoaderSha256 = "5B2B2F3D1CD42B59EC886C5BDC2663EDAE87A0097A4F4A8F58C0965A99DDA416";
        internal const string RuntimeResource = "dotnet-runtime-win-x64.zip";
        internal const string RuntimeVersion = "6.0.36";
        internal const string RuntimeSha256 = "C077CCC342C5571CEB7A3C06D1DFBC99B989ED5A6E0F3A0B0B450531C1259615";

        // The 0.7.3 bootstrap looks for a configured override first, then the
        // game's portable folders, then nethost. Never execute an unknown DLL,
        // dotnet.exe, or an installer to test runtime availability.
        internal static bool HasRuntime(string game)
        {
            return HasRuntime(game, null);
        }

        // Explicit roots allow deterministic tests with no installed runtime.
        internal static bool HasRuntime(string game, IEnumerable<string> globalRoots)
        {
            return HasRuntime(game, globalRoots, false);
        }

        // The installer may verify and resume its own partial portable tree.
        // Higher-priority custom and game-root installations still win.
        internal static bool HasRuntime(string game, IEnumerable<string> globalRoots, bool skipPortable)
        {
            if (string.IsNullOrWhiteSpace(game)) throw new ArgumentException("Choose the game folder.");
            string root = Path.GetFullPath(game);
            string custom = OverrideRoot(Path.Combine(root, "UserData", "Loader.cfg"));
            if (custom != null && LocalRuntime(custom, true)) return true;
            if (LocalRuntime(Path.Combine(root, "dotnet"), false)) return true;
            if (!skipPortable && LocalRuntime(Path.Combine(root, "MelonLoader", "Dependencies", "dotnet"), false)) return true;
            if (globalRoots == null) return SystemRuntime();
            foreach (string location in globalRoots)
                if (AbsoluteLocalPath(location) && CheckSystem(location)) return true;
            return false;
        }

        private static string OverrideRoot(string config)
        {
            if (!File.Exists(config)) return null;
            foreach (string row in File.ReadLines(config))
            {
                int eq = row.IndexOf('=');
                if (eq < 0 || !string.Equals(row.Substring(0, eq).Trim(), "hostfxr_path_override",
                    StringComparison.OrdinalIgnoreCase)) continue;
                string value = row.Substring(eq + 1).Trim();
                if (value.Length == 0) continue;
                if (value[0] == '"' || value[0] == '\'')
                {
                    int end = value.IndexOf(value[0], 1);
                    if (end < 0) throw new InvalidOperationException("Check the hostfxr_path_override entry in Loader.cfg.");
                    bool basic = value[0] == '"';
                    value = value.Substring(1, end - 1);
                    if (basic) value = value.Replace(@"\\", @"\");
                }
                if (string.IsNullOrWhiteSpace(value)) return null;
                if (!AbsoluteLocalPath(value)) throw new InvalidOperationException(
                    "MelonLoader has a custom runtime path in Loader.cfg. Check that it points to a local x64 .NET 6 folder.");
                string path = Path.GetFullPath(value);
                if (string.Equals(Path.GetFileName(path), "hostfxr.dll", StringComparison.OrdinalIgnoreCase))
                {
                    if (!File.Exists(path)) throw Broken(path);
                    // <runtime>/host/fxr/<version>/hostfxr.dll
                    for (int i = 0; i < 4; i++)
                    {
                        path = Path.GetDirectoryName(path);
                        if (string.IsNullOrEmpty(path)) throw Broken(value);
                    }
                }
                return path;
            }
            return null;
        }

        private static bool AbsoluteLocalPath(string path)
        {
            return !string.IsNullOrWhiteSpace(path) && path.Length > 2 && char.IsLetter(path[0])
                && path[1] == ':' && (path[2] == '\\' || path[2] == '/');
        }

        private static InvalidOperationException Broken(string path)
        {
            return new InvalidOperationException("MelonLoader found an incomplete or incompatible local runtime at " +
                path + ". Repair the x64 .NET 6 runtime there, then run setup again.");
        }

        private static bool LocalRuntime(string root, bool configured)
        {
            if (File.Exists(root)) throw Broken(root);
            if (!Directory.Exists(root))
            {
                if (configured) throw Broken(root);
                return false;
            }
            if (!configured && Directory.GetFileSystemEntries(root).Length == 0) return false;
            if (!Compatible(root)) throw Broken(root);
            return true;
        }

        private static bool SystemRuntime()
        {
            // An unusable global installation can be left alone because the
            // loader tries its game-local copy before consulting nethost.
            foreach (string variable in new[] { "DOTNET_ROOT_X64", "DOTNET_ROOT" })
            {
                string root = Environment.GetEnvironmentVariable(variable);
                if (AbsoluteLocalPath(root) && Directory.Exists(root)) return CheckSystem(root);
            }
            foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var key = machine.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64"))
                    {
                        var path = key == null ? null : key.GetValue("InstallLocation") as string;
                        if (AbsoluteLocalPath(path) && Directory.Exists(path)) return CheckSystem(path);
                    }
                }
                catch (SecurityException) { }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
            var programFiles = Environment.GetEnvironmentVariable("ProgramW6432");
            if (string.IsNullOrEmpty(programFiles)) programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            return AbsoluteLocalPath(programFiles) && CheckSystem(Path.Combine(programFiles, "dotnet"));
        }

        private static bool CheckSystem(string root)
        {
            try { return Compatible(root); }
            catch (SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (IOException) { return false; }
            catch (ArgumentException) { return false; }
        }

        private static bool Compatible(string root)
        {
            string hosts = Path.Combine(root, "host", "fxr");
            string frameworks = Path.Combine(root, "shared", "Microsoft.NETCore.App");
            if (!Directory.Exists(hosts) || !Directory.Exists(frameworks)) return false;
            bool nativeHost = false;
            foreach (string folder in Directory.GetDirectories(hosts))
            {
                Version version;
                if (Version.TryParse(Path.GetFileName(folder), out version) && version.Major >= 6
                    && X64(Path.Combine(folder, "hostfxr.dll"))) { nativeHost = true; break; }
            }
            if (!nativeHost) return false;
            Version newest = null;
            string selected = null;
            foreach (string folder in Directory.GetDirectories(frameworks))
            {
                Version version;
                if (!Version.TryParse(Path.GetFileName(folder), out version)
                    || version.Major != 6 || version.Minor != 0 || version.Build < 0) continue;
                if (newest == null || version > newest) { selected = folder; newest = version; }
            }
            if (selected == null) return false;
            foreach (string library in new[] { "hostpolicy.dll", "coreclr.dll", "clrjit.dll" })
                if (!X64(Path.Combine(selected, library))) return false;
            foreach (string item in new[] { "Microsoft.NETCore.App.deps.json", "Microsoft.NETCore.App.runtimeconfig.json",
                "System.Private.CoreLib.dll", "System.Runtime.dll", "System.Text.Json.dll" })
            {
                var file = new FileInfo(Path.Combine(selected, item));
                if (!file.Exists || file.Length == 0) return false;
            }
            return true;
        }

        private static bool X64(string file)
        {
            if (!File.Exists(file)) return false;
            using (var input = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new BinaryReader(input))
            {
                if (input.Length < 64 || reader.ReadUInt16() != 0x5A4D) return false;
                input.Position = 0x3C;
                int pe = reader.ReadInt32();
                if (pe < 64 || pe > input.Length - 26) return false;
                input.Position = pe;
                if (reader.ReadUInt32() != 0x4550 || reader.ReadUInt16() != 0x8664) return false;
                input.Position = pe + 24;
                return reader.ReadUInt16() == 0x20B;
            }
        }
    }
}
