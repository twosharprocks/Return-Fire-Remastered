using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;
using Microsoft.Win32;

[assembly: AssemblyTitle("Return Fire Remastered")]
[assembly: AssemblyVersion("0.4.0.0")]
[assembly: AssemblyInformationalVersion("0.4.0-rc.2")]

internal sealed partial class Launcher : Form
{
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string SettingsFile = Path.Combine(Root, "Settings", "launcher.xml");
    static readonly string ProfileDir = Path.Combine(Root, "Profiles");
    static readonly string Game = Path.Combine(Root, "PrivateGame", "ReturnFireGame.exe");
    const string IsoHash = "DC79163FC1C935CF3D4D8F7E68964F46990E439B41414960F2DA6C77EB1684E2";
    const string RipHash = "5181D9C4B3F7ED9E8571D4B52BE17835AAD9DA4BC65227B73244CF1CEDE92449";
    readonly Color gold = Color.FromArgb(255,180,0);
    readonly Color textColor = Color.FromArgb(235,235,232);
    readonly Color muted = Color.FromArgb(178,182,186);
    readonly ComboBox display = new ComboBox(), size = new ComboBox(), filter = new ComboBox();
    readonly ComboBox player = new ComboBox();
    string Player { get { return player.SelectedIndex<=0 ? "" : player.Text; } }
    readonly CheckBox hd = new CheckBox();
    readonly Button play, build, controls;
    readonly Label edition, status;
    bool installed, iso, available, busy, loading;
    bool preferWide, preferHd = true;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main()
    {
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var mutex = new Mutex(false, @"Local\ReturnFireRemasteredDesktop"))
        {
            bool acquired;
            try { acquired = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) { MessageBox.Show("Return Fire Remastered is already open."); return; }
            try
            {
                if (PortableSession.Recover())
                    MessageBox.Show("An interrupted portable session was recovered. Your Windows settings have been restored. Check "+PortableSession.Local+" for interrupted saves.","Return Fire Remastered");
                Application.Run(new Launcher());
            }
            catch (Exception error) { MessageBox.Show(error.Message, "Return Fire Remastered"); }
            finally { mutex.ReleaseMutex(); }
        }
    }

    Launcher()
    {
        Text = "Return Fire Remastered";
        Font = new Font("Segoe UI", 10);
        BackColor = Color.FromArgb(23,25,28);
        ForeColor = textColor;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(520,608);
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("title.png"))
        using (var image = Image.FromStream(stream))
        {
            var logo = new PictureBox { Image = new Bitmap(image), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
            Place(logo,0,0,520,116);
        }
        edition = Caption("",24,119,465,26,gold);
        Field(display,"Display",152);
        Field(size,"Window size",192);
        Field(filter,"Rendering",232);
        size.Items.AddRange(new string[] { "Fit desktop (up to 1080p)", "Up to 720p", "Original (640 x 480)" });
        filter.Items.AddRange(new string[] { "Sharp", "Pixel Perfect", "Smooth", "xBR" });
        hd.Text = "Play installed HD films";
        hd.AutoSize = false;
        Place(hd,24,277,258,32);
        build = ActionButton("Build HD films",308,274,188,36);
        build.Click += async (s,e) => await Run(true);
        Caption("CONTROLS AND PROGRESS",24,318,300,24,muted);
        player.DropDownStyle=ComboBoxStyle.DropDownList;
        player.AccessibleName="Player profile";
        Place(player,24,348,310,30);
        player.Items.Add("Windows (shared)");
        player.Items.Add("Portable");
        var directory=Path.Combine(ProfileDir,"Portable");
        if (Directory.Exists(directory))
            foreach(var file in Directory.GetFiles(directory,"Player-*.xml"))
            {
                string id=Path.GetFileNameWithoutExtension(file).Substring(7);
                if (PortableSession.Valid(id) && player.FindStringExact(id)<0) player.Items.Add(id);
            }
        player.SelectedIndex=0;
        ActionButton("New profile",346,345,150,33).Click+=(s,e)=>NewPlayer();
        controls=ActionButton("&Keyboard && joystick",24,420,230,34);
        controls.Click+=async (s,e)=>await Run(false,true);
        ActionButton("Verify installation",266,420,230,34).Click+=async (s,e)=>await Verify();
        ActionButton("Back up to folder",24,382,230,33).Click += (s,e) => Transfer(false);
        ActionButton("Restore from file",266,382,230,33).Click += (s,e) => Transfer(true);
        status = Caption("",24,459,472,58,muted);
        play = ActionButton("Play",24,528,472,54);
        play.Font = new Font(Font.FontFamily,13,FontStyle.Bold);
        play.BackColor = gold;
        play.ForeColor = Color.Black;
        play.Click += async (s,e) => await Run(false);
        AcceptButton = play;
        LoadSettings();
        RefreshInstall();
        player.SelectedIndexChanged+=(s,e)=>ProfileStatus();
        display.SelectedIndexChanged += (s,e) => {
            if (loading) return;
            preferWide = display.SelectedIndex == 1;
            size.Enabled = !preferWide;
        };
        hd.CheckedChanged += (s,e) => { if (!loading && available) preferHd = hd.Checked; };
        FormClosing += (s,e) => {
            if (busy && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; return; }
            try { SaveSettings(); } catch (Exception error) { MessageBox.Show(error.Message,Text); }
        };
    }

    void ProfileStatus()
    {
        if (Player!="") status.Text=File.Exists(PortableSession.FileFor(Root,Player)) ?
            "Portable mode. Changes save to this folder. Windows progress is restored after play." :
            "First play copies your Windows controls and progress into this folder.";
        else status.Text="Shared mode. Controls and progress stay in this Windows account.";
    }

    void NewPlayer()
    {
        using(var dialog=new Form { Text="Create a portable profile", ClientSize=new Size(430,150),
            StartPosition=FormStartPosition.CenterParent, FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false, MinimizeBox=false })
        {
            var input=new TextBox { Left=16,Top=60,Width=396,MaxLength=24 };
            var ok=new Button { Text="Create",Left=305,Top=100,Width=105,DialogResult=DialogResult.OK };
            dialog.Controls.Add(new Label { Text="Enter a name using letters, numbers, spaces, _ or -. First play copies the current Windows profile.",Left=16,Top=12,Width=395,Height=44 });
            dialog.Controls.Add(input);
            dialog.Controls.Add(ok);
            dialog.AcceptButton=ok;
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            string name=input.Text.Trim();
            if(!PortableSession.Valid(name) || player.FindStringExact(name)>=0)
            { MessageBox.Show(this,"Choose an unused name starting with a letter or number.",Text); return; }
            player.SelectedIndex=player.Items.Add(name);
        }
    }

    void Place(Control control,int left,int top,int width,int height)
    {
        control.SetBounds(left,top,width,height);
        Controls.Add(control);
    }

    Label Caption(string label,int left,int top,int width,int height,Color color)
    {
        var item = new Label { Text = label, ForeColor = color, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
        Place(item,left,top,width,height);
        return item;
    }

    void Field(ComboBox box,string name,int y)
    {
        Caption(name,24,y,142,30,textColor);
        box.AccessibleName = name;
        box.DropDownStyle = ComboBoxStyle.DropDownList;
        box.FlatStyle = FlatStyle.Flat;
        box.BackColor = Color.FromArgb(48,52,58);
        box.ForeColor = textColor;
        Place(box,170,y,326,30);
    }

    Button ActionButton(string label,int x,int y,int width,int height)
    {
        var button = new Button { Text = label, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(49,53,58), Cursor = Cursors.Hand };
        button.FlatAppearance.BorderSize = 0;
        Place(button,x,y,width,height);
        return button;
    }

    static readonly string[] Sizes = { "1080p","720p","Original" };
    void LoadSettings()
    {
        size.SelectedIndex = filter.SelectedIndex = 0;
        if (!File.Exists(SettingsFile)) return;
        try
        {
            var settings = Profiles.Load(SettingsFile);
            string id=(string)settings.Attribute("player");
            if (PortableSession.Valid(id))
            {
                int index=player.FindStringExact(id);
                player.SelectedIndex=index>=0 ? index : player.Items.Add(id);
            }
            preferWide = (string)settings.Attribute("display") == "Fullscreen16x9";
            preferHd = (string)settings.Attribute("hd") != "false";
            size.SelectedIndex = Math.Max(0,Array.IndexOf(Sizes,(string)settings.Attribute("size")));
            filter.SelectedIndex = Math.Max(0,filter.Items.IndexOf((string)settings.Attribute("filter") ?? ""));
        }
        catch (System.Xml.XmlException) { MessageBox.Show("Settings could not be read. Defaults will be used.",Text); }
    }

    void SaveSettings()
    {
        if (iso) preferWide = display.SelectedIndex == 1;
        if (available) preferHd = hd.Checked;
        Profiles.Save(new XElement("Launcher",
            new XAttribute("player",Player), new XAttribute("display",preferWide ? "Fullscreen16x9" : "Windowed4x3"),
            new XAttribute("hd",preferHd), new XAttribute("size",Sizes[size.SelectedIndex]),
            new XAttribute("filter",filter.Text)),SettingsFile);
    }

    void RefreshInstall()
    {
        loading = true;
        installed = File.Exists(Game);
        string hash = "";
        if (installed)
        using (var sha = SHA256.Create())
        using (var file = File.OpenRead(Game)) hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
        iso = hash == IsoHash;
        controls.Enabled = iso || hash == RipHash;
        edition.Text = !installed ? "First setup" : iso ? "English ISO" : hash == RipHash ? "English RIP" : "Original Windows edition";
        display.Items.Clear();
        display.Items.Add("Original 4:3 window");
        if (iso) display.Items.Add("Experimental 16:9 fullscreen");
        display.SelectedIndex = iso && preferWide ? 1 : 0;
        display.Enabled = installed;
        size.Enabled = display.SelectedIndex == 0;
        available = iso && new [] {"rf","win","win1","win2","win3"}.All(n => File.Exists(Path.Combine(Root,"HD-Cinematics",n+".mp4")));
        hd.Visible = available;
        build.Visible = iso && !available;
        hd.Enabled = available;
        hd.Checked = available && preferHd;
        build.Enabled = iso && !Directory.Exists(Path.Combine(Root,"HD-Cinematics"));
        if (!installed)
        {
            size.Enabled = false;
            filter.Enabled = false;
        }
        else filter.Enabled = true;
        play.Text = installed ? "Play" : "Choose game folder";
        status.Text = !installed ? "Select the folder containing RFIRE.BIN from your mounted ISO or extracted Windows game." :
            !iso ? "Widescreen and HD films require the supported English ISO." :
            available ? "HD films installed. Back up your Windows profile before moving the folder to another PC." :
            build.Enabled ? "Optional HD films require Python 3, FFmpeg, OpenCV and psutil." : "HD films are incomplete. Rename HD-Cinematics before rebuilding.";
        loading = false;
        if(installed && Player!="") ProfileStatus();
    }
}
