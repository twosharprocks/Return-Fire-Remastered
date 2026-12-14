using System;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.Win32;

internal static class Profiles
{
    const string Game = @"Software\Silent Software, Inc.\Return Fire\1.0";
    const string Controls = "Keyboard and Joystick";
    static readonly Regex Level = new Regex(@"^Levels\\[12]Player\\Level[0-9]{1,3}$", RegexOptions.CultureInvariant);

    internal static void Save(XElement document, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string temp = Path.Combine(Path.GetDirectoryName(file),Path.GetRandomFileName());
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created = true;
                document.Save(stream);
                stream.Flush(true);
            }
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }
        finally { if (created && File.Exists(temp)) File.Delete(temp); }
    }

    internal static XElement Load(string file)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 2000000, IgnoreWhitespace = true, XmlResolver = null };
        using (var reader = XmlReader.Create(file, settings)) return XElement.Load(reader);
    }

    static bool Allowed(string path, string name, object value)
    {
        byte[] binary = value as byte[];
        if (path == "Configuration")
            return name == Controls && binary != null && binary.Length == 132;
        if (!Level.IsMatch(path) || String.IsNullOrEmpty(name) || name.Length > 256 || name.Contains("\0")) return false;
        if (name == "Active" || name == "Numb") return value is int;
        return binary != null && binary.Length == 32;
    }

    static void ReadKey(RegistryKey root, string path, XElement snapshot)
    {
        using (var key = root.OpenSubKey(path))
        {
            if (key == null) return;
            foreach (string name in key.GetValueNames())
            {
                object data = key.GetValue(name);
                if (!Allowed(path, name, data)) continue;
                var entry = new XElement("Value", new XAttribute("path", path), new XAttribute("name", name));
                if (data is int) entry.SetAttributeValue("number", data);
                else entry.Value = Convert.ToBase64String((byte[])data);
                snapshot.Add(entry);
            }
        }
    }

    internal static XElement Capture(RegistryKey hive)
    {
        var result = new XElement("ReturnFireProfile", new XAttribute("version", 1));
        using (var root = hive.OpenSubKey(Game))
        {
            if (root == null) return result;
            ReadKey(root, "Configuration", result);
            foreach (string player in new [] { @"Levels\1Player", @"Levels\2Player" })
            using (var levels = root.OpenSubKey(player))
            {
                if (levels == null) continue;
                foreach (string level in levels.GetSubKeyNames())
                    ReadKey(root, player + "\\" + level, result);
            }
        }
        return result;
    }

    static object Data(XElement entry)
    {
        if (entry.Attribute("number") != null) return (int)entry.Attribute("number");
        return Convert.FromBase64String(entry.Value);
    }

    internal static void Validate(XElement snapshot)
    {
        if (snapshot.Name != "ReturnFireProfile" || (string)snapshot.Attribute("version") != "1" || !snapshot.HasElements)
            throw new InvalidDataException("Choose a Return Fire profile containing controls or mission records.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in snapshot.Elements())
        {
            string path = (string)entry.Attribute("path") ?? "";
            string name = (string)entry.Attribute("name");
            if (entry.Name != "Value" || !Allowed(path, name, Data(entry)) || !seen.Add(path + "\0" + name))
                throw new InvalidDataException("The profile contains an unsupported or duplicate record.");
        }
    }

    // Capture only values we know how to round-trip. Other settings belong to Windows or the installation.
    static void Apply(RegistryKey root, XElement before, XElement after)
    {
        foreach (var entry in after.Elements())
        {
            using (var key = root.CreateSubKey((string)entry.Attribute("path")))
                key.SetValue((string)entry.Attribute("name"), Data(entry));
        }
        foreach (var entry in before.Elements())
        {
            string path = (string)entry.Attribute("path");
            string name = (string)entry.Attribute("name");
            if (after.Elements().Any(e => (string)e.Attribute("path") == path && String.Equals((string)e.Attribute("name"), name, StringComparison.OrdinalIgnoreCase))) continue;
            using (var key = root.OpenSubKey(path, true))
                if (key != null) key.DeleteValue(name, false);
        }
    }

    internal static bool ControlsOnlyRecord(XElement entry)
    {
        return (string)entry.Attribute("path") == "Configuration";
    }

    internal static bool Same(XElement a, XElement b)
    {
        Func<XElement,string> key = e => (string)e.Attribute("path") + "\0" + (string)e.Attribute("name");
        var values = a.Elements().ToDictionary(key, e=>Data(e),StringComparer.OrdinalIgnoreCase);
        if (values.Count != b.Elements().Count()) return false;
        foreach (var record in b.Elements())
        {
            object value;
            if (!values.TryGetValue(key(record),out value) ||
                !System.Collections.StructuralComparisons.StructuralEqualityComparer.Equals(value,Data(record))) return false;
        }
        return true;
    }

    internal static XElement Merge(XElement current, XElement incoming)
    {
        Validate(incoming);
        var categories = new HashSet<bool>(incoming.Elements().Select(ControlsOnlyRecord));
        return new XElement("ReturnFireProfile",new XAttribute("version",1),
            current.Elements().Where(e=>!categories.Contains(ControlsOnlyRecord(e))),incoming.Elements());
    }

    // Full portable sessions must also put an initially empty Windows profile back.
    internal static void ReplaceAll(RegistryKey hive, XElement target)
    {
        if (target.HasElements) Validate(target);
        var before=Capture(hive);
        using (var root=hive.CreateSubKey(Game)) Apply(root,before,target);
    }

    internal static void Restore(RegistryKey hive, XElement profile, string backup)
    {
        Validate(profile);
        var previous = Capture(hive);
        if (previous.HasElements) Save(previous, backup);
        // A controls-only transfer must leave the destination campaign intact, and vice versa.
        var included = new HashSet<bool>(profile.Elements().Select(ControlsOnlyRecord));
        var replaced = new XElement("Records", previous.Elements().Where(e => included.Contains(ControlsOnlyRecord(e))));
        using (var root = hive.CreateSubKey(Game))
        {
            try { Apply(root, replaced, profile); }
            catch { Apply(root, profile, replaced); throw; }
        }
    }
}
