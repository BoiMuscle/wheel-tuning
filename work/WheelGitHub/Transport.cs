using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace WheelReleases
{
    internal static class Transport
    {
        internal static string Resource(string name)
        {
            using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var reader = new StreamReader(input)) return reader.ReadToEnd().Trim();
        }
        internal static RSACryptoServiceProvider Trusted()
        {
            var rsa = new RSACryptoServiceProvider(new CspParameters(24) { Flags = CspProviderFlags.CreateEphemeralKey });
            rsa.FromXmlString(Resource("release-public.xml"));
            return rsa;
        }

        internal static string Repository(string value)
        {
            value = value.Trim().TrimEnd('/');
            const string prefix = "https://github.com/";
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) value = value.Substring(prefix.Length);
            if (value.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) value = value.Substring(0, value.Length - 4);
            Channel.Require(Regex.IsMatch(value, @"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_.-]{1,100}\z")
                && !value.EndsWith("/.") && !value.EndsWith("/.."), "Use the GitHub project URL or owner/repository.");
            return value;
        }

        private static string Run(string directory, string tool, string arguments, string failure)
        {
            string relative = tool == "git" ? @"Git\cmd\git.exe" : @"GitHub CLI\gh.exe";
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), relative);
            if (!File.Exists(path))
            {
                path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
                    .Where(x => Regex.IsMatch(x, @"^[A-Za-z]:\\")).Select(x => Path.Combine(x, tool + ".exe"))
                    .FirstOrDefault(x => File.Exists(x));
            }
            Channel.Require(path != null, "Install " + (tool == "git" ? "Git for Windows." : "GitHub CLI and sign in with gh auth login."));
            var config = new ProcessStartInfo(path, arguments) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = directory,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
            };
            config.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            config.EnvironmentVariables["GH_PROMPT_DISABLED"] = "1";
            using (var child = Process.Start(config))
            {
                child.StandardInput.Close();
                var stdout = child.StandardOutput.ReadToEndAsync();
                var stderr = child.StandardError.ReadToEndAsync();
                if (!child.WaitForExit(300000))
                {
                    try { child.Kill(); } catch (InvalidOperationException) { }
                    throw new IOException("The GitHub request timed out. Check the connection and try again.");
                }
                Task.WaitAll(stdout, stderr);
                Channel.Require(child.ExitCode == 0, failure);
                return stdout.Result.Trim();
            }
        }

#if PUBLISHER || FIXTURE
        internal static RSACryptoServiceProvider SigningKey()
        {
            var key = new RSACryptoServiceProvider(new CspParameters(24) {
                KeyContainerName = "WheelTuning-GitHub-stable-v1", Flags = CspProviderFlags.UseExistingKey
            });
            Channel.Require(!key.PublicOnly && !key.CspKeyContainerInfo.Exportable &&
                key.ToXmlString(false) == Resource("release-public.xml"),
                "This Windows account is not the trusted release publisher.");
            return key;
        }

        internal static byte[] Bootstrap()
        {
            using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream(Channel.Updater))
            using (var output = new MemoryStream()) { input.CopyTo(output); return output.ToArray(); }
        }

        private const string Paths = "channel/HEAD.txt channel/Wheel-Tuning-Latest.zip channel/Wheel-Tuning-Update.exe";
        private static string Git(string root, string args)
        {
            return Run(root, "git", args, "Git could not complete this operation. Check the repository, sign-in and permissions.");
        }

        internal static string Remote(string root)
        {
            Channel.Require(Directory.Exists(Path.Combine(root, ".git")), "Select the root of your local GitHub clone.");
            string url = Git(root, "remote get-url --push --all origin");
            Channel.Require(url == Git(root, "remote get-url --all origin"), "Use a single GitHub origin for fetching and pushing.");
#if FIXTURE
            if (Directory.Exists(url)) return "local/fixture";
#endif
            if (url.StartsWith("git@github.com:", StringComparison.Ordinal)) url = url.Substring("git@github.com:".Length);
            else Channel.Require(url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase),
                "Use an HTTPS or SSH GitHub.com origin without embedded credentials.");
            return Repository(url);
        }

        internal static string PublishGit(string root, string expectedRemote, string files, Version version,
                                          RSACryptoServiceProvider key, byte[] updater, Action<string> report)
        {
            Channel.Require(Remote(root) == expectedRemote, "The GitHub destination changed. Choose the clone again.");
            var anchor = Path.Combine(root, @".github\release-public.xml");
            Channel.Require(File.Exists(anchor) && File.ReadAllText(anchor).Trim() == key.ToXmlString(false),
                            "The release key does not match this repository.");
            string target = Path.Combine(root, "channel");
            Channel.Require(!Directory.Exists(target) || (File.GetAttributes(target) & FileAttributes.ReparsePoint) == 0,
                            "The channel folder must be inside the clone.");
            report("Checking the default branch and working tree...");
            Channel.Require(Git(root, "status --porcelain --untracked-files=normal").Length == 0 &&
                            Git(root, "status --porcelain --untracked-files=all -- channel").Length == 0,
                            "Commit or set aside local edits first. No release was pushed.");
            string branch = Git(root, "symbolic-ref -q HEAD");
            string old = Git(root, "rev-parse HEAD");
            string remote = Git(root, "ls-remote --symref origin HEAD").Replace("\r", "");
            bool fromMaster = branch == "refs/heads/master";
            Channel.Require(remote.StartsWith("ref: refs/heads/master\tHEAD\n",StringComparison.Ordinal) &&
                    (fromMaster || Regex.IsMatch(branch, @"\Arefs/heads/(?:feature|release)/[A-Za-z0-9][A-Za-z0-9_./-]*\z")) &&
                    Git(root,"ls-remote --heads origin " + branch) == old + "\t" + branch,
                    "Use a clean master, feature/* or release/* branch already synced with origin.");
            Channel.Require(Git(root, "ls-remote --tags origin refs/tags/v" + version).Length == 0,
                    "That release tag already exists. Choose a higher version.");
            string releaseBranch = fromMaster ? "release/" + version : branch.Substring("refs/heads/".Length);
            Channel.Require(!fromMaster || Git(root, "ls-remote --heads origin refs/heads/" + releaseBranch).Length == 0,
                "A release branch already exists for this version. Review its pull request first.");
            string pin = Path.Combine(root, @".github\updater.sha256");
            Channel.Require(File.Exists(pin) && File.ReadAllText(pin).Trim().Equals(Channel.Hash(updater), StringComparison.OrdinalIgnoreCase),
                "The pinned updater differs. Use the publisher built with the approved updater.");
            if (Directory.Exists(target) && File.Exists(Path.Combine(target, Channel.Head)))
                Channel.Require(Channel.Pull(target,key,null).Version < version, "Publish a higher version than the signed release on master.");
            if (fromMaster) Git(root,"checkout -b " + releaseBranch);
            Directory.CreateDirectory(target);
            Channel.Publish(files, target, version, key, updater, report);
            report("Committing the three channel files...");
            Git(root, "add -- " + Paths);
            if (Git(root, "diff --cached --name-only").Length == 0) return "These files are already on the default branch.";
            Git(root, "commit --only -m \"Release Wheel Tuning " + version + "\" -- " + Paths);
            string commit = Git(root, "rev-parse HEAD");
            string[] changed = Git(root, "diff --name-only " + old + " " + commit).Split(new[] {'\r','\n'}, StringSplitOptions.RemoveEmptyEntries);
            Channel.Require(Git(root, "rev-parse HEAD^") == old && changed.Length > 0 &&
                            changed.All(name => Paths.Split(' ').Contains(name)) && Remote(root) == expectedRemote,
                            "Unexpected changes in the local commit. Review it before pushing.");
            report("Pushing the signed release to GitHub...");
            Run(root, "git", "push --no-follow-tags origin " + commit + ":refs/heads/" + releaseBranch,
                "The signed branch is local. Check access, then push " + releaseBranch + " and open a pull request.");
            if (fromMaster) Git(root, "checkout master");
#if FIXTURE
            if (expectedRemote == "local/fixture") return "Local release branch pushed.";
#endif
            report("Opening a pull request into master...");
            try
            {
                string result=Run(root, "gh", "pr create --repo github.com/" + expectedRemote + " --base master --head " + releaseBranch +
                    " --title \"Release Wheel Tuning " + version + "\" --body \"Publish the signed player update after required checks pass.\"",
                    "GitHub CLI could not create the pull request.");
                return "Pull request opened. " + result;
            }
            catch (Exception)
            {
                string link="https://github.com/" + expectedRemote + "/compare/master..." + releaseBranch + "?expand=1";
                try { Process.Start(new ProcessStartInfo(link) { UseShellExecute=true }); }
                catch (Exception) { }
                return "Finish the pull request in your browser. " + link;
            }
        }
#endif

#if !PUBLISHER || FIXTURE
        private static void PublicAsset(string repo, string name, string directory, int bound)
        {
            var request = (HttpWebRequest)WebRequest.Create("https://github.com/" + repo + "/releases/latest/download/" + name);
            request.UserAgent = "Wheel-Tuning-Updater/1";
            request.Timeout = 120000;
            request.ReadWriteTimeout = 120000;
            request.MaximumAutomaticRedirections = 5;
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                Channel.Require(response.ResponseUri.Scheme == Uri.UriSchemeHttps && response.StatusCode == HttpStatusCode.OK &&
                    response.ContentLength <= bound, "The GitHub download was unavailable or too large.");
                using (var stream = response.GetResponseStream())
                using (var file = new FileStream(Path.Combine(directory, name), FileMode.CreateNew, FileAccess.Write))
                {
                    var bytes = new byte[65536];
                    int n;
                    while ((n = stream.Read(bytes, 0, bytes.Length)) > 0)
                    {
                        Channel.Require(file.Length + n <= bound, "Update exceeds the size limit.");
                        file.Write(bytes, 0, n);
                    }
                }
            }
        }

        internal static Channel Download(string value, bool authenticated, RSACryptoServiceProvider key, string receipt)
        {
            string repo = Repository(value);
            string directory = Path.Combine(Path.GetTempPath(), "wheel-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                if (authenticated)
                    Run(directory, "gh", "release download --repo github.com/" + repo +
                        " --pattern " + Channel.Head + " --pattern " + Channel.Latest,
                        "GitHub CLI could not download this release. Check gh auth status, repository access and the latest release.");
                else
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    PublicAsset(repo, Channel.Head, directory, 4096);
                    PublicAsset(repo, Channel.Latest, directory, 144 * 1024 * 1024);
                }
                return Channel.Pull(directory, key, receipt);
            }
            finally
            {
                try
                {
                    File.Delete(Path.Combine(directory, Channel.Head));
                    File.Delete(Path.Combine(directory, Channel.Latest));
                    Directory.Delete(directory, false);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
#endif
    }
}
