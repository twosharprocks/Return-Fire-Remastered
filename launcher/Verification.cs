using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Launcher
{
    internal static string Digest(string path)
    {
        using(var file=File.OpenRead(path))
        using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
    }

    static Dictionary<string,string> Manifest(string editionName)
    {
        var files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(editionName+".sha256"))
        using(var lines=new StreamReader(stream))
        {
            string line;
            while ((line=lines.ReadLine())!=null)
                files.Add(line.Substring(66),line.Substring(0,64).ToUpperInvariant());
        }
        return files;
    }

    internal static string CheckInstallation(string root, string player, out int problems)
    {
        string game=Path.Combine(root,"PrivateGame");
        string exe=Path.Combine(game,"ReturnFireGame.exe");
        var report=new List<string>();
        var errors=new List<string>();
        string hash=File.Exists(exe) ? Digest(exe) : "";
        string editionName=hash==IsoHash ? "ISO" : hash==RipHash ? "RIP" : null;
        if (editionName==null)
            errors.Add("ReturnFireGame.exe missing or unsupported. Import a clean English Windows edition into a fresh folder.");
        else
        {
            var files=Manifest(editionName);
            foreach (var item in files)
            {
                string file=Path.Combine(game,item.Key);
                try
                {
                    if (!File.Exists(file)) errors.Add("Missing "+item.Key);
                    else if (Digest(file)!=item.Value) errors.Add("Checksum differs "+item.Key);
                }
                catch(IOException) {errors.Add("Unreadable "+item.Key);}
                catch(UnauthorizedAccessException) {errors.Add("Access denied "+item.Key);}
            }
            report.Add("English "+editionName+" | "+(files.Count-errors.Count)+" of "+files.Count+" reference files matched (SHA-256).");
            if (errors.Count>0)
                report.Add("Use a fresh import from your own media. Keep Profiles and Settings. For ddraw.dll use the pinned cnc-ddraw archive.");
            string films=Path.Combine(root,"HD-Cinematics");
            if (editionName=="ISO" && Directory.Exists(films))
            {
                string bundled=Path.Combine(root,"Tools","python","python.exe");
                var check=new ProcessStartInfo(File.Exists(bundled)?bundled:"python.exe",
                    "-B \"" + Path.Combine(Path.GetDirectoryName(ExtractEngine(root)),"verify_media.py") + "\"");
                check.WorkingDirectory=films;
                check.UseShellExecute=false;
                check.CreateNoWindow=true;
                check.RedirectStandardOutput=check.RedirectStandardError=true;
                try
                {
                    using(var process=Process.Start(check))
                    {
                        var output=process.StandardOutput.ReadToEndAsync();
                        var stderr=process.StandardError.ReadToEndAsync();
                        if (!process.WaitForExit(30000))
                        {
                            process.Kill();
                            errors.Add("HD playback check timed out.");
                        }
                        else if(process.ExitCode!=0)
                            errors.Add("HD playback check failed. Check Python, OpenCV, NumPy and psutil.");
                        else
                        {
                            var lines=output.Result.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
                            foreach(string name in new[]{"rf","win","win1","win2","win3"})
                                if(!lines.Contains(name+" 1")) errors.Add("Check HD-Cinematics/"+name+".mp4. Rebuild from your ISO if needed.");
                            report.Add("HD check sampled first and last frames and checked 1080p / 15 fps. Playback dependencies loaded.");
                        }
                    }
                }
                catch(System.ComponentModel.Win32Exception) {errors.Add("Python unavailable. HD playback needs Python, OpenCV and psutil.");}
            }
            else report.Add(editionName=="ISO"?"Optional HD films absent. Native playback available.":"RIP uses native playback. No ISO music or HD films expected.");
        }
        if(player!="")
        {
            string file=PortableSession.FileFor(root,player);
            if(!File.Exists(file))report.Add("Portable profile will start from this Windows account on first play.");
            else try { PortableSession.Read(file); report.Add("Selected portable profile validated."); }
            catch(Exception) { errors.Add("Invalid portable profile. Recover a backup from Profiles/Portable/History."); }
        }
        if(PortableSession.Pending)errors.Add("Pending recovery. Close Return Fire and reopen the launcher.");
        problems=errors.Count;
        report.AddRange(errors);
        report.Add("Verification issues="+problems);
        return String.Join(Environment.NewLine,report);
    }

    async Task Verify()
    {
        if(busy)return;
        busy=true;
        Enabled=false;
        status.Text="Checking the installed files...";
        try
        {
            int issues=0;
            string name=Player;
            string report=await Task.Run(()=>CheckInstallation(Root,name,out issues));
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile));
            File.WriteAllText(Path.Combine(Root,"Settings","verification.txt"),report);
            status.Text=(issues==0?"Verification passed.":issues+" issue(s) found.")+" See Settings\\verification.txt.";
            Enabled=true;
            MessageBox.Show(this,report.Substring(0,Math.Min(1000,report.Length)),status.Text,MessageBoxButtons.OK,
                issues==0?MessageBoxIcon.Information:MessageBoxIcon.Warning);
        }
        catch(Exception e) { Enabled=true; status.Text="Verification failed."; MessageBox.Show(this,e.Message,Text); }
        finally { Enabled=true; busy=false; }
    }
}
