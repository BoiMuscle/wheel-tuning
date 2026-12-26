using System;
using System.IO;
namespace WheelReleases
{
    // Local preparation for a repository's first commit. No Git subprocess
    // or network access. Subsequent releases use the publisher window.
    internal static class Stage
    {
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length != 2) throw new ArgumentException("Pass local outputs and the destination channel folder.");
                var version = Channel.Newest(args[0]);
                using (var key = Transport.SigningKey())
                    Channel.Publish(args[0], args[1], version, key, Transport.Bootstrap(), Console.WriteLine);
                using (var trust = Transport.Trusted())
                    Console.WriteLine("Verified signed release " + Channel.Pull(args[1], trust, null).Version + ".");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
