using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace WheelReleases
{
    internal static class Fixture
    {
        private static int tests;
        private static void Check(bool pass, string name)
        {
            if (!pass) throw new Exception(name);
            tests++;
            Console.WriteLine("PASS " + name);
        }
        private static void Refuse(Action a, string name)
        {
            try { a(); }
            catch (Exception e)
            {
                if (e is IOException || e is InvalidDataException || e is FormatException || e is CryptographicException)
                { Check(true,name); return; }
                throw;
            }
            throw new Exception("Accepted " + name);
        }
        private static RSACryptoServiceProvider Temp()
        {
            return new RSACryptoServiceProvider(2048, new CspParameters(24) { Flags=CspProviderFlags.CreateEphemeralKey });
        }
        private static void Quiet(string message) {}
        private static int Main(string[] args)
        {
            try
            {
                string root=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                if (!Path.GetFileName(root).StartsWith("qa-")) return 3;
                string repo=Path.Combine(root,"clone");
                string files=args[0], bootstrap=args[1], command=args[2];
                byte[] starter=File.ReadAllBytes(bootstrap);
                if (command=="git")
                {
                    using (var sign=Temp())
                    {
                        Directory.CreateDirectory(Path.Combine(repo,".github"));
                        File.WriteAllText(Path.Combine(repo,".github","release-public.xml"),sign.ToXmlString(false));
                        File.WriteAllText(Path.Combine(repo,".github","updater.sha256"),Channel.Hash(starter));
                        Check(Transport.Remote(repo)=="local/fixture","local Git fixture");
                        var selected=Channel.Newest(files);
                        File.AppendAllText(Path.Combine(repo,"README.md"),"dirty");
                        Refuse(()=>Transport.PublishGit(repo,"local/fixture",files,selected,sign,starter,Quiet),"dirty tree blocked");
                        File.WriteAllText(Path.Combine(repo,"README.md"),"baseline");
                        Transport.PublishGit(repo,"local/fixture",files,selected,sign,starter,Console.WriteLine);
                        Check(true,"local branch published");
                    }
                    return 0;
                }
                string game=Directory.CreateDirectory(Path.Combine(root,"game")).FullName;
                foreach (string filename in new[] {"over the hill.exe", "UnityPlayer.dll", "GameAssembly.dll"})
                    File.Copy(Assembly.GetExecutingAssembly().Location,Path.Combine(game,filename));
                string data=Path.Combine(game,"over the hill_Data");
                Directory.CreateDirectory(Path.Combine(data,"il2cpp_data","Metadata"));
                File.WriteAllText(Path.Combine(data,"app.info"),"Funselektor\nover the hill\n");
                File.WriteAllText(Path.Combine(data,"globalgamemanagers"),"fixture");
                File.WriteAllText(Path.Combine(data,"il2cpp_data","Metadata","global-metadata.dat"),"fixture");
                string share=Directory.CreateDirectory(Path.Combine(root,"channel")).FullName;
                string local=Path.Combine(root,"local",Channel.Head);
                string mod=Path.Combine(game,"Mods","WheelTuning.dll");
                using (var signer=Temp())
                using (var trust=Temp())
                using (var other=Temp())
                {
                    trust.FromXmlString(signer.ToXmlString(false));
                    var current=Channel.Newest(files);
                    Check(Transport.Repository("https://github.com/test/fixture.git")=="test/fixture","GitHub project URL");
                    Refuse(()=>Transport.Repository("example/test --output x"),"invalid repository argument");
                    Refuse(()=>Transport.Repository("https://example.com/bad/owner"),"unsupported host");
                    Channel prior=null;
                    if (args.Length>3)
                    {
                        prior=Channel.Publish(args[3],share,new Version(1,3,0),signer,starter,Quiet);
                        Channel.Pull(share,trust,local).Install(game,local,Quiet);
                        Check(AssemblyName.GetAssemblyName(mod).Version.ToString()=="1.3.0.0","install earlier signed release");
                        File.Copy(Path.Combine(share,Channel.Latest),Path.Combine(root,"previous.zip"));
                    }
                    var signed=Channel.Publish(files,share,current,signer,starter,Quiet);
                    var delivered=Channel.Pull(share,trust,local);
                    Check(signed.Manifest.SequenceEqual(delivered.Manifest),"signed channel and matching HEAD");
                    delivered.Install(game,local,Quiet);
                    Check(AssemblyName.GetAssemblyName(mod).Version.ToString()==current+".0","verified setup core installed " + current);
                    Check(File.ReadAllBytes(Path.Combine(root,"local",Channel.Prefix+"Uninstall.exe")).SequenceEqual(signed.Removal),"signed uninstaller cached");
                    string zip=Path.Combine(share,Channel.Latest);
                    DateTime stamp=File.GetLastWriteTimeUtc(mod);
                    Channel.Pull(zip,trust,local).Install(game,local,Quiet);
                    Check(File.GetLastWriteTimeUtc(mod)==stamp,"repeat offline install preserves identical DLL");
                    Refuse(()=>Channel.Pull(share,other,local),"untrusted key blocked");
                    if (prior!=null)
                    {
                        Refuse(()=>Channel.Pull(Path.Combine(root,"previous.zip"),trust,local),"signed rollback blocked");
                        Refuse(()=>prior.Install(game,local,Quiet),"installed newer version protected");
                        Refuse(()=>Channel.Publish(args[3],share,prior.Version,signer,starter,Quiet),"publishing older version blocked");
                    }
                    string head=Path.Combine(share,Channel.Head);
                    byte[] corrupt=File.ReadAllBytes(head);
                    corrupt[corrupt.Length-22]^=1;
                    File.WriteAllBytes(head,corrupt);
                    Refuse(()=>Channel.Pull(share,trust,local),"tampered signature blocked");
                    File.WriteAllBytes(head,signed.Manifest);
                    using (var input=File.Open(zip,FileMode.Open,FileAccess.ReadWrite))
                    using (var archive=new ZipArchive(input,ZipArchiveMode.Update))
                    {
                        string name=Channel.Prefix+current+Channel.Remove;
                        archive.GetEntry(name).Delete();
                        byte[] wrong=(byte[])signed.Removal.Clone();
                        wrong[10]^=1;
                        using (var output=archive.CreateEntry(name).Open()) output.Write(wrong,0,wrong.Length);
                    }
                    Refuse(()=>Channel.Pull(zip,trust,local),"tampered executable blocked");
                    using (var file=File.OpenWrite(zip)) file.SetLength(20);
                    Refuse(()=>Channel.Pull(share,trust,local),"partial download blocked");
                    Check(File.GetLastWriteTimeUtc(mod)==stamp,"failed updates left mod untouched");
                }
                Console.WriteLine("PASS " + tests + " channel checks");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }
}
