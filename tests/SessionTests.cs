using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.Win32;

class SessionTests
{
    static XElement Sample(int seed)
    {
        return new XElement("ReturnFireProfile",new XAttribute("version",1),
            new XElement("Value",new XAttribute("path","Configuration"),new XAttribute("name","Keyboard and Joystick"),
                Convert.ToBase64String(Enumerable.Repeat((byte)seed,132).ToArray())),
            new XElement("Value",new XAttribute("path",@"Levels\1Player\Level1"),new XAttribute("name","Active"),new XAttribute("number",seed)),
            new XElement("Value",new XAttribute("path",@"Levels\1Player\Level1"),new XAttribute("name","Mission"),
                Convert.ToBase64String(Enumerable.Repeat((byte)seed,32).ToArray())));
    }
    static string Canonical(XElement data) {
        return String.Join("|",data.Elements().Select(e=>e.ToString()).OrderBy(s=>s));
    }
    static void Match(XElement data,int seed)
    {
        if (Canonical(data)!=Canonical(Sample(seed))) throw new Exception("Unexpected snapshot, expected "+seed);
    }
    static void Require(bool value,string name)
    {
        if (!value)throw new Exception(name);
        Console.WriteLine("PASS "+name);
    }
    static void Main()
    {
        var id="RFR-"+Guid.NewGuid().ToString("N");
        var key=@"Software\"+id;
        var root=Path.Combine(Path.GetTempPath(),id);
        var local=Path.Combine(root,"Local");
        var file=PortableSession.FileFor(root,"One");
        const string config=@"Software\Silent Software, Inc.\Return Fire\1.0\Configuration";
        try
        {
            using(var hive=Registry.CurrentUser.CreateSubKey(key))
            {
                Profiles.ReplaceAll(hive,Sample(1));
                using(var k=hive.CreateSubKey(config)) {k.SetValue("Display Type",9);k.SetValue("other","keep");}
                PortableSession.Start(hive,local,root,"One");
                Match(PortableSession.Read(file),1);
                Profiles.ReplaceAll(hive,Sample(2));
                using(var k=hive.CreateSubKey(config)) {k.SetValue("Display Type",4);k.SetValue("Full Screen",1);}
                PortableSession.End(hive,local,root,true);
                Match(Profiles.Capture(hive),1);
                Match(PortableSession.Read(file),2);
                using(var k=hive.OpenSubKey(config))
                    Require((int)k.GetValue("Display Type")==9 && k.GetValue("Full Screen")==null && (string)k.GetValue("other")=="keep","seed, save and restore host values");
                PortableSession.Start(hive,local,root,"Two");
                Match(Profiles.Capture(hive),1);
                PortableSession.End(hive,local,root,true);
                PortableSession.Start(hive,local,root,"One");
                Match(Profiles.Capture(hive),2);
                Profiles.ReplaceAll(hive,Sample(3));
                bool blocked=false;
                try{PortableSession.Start(hive,local,root,"Two");}catch(IOException){blocked=true;}
                Require(blocked,"overlap refused");
                PortableSession.End(hive,local,null,false);
                Match(PortableSession.Read(file),2);
                Match(Profiles.Capture(hive),1);
                Match(PortableSession.Read(Directory.GetFiles(local,"Interrupted-*.xml").Single()),3);
                Require(!File.Exists(Path.Combine(local,"pending.xml")),"interrupted data isolated, host restored without installation");
                for(int i=3;i<=11;i++)PortableSession.Write(file,Sample(i));
                Require(Directory.GetFiles(Path.Combine(root,"Profiles","Portable","History","Player-One")).Length==5,"five rolling backups");
                Match(PortableSession.Read(PortableSession.FileFor(root,"Two")),1);
                var controls=Sample(12);
                controls.Elements().Where(e=>!Profiles.ControlsOnlyRecord(e)).Remove();
                PortableSession.Import(file,controls);
                var after=PortableSession.Read(file);
                Require(after.Elements().Count()==3 && after.Elements().Single(Profiles.ControlsOnlyRecord).Value==controls.Elements().Single().Value &&
                    after.Elements().Any(e=>(int?)e.Attribute("number")==11),"controls-only import preserves missions");
                var missions=Sample(13);
                missions.Elements().Where(Profiles.ControlsOnlyRecord).Remove();
                PortableSession.Import(file,missions);
                after=PortableSession.Read(file);
                Require(after.Elements().Count()==3 && after.Elements().Single(Profiles.ControlsOnlyRecord).Value==controls.Elements().Single().Value &&
                    after.Elements().Any(e=>(int?)e.Attribute("number")==13),"missions-only import preserves controls");
                PortableSession.Import(file,Sample(11));
                Match(PortableSession.Read(file),11);
                string folder=Path.Combine(root,new string('x',Math.Max(1,142-root.Length))+" test");
                const string longest="Final test 1234567890123";
                var deep=PortableSession.FileFor(folder,longest);
                PortableSession.Start(hive,local,folder,longest);
                Profiles.ReplaceAll(hive,Sample(19));
                PortableSession.End(hive,local,folder,true);
                Match(PortableSession.Read(deep),19);
                PortableSession.Start(hive,local,folder,longest);
                Match(Profiles.Capture(hive),19);
                PortableSession.End(hive,local,folder,true);
                Require(longest.Length==24 && Directory.GetFiles(Path.Combine(folder,"Profiles","Portable","History","Player-"+longest)).Length==1,
                    "deep path and 24-character name, changed save followed by reload");
                Match(Profiles.Capture(hive),1);
                PortableSession.Start(hive,local,root,"One");
                Profiles.ReplaceAll(hive,Sample(22));
                blocked=false;
                using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
                {
                    try{PortableSession.End(hive,local,root,true);}
                    catch(IOException e){blocked=e.Message.Contains("Recovery copy:");}
                }
                Match(Profiles.Capture(hive),1);
                Match(PortableSession.Read(file),11);
                Require(blocked && Directory.GetFiles(local,"Interrupted-*.xml").Any(f=>Profiles.Same(PortableSession.Read(f),Sample(22))),
                    "locked destination leaves last good save, recovered change and Windows data intact");
                File.SetAttributes(file,FileAttributes.ReadOnly);
                blocked=false;
                try{PortableSession.Start(hive,local,root,"One");}
                catch(IOException){blocked=true;}
                finally{File.SetAttributes(file,FileAttributes.Normal);}
                Require(blocked && !File.Exists(Path.Combine(local,"pending.xml")) && Profiles.Same(Profiles.Capture(hive),Sample(1)),
                    "read-only save rejected before session");
                Profiles.ReplaceAll(hive,new XElement("ReturnFireProfile",new XAttribute("version",1)));
                PortableSession.Start(hive,local,root,"One");
                Match(Profiles.Capture(hive),11);
                PortableSession.End(hive,local,root,true);
                Require(!Profiles.Capture(hive).HasElements,"restore initially empty account");
                File.WriteAllText(file,"<invalid/>");
                blocked=false;
                try{PortableSession.Start(hive,local,root,"One");}catch(InvalidDataException){blocked=true;}
                Require(blocked && !Profiles.Capture(hive).HasElements && !File.Exists(Path.Combine(local,"pending.xml")),"corrupt save rejected before mutation");
                Require(!PortableSession.Valid("../other") && !PortableSession.Valid("a:b"),"profile name restrictions");
            }
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(key,false);
            if(Directory.Exists(root) && new DirectoryInfo(root).Name==id) Directory.Delete(root,true);
        }
    }
}
