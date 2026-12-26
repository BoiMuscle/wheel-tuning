using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace WheelSetup
{
    // Discovery only. The installation path is validated again at install time.
    internal static class SteamGame
    {
        private const string AppId = "2929250";
        private const string Key = @"Software\Valve\Steam";

        internal static string Find()
        {
            var roots = new List<string>();
            foreach (RegistryHive hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            {
                foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    try
                    {
                        using (var baseKey = RegistryKey.OpenBaseKey(hive, view))
                        using (var steam = baseKey.OpenSubKey(Key, false))
                        {
                            if (steam == null) continue;
                            AddRoot(roots, steam.GetValue("SteamPath") as string);
                            AddRoot(roots, steam.GetValue("InstallPath") as string);
                            var exe = steam.GetValue("SteamExe") as string;
                            if (!string.IsNullOrWhiteSpace(exe)) AddRoot(roots, Path.GetDirectoryName(exe));
                        }
                    }
                    catch (Exception ex) { if (!Unusable(ex)) throw; }
                }
            }

            foreach (var folder in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
            {
                string parent = Environment.GetFolderPath(folder);
                if (!string.IsNullOrEmpty(parent)) AddRoot(roots, Path.Combine(parent, "Steam"));
            }
            return FindInRoots(roots);
        }

        internal static string FindInRoots(IEnumerable<string> roots)
        {
            var libraries = new List<string>();
            foreach (string root in roots)
            {
                string path = AddRoot(libraries, root);
                if (path == null) continue;
                foreach (string subfolder in new[] { "steamapps", "config" })
                {
                    try
                    {
                        var vdf = Read(Path.Combine(path, subfolder, "libraryfolders.vdf"));
                        foreach (var row in vdf.Children("libraryfolders"))
                        {
                            int index;
                            if (!int.TryParse(row.Key, out index) || index < 0) continue;
                            // Both old flat paths and current nested library records.
                            AddRoot(libraries, row.Value.Text ?? row.Value.Get("path"));
                        }
                    }
                    catch (Exception ex) { if (!Unusable(ex)) throw; }
                }
            }

            string fallback = null;
            foreach (string library in libraries)
            {
                try
                {
                    string apps = Path.Combine(library, "steamapps");
                    string manifest = Path.Combine(apps, "appmanifest_" + AppId + ".acf");
                    if (!File.Exists(manifest))
                    {
                        if (fallback == null) fallback = Installed(apps, "over the hill");
                        continue;
                    }
                    var state = Read(manifest).Child("AppState");
                    if (state == null || state.Get("appid") != AppId) continue;
                    string found = Installed(apps, state.Get("installdir"));
                    if (found != null) return found;
                }
                catch (Exception ex) { if (!Unusable(ex)) throw; }
            }
            return fallback;
        }

        private static string Installed(string apps, string name)
        {
            // An installdir is a single folder name directly beneath common.
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                name == "." || name == ".." || name != name.TrimEnd(' ', '.')) return null;
            string root = Path.Combine(apps, "common", name);
            return File.Exists(Path.Combine(root, "over the hill.exe")) &&
                   File.Exists(Path.Combine(root, "GameAssembly.dll")) &&
                   Directory.Exists(Path.Combine(root, "over the hill_Data")) ? root : null;
        }

        private static string AddRoot(List<string> folders, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string path = value.Trim().Replace('/', '\\');
            // Don't probe network shares or drive-relative paths automatically.
            if (path.Length < 3 || path[1] != ':' || path[2] != '\\' || !char.IsLetter(path[0])) return null;
            try
            {
                path = Path.GetFullPath(path);
                if (path.Length > 3) path = path.TrimEnd('\\');
                foreach (string old in folders)
                    if (string.Equals(old, path, StringComparison.OrdinalIgnoreCase)) return path;
                folders.Add(path);
                return path;
            }
            catch (Exception ex) { if (!Unusable(ex)) throw; return null; }
        }

        private static bool Unusable(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException ||
                ex is InvalidDataException || ex is ArgumentException || ex is NotSupportedException;
        }

        // Read only Steam's KeyValues subset. Quoted data is never expanded
        // into a command, and comment text and nested app IDs are ignored.
        private sealed class Node : Dictionary<string, Node>
        {
            internal string Text;
            internal Node() : base(StringComparer.OrdinalIgnoreCase) { }
            internal Node Child(string key) { Node n; return TryGetValue(key, out n) ? n : null; }
            internal string Get(string key) { var n = Child(key); return n == null ? null : n.Text; }
            internal Node Children(string key) { return Child(key) ?? new Node(); }
        }

        private static Node Read(string path)
        {
            if (!File.Exists(path)) return new Node();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length > 8 * 1024 * 1024) throw new InvalidDataException("Steam metadata is too large.");
                using (var input = new StreamReader(stream, Encoding.UTF8, true)) return Block(input, 0);
            }
        }

        private static Node Block(StreamReader input, int depth)
        {
            if (depth > 24) throw new InvalidDataException("Invalid Steam metadata nesting.");
            var node = new Node();
            while (true)
            {
                int c = Next(input);
                if (c < 0 && depth == 0 || c == '}' && depth > 0) return node;
                string key = Token(input, c);
                c = Next(input);
                node[key] = c == '{' ? Block(input, depth + 1) : new Node { Text = Token(input, c) };
            }
        }

        private static int Next(StreamReader input)
        {
            for (;;)
            {
                int c = input.Read();
                if (c == '/' && input.Peek() == '/') { input.ReadLine(); continue; }
                if (c < 0 || !char.IsWhiteSpace((char)c)) return c;
            }
        }

        private static string Token(StreamReader input, int c)
        {
            if (c != '"') throw new InvalidDataException("Expected quoted Steam metadata.");
            var text = new StringBuilder();
            for (;;)
            {
                c = input.Read();
                if (c < 0) throw new InvalidDataException("Incomplete Steam metadata.");
                if (c == '"') return text.ToString();
                if (c == '\\' && (input.Peek() == '\\' || input.Peek() == '"')) c = input.Read();
                text.Append((char)c);
            }
        }
    }
}
