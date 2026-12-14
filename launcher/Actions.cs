using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed partial class Launcher
{
    string BackupPath()
    {
        return Path.Combine(ProfileDir, "Return Fire " + DateTime.Now.ToString("yyyy-MM-dd HHmmss fff") + ".xml");
    }

    void Transfer(bool restore)
    {
        try
        {
            using (var gate = new Mutex(false, @"Local\ReturnFireHDLauncher"))
            {
                bool owned;
                try { owned = gate.WaitOne(0); }
                catch (AbandonedMutexException) { owned = true; }
                if (!owned) throw new InvalidOperationException("Close Return Fire before transferring a profile.");
                try
                {
                    if (new [] {"RFKeys","ReturnFireClassic","ReturnFireGame","ReturnFireMovieFix","ReturnFireWide"}.Any(n => Process.GetProcessesByName(n).Length > 0))
                        throw new InvalidOperationException("Close the game first so progress is saved.");
                    if (PortableSession.Pending)throw new InvalidOperationException("Reopen the launcher to recover the interrupted session.");
                    string selected=Player=="" ? null : PortableSession.FileFor(Root,Player);
                    if (!restore)
                    {
                        var snapshot = selected!=null && File.Exists(selected) ? PortableSession.Read(selected) : Profiles.Capture(Registry.CurrentUser);
                        if (!snapshot.HasElements) throw new InvalidOperationException("No saved Return Fire controls or missions were found for this Windows user.");
                        string file = BackupPath();
                        Profiles.Save(snapshot, file);
                        status.Text = "Saved in Profiles: " + Path.GetFileName(file);
                        return;
                    }
                    using (var dialog = new OpenFileDialog { Filter = "Return Fire profile (*.xml)|*.xml", InitialDirectory = Directory.Exists(ProfileDir) ? ProfileDir : Root })
                    {
                        if (dialog.ShowDialog(this) != DialogResult.OK) return;
                        var profile = Profiles.Load(dialog.FileName);
                        Profiles.Validate(profile);
                        if (selected!=null)
                        {
                            bool controls=profile.Elements().Any(Profiles.ControlsOnlyRecord);
                            bool missions=profile.Elements().Any(e=>!Profiles.ControlsOnlyRecord(e));
                            string what=controls && missions ? "controls and missions" : controls ? "controls only" : "missions only";
                            if(MessageBox.Show(this,"Restore "+what+" to "+Player+"? Categories absent from the file and your Windows profile will stay unchanged.",Text,
                               MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                            if(File.Exists(selected))
                            {
                                bool invalid=false;
                                try { PortableSession.Read(selected); }
                                catch(System.Xml.XmlException) { invalid=true; }
                                catch(InvalidDataException) { invalid=true; }
                                catch(FormatException) { invalid=true; }
                                catch(OverflowException) { invalid=true; }
                                if(invalid)
                                {
                                    if (!controls || !missions) throw new InvalidDataException("Cannot merge with a damaged profile. Restore a full backup or use a new slot.");
                                    File.Move(selected,Path.Combine(Path.GetDirectoryName(selected),Path.GetRandomFileName()+".damaged"));
                                }
                            }
                            PortableSession.Import(selected,profile);
                            status.Text="Portable profile restored. Windows records unchanged.";
                            return;
                        }
                        if (MessageBox.Show(this,"Restore " + Path.GetFileName(dialog.FileName) +
                            "? This replaces the included controls and/or mission progress for this Windows user across installations. A backup of any existing records will be saved in Profiles first.",
                            Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                        Profiles.Restore(Registry.CurrentUser,profile,BackupPath());
                        status.Text = "Profile restored for this Windows user.";
                    }
                }
                finally { gate.ReleaseMutex(); }
            }
        }
        catch (Exception error) { MessageBox.Show(this,error.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
    }

    // The versioned directory carries only bundled code. Player data stays beside the EXE.
    static string PrepareEngine() { return ExtractEngine(Root); }

    static string ExtractEngine(string root)
    {
        var assembly = Assembly.GetExecutingAssembly();
        string target = Path.Combine(root,".launcher-" + assembly.ManifestModule.ModuleVersionId.ToString("N"));
        Directory.CreateDirectory(target);
        foreach (string name in new [] {"Launcher.ps1","build_cinematics.py","hd_player.py","verify_media.py","xbr-lv2-noblend.glsl"})
        {
            string path = Path.Combine(target,name);
            using (var stream = assembly.GetManifestResourceStream(name))
            using (var buffer = new MemoryStream())
            {
                stream.CopyTo(buffer);
                byte[] bytes = buffer.ToArray();
                if (File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(bytes)) continue;
                string temp = path + ".tmp";
                File.WriteAllBytes(temp,bytes);
                if (File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
        }
        return Path.Combine(target,"Launcher.ps1");
    }

    static void Execute(string args)
    {
        string shell = Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
        var start = new ProcessStartInfo(shell,"-NoProfile -NonInteractive -STA -ExecutionPolicy RemoteSigned -File \"" + PrepareEngine() + "\" -PortableLauncher " + args);
        start.WorkingDirectory = Root;
        string python = Path.Combine(Root,"Tools","python");
        if (File.Exists(Path.Combine(python,"python.exe")))
            start.EnvironmentVariables["PATH"] = python + ";" + Environment.GetEnvironmentVariable("PATH");
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardError = true;
        start.RedirectStandardOutput = true;
        using (var worker = Process.Start(start))
        {
            var output = worker.StandardOutput.ReadToEndAsync();
            string errors = worker.StandardError.ReadToEnd();
            worker.WaitForExit();
            string logName=args.StartsWith("-ControlsOnly")?"controls.log":"last-run.log";
            string log = output.Result + Environment.NewLine + errors;
            File.WriteAllText(Path.Combine(Root,"Settings",logName),log);
            if (worker.ExitCode != 0)
            {
                string recovery=log.Split('\n').FirstOrDefault(line=>line.StartsWith("Recovery copy: "));
                throw new InvalidOperationException((recovery??"See Settings\\"+logName+" for details.")+"\n\n"+log.Substring(0,Math.Min(600,log.Length)));
            }
        }
    }

    async Task Run(bool building, bool configuring=false)
    {
        if (busy) return;
        bool setup = !installed;
        string args;
        if (setup)
        {
            using (var dialog = new FolderBrowserDialog { Description = "Select the folder containing RFIRE.BIN", ShowNewFolderButton = false })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                args = "-SetupOnly -Source \"" + Path.Combine(dialog.SelectedPath,".") + "\"";
                if (File.Exists(Path.Combine(Root,"cnc-ddraw.zip"))) args += " -WrapperZip \"" + Path.Combine(Root,"cnc-ddraw.zip") + "\"";
            }
        }
        else if (configuring) args = "-ControlsOnly" + (Player=="" ? "" : " -Player \""+Player+"\"");
        else if (building) args = "-BuildCinematics";
        else
        {
            args = "-DisplayMode " + (display.SelectedIndex == 1 ? "Fullscreen16x9" : "Windowed4x3") +
                " -ProfileName " + Sizes[size.SelectedIndex] + " -Filter " + filter.Text.Replace(" ", "");
            if (Player!="") args += " -Player \"" + Player + "\"";
            if (hd.Checked) args += " -HDCinematics";
            else if (iso) args += " -MovieFix";
        }
        try
        {
            if (PortableSession.Pending)throw new IOException("Reopen this launcher to recover the previous session.");
            if (!setup && !building && Player!="")
            {
                string path=PortableSession.FileFor(Root,Player);
                if (File.Exists(path)) PortableSession.Read(path);
            }
            SaveSettings();
            busy = true;
            Enabled = false;
            if (!setup && !building) Hide();
            status.Text = setup ? "Importing game files and verifying the display wrapper..." : building ? "Building five films from your ISO files..." : "Playing Return Fire";
            await Task.Run(() => Execute(args));
            RefreshInstall();
            if(!setup && !building && Player!="")
                status.Text="Portable session complete. Windows profile restored.";

        }
        catch (Exception error)
        {
            Enabled=true;
            Show();
            status.Text = PortableSession.Pending ? "Close the game, then reopen the launcher to recover." :
                "Check Settings and backups. Interrupted saves are in LocalAppData under Return Fire Remastered.";

            MessageBox.Show(error.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        finally
        {
            busy = false;
            Enabled = true;
            Show();
            Activate();
        }
    }
}
