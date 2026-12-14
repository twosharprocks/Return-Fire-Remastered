using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;
using Microsoft.Win32;

// The PowerShell worker owns the game mutex and the transaction. Its lifetime
// includes game shutdown even if the desktop launcher is closed unexpectedly.
public static class PortableSession
{
    internal static readonly string Local = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Return Fire Remastered", "Recovery");
    const string Config = @"Software\Silent Software, Inc.\Return Fire\1.0\Configuration";
    const string Install = @"Software\Classes\VirtualStore\MACHINE\SOFTWARE\WOW6432Node\Silent Software, Inc.\Return Fire\1.0";
    static readonly string[] Settings = {"Display Type","Full Screen","CD Music","Installed Path","Installation Complete"};
    static string Journal(string local) { return Path.Combine(local,"pending.xml"); }

    internal static bool Valid(string name)
    {
        return name != null && Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9 _-]{0,23}\z") && name == name.Trim();
    }

    internal static string FileFor(string root, string name)
    {
        if (!Valid(name)) throw new InvalidDataException("Invalid portable profile name.");
        return Path.Combine(root,"Profiles","Portable","Player-"+name+".xml");
    }

    internal static XElement Read(string file)
    {
        var data = Profiles.Load(file);
        Profiles.Validate(data);
        return data;
    }

    static string History(string file)
    {
        return Path.Combine(Path.GetDirectoryName(file),"History",Path.GetFileNameWithoutExtension(file));
    }

    static void Preflight(string file)
    {
        try
        {
            // Probe both directories, including a name as long as a history entry.
            // Do not enter a game with a slot that we already know cannot be saved.
            foreach (var dir in new[]{Path.GetDirectoryName(file),History(file)})
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir,Guid.NewGuid().ToString("N").Substring(0,19)+".tmp");
                using (new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,
                                      4096,FileOptions.DeleteOnClose)) {}
            }
            if (File.Exists(file) && (File.GetAttributes(file)&FileAttributes.ReadOnly)!=0)
                throw new IOException("Profile is read-only.");
        }
        catch (Exception e)
        {
            if (!(e is IOException || e is UnauthorizedAccessException)) throw;
            throw new IOException("Cannot write the profile or its history. Use a shorter, writable installation path. "+e.Message,e);
        }
    }

    internal static void Import(string file, XElement incoming)
    {
        Profiles.Validate(incoming);
        Write(file,File.Exists(file) ? Profiles.Merge(Read(file),incoming) : incoming);
    }

    internal static void Write(string file, XElement data)
    {
        Profiles.Validate(data);
        XElement previous = File.Exists(file) ? Read(file) : null;
        if (previous!=null && Profiles.Same(previous,data)) return;
        var folder = History(file);
        if (previous!=null)
        {
            long ticks=DateTime.UtcNow.Ticks;
            string path;
            do { path=Path.Combine(folder,(ticks++).ToString("D19")+".xml"); } while(File.Exists(path));
            Profiles.Save(previous,path);
        }
        // Random revision allows one test run to confirm the next load without
        // returning profile contents, the profile name or a fingerprint of the data.
        var copy=new XElement(data);
        copy.SetAttributeValue("revision",Guid.NewGuid().ToString("N"));
        Profiles.Save(copy,file);
        if (previous==null) return;
        foreach (var old in Directory.GetFiles(folder,"*.xml").Where(f =>
            Regex.IsMatch(Path.GetFileName(f),@"^(?:\d{19}|\d{8}-\d{6}-\d{7}-[a-f0-9]{32})\.xml$"))
            .OrderByDescending(f=>File.GetLastWriteTimeUtc(f)).ThenByDescending(f=>f).Skip(5)) File.Delete(old);
    }

    static string Revision(XElement data)
    {
        Guid id;
        return Guid.TryParseExact((string)data.Attribute("revision"),"N",out id) ? id.ToString("N") : "legacy";
    }

    static XElement Snapshot(RegistryKey hive)
    {
        var profile = Profiles.Capture(hive);
        if (profile.HasElements) Profiles.Validate(profile);
        var journal = new XElement("Session",new XAttribute("version",1),profile);
        for (int i=0;i<Settings.Length;i++)
        using (var key = hive.OpenSubKey(i<3 ? Config : Install))
        {
            var item = new XElement("Setting",new XAttribute("id",i));
            var value = key == null ? null : key.GetValue(Settings[i],null,RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (value!=null)
            {
                if (key.GetValueKind(Settings[i]) != (i==3 ? RegistryValueKind.String : RegistryValueKind.DWord))
                    throw new InvalidDataException("Unsupported Windows setting type: "+Settings[i]);
                item.SetAttributeValue("value",value);
            }
            journal.Add(item);
        }
        return journal;
    }

    internal static void Start(RegistryKey hive,string local,string root,string name)
    {
        string journal = Journal(local);
        if (File.Exists(journal)) throw new IOException("Restart the desktop launcher to recover the previous session.");
        var state = Snapshot(hive);
        var original = state.Element("ReturnFireProfile");
        var file = FileFor(root,name);
        Preflight(file);
        bool existing = File.Exists(file);
        if (!existing && original.HasElements) Write(file,original);
        var selected = File.Exists(file) ? Read(file) : original;
        state.SetAttributeValue("runtime",Path.GetFullPath(Path.Combine(root,"PrivateGame")));
        state.SetAttributeValue("profile",name);
        Profiles.Save(state,journal);
        try
        {
            Profiles.ReplaceAll(hive,selected);
            if (!Profiles.Same(selected,Profiles.Capture(hive))) throw new IOException("Profile read-back failed.");
            Console.WriteLine("Profile load="+(existing?"existing":"seed")+" verified=True revision="+Revision(selected));
        }
        catch { RestoreHost(hive,local); throw; }
    }

    public static void Begin(string root,string name)
    {
        Start(Registry.CurrentUser,Local,root,name);
    }

    public static void RecordDrive(string drive)
    {
        var state = Profiles.Load(Journal(Local));
        state.SetAttributeValue("drive",drive);
        Profiles.Save(state,Journal(Local));
    }

    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
    static extern uint QueryDosDevice(string name, StringBuilder path, int size);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool DefineDosDevice(uint flags,string name,string target);

    internal static void ReleaseDrive(string drive,string runtime)
    {
        if (String.IsNullOrEmpty(drive) || !Regex.IsMatch(drive,@"^[S-Z]:$") ||
            !String.Equals(Path.GetFileName(runtime),"PrivateGame",StringComparison.OrdinalIgnoreCase)) return;
        var current = new StringBuilder(32768);
        if (QueryDosDevice(drive,current,current.Capacity)==0) return;
        if (!String.Equals(current.ToString(),@"\??\"+runtime,StringComparison.OrdinalIgnoreCase)) return;
        // RAW_TARGET_PATH | REMOVE_DEFINITION | EXACT_MATCH_ON_REMOVE
        if (!DefineDosDevice(7,drive,current.ToString()))
            throw new IOException("Could not release the matching game drive "+drive);
    }

    static void RestoreHost(RegistryKey hive,string local)
    {
        string file = Journal(local);
        var state = Profiles.Load(file);
        if (state.Name!="Session" || (string)state.Attribute("version")!="1" ||
            state.Elements("Setting").Count()!=Settings.Length)
            throw new InvalidDataException("Invalid local recovery journal. Kept for inspection.");
        var original = state.Element("ReturnFireProfile");
        if (original==null || (string)original.Attribute("version")!="1") throw new InvalidDataException("Missing host snapshot.");
        if (original.HasElements) Profiles.Validate(original);
        var values = new object[Settings.Length];
        for (int i=0;i<Settings.Length;i++)
        {
            var setting = state.Elements("Setting").Single(e=>(int)e.Attribute("id")==i);
            var value = setting.Attribute("value");
            if (value!=null) values[i]=i==3 ? (object)value.Value : (int)value;
        }
        Profiles.ReplaceAll(hive,original);
        for (int i=0;i<Settings.Length;i++)
        using (var key = hive.CreateSubKey(i<3 ? Config : Install))
        {
            if (values[i]==null) key.DeleteValue(Settings[i],false);
            else key.SetValue(Settings[i],values[i]);
        }
        ReleaseDrive((string)state.Attribute("drive"),(string)state.Attribute("runtime"));
        File.Delete(file);
    }

    internal static void End(RegistryKey hive,string local,string root,bool success)
    {
        string file = Journal(local);
        var state = Profiles.Load(file);
        string id = (string)state.Attribute("profile");
        var data = Profiles.Capture(hive);
        try
        {
            if (data.HasElements)
            {
                Profiles.Validate(data);
                if (success)
                {
                    string slot=FileFor(root,id);
                    bool changed=!File.Exists(slot) || !Profiles.Same(Read(slot),data);
                    Write(slot,data);
                    var saved=Read(slot);
                    if (!Profiles.Same(saved,data)) throw new IOException("Profile save read-back failed.");
                    Console.WriteLine("Profile save="+(changed?"changed":"unchanged")+" verified=True revision="+Revision(saved));
                }
                else SaveInterrupted(local,id,data);
            }
        }
        catch (Exception error)
        {
            if (!success || !data.HasElements) throw;
            string path=SaveInterrupted(local,id,data);
            throw new IOException("Portable save failed. Recovery copy: "+path+" ("+error.Message+")",error);
        }
        finally { RestoreHost(hive,local); }
    }

    static string SaveInterrupted(string local,string name,XElement data)
    {
        if (!Valid(name)) throw new InvalidDataException("Invalid recovery profile name.");
        string path=Path.Combine(local,"Interrupted-"+name+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff")+".xml");
        Profiles.Save(data,path);
        Console.WriteLine("Recovery copy: "+path);
        return path;
    }

    public static void Finish(string root,bool success)
    {
        End(Registry.CurrentUser,Local,root,success);
    }

    internal static bool Pending { get { return File.Exists(Journal(Local)); } }

    internal static bool Recover()
    {
        if (!Pending) return false;
        using (var gate = new Mutex(false,@"Local\ReturnFireHDLauncher"))
        {
            bool held;
            try { held=gate.WaitOne(0); } catch (AbandonedMutexException) { held=true; }
            if (!held) throw new IOException("A session is still running. Close the game and reopen this launcher.");
            try
            {
                if (!Pending) return false;
                if (new[]{"RFKeys","ReturnFireClassic","ReturnFireGame","ReturnFireMovieFix","ReturnFireWide","RFIRE"}.Any(n=>Process.GetProcessesByName(n).Length>0))
                    throw new IOException("Close Return Fire before recovering a portable session.");
                Finish(null,false);
                return true;
            }
            finally { gate.ReleaseMutex(); }
        }
    }
}
