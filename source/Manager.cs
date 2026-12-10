// Photo Mode family for Left 4 Dead 2 - one source file, three separate apps (pick one with /define):
//   CINEMA_APP -> "Cinematic Mode Manager.exe"      Cinematic Mode + its SourceMod plugin (+ SourceMod / MetaMod if missing)
//   WALL_APP   -> "Wallpaper Add-On Manager.exe"    Wallpaper Add-On (PM&CM): built-in + your own pictures, Text Bolden
//   AIO_APP    -> "All In One Mod Menu Manager.exe" Photo Mode + Cinematic Mode + Wallpaper Add-On
// For Left 4 Dead 2 on your own PC only (local host, sv_cheats 1). Not for official / VAC servers.
//
// What the apps touch (nothing else):
//   <L4D2>\left4dead2\addons\         the mod files (*.vpk), SourceMod / MetaMod (Cinematic Mode only)
//   <L4D2>\left4dead2\addonlist.txt   the game's own on / off list for add-ons
//   <L4D2>\left4dead2\ems\photomode\  your pictures and settings
//   <L4D2>\PhotoModeApps_state.txt    what the app installed (so Uninstall removes only that)
// No admin rights, no background service, no registry writes, no auto-start. The only internet use
// is "Add from web" in the Wallpaper / All In One app, and only when you click it.
//
// Build (no Visual Studio needed), see tools\build.ps1:
//   csc /target:winexe /define:AIO_APP /win32manifest:app.manifest /out:"All In One Mod Menu Manager.exe"
//       /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:WPF\PresentationCore.dll /r:WPF\WindowsBase.dll
//       /r:System.Xaml.dll Manager.cs version.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

#if CINEMA_APP
[assembly: AssemblyTitle("Cinematic Mode Manager")]
[assembly: AssemblyProduct("Cinematic Mode for Left 4 Dead 2")]
[assembly: AssemblyDescription("Installs, switches on / off and removes the Cinematic Mode add-on and its SourceMod plugin for Left 4 Dead 2.")]
#elif WALL_APP
[assembly: AssemblyTitle("Wallpaper Add-On Manager")]
[assembly: AssemblyProduct("Wallpaper Add-On (PM&CM) for Left 4 Dead 2")]
[assembly: AssemblyDescription("Installs the Wallpaper Add-On for Photo Mode / Cinematic Mode and adds your own pictures to it.")]
#else
[assembly: AssemblyTitle("All In One Mod Menu Manager")]
[assembly: AssemblyProduct("All In One Mod Menu for Left 4 Dead 2")]
[assembly: AssemblyDescription("Installs, switches on / off and removes Photo Mode, Cinematic Mode and the Wallpaper Add-On for Left 4 Dead 2.")]
#endif
[assembly: AssemblyCompany("Photo Mode for L4D2 (fan-made, free)")]
[assembly: AssemblyCopyright("Free fan-made tool. Not made by or affiliated with Valve.")]
[assembly: ComVisible(false)]

static class App
{
#if CINEMA_APP
    public const string Name = "Cinematic Mode Manager";
    public static readonly string[] Mods = { "cinema" };
#elif WALL_APP
    public const string Name = "Wallpaper Add-On Manager";
    public static readonly string[] Mods = { "wall" };
#else
    public const string Name = "All In One Mod Menu Manager";
    public static readonly string[] Mods = { "photo", "cinema", "wall" };
#endif
    public static bool Has(string id) { return Array.IndexOf(Mods, id) >= 0; }
    public static bool Pictures { get { return Has("wall"); } }
    public static bool Sm { get { return Has("cinema"); } }
}

static class Program
{
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            AttachConsole(-1);
            Console.WriteLine();
            try { return Cli.Run(args); }
            catch (Exception e) { Console.WriteLine("ERROR: " + e.Message); return 1; }
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
        return 0;
    }
}

// ======================================================================
//  Where things are
// ======================================================================
class Game
{
    public string Base;   // ...\Left 4 Dead 2
    public string GD { get { return Path.Combine(Base, "left4dead2"); } }
    public string GameInfo { get { return Path.Combine(GD, "gameinfo.txt"); } }
    public string Addons { get { return Path.Combine(GD, "addons"); } }
    public string Workshop { get { return Path.Combine(Addons, "workshop"); } }
    public string AddonListFile { get { return Path.Combine(GD, "addonlist.txt"); } }
    public string SM { get { return Path.Combine(Addons, "sourcemod"); } }
    public string Ems { get { return Path.Combine(GD, "ems\\photomode"); } }
    public string MyPictures { get { return Path.Combine(Ems, "my_pictures"); } }
    public string VpkExe { get { return Path.Combine(Base, @"bin\vpk.exe"); } }
    public string StateFile { get { return Path.Combine(Base, "PhotoModeApps_state.txt"); } }
    public Game(string b) { Base = b ?? ""; }

    public bool Valid { get { try { return File.Exists(Path.Combine(Base, "left4dead2.exe")) && Directory.Exists(GD); } catch (Exception) { return false; } } }
    public static bool Running { get { return Process.GetProcessesByName("left4dead2").Length > 0; } }

    public static string Find()
    {
        var tries = new List<string>();
        foreach (var key in new[] { @"HKEY_CURRENT_USER\Software\Valve\Steam", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam" })
        {
            object v = null;
            try { v = Registry.GetValue(key, key.StartsWith("HKEY_CURRENT") ? "SteamPath" : "InstallPath", null); } catch (Exception) { }
            if (v == null) continue;
            string steam = v.ToString().Replace('/', '\\');
            tries.Add(Path.Combine(steam, @"steamapps\common\Left 4 Dead 2"));
            string lib = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(lib))
                foreach (string line in File.ReadAllLines(lib))
                {
                    string t = line.Trim();
                    if (!t.StartsWith("\"path\"")) continue;
                    string p = t.Substring(6).Trim().Trim('"').Replace("\\\\", "\\");
                    tries.Add(Path.Combine(p, @"steamapps\common\Left 4 Dead 2"));
                }
        }
        tries.Add(@"C:\Program Files (x86)\Steam\steamapps\common\Left 4 Dead 2");
        foreach (string t in tries) if (new Game(t).Valid) return t;
        return "";
    }

    // ---- small saved state (what the apps installed) ----
    public Dictionary<string, string> LoadState()
    {
        var d = new Dictionary<string, string>();
        foreach (string f in new[] { Path.Combine(Base, "PhotoModeManager_state.txt"), StateFile })   // (the old v47-v51 file first)
            if (File.Exists(f))
                foreach (string l in File.ReadAllLines(f)) { int i = l.IndexOf('='); if (i > 0 && !l.StartsWith("#")) d[l.Substring(0, i)] = l.Substring(i + 1); }
        return d;
    }
    public void SaveState(Dictionary<string, string> d)
    {
        var sb = new StringBuilder("# Photo Mode apps: what they installed (used by Uninstall)\r\n");
        foreach (var kv in d) sb.Append(kv.Key + "=" + kv.Value + "\r\n");
        File.WriteAllText(StateFile, sb.ToString());
    }
}

// ======================================================================
//  VPK: list the files inside an add-on (to recognise Steam Workshop copies of these mods)
// ======================================================================
static class VpkDir
{
    public static List<string> Files(string path)
    {
        var r = new List<string>();
        using (var f = new BinaryReader(File.OpenRead(path)))
        {
            if (f.ReadUInt32() != 0x55AA1234) return r;
            uint ver = f.ReadUInt32(); f.ReadUInt32();
            if (ver == 2) f.ReadBytes(16);
            while (true)
            {
                string ext = Str(f); if (ext == "") break;
                while (true)
                {
                    string dir = Str(f); if (dir == "") break;
                    while (true)
                    {
                        string name = Str(f); if (name == "") break;
                        f.ReadUInt32(); ushort pre = f.ReadUInt16(); f.ReadUInt16(); f.ReadUInt32(); f.ReadUInt32(); f.ReadUInt16();
                        if (pre > 0) f.ReadBytes(pre);
                        r.Add(((dir == " " ? "" : dir + "/") + name + "." + ext).ToLowerInvariant());
                    }
                }
            }
        }
        return r;
    }
    // one file's bytes from a single-file .vpk (all data inside it), or null
    public static byte[] Read(string path, string want)
    {
        want = want.ToLowerInvariant();
        using (var f = new BinaryReader(File.OpenRead(path)))
        {
            if (f.ReadUInt32() != 0x55AA1234) return null;
            uint ver = f.ReadUInt32(); uint tree = f.ReadUInt32();
            long dataStart = (ver == 2 ? 28 : 12) + tree;
            if (ver == 2) f.ReadBytes(16);
            while (true)
            {
                string ext = Str(f); if (ext == "") break;
                while (true)
                {
                    string dir = Str(f); if (dir == "") break;
                    while (true)
                    {
                        string name = Str(f); if (name == "") break;
                        f.ReadUInt32(); ushort pre = f.ReadUInt16(); ushort arc = f.ReadUInt16(); uint off = f.ReadUInt32(); uint len = f.ReadUInt32(); f.ReadUInt16();
                        byte[] pb = pre > 0 ? f.ReadBytes(pre) : new byte[0];
                        if (((dir == " " ? "" : dir + "/") + name + "." + ext).ToLowerInvariant() != want) continue;
                        if (arc != 0x7FFF && len > 0) return null;
                        var r = new byte[pre + len];
                        Buffer.BlockCopy(pb, 0, r, 0, pre);
                        if (len > 0) { f.BaseStream.Position = dataStart + off; byte[] d = f.ReadBytes((int)len); Buffer.BlockCopy(d, 0, r, pre, d.Length); }
                        return r;
                    }
                }
            }
        }
        return null;
    }
    static string Str(BinaryReader f) { var sb = new StringBuilder(); int c; while ((c = f.ReadByte()) != 0) sb.Append((char)c); return sb.ToString(); }
}

// ======================================================================
//  left4dead2\addonlist.txt - the game's on / off list ("name.vpk" "1" / "0")
// ======================================================================
static class AddonList
{
    static readonly Regex Line = new Regex("^\\s*\"([^\"]+)\"\\s+\"([^\"]*)\"");
    public static string Get(Game g, string name)
    {
        if (!File.Exists(g.AddonListFile)) return null;
        foreach (string l in File.ReadAllLines(g.AddonListFile))
        {
            var m = Line.Match(l);
            if (m.Success && m.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase)) return m.Groups[2].Value;
        }
        return null;
    }
    // val = "1" / "0", or null to remove the line
    public static void Set(Game g, string name, string val)
    {
        var lines = File.Exists(g.AddonListFile) ? new List<string>(File.ReadAllLines(g.AddonListFile)) : new List<string> { "\"AddonList\"", "{", "}" };
        bool done = false;
        for (int i = 0; i < lines.Count; i++)
        {
            var m = Line.Match(lines[i]);
            if (!m.Success || !m.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (val == null) { lines.RemoveAt(i); i--; }
            else lines[i] = "\t\"" + m.Groups[1].Value + "\"\t\t\"" + val + "\"";
            done = true;
        }
        if (!done && val != null)
        {
            int at = lines.FindIndex(delegate(string s) { return s.Trim() == "{"; });
            if (at < 0) { lines.Add("{"); at = lines.Count - 1; lines.Add("}"); }
            lines.Insert(at + 1, "\t\"" + name + "\"\t\t\"" + val + "\"");
        }
        // The game gives the add-on listed FIRST in addonlist.txt priority over the ones below it
        // (tested). The Wallpaper Add-On (its picture texture replaces Photo Mode's plain white
        // stand-in) and Text Bolden (its menu layout replaces the normal one) must come first.
        int top = lines.FindIndex(delegate(string s) { return s.Trim() == "{"; });
        if (top >= 0)
            foreach (string f in First)
            {
                string want = f;
                int i = lines.FindIndex(delegate(string s) { var m = Line.Match(s); return m.Success && m.Groups[1].Value.Equals(want, StringComparison.OrdinalIgnoreCase); });
                if (i > top + 1) { string l = lines[i]; lines.RemoveAt(i); lines.Insert(top + 1, l); }
            }
        // v53: Photo Mode and Cinematic Mode both bring the pause-menu button. With both installed it
        // must say PHOTO MODE (Photo Mode has every tab, CINEMA included), so photomode.vpk goes above.
        int ip = lines.FindIndex(delegate(string s) { var m = Line.Match(s); return m.Success && m.Groups[1].Value.Equals("photomode.vpk", StringComparison.OrdinalIgnoreCase); });
        int ic = lines.FindIndex(delegate(string s) { var m = Line.Match(s); return m.Success && m.Groups[1].Value.Equals("cinematicmode.vpk", StringComparison.OrdinalIgnoreCase); });
        if (ip > ic && ic >= 0) { string l = lines[ip]; lines.RemoveAt(ip); lines.Insert(ic, l); }
        File.WriteAllLines(g.AddonListFile, lines.ToArray());
    }
    // (pm_personal_menu.vpk: an optional personal pause-menu add-on of the mod author; the apps never make it)
    static readonly string[] First = { "pm_wallpaper.vpk", "0pm_textstyle.vpk", "pm_personal_menu.vpk" };
}

// ======================================================================
//  The mods
// ======================================================================
class Mod
{
    public string Id, Name, Vpk, Marker, Blurb;
    public Mod(string id, string name, string vpk, string marker, string blurb) { Id = id; Name = name; Vpk = vpk; Marker = marker; Blurb = blurb; }
    public static readonly Mod[] All = {
        new Mod("photo", "Photo Mode", "photomode.vpk", "scripts/vscripts/photomode/pm_photo.nut",
            "The Photo Mode menu: free camera, poses, spawning, lights, effects, photos. In game: pause menu > PHOTO MODE, or F4. Needs nothing else."),
        new Mod("cinema", "Cinematic Mode", "cinematicmode.vpk", "scripts/vscripts/photomode/pm_cinema.nut",
            "The CINEMA tab: record your moves, bots play them back, movie cameras. Needs SourceMod + MetaMod (this app adds them) and the game started with -insecure."),
        new Mod("wall", "Wallpaper Add-On (PM&CM)", "pm_wallpaper.vpk", "scripts/vscripts/photomode/pm_wall.nut",
            "Pictures behind the menu windows, BPEM (move / zoom them) and Text Bolden. Needs Photo Mode or Cinematic Mode (from the Workshop or an app).") };
    public static Mod Get(string id) { foreach (Mod m in All) if (m.Id == id) return m; return null; }
}

enum ModState { NotInstalled, On, Off, Workshop, NeedsRepair }

// ======================================================================
//  Installing / switching / removing
// ======================================================================
class Installer
{
    public Game G;
    public string Payload;
    public Action<string> Log = delegate { };
    public const string TextVpk = "0pm_textstyle.vpk";   // (the "0" makes it load before the menu mods, so its layout wins)

    public Installer(Game g, string payload) { G = g; Payload = payload; }

    string Local(Mod m) { return Path.Combine(G.Addons, m.Vpk); }
    public bool Installed(Mod m) { return File.Exists(Local(m)); }
    void NeedGameClosed() { if (Game.Running) throw new Exception("Left 4 Dead 2 is running. Close the game first."); }

    // ---------- Steam Workshop copies of these mods ----------
    Dictionary<string, List<string>> wsCache = new Dictionary<string, List<string>>();
    // every Workshop add-on that contains one of these mods -> the mod ids inside it
    public Dictionary<string, List<string>> WorkshopMods()
    {
        var r = new Dictionary<string, List<string>>();
        if (!Directory.Exists(G.Workshop)) return r;
        foreach (string f in Directory.GetFiles(G.Workshop, "*.vpk"))
        {
            string key = f + "|" + File.GetLastWriteTimeUtc(f).Ticks;
            List<string> ids;
            if (!wsCache.TryGetValue(key, out ids))
            {
                ids = new List<string>();
                try
                {
                    var files = new HashSet<string>(VpkDir.Files(f));
                    foreach (Mod m in Mod.All) if (files.Contains(m.Marker)) ids.Add(m.Id);
                }
                catch (Exception) { }
                wsCache[key] = ids;
            }
            if (ids.Count > 0) r["workshop\\" + Path.GetFileName(f)] = ids;
        }
        return r;
    }
    public bool WorkshopOn(Mod m)
    {
        foreach (var kv in WorkshopMods()) if (kv.Value.Contains(m.Id) && AddonList.Get(G, kv.Key) == "1") return true;
        return false;
    }

    // ---------- state ----------
    string PluginOn { get { return Path.Combine(G.SM, @"plugins\pm_cinema.smx"); } }
    string PluginOff { get { return Path.Combine(G.SM, @"plugins\disabled\pm_cinema.smx"); } }
    public bool SmInstalled { get { return File.Exists(Path.Combine(G.SM, @"bin\sourcemod_mm.dll")) && Directory.Exists(Path.Combine(G.Addons, "metamod")); } }
    public bool SmOn { get { return File.Exists(Path.Combine(G.Addons, "metamod.vdf")); } }

    public ModState State(Mod m)
    {
        if (!Installed(m)) return WorkshopOn(m) ? (m.Id == "cinema" ? ModState.NeedsRepair : ModState.Workshop) : ModState.NotInstalled;
        bool on = AddonList.Get(G, m.Vpk) != "0";
        if (m.Id == "cinema" && on && !File.Exists(PluginOn)) return ModState.NeedsRepair;
        return on ? ModState.On : ModState.Off;
    }

    static void CopyDir(string from, string to, bool overwrite)
    {
        Directory.CreateDirectory(to);
        foreach (string f in Directory.GetFiles(from)) { string t = Path.Combine(to, Path.GetFileName(f)); if (overwrite || !File.Exists(t)) File.Copy(f, t, true); }
        foreach (string d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)), overwrite);
    }

    // ---------- install ----------
    public void Install(Mod m)
    {
        NeedGameClosed();
        CleanOldVersions();
        Directory.CreateDirectory(G.Addons);
        if (m.Id == "wall") BuildWallpaper();
        else
        {
            string src = Path.Combine(Payload, @"addons\" + m.Vpk);
            if (!File.Exists(src)) throw new Exception("The package is missing: " + src + " (keep the 'payload' folder next to the app).");
            File.Copy(src, Local(m), true);
        }
        AddonList.Set(G, m.Vpk, "1");
        Log(m.Name + ": addons\\" + m.Vpk);
        if (m.Id == "cinema") InstallCinemaPlugin();
        if (m.Id == "wall") ApplyTextStyle(true);
        WorkshopDuplicates();
        Log(m.Name + ": installed and ON. Start (or restart) the game to use it.");
    }

    // A Steam Workshop copy of a mod this app also installed would load twice. It is switched off
    // only when every mod inside it is installed here too (so nothing else goes missing);
    // Uninstall here switches it back on.
    void WorkshopDuplicates()
    {
        var st = G.LoadState();
        string offList; st.TryGetValue("workshop_off", out offList);
        var off = new List<string>((offList ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
        foreach (var kv in WorkshopMods())
        {
            if (AddonList.Get(G, kv.Key) != "1") continue;
            bool all = true;
            foreach (string id in kv.Value) if (!Installed(Mod.Get(id))) all = false;
            if (all)
            {
                AddonList.Set(G, kv.Key, "0");
                if (!off.Contains(kv.Key)) off.Add(kv.Key);
                Log("Switched off the Steam Workshop copy " + kv.Key + " (the same mod is now installed here, so it would load twice). Uninstalling here switches it back on.");
            }
            else if (kv.Value.Contains("wall") && Installed(Mod.Get("wall")))
                Log("Note: the Steam Workshop add-on " + kv.Key + " has its own copy of the wallpaper pictures. If your own pictures don't show, switch it off in the game's Add-ons menu.");
        }
        st["workshop_off"] = string.Join(";", off.ToArray());
        G.SaveState(st);
    }
    void WorkshopBackOn()
    {
        var st = G.LoadState();
        string offList; if (!st.TryGetValue("workshop_off", out offList) || offList == "") return;
        var keep = new List<string>();
        foreach (string w in offList.Split(';'))
        {
            List<string> ids;
            if (!WorkshopMods().TryGetValue(w, out ids)) continue;
            bool stillHere = false;
            foreach (string id in ids) if (Installed(Mod.Get(id))) stillHere = true;
            if (stillHere) { keep.Add(w); continue; }
            AddonList.Set(G, w, "1");
            Log("Switched the Steam Workshop copy " + w + " back on.");
        }
        st["workshop_off"] = string.Join(";", keep.ToArray());
        G.SaveState(st);
    }

    // v47-v51 kept the mods in folders listed in gameinfo.txt; these versions use normal add-ons.
    public bool HasOldVersion()
    {
        foreach (string d in new[] { "PhotoMode", "CinematicMode", "PMWallpaper" }) if (Directory.Exists(Path.Combine(G.Base, d))) return true;
        if (File.Exists(G.GameInfo)) foreach (string l in File.ReadAllLines(G.GameInfo)) if (IsOldLine(l)) return true;
        return OldMenuButton();
    }
    static bool IsOldLine(string line)
    {
        string t = line.Trim();
        if (t.StartsWith("//PMM-OFF")) t = t.Substring(9).Trim();
        string[] p = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        return p.Length == 2 && p[0].Equals("Game", StringComparison.OrdinalIgnoreCase)
            && (p[1].Equals("PhotoMode", StringComparison.OrdinalIgnoreCase) || p[1].Equals("CinematicMode", StringComparison.OrdinalIgnoreCase) || p[1].Equals("PMWallpaper", StringComparison.OrdinalIgnoreCase));
    }
    // the old addons\photomode.vpk held only the pause menu button (no scripts)
    bool OldMenuButton()
    {
        string f = Path.Combine(G.Addons, "photomode.vpk");
        if (!File.Exists(f)) return false;
        try { return !VpkDir.Files(f).Contains("scripts/vscripts/photomode/pm_main.nut"); } catch (Exception) { return false; }
    }
    public void CleanOldVersions()
    {
        if (!HasOldVersion()) return;
        NeedGameClosed();
        if (File.Exists(G.GameInfo))
        {
            var lines = new List<string>(File.ReadAllLines(G.GameInfo));
            int n = lines.RemoveAll(IsOldLine);
            if (n > 0) { File.WriteAllLines(G.GameInfo, lines.ToArray()); Log("Old version: removed its " + n + " line(s) from gameinfo.txt (PhotoMode / CinematicMode / PMWallpaper)."); }
        }
        // your own pictures from the old Window Wallpaper folder move to ems\photomode\my_pictures
        string oldPics = Path.Combine(G.Base, @"PMWallpaper\pictures");
        string uf = Path.Combine(oldPics, "user.txt");
        if (File.Exists(uf))
            foreach (string l in File.ReadAllLines(uf))
            {
                string[] p = l.Split('|');
                if (p.Length < 2 || !File.Exists(Path.Combine(oldPics, p[0]))) continue;
                Wall.AddFile(G, File.ReadAllBytes(Path.Combine(oldPics, p[0])), Path.GetExtension(p[0]), p[1]);
                Log("Kept your picture '" + p[1] + "' (now in left4dead2\\ems\\photomode\\my_pictures).");
            }
        foreach (string d in new[] { "PhotoMode", "CinematicMode", "PMWallpaper" })
        {
            string p = Path.Combine(G.Base, d);
            if (Directory.Exists(p)) { Directory.Delete(p, true); Log("Old version: removed the folder " + p); }
        }
        if (OldMenuButton())
        {
            File.Delete(Path.Combine(G.Addons, "photomode.vpk"));
            if (!App.Has("photo")) AddonList.Set(G, "photomode.vpk", null);
            Log("Old version: removed the old pause-menu-only addons\\photomode.vpk (each mod has its own menu button now).");
        }
    }

    void InstallCinemaPlugin()
    {
        var st = G.LoadState();
        if (!SmInstalled)
        {
            string b = Path.Combine(Payload, @"sourcemod_bundle\addons");
            if (!Directory.Exists(b)) throw new Exception("SourceMod / MetaMod package missing: " + b);
            CopyDir(b, G.Addons, false);
            st["sourcemod"] = "installed by manager";
            Log("Installed MetaMod:Source and SourceMod (needed by Cinematic Mode) into addons\\.");
        }
        else if (!st.ContainsKey("sourcemod")) st["sourcemod"] = "was already there";
        G.SaveState(st);
        SmSwitch(true);
        if (File.Exists(PluginOff)) File.Delete(PluginOff);
        File.Copy(Path.Combine(Payload, @"cinema_plugin\pm_cinema.smx"), PluginOn, true);
        Log("Cinematic Mode plugin: addons\\sourcemod\\plugins\\pm_cinema.smx");
    }

    // ---------- on / off ----------
    public void Switch(Mod m, bool on)
    {
        NeedGameClosed();
        if (!Installed(m)) throw new Exception(m.Name + " is not installed by this app.");
        AddonList.Set(G, m.Vpk, on ? "1" : "0");
        if (m.Id == "cinema")
        {
            if (on)
            {
                if (File.Exists(PluginOff)) { if (File.Exists(PluginOn)) File.Delete(PluginOn); File.Move(PluginOff, PluginOn); }
                else if (!File.Exists(PluginOn)) InstallCinemaPlugin();
                SmSwitch(true);
            }
            else
            {
                if (File.Exists(PluginOn)) { Directory.CreateDirectory(Path.GetDirectoryName(PluginOff)); if (File.Exists(PluginOff)) File.Delete(PluginOff); File.Move(PluginOn, PluginOff); }
                SmSwitch(false);
            }
        }
        if (m.Id == "wall" && File.Exists(Path.Combine(G.Addons, TextVpk))) { AddonList.Set(G, TextVpk, on ? "1" : "0"); WriteApplied(on && TextStyle.Load(G).Bold); }
        Log(m.Name + (on ? ": ON." : ": OFF (files kept; switch it on again any time)."));
    }
    // MetaMod's loader files: addons\metamod.vdf / metamod_x64.vdf  ->  .vdf.off
    public void SmSwitch(bool on)
    {
        foreach (string n in new[] { "metamod.vdf", "metamod_x64.vdf" })
        {
            string a = Path.Combine(G.Addons, n), b = a + ".off";
            if (on && File.Exists(b)) { if (File.Exists(a)) File.Delete(a); File.Move(b, a); }
            if (!on && File.Exists(a)) { if (File.Exists(b)) File.Delete(b); File.Move(a, b); }
        }
        Log("SourceMod / MetaMod: " + (on ? "ON (start the game with -insecure)." : "OFF (not loaded by the game)."));
    }

    // ---------- uninstall ----------
    public void Uninstall(Mod m)
    {
        NeedGameClosed();
        if (File.Exists(Local(m))) File.Delete(Local(m));
        AddonList.Set(G, m.Vpk, null);
        Log("Removed addons\\" + m.Vpk);
        if (m.Id == "cinema")
        {
            foreach (string f in new[] { PluginOn, PluginOff }) if (File.Exists(f)) File.Delete(f);
            Log("Removed the Cinematic Mode plugin. Your recorded takes (left4dead2\\ems\\photomode) are kept.");
            var st = G.LoadState();
            string how;
            if (st.TryGetValue("sourcemod", out how) && how == "installed by manager") RemoveSourceMod();
            else if (SmInstalled) Log("SourceMod / MetaMod were already there before - left installed (use 'Remove SourceMod' to take them off).");
        }
        if (m.Id == "wall")
        {
            string t = Path.Combine(G.Addons, TextVpk);
            if (File.Exists(t)) File.Delete(t);
            AddonList.Set(G, TextVpk, null);
            WriteApplied(false);
            Log("Your own pictures are kept in left4dead2\\ems\\photomode\\my_pictures (delete that folder to remove them too).");
        }
        WorkshopBackOn();
        Log(m.Name + ": uninstalled.");
    }
    public void RemoveSourceMod()
    {
        NeedGameClosed();
        foreach (string n in new[] { "metamod.vdf", "metamod_x64.vdf", "metamod.vdf.off", "metamod_x64.vdf.off" })
        { string f = Path.Combine(G.Addons, n); if (File.Exists(f)) File.Delete(f); }
        foreach (string n in new[] { "metamod", "sourcemod" })
        { string d = Path.Combine(G.Addons, n); if (Directory.Exists(d)) Directory.Delete(d, true); }
        var st = G.LoadState(); st.Remove("sourcemod"); G.SaveState(st);
        Log("Removed MetaMod:Source and SourceMod (addons\\metamod, addons\\sourcemod and the .vdf files).");
    }

    // ---------- wallpaper: built-in pictures + yours -> addons\pm_wallpaper.vpk ----------
    string Run(string exe, string args, string dir)
    {
        var psi = new ProcessStartInfo(exe, args);
        psi.WorkingDirectory = dir; psi.UseShellExecute = false; psi.CreateNoWindow = true;
        using (var p = Process.Start(psi)) { if (!p.WaitForExit(180000)) { p.Kill(); throw new Exception(Path.GetFileName(exe) + " took too long."); } return ""; }
    }
    // the game's own tool (left4dead2\..\bin\vpk.exe) packs a folder into an add-on file
    string Pack(string stage)
    {
        if (!File.Exists(G.VpkExe)) throw new Exception("The game's bin\\vpk.exe is missing (Steam > Left 4 Dead 2 > Properties > Verify files).");
        string vpk = stage + ".vpk";
        if (File.Exists(vpk)) File.Delete(vpk);
        Run(G.VpkExe, "\"" + Path.GetFileName(stage) + "\"", Path.GetDirectoryName(stage));
        if (!File.Exists(vpk)) throw new Exception("vpk.exe did not make the add-on file.");
        return vpk;
    }
    public void BuildWallpaper()
    {
        NeedGameClosed();
        string pre = Path.Combine(Payload, @"addons\pm_wallpaper.vpk");
        var mine = Wall.Mine(G);
        string target = Path.Combine(G.Addons, "pm_wallpaper.vpk");
        bool own = Wall.BuiltinCount(Payload) > 0;   // (the GitHub downloads have no built-in pictures)
        string src = PictureSource();
        if (mine.Count == 0 && own && !Wall.FitOn(G))
        {
            if (!File.Exists(pre)) throw new Exception("The package is missing: " + pre);
            File.Copy(pre, target, true);
            Log("Wallpaper Add-On: " + Wall.BuiltinCount(Payload) + " built-in pictures.");
            return;
        }
        string work = Path.Combine(Path.GetTempPath(), "pm_wall_build");
        if (Directory.Exists(work)) Directory.Delete(work, true);
        string stage = Path.Combine(work, "pm_wallpaper");
        CopyDir(Path.Combine(Payload, @"wallpaper\stage"), stage, true);
        if (BuiltinNames().Count == 0)
            Log("Wallpaper Add-On: no built-in pictures found on this PC (this download doesn't include them - subscribe to the Wallpaper Add-On or All In One on the Steam Workshop, then click 'Put my pictures in the game' again). Only your own pictures go in for now.");
        Wall.BuildWithMine(src, G, stage, Log);
        File.Copy(Pack(stage), target, true);
        Directory.Delete(work, true);
        Log("Wallpaper Add-On: " + (src == pre ? (own ? "built-in pictures + " : "") : "the built-in pictures of " + Path.GetFileName(src) + " + ") + mine.Count + " of yours put into addons\\pm_wallpaper.vpk.");
    }
    // Where the built-in pictures come from: this app's package, or - for the GitHub download, which
    // has none - a Steam Workshop copy of the Wallpaper Add-On / All In One already on this PC
    // (only READ; the Workshop file itself is never changed).
    string PictureSource()
    {
        string pre = Path.Combine(Payload, @"addons\pm_wallpaper.vpk");
        if (Wall.BuiltinCount(Payload) > 0) return pre;
        foreach (var kv in WorkshopMods())
        {
            if (!kv.Value.Contains("wall")) continue;
            string f = Path.Combine(G.Addons, kv.Key);
            try { if (VpkDir.Read(f, "materials/vgui/photomode/pm_wallpics.vtf") != null && VpkDir.Read(f, "scripts/vscripts/photomode/pm_wall_list.nut") != null) return f; }
            catch (Exception) { }
        }
        // v53: or an add-on placed straight in addons\ (e.g. photomode_allinone.vpk copied there by hand).
        // Not pm_wallpaper.vpk: that is the one this app makes, and it holds your own pictures too.
        if (Directory.Exists(G.Addons))
            foreach (string f in Directory.GetFiles(G.Addons, "*.vpk"))
            {
                if (Path.GetFileName(f).Equals("pm_wallpaper.vpk", StringComparison.OrdinalIgnoreCase)) continue;
                string key = f + "|" + File.GetLastWriteTimeUtc(f).Ticks;
                bool has;
                if (!picCache.TryGetValue(key, out has))
                {
                    has = false;
                    try
                    {
                        var files = new HashSet<string>(VpkDir.Files(f));
                        has = files.Contains("materials/vgui/photomode/pm_wallpics.vtf") && files.Contains("scripts/vscripts/photomode/pm_wall_list.nut");
                    }
                    catch (Exception) { }
                    picCache[key] = has;
                }
                if (has) return f;
            }
        return pre;
    }
    static readonly Dictionary<string, bool> picCache = new Dictionary<string, bool>();
    // v53: the built-in pictures' names, from wherever they come from (this app's package, or a
    // Workshop / All In One copy on this PC). Empty = no built-in pictures found.
    public List<string> BuiltinNames()
    {
        var r = new List<string>();
        foreach (var p in Wall.Builtin(Payload)) r.Add(p[1]);
        if (r.Count > 0) return r;
        string src = PictureSource();
        try
        {
            byte[] bl = File.Exists(src) ? VpkDir.Read(src, "scripts/vscripts/photomode/pm_wall_list.nut") : null;
            if (bl != null)
                foreach (string l in Encoding.UTF8.GetString(bl).Split('\n'))
                {
                    var m = Regex.Match(l, "^\\s*\\[\"([^\"]*)\"");
                    if (m.Success) r.Add(m.Groups[1].Value);
                }
        }
        catch (Exception) { }
        return r;
    }

    // ---------- Text Bolden ----------
    // tells the game which font the menu really has (it sizes the text with it)
    public void WriteApplied(bool bold) { Directory.CreateDirectory(G.Ems); File.WriteAllText(Path.Combine(G.Ems, "textstyle_applied.txt"), bold ? "1" : "0"); }
    // builds addons\0pm_textstyle.vpk: the menu's HUD layout with the bold font and the colour.
    // Without Text Bolden that file is removed (the menu mods' own layout is used).
    public bool ApplyTextStyle(bool force)
    {
        var ts = TextStyle.Load(G);
        var st = G.LoadState();
        string done; if (!st.TryGetValue("textstyle", out done)) done = "";
        string target = Path.Combine(G.Addons, TextVpk);
        bool wallOn = Installed(Mod.Get("wall")) && AddonList.Get(G, Mod.Get("wall").Vpk) != "0";
        string want = wallOn && ts.Bold ? ts.Key : "off";
        if (!force && done == want && (want == "off") == !File.Exists(target)) return false;
        if (Game.Running) { Log("Text Bolden: applied once the game is closed (open this app again, or use its Start button)."); return false; }
        if (want == "off")
        {
            if (File.Exists(target)) { File.Delete(target); Log("Text Bolden: OFF (normal menu text)."); }
            AddonList.Set(G, TextVpk, null);
            WriteApplied(false);
        }
        else
        {
            string res0 = Path.Combine(Payload, @"menu_src\resource\ui\hud\hudscriptedmode.res");
            if (!File.Exists(res0)) { Log("Text Bolden: payload\\menu_src is missing."); return false; }
            string work = Path.Combine(Path.GetTempPath(), "pm_textstyle_build");
            if (Directory.Exists(work)) Directory.Delete(work, true);
            string stage = Path.Combine(work, "0pm_textstyle");
            string res = Path.Combine(stage, @"resource\ui\hud\hudscriptedmode.res");
            Directory.CreateDirectory(Path.GetDirectoryName(res));
            // same typeface and size as the normal menu font, but extra bold and with a shadow
            string t = File.ReadAllText(res0);
            t = Regex.Replace(t, "(\"font\"\\s+)\"DefaultSmall\"", "$1\"DefaultDropShadowBold\"");
            t = Regex.Replace(t, "(\"ControlName\"\\s+\"Label\")", "$1\r\n\t\t\"fgcolor_override\"\t\"" + ts.Col.R + " " + ts.Col.G + " " + ts.Col.B + " 255\"");
            File.WriteAllText(res, t);
            File.WriteAllText(Path.Combine(stage, "addoninfo.txt"),
                "\"AddonInfo\"\r\n{\r\n\taddontitle\t\t\"Photo Mode - Text Bolden (made by the Wallpaper Add-On app)\"\r\n\taddonversion\t\t\"1\"\r\n\taddonauthor\t\t\"Photo Mode apps\"\r\n\taddonDescription\t\"Bold, coloured menu text for Photo Mode / Cinematic Mode.\"\r\n\taddonContent_Script\t0\r\n}\r\n");
            File.Copy(Pack(stage), target, true);
            Directory.Delete(work, true);
            AddonList.Set(G, TextVpk, "1");
            WriteApplied(true);
            Log("Text Bolden: ON, colour " + ts.Col.R + " " + ts.Col.G + " " + ts.Col.B + ". Shows the next time the game starts.");
        }
        st["textstyle"] = want; G.SaveState(st);
        return true;
    }
}

// ======================================================================
//  Text Bolden: left4dead2\ems\photomode\textstyle.txt  (bold=0/1, color=R G B)
//  written by the game (HUD tab > Text Bolden) or by this window
// ======================================================================
class TextStyle
{
    public bool Bold;
    public Color Col = Color.White;
    public string Key { get { return (Bold ? "1" : "0") + "|" + Col.R + " " + Col.G + " " + Col.B; } }
    public static string File_(Game g) { return Path.Combine(g.Ems, "textstyle.txt"); }
    public static TextStyle Load(Game g)
    {
        var s = new TextStyle();
        string f = File_(g);
        if (!File.Exists(f)) return s;
        foreach (string l in File.ReadAllLines(f))
        {
            string[] p = l.Split('=');
            if (p.Length != 2) continue;
            if (p[0].Trim() == "bold") s.Bold = p[1].Trim() == "1";
            if (p[0].Trim() == "color")
            {
                string[] c = p[1].Trim().Split(' ');
                int r, gg, b;
                if (c.Length == 3 && int.TryParse(c[0], out r) && int.TryParse(c[1], out gg) && int.TryParse(c[2], out b))
                    s.Col = Color.FromArgb(Math.Min(255, Math.Max(0, r)), Math.Min(255, Math.Max(0, gg)), Math.Min(255, Math.Max(0, b)));
            }
        }
        return s;
    }
    public void Save(Game g)
    {
        Directory.CreateDirectory(g.Ems);
        File.WriteAllText(File_(g), "bold=" + (Bold ? 1 : 0) + "\r\ncolor=" + Col.R + " " + Col.G + " " + Col.B + "\r\n");
    }
}

// ======================================================================
//  Wallpaper pictures
//  built in: payload\wallpaper\pictures\order.txt (file|Name) -> payload\addons\pm_wallpaper.vpk
//  yours:    left4dead2\ems\photomode\my_pictures\order.txt (file|Name) + the picture files
//  In the add-on: materials\vgui\photomode\pm_wallpics.vtf (frame 0 white, frame n = picture n)
//                 scripts\vscripts\photomode\pm_wall_list.nut (names + shapes, same order)
// ======================================================================
static class Wall
{
    public const int Size = 1024;

    static List<string[]> ReadOrder(string dir)
    {
        var r = new List<string[]>();
        string f = Path.Combine(dir, "order.txt");
        if (!File.Exists(f)) return r;
        foreach (string l in File.ReadAllLines(f))
        {
            string[] p = l.Split('|');
            if (p.Length >= 2 && p[0].Trim() != "" && File.Exists(Path.Combine(dir, p[0].Trim()))) r.Add(new[] { p[0].Trim(), p[1].Trim() });
        }
        return r;
    }
    static void SaveOrder(string dir, List<string[]> o)
    {
        var sb = new StringBuilder();
        foreach (var p in o) sb.Append(p[0] + "|" + p[1] + "\r\n");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "order.txt"), sb.ToString());
    }
    public static List<string[]> Mine(Game g) { return ReadOrder(g.MyPictures); }
    public static List<string[]> Builtin(string payload) { return ReadOrder(Path.Combine(payload, @"wallpaper\pictures")); }
    public static int BuiltinCount(string payload) { return Builtin(payload).Count; }

    public static string CleanName(string n)
    {
        var sb = new StringBuilder();
        foreach (char c in n) if (c >= ' ' && c != '|' && c != '"' && c != '\\' && c < 127) sb.Append(c);
        string s = sb.ToString().Trim();
        if (s.Length > 28) s = s.Substring(0, 28).Trim();
        return s == "" ? "My picture" : s;
    }
    static string UniqueName(List<string[]> taken, string n)
    {
        string b = n; int k = 2;
        while (true) { bool used = false; foreach (var p in taken) if (p[1].Equals(n, StringComparison.OrdinalIgnoreCase)) used = true; if (!used) return n; n = b + " " + k++; }
    }
    // adds a picture (already checked to be a picture); returns its name
    public static string AddFile(Game g, byte[] data, string ext, string name)
    {
        var o = Mine(g);
        name = UniqueName(o, CleanName(name));
        if (ext == null || ext.Length < 2 || ext.Length > 6) ext = ".img";
        string file = "pic_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ext;
        Directory.CreateDirectory(g.MyPictures);
        File.WriteAllBytes(Path.Combine(g.MyPictures, file), data);
        o.Add(new[] { file, name });
        SaveOrder(g.MyPictures, o);
        return name;
    }
    public static void Remove(Game g, int i)
    {
        var o = Mine(g); if (i < 0 || i >= o.Count) return;
        string f = Path.Combine(g.MyPictures, o[i][0]); if (File.Exists(f)) File.Delete(f);
        o.RemoveAt(i); SaveOrder(g.MyPictures, o);
    }
    public static void Rename(Game g, int i, string name)
    {
        var o = Mine(g); if (i < 0 || i >= o.Count) return;
        o[i][1] = ""; o[i][1] = UniqueName(o, CleanName(name)); SaveOrder(g.MyPictures, o);
    }
    public static void Move(Game g, int i, int dir)
    {
        var o = Mine(g); int j = i + dir;
        if (i < 0 || i >= o.Count || j < 0 || j >= o.Count) return;
        var t = o[i]; o[i] = o[j]; o[j] = t; SaveOrder(g.MyPictures, o);
    }

    static int[] White() { var w = new int[Size * Size]; for (int i = 0; i < w.Length; i++) w[i] = -1; return w; }
    static string Aspect(Bitmap b) { return (b.Width / (double)b.Height).ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture); }
    static void WriteList(string stage, List<string> lines)
    {
        string f = Path.Combine(stage, @"scripts\vscripts\photomode\pm_wall_list.nut");
        Directory.CreateDirectory(Path.GetDirectoryName(f));
        File.WriteAllText(f, "// Wallpaper Add-On: picture names and shapes (width / height). Picture n = frame n of pm_wallpics.vtf.\n::PM_WallBuiltin <- [\n"
            + string.Join(",\n", lines.ToArray()) + "\n];\n");
    }
    static void AddPic(List<int[]> frames, List<string> list, string file, string name, Action<string> log, bool fit = false)
    {
        try
        {
            using (Bitmap b = Pictures.Load(File.ReadAllBytes(file)))
            {
                if (fit)
                {
                    frames.Add(FitFrame(b, new RectangleF(0, 0, b.Width, b.Height), b.Width / (double)b.Height));
                    list.Add("\t[\"" + CleanName(name) + "\", " + FitAspect + "]");
                }
                else
                {
                    frames.Add(Pictures.Upscale(b, Size, Size));
                    list.Add("\t[\"" + CleanName(name) + "\", " + Aspect(b) + "]");
                }
            }
        }
        catch (Exception e) { log("Skipped picture '" + name + "': " + e.Message); }
    }

    // ---------- v53: "Fit pictures to 640 x 480" ----------
    // The menu windows are about 4:3, so a 640 x 480 picture fills them with no big zoom or cut.
    // Each picture is cut to 4:3 from its middle (not stretched), made 640 x 480, then put in its frame.
    // On / off: ems\photomode\wall_fit.txt ("1" = on). Applies to the built-in pictures and yours.
    public const int FitW = 640, FitH = 480;
    const string FitAspect = "1.3333";
    static string FitFile(Game g) { return Path.Combine(g.Ems, "wall_fit.txt"); }
    public static bool FitOn(Game g) { try { return File.Exists(FitFile(g)) && File.ReadAllText(FitFile(g)).Trim() == "1"; } catch (Exception) { return false; } }
    public static void SetFit(Game g, bool on) { Directory.CreateDirectory(g.Ems); File.WriteAllText(FitFile(g), on ? "1" : "0"); }
    // src = the area of b that holds the picture, aspect = the picture's real shape (width / height)
    static int[] FitFrame(Bitmap b, RectangleF src, double aspect)
    {
        double want = FitW / (double)FitH;
        RectangleF r = src;
        if (aspect > want) { float keep = (float)(want / aspect); r = new RectangleF(src.X + src.Width * (1 - keep) / 2, src.Y, src.Width * keep, src.Height); }
        else if (aspect < want) { float keep = (float)(aspect / want); r = new RectangleF(src.X, src.Y + src.Height * (1 - keep) / 2, src.Width, src.Height * keep); }
        using (var small = new Bitmap(FitW, FitH, PixelFormat.Format32bppArgb))
        {
            using (var gr = Graphics.FromImage(small))
            using (var ia = new ImageAttributes())
            {
                gr.InterpolationMode = InterpolationMode.HighQualityBicubic;
                gr.PixelOffsetMode = PixelOffsetMode.HighQuality;
                ia.SetWrapMode(WrapMode.TileFlipXY);   // (no dark rim at the edges)
                gr.DrawImage(b, new Rectangle(0, 0, FitW, FitH), r.X, r.Y, r.Width, r.Height, GraphicsUnit.Pixel, ia);
            }
            return Pictures.Upscale(small, Size, Size);
        }
    }
    // a finished frame (the picture stretched over Size x Size) -> the same picture fitted to 640 x 480
    static int[] FitStoredFrame(int[] frame, double aspect)
    {
        using (var b = new Bitmap(Size, Size, PixelFormat.Format32bppArgb))
        {
            var bd = b.LockBits(new Rectangle(0, 0, Size, Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(frame, 0, bd.Scan0, frame.Length); b.UnlockBits(bd);
            return FitFrame(b, new RectangleF(0, 0, Size, Size), aspect);
        }
    }
    static void Finish(string stage, List<int[]> frames, List<string> list, Action<string> log)
    {
        string outDir = Path.Combine(stage, @"materials\vgui\photomode");
        Directory.CreateDirectory(outDir);
        // full colour (no compression blocks); with very many pictures compressed to save memory
        bool dxt = frames.Count > 90;
        Vtf.Write(Path.Combine(outDir, "pm_wallpics.vtf"), Size, Size, frames, dxt);
        if (dxt) log("Very many pictures: they are stored compressed (a bit lower quality) to save memory.");
        WriteList(stage, list);
    }
    // the build: all built-in pictures from scratch
    public static void BuildBuiltin(string picDir, string stage, Action<string> log)
    {
        var frames = new List<int[]> { White() }; var list = new List<string>();
        foreach (var p in ReadOrder(picDir)) AddPic(frames, list, Path.Combine(picDir, p[0]), p[1], log);
        Finish(stage, frames, list, log);
        log("Wallpaper Add-On: " + (frames.Count - 1) + " built-in picture(s).");
    }
    // the app: the finished built-in pictures + yours
    public static void BuildWithMine(string pre, Game g, string stage, Action<string> log)
    {
        var frames = new List<int[]>(); var list = new List<string>();
        // the finished built-in pictures come out of an add-on file (the payload's, or a Workshop copy)
        byte[] bv = File.Exists(pre) ? VpkDir.Read(pre, "materials/vgui/photomode/pm_wallpics.vtf") : null;
        byte[] bl = File.Exists(pre) ? VpkDir.Read(pre, "scripts/vscripts/photomode/pm_wall_list.nut") : null;
        bool fit = FitOn(g);
        if (bv != null && bl != null)
        {
            using (var ms = new MemoryStream(bv)) frames.AddRange(Vtf.ReadFrames(ms));
            foreach (string l in Encoding.UTF8.GetString(bl).Split('\n')) if (l.TrimStart().StartsWith("[\"")) list.Add("\t" + l.Trim().TrimEnd(','));
            if (fit)
            {
                // v53: the built-in pictures fitted to 640 x 480 too (frame 0 is the plain white one)
                var shape = new Regex("^\\s*\\[\"([^\"]*)\",\\s*([0-9.]+)\\]");
                for (int i = 0; i < list.Count && i + 1 < frames.Count; i++)
                {
                    var m = shape.Match(list[i]);
                    if (!m.Success) continue;
                    double a;
                    if (!double.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out a) || a < 0.05) a = 1.0;
                    frames[i + 1] = FitStoredFrame(frames[i + 1], a);
                    list[i] = "\t[\"" + m.Groups[1].Value + "\", " + FitAspect + "]";
                }
            }
        }
        else frames.Add(White());
        foreach (var p in Mine(g)) AddPic(frames, list, Path.Combine(g.MyPictures, p[0]), p[1], log, fit);
        if (fit) log("Wallpaper Add-On: all pictures fitted to " + FitW + " x " + FitH + " (4:3, cut from the middle).");
        Finish(stage, frames, list, log);
    }
}

static class Pictures
{
    // any picture Windows can open (jpg, png, bmp, gif, tiff, webp / heic with Windows' codecs)
    public static Bitmap Load(byte[] data)
    {
        try
        {
            using (var ms = new MemoryStream(data))
            {
                var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(ms,
                    System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                System.Windows.Media.Imaging.BitmapSource src = dec.Frames[0];
                var conv = new System.Windows.Media.Imaging.FormatConvertedBitmap(src, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                int w = conv.PixelWidth, h = conv.PixelHeight;
                if (w < 1 || h < 1) throw new Exception("empty picture");
                var px = new int[w * h];
                conv.CopyPixels(px, w * 4, 0);
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                for (int y = 0; y < h; y++) Marshal.Copy(px, y * w, bd.Scan0 + y * bd.Stride, w);
                bmp.UnlockBits(bd);
                return bmp;
            }
        }
        catch (Exception)
        {
            using (var ms = new MemoryStream(data))
            using (var im = Image.FromStream(ms))
                return new Bitmap(im);
        }
    }
    // ---------- v52: sharper enlarging ----------
    // Lanczos-3 resize (keeps edges much crisper than Windows' bicubic), then an unsharp mask whose
    // size follows how much the picture was enlarged, with a small threshold so flat areas and
    // JPEG noise are left alone.
    public static int[] Upscale(Bitmap b, int w, int h)
    {
        int sw = b.Width, sh = b.Height;
        float[][] ch = Planes(b);
        double up = Math.Max(w / (double)sw, h / (double)sh);
        var o = new int[w * h];
        var res = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            float[] t = ResampleX(ch[c], sw, sh, w);
            res[c] = ResampleY(t, w, sh, h);
            if (up > 1.25) Unsharp(res[c], w, h, Math.Min(3.0, 0.42 * up), up > 4.5 ? 0.55 : (up > 3.0 ? 0.75 : 0.6), 3f);
        }
        for (int i = 0; i < o.Length; i++)
            o[i] = unchecked((int)0xFF000000) | (C8(res[0][i]) << 16) | (C8(res[1][i]) << 8) | C8(res[2][i]);
        return o;
    }
    static int C8(float v) { int i = (int)(v + 0.5f); return i < 0 ? 0 : (i > 255 ? 255 : i); }
    static float[][] Planes(Bitmap b)
    {
        int w = b.Width, h = b.Height;
        var px = new int[w * h];
        using (var c = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(c)) { g.Clear(Color.Black); g.DrawImageUnscaled(b, 0, 0); }
            var bd = c.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            for (int y = 0; y < h; y++) Marshal.Copy(bd.Scan0 + y * bd.Stride, px, y * w, w);
            c.UnlockBits(bd);
        }
        var r = new float[3][] { new float[w * h], new float[w * h], new float[w * h] };
        for (int i = 0; i < px.Length; i++) { int p = px[i]; r[0][i] = (p >> 16) & 255; r[1][i] = (p >> 8) & 255; r[2][i] = p & 255; }
        return r;
    }
    static double Lanczos(double x)
    {
        x = Math.Abs(x);
        if (x < 1e-7) return 1.0;
        if (x >= 3.0) return 0.0;
        double px = Math.PI * x;
        return 3.0 * Math.Sin(px) * Math.Sin(px / 3.0) / (px * px);
    }
    // for every output position: the source positions and weights
    static void Weights(int src, int dst, out int[][] idx, out float[][] wt)
    {
        double scale = dst / (double)src, fs = Math.Min(1.0, scale), support = 3.0 / fs;
        idx = new int[dst][]; wt = new float[dst][];
        for (int i = 0; i < dst; i++)
        {
            double center = (i + 0.5) / scale - 0.5;
            int a = (int)Math.Ceiling(center - support), z = (int)Math.Floor(center + support);
            var li = new List<int>(); var lw = new List<double>(); double sum = 0;
            for (int j = a; j <= z; j++)
            {
                double wgt = Lanczos((j - center) * fs);
                if (wgt == 0) continue;
                li.Add(Math.Min(src - 1, Math.Max(0, j))); lw.Add(wgt); sum += wgt;
            }
            idx[i] = li.ToArray(); wt[i] = new float[lw.Count];
            for (int k = 0; k < lw.Count; k++) wt[i][k] = (float)(lw[k] / sum);
        }
    }
    static float[] ResampleX(float[] s, int sw, int sh, int dw)
    {
        int[][] idx; float[][] wt; Weights(sw, dw, out idx, out wt);
        var d = new float[dw * sh];
        for (int y = 0; y < sh; y++)
        {
            int row = y * sw, orow = y * dw;
            for (int x = 0; x < dw; x++) { float v = 0; int[] ii = idx[x]; float[] ww = wt[x]; for (int k = 0; k < ii.Length; k++) v += s[row + ii[k]] * ww[k]; d[orow + x] = v; }
        }
        return d;
    }
    static float[] ResampleY(float[] s, int w, int sh, int dh)
    {
        int[][] idx; float[][] wt; Weights(sh, dh, out idx, out wt);
        var d = new float[w * dh];
        for (int y = 0; y < dh; y++)
        {
            int[] ii = idx[y]; float[] ww = wt[y]; int orow = y * w;
            for (int k = 0; k < ii.Length; k++) { int row = ii[k] * w; float f = ww[k]; for (int x = 0; x < w; x++) d[orow + x] += s[row + x] * f; }
        }
        return d;
    }
    static void Unsharp(float[] p, int w, int h, double sigma, double amount, float threshold)
    {
        int r = (int)Math.Ceiling(sigma * 3);
        var k = new float[2 * r + 1]; double sum = 0;
        for (int i = -r; i <= r; i++) { k[i + r] = (float)Math.Exp(-i * i / (2 * sigma * sigma)); sum += k[i + r]; }
        for (int i = 0; i < k.Length; i++) k[i] = (float)(k[i] / sum);
        var t = new float[w * h]; var bl = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) { float v = 0; for (int i = -r; i <= r; i++) v += p[y * w + Math.Min(w - 1, Math.Max(0, x + i))] * k[i + r]; t[y * w + x] = v; }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) { float v = 0; for (int i = -r; i <= r; i++) v += t[Math.Min(h - 1, Math.Max(0, y + i)) * w + x] * k[i + r]; bl[y * w + x] = v; }
        for (int i = 0; i < p.Length; i++)
        {
            float d = p[i] - bl[i];
            if (Math.Abs(d) <= threshold) continue;
            d = d > 0 ? d - threshold : d + threshold;
            p[i] += (float)(amount * d);
        }
    }
    // unsharp mask: picture + amount * (picture - blurred picture)
    public static void Sharpen(int[] px, int w, int h, double amount)
    {
        var src = (int[])px.Clone();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int r = 0, g = 0, b = 0;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int q = src[Math.Min(h - 1, Math.Max(0, y + dy)) * w + Math.Min(w - 1, Math.Max(0, x + dx))];
                        r += (q >> 16) & 255; g += (q >> 8) & 255; b += q & 255;
                    }
                int c = src[y * w + x];
                int nr = Clamp((int)(((c >> 16) & 255) + amount * (((c >> 16) & 255) - r / 9.0)));
                int ng = Clamp((int)(((c >> 8) & 255) + amount * (((c >> 8) & 255) - g / 9.0)));
                int nb = Clamp((int)((c & 255) + amount * ((c & 255) - b / 9.0)));
                px[y * w + x] = unchecked((int)0xFF000000) | (nr << 16) | (ng << 8) | nb;
            }
    }
    static int Clamp(int v) { return v < 0 ? 0 : (v > 255 ? 255 : v); }
    public static int[] Stretch(Bitmap b, int w, int h)
    {
        using (var dst = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(dst))
            using (var ia = new ImageAttributes())
            {
                g.Clear(Color.Black);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                ia.SetWrapMode(WrapMode.TileFlipXY);   // (no dark seams at the edges)
                g.DrawImage(b, new Rectangle(0, 0, w, h), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, ia);
            }
            var px = new int[w * h];
            var bd = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            for (int y = 0; y < h; y++) Marshal.Copy(bd.Scan0 + y * bd.Stride, px, y * w, w);
            dst.UnlockBits(bd);
            return px;
        }
    }
}

// ======================================================================
//  VTF 7.2 writer: DXT1, all mipmaps, several frames
// ======================================================================
static class Vtf
{
    // dxt = true: DXT1 (small, some blocks / banding), false: BGR888 (full colour, 3 bytes a pixel)
    public static void Write(string path, int w, int h, List<int[]> frames, bool dxt)
    {
        // mip chain per frame (largest first)
        // (v52: no smaller copies - menu pictures are always shown near full size, and it saves memory)
        int mips = 1;
        var chain = new List<List<int[]>>();   // [frame][mip]
        foreach (int[] f in frames)
        {
            var c = new List<int[]>(); c.Add(f);
            int cw = w, ch = h;
            for (int m = 1; m < mips; m++) { int nw = Math.Max(1, cw / 2), nh = Math.Max(1, ch / 2); c.Add(Half(c[m - 1], cw, ch, nw, nh)); cw = nw; ch = nh; }
            chain.Add(c);
        }
        using (var bw = new BinaryWriter(File.Create(path)))
        {
            bw.Write(new byte[] { (byte)'V', (byte)'T', (byte)'F', 0 });
            bw.Write(7); bw.Write(2);               // version 7.2
            bw.Write(80);                           // header size
            bw.Write((ushort)w); bw.Write((ushort)h);
            bw.Write(0x4 | 0x8 | 0x100 | 0x200);    // CLAMPS | CLAMPT | NOMIP | NOLOD (always full quality)
            bw.Write((ushort)frames.Count); bw.Write((ushort)0);
            bw.Write(0);                             // padding
            bw.Write(0.2f); bw.Write(0.2f); bw.Write(0.2f);   // reflectivity
            bw.Write(0);                             // padding
            bw.Write(1.0f);                          // bumpmap scale
            bw.Write(dxt ? 13 : 3);                  // high res format: DXT1 or BGR888
            bw.Write((byte)mips);
            bw.Write(-1);                            // no low res image
            bw.Write((byte)0); bw.Write((byte)0);
            bw.Write((ushort)1);                     // depth
            while (bw.BaseStream.Position < 80) bw.Write((byte)0);
            // smallest mip first; inside each mip, every frame
            for (int m = mips - 1; m >= 0; m--)
            {
                int mw = Math.Max(1, w >> m), mh = Math.Max(1, h >> m);
                foreach (var c in chain) bw.Write(dxt ? Dxt1.Encode(c[m], mw, mh) : Bgr(c[m]));
            }
        }
    }
    public static List<int[]> ReadFrames(Stream s)
    {
        var r = new List<int[]>();
        using (var f = new BinaryReader(s))
        {
            f.BaseStream.Position = 12; int hdr = f.ReadInt32();
            int w = f.ReadUInt16(), h = f.ReadUInt16(); f.ReadInt32(); int n = f.ReadUInt16();
            f.BaseStream.Position = 52; int fmt = f.ReadInt32(); int mips = f.ReadByte();
            if (fmt != 3 || mips != 1) throw new Exception("built-in pictures: unexpected texture format");
            f.BaseStream.Position = hdr;
            for (int k = 0; k < n; k++)
            {
                byte[] d = f.ReadBytes(w * h * 3); var px = new int[w * h];
                for (int i = 0, j = 0; i < px.Length; i++, j += 3) px[i] = unchecked((int)0xFF000000) | (d[j + 2] << 16) | (d[j + 1] << 8) | d[j];
                r.Add(px);
            }
        }
        return r;
    }
    static byte[] Bgr(int[] px)
    {
        var o = new byte[px.Length * 3];
        for (int i = 0, k = 0; i < px.Length; i++) { int p = px[i]; o[k++] = (byte)(p & 255); o[k++] = (byte)((p >> 8) & 255); o[k++] = (byte)((p >> 16) & 255); }
        return o;
    }
    static int[] Half(int[] s, int sw, int sh, int w, int h)
    {
        var d = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int r = 0, g = 0, b = 0, n = 0;
                for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int sx = Math.Min(sw - 1, x * 2 + dx), sy = Math.Min(sh - 1, y * 2 + dy);
                        int p = s[sy * sw + sx];
                        r += (p >> 16) & 255; g += (p >> 8) & 255; b += p & 255; n++;
                    }
                d[y * w + x] = unchecked((int)0xFF000000) | ((r / n) << 16) | ((g / n) << 8) | (b / n);
            }
        return d;
    }
}

static class Dxt1
{
    static int To565(int r, int g, int b) { return ((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3); }
    static void From565(int c, out int r, out int g, out int b)
    {
        r = (c >> 11) & 31; g = (c >> 5) & 63; b = c & 31;
        r = (r << 3) | (r >> 2); g = (g << 2) | (g >> 4); b = (b << 3) | (b >> 2);
    }
    public static byte[] Encode(int[] px, int w, int h)
    {
        int bx = Math.Max(1, (w + 3) / 4), by = Math.Max(1, (h + 3) / 4);
        var o = new byte[bx * by * 8];
        int[] br = new int[16], bg = new int[16], bb = new int[16];
        int k = 0;
        for (int y0 = 0; y0 < by; y0++)
            for (int x0 = 0; x0 < bx; x0++)
            {
                int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;
                for (int i = 0; i < 16; i++)
                {
                    int x = Math.Min(w - 1, x0 * 4 + (i & 3)), y = Math.Min(h - 1, y0 * 4 + (i >> 2));
                    int p = px[y * w + x];
                    br[i] = (p >> 16) & 255; bg[i] = (p >> 8) & 255; bb[i] = p & 255;
                    minR = Math.Min(minR, br[i]); minG = Math.Min(minG, bg[i]); minB = Math.Min(minB, bb[i]);
                    maxR = Math.Max(maxR, br[i]); maxG = Math.Max(maxG, bg[i]); maxB = Math.Max(maxB, bb[i]);
                }
                // pull the box ends in a little (fewer extreme colours, better gradients)
                int iR = (maxR - minR) >> 4, iG = (maxG - minG) >> 4, iB = (maxB - minB) >> 4;
                minR += iR; minG += iG; minB += iB; maxR -= iR; maxG -= iG; maxB -= iB;
                // pick the box diagonal that matches the colours best
                int cov = 0;
                int mr = (minR + maxR) / 2, mg = (minG + maxG) / 2, mb = (minB + maxB) / 2;
                for (int i = 0; i < 16; i++) cov += (br[i] - mr) * (bb[i] - mb);
                int covG = 0;
                for (int i = 0; i < 16; i++) covG += (br[i] - mr) * (bg[i] - mg);
                int c0r = maxR, c0g = maxG, c0b = maxB, c1r = minR, c1g = minG, c1b = minB;
                if (covG < 0) { int t = c0g; c0g = c1g; c1g = t; }
                if (cov < 0) { int t = c0b; c0b = c1b; c1b = t; }
                int c0 = To565(c0r, c0g, c0b), c1 = To565(c1r, c1g, c1b);
                if (c0 < c1) { int t = c0; c0 = c1; c1 = t; }
                uint idx = 0;
                if (c0 != c1)
                {
                    int[] pr = new int[4], pg = new int[4], pb = new int[4];
                    From565(c0, out pr[0], out pg[0], out pb[0]);
                    From565(c1, out pr[1], out pg[1], out pb[1]);
                    pr[2] = (2 * pr[0] + pr[1]) / 3; pg[2] = (2 * pg[0] + pg[1]) / 3; pb[2] = (2 * pb[0] + pb[1]) / 3;
                    pr[3] = (pr[0] + 2 * pr[1]) / 3; pg[3] = (pg[0] + 2 * pg[1]) / 3; pb[3] = (pb[0] + 2 * pb[1]) / 3;
                    for (int i = 15; i >= 0; i--)
                    {
                        int best = 0, bd = int.MaxValue;
                        for (int c = 0; c < 4; c++)
                        {
                            int dr = br[i] - pr[c], dg = bg[i] - pg[c], db = bb[i] - pb[c];
                            int d = dr * dr * 3 + dg * dg * 4 + db * db * 2;
                            if (d < bd) { bd = d; best = c; }
                        }
                        idx = (idx << 2) | (uint)best;
                    }
                }
                o[k++] = (byte)(c0 & 255); o[k++] = (byte)(c0 >> 8);
                o[k++] = (byte)(c1 & 255); o[k++] = (byte)(c1 >> 8);
                o[k++] = (byte)(idx & 255); o[k++] = (byte)((idx >> 8) & 255); o[k++] = (byte)((idx >> 16) & 255); o[k++] = (byte)(idx >> 24);
            }
        return o;
    }
}


// ======================================================================
//  Command line (used by the build script and for testing)
//    --buildwall <pictures folder> <stage folder>   built-in pictures -> texture + list
//    --preview <picture> <out.png>                  one picture the way the game gets it
//    --install / --uninstall / --on / --off  photo,cinema,wall,sm  [--game <Left 4 Dead 2 folder>]
//    --status   --textstyle   --addpic <file>   --cleanold
// ======================================================================
// ======================================================================
//  v53: Key bind check. Photo Mode swaps in its own keys while it is open and puts yours back
//  from a snapshot (cfg\photomode_keys_backup.cfg) when it closes. If the game is closed while
//  Photo Mode is open, or the snapshot was taken while Photo Mode's keys were still bound (e.g.
//  its "keys are on" marker, ems\photomode\active.txt, got out of step), your keys could stay
//  Photo Mode's. While the game is closed this check reads both files and puts back your own
//  bind for every key still bound to Photo Mode. Nothing else in the files is changed; the files
//  as they were are kept next to them as *.before_keyfix.cfg.
// ======================================================================
static class KeyGuard
{
    static readonly Regex Bind = new Regex("^\\s*bind\\s+\"([^\"]+)\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
    // the commands Photo Mode binds (pm_main.nut PM_Actions + Cinematic Mode's camera keys)
    static readonly Regex PmCmd = new Regex("(^script\\s+PM_|^[+-]pm\\w+$|^[+-]move(up|down)$)", RegexOptions.IgnoreCase);
    // the game's standard binds (used only when neither file still has your own bind for a key)
    static readonly Dictionary<string, string> GameBinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
        { "MWHEELUP", "invprev" }, { "MWHEELDOWN", "invnext" }, { "MOUSE1", "+attack" }, { "MOUSE2", "+attack2" }, { "MOUSE3", "+zoom" },
        { "Q", "lastinv" }, { "E", "+use" }, { "F", "impulse 100" }, { "R", "+reload" }, { "TAB", "+showscores" }, { "SPACE", "+jump" },
        { "SHIFT", "+speed" }, { "CTRL", "+duck" }, { "W", "+forward" }, { "A", "+moveleft" }, { "S", "+back" }, { "D", "+moveright" },
        { "C", "+voicerecord" }, { "T", "impulse 201" }, { "1", "slot1" }, { "2", "slot2" }, { "3", "slot3" }, { "4", "slot4" }, { "5", "slot5" },
        { "F5", "jpeg" } };

    static Dictionary<string, string> Binds(string[] lines)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string l in lines) { Match m = Bind.Match(l); if (m.Success) d[m.Groups[1].Value] = m.Groups[2].Value; }
        return d;
    }
    static bool IsPm(string cmd) { return PmCmd.IsMatch(cmd.Trim()); }
    // v53: mouse turning speed (m_yaw / m_pitch) left slowed down by Photo Mode's mouse mode (locks the mouse in game)
    static readonly Regex MouseCv = new Regex("^\\s*(m_yaw|m_pitch)\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
    static bool Slow(string v) { double d; return !double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) || Math.Abs(d) < 0.002; }

    // Where the game keeps your config: with Steam Cloud on (the normal case) the game reads and writes
    // Steam\userdata\<your id>\550\remote\cfg - not left4dead2\cfg. Both are checked.
    public static List<string> CfgDirs(Game g)
    {
        var r = new List<string>();
        r.Add(Path.Combine(g.GD, "cfg"));
        var roots = new List<string>();
        try { object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null); if (v != null) roots.Add(v.ToString().Replace('/', '\\')); } catch (Exception) { }
        try { var d = new DirectoryInfo(g.Base); while (d != null && !d.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase)) d = d.Parent; if (d != null && d.Parent != null) roots.Add(d.Parent.FullName); } catch (Exception) { }
        foreach (string root in roots)
        {
            string ud = Path.Combine(root, "userdata");
            if (!Directory.Exists(ud)) continue;
            foreach (string u in Directory.GetDirectories(ud))
            {
                string c = Path.Combine(u, @"550\remote\cfg");
                if (File.Exists(Path.Combine(c, "config.cfg")) && !r.Exists(delegate(string x) { return string.Equals(Path.GetFullPath(x), Path.GetFullPath(c), StringComparison.OrdinalIgnoreCase); })) r.Add(c);
            }
        }
        return r;
    }

    // returns how many keys were put back (0 = all fine / nothing to do)
    public static int Check(Game g, Action<string> log)
    {
        try
        {
            if (Game.Running || !g.Valid) return 0;
            var dirs = CfgDirs(g);
            // every copy of config.cfg / the key snapshot, read once: [path, lines, binds]
            var files = new List<object[]>();
            foreach (string d in dirs)
                foreach (string n in new[] { "photomode_keys_backup.cfg", "config.cfg" })
                {
                    string f = Path.Combine(d, n);
                    if (!File.Exists(f)) continue;
                    string[] lines = File.ReadAllLines(f);
                    files.Add(new object[] { f, lines, Binds(lines) });
                }
            // your own bind for a key: from the snapshot / config next to the file first, then from any
            // other copy where that key is still yours, else the game's standard bind (else none)
            Func<string, string, string> own = delegate(string dir, string k) {
                string v;
                foreach (bool same in new[] { true, false })
                    foreach (object[] f in files)
                    {
                        if ((Path.GetDirectoryName((string)f[0]) == dir) != same) continue;
                        var b = (Dictionary<string, string>)f[2];
                        if (b.TryGetValue(k, out v) && !IsPm(v)) return v;
                    }
                return GameBinds.TryGetValue(k, out v) ? v : null;
            };
            var fixedKeys = new List<string>();
            var fixedFiles = new List<string>();
            foreach (object[] f in files)
            {
                string path = (string)f[0], dir = Path.GetDirectoryName(path);
                var o = new List<string>(); bool changed = false;
                foreach (string l in (string[])f[1])
                {
                    Match mc = MouseCv.Match(l);
                    if (mc.Success && Slow(mc.Groups[2].Value))
                    {
                        string cv = mc.Groups[1].Value.ToLowerInvariant(), good = "0.022";
                        foreach (object[] f2 in files) foreach (string l2 in (string[])f2[1]) { Match m2 = MouseCv.Match(l2); if (m2.Success && m2.Groups[1].Value.ToLowerInvariant() == cv && !Slow(m2.Groups[2].Value)) good = m2.Groups[2].Value; }
                        if (mc.Groups[2].Value.Trim().StartsWith("-") && !good.StartsWith("-")) good = "-" + good;
                        o.Add(cv + " \"" + good + "\""); changed = true;
                        if (!fixedKeys.Contains("mouse turning speed")) fixedKeys.Add("mouse turning speed");
                        continue;
                    }
                    Match m = Bind.Match(l);
                    if (!m.Success || !IsPm(m.Groups[2].Value)) { o.Add(l); continue; }
                    string k = m.Groups[1].Value, v = own(dir, k);
                    changed = true;
                    if (!fixedKeys.Contains(k.ToUpperInvariant())) fixedKeys.Add(k.ToUpperInvariant());
                    if (v != null) o.Add("bind \"" + k + "\" \"" + v + "\"");
                }
                if (!changed) continue;
                File.Copy(path, Path.ChangeExtension(path, ".before_keyfix.cfg"), true);
                File.WriteAllLines(path, o.ToArray());
                fixedFiles.Add(path.Contains(@"\remote\cfg") ? "Steam Cloud " + Path.GetFileName(path) : "left4dead2\\cfg\\" + Path.GetFileName(path));
            }
            if (fixedFiles.Count == 0) return 0;
            try { Directory.CreateDirectory(g.Ems); File.WriteAllText(Path.Combine(g.Ems, "active.txt"), "0"); } catch (Exception) { }
            if (log != null) log("Key binds / mouse: " + fixedKeys.Count + " thing(s) were still set by Photo Mode - yours are back: " +
                string.Join(", ", fixedKeys.ToArray()) + ". Fixed: " + string.Join(", ", fixedFiles.ToArray()) + ". (The files as they were: *.before_keyfix.cfg next to them)");
            return fixedKeys.Count;
        }
        catch (Exception e) { if (log != null) log("Key bind check skipped: " + e.Message); return 0; }
    }
}

static class Cli
{
    public static int Run(string[] a)
    {
        string game = null, cmd = null, what = null;
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] == "--game" && i + 1 < a.Length) game = a[++i];
            else if (a[i] == "--buildwall" && i + 2 < a.Length) { Wall.BuildBuiltin(a[i + 1], a[i + 2], Console.WriteLine); return 0; }
            else if (a[i] == "--preview" && i + 2 < a.Length)
            {
                using (Bitmap b = Pictures.Load(File.ReadAllBytes(a[i + 1])))
                {
                    int[] px = Pictures.Upscale(b, Wall.Size, Wall.Size);
                    using (var o = new Bitmap(Wall.Size, Wall.Size, PixelFormat.Format32bppArgb))
                    {
                        var bd = o.LockBits(new Rectangle(0, 0, Wall.Size, Wall.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                        Marshal.Copy(px, 0, bd.Scan0, px.Length); o.UnlockBits(bd); o.Save(a[i + 2], ImageFormat.Png);
                    }
                }
                return 0;
            }
            else if (a[i].StartsWith("--")) { cmd = a[i].Substring(2); if (i + 1 < a.Length && !a[i + 1].StartsWith("--")) what = a[++i]; }
        }
        if (game == null) game = Game.Find();
        var g = new Game(game);
        if (!g.Valid) { Console.WriteLine("Left 4 Dead 2 not found (use --game <folder>)."); return 1; }
        var ins = new Installer(g, Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "payload"));
        ins.Log = Console.WriteLine;
        KeyGuard.Check(g, Console.WriteLine);   // v53
        if (cmd == "fixkeys") return 0;
        if (cmd == "cleanold") { ins.CleanOldVersions(); return 0; }
        if (cmd == "textstyle") { ins.ApplyTextStyle(true); return 0; }
        if (cmd == "status")
        {
            foreach (Mod m in Mod.All) if (App.Has(m.Id)) Console.WriteLine(m.Name + ": " + ins.State(m));
            if (App.Sm) Console.WriteLine("SourceMod / MetaMod: " + (ins.SmInstalled ? (ins.SmOn ? "On" : "Off") : "NotInstalled"));
            return 0;
        }
        if (cmd == "fit" && App.Pictures)   // v53: --fit on / off  (pictures fitted to 640 x 480)
        {
            Wall.SetFit(g, what == "on" || what == "1");
            Console.WriteLine("Fit pictures to 640 x 480: " + (Wall.FitOn(g) ? "on" : "off"));
            if (ins.Installed(Mod.Get("wall"))) ins.BuildWallpaper();
            return 0;
        }
        if (cmd == "addpic" && App.Pictures)
        {
            byte[] data = File.ReadAllBytes(what);
            using (Bitmap b = Pictures.Load(data)) { }
            Console.WriteLine("Added: " + Wall.AddFile(g, data, Path.GetExtension(what).ToLowerInvariant(), Path.GetFileNameWithoutExtension(what)));
            if (ins.Installed(Mod.Get("wall"))) ins.BuildWallpaper();
            return 0;
        }
        if (what == null) { Console.WriteLine("Which? " + string.Join(",", App.Mods) + (App.Sm ? ",sm" : "")); return 1; }
        foreach (string id in what.Split(','))
        {
            if (id == "sm" && App.Sm)
            {
                if (cmd == "on" || cmd == "off") ins.SmSwitch(cmd == "on");
                else if (cmd == "uninstall") ins.RemoveSourceMod();
                continue;
            }
            Mod m = Mod.Get(id);
            if (m == null || !App.Has(id)) { Console.WriteLine("Not part of this app: " + id); return 1; }
            switch (cmd)
            {
                case "install": ins.Install(m); break;
                case "uninstall": ins.Uninstall(m); break;
                case "on": ins.Switch(m, true); break;
                case "off": ins.Switch(m, false); break;
                default: Console.WriteLine("Unknown command: " + cmd); return 1;
            }
        }
        return 0;
    }
}

// ======================================================================
//  Window
// ======================================================================
class MainForm : Form
{
    TextBox gameBox = new TextBox();
    TextBox logBox = new TextBox();
    Label smLabel = new Label();
    Button smToggle, smRemove;
    Dictionary<string, Label> stateLabels = new Dictionary<string, Label>();
    Dictionary<string, Button[]> modButtons = new Dictionary<string, Button[]>();
    ListBox pics = new ListBox();
    TextBox urlBox = new TextBox();
    CheckBox boldBox = new CheckBox();
    CheckBox fitBox = new CheckBox();   // v53: fit pictures to 640 x 480
    ToolTip tips = new ToolTip();
    Button colBtn = new Button();
    Label picNote = new Label();
    bool loadingStyle, picsChanged;
    Button[] picButtons = new Button[0];
    Timer runTimer = new Timer();
    Label runLabel = new Label();
    Button oldBtn;

    Game G;
    Installer Ins;
    string Dir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }
    string Payload { get { return Path.Combine(Dir, "payload"); } }
    string SettingsFile { get { return Path.Combine(Dir, "app_settings.txt"); } }
    int nBuiltin;
    List<string> builtinNames = new List<string>();   // v53: shown in the picture list (from Ins.BuiltinNames)

    public MainForm()
    {
        Text = App.Name + "  -  Left 4 Dead 2  (" + Ver.V + ")";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
        Font = new Font("Segoe UI", 9f);
        AutoScroll = true;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(28, 28, 32); ForeColor = Color.Gainsboro;
        Shown += delegate { gameBox.SelectionStart = gameBox.Text.Length; gameBox.SelectionLength = 0; ActiveControl = null; };   // (no highlighted folder box on open)

        int y = 10;
        Controls.Add(Lbl("For your own PC only: local host games with sv_cheats 1. NOT for official or VAC servers.", 12, y, 860, Color.Orange, true)); y += 26;
        Controls.Add(Lbl("Left 4 Dead 2 folder:", 12, y + 3, 130, ForeColor, false));
        gameBox.SetBounds(145, y, 600, 24); Style(gameBox); Controls.Add(gameBox);
        Controls.Add(Btn("Browse...", 752, y - 1, 130, delegate { PickGame(); }));
        y += 32;
        runLabel.SetBounds(12, y, 860, 20); runLabel.ForeColor = Color.Tomato; Controls.Add(runLabel);
        oldBtn = Btn("Remove old version (v47-v51)", 640, y - 4, 242, delegate {
            if (Ask("An older Photo Mode version (folders listed in gameinfo.txt) is installed.\r\n\r\nRemove it? Its gameinfo.txt lines and folders are removed; pictures you added are kept.")) Do(delegate { Ins.CleanOldVersions(); });
        });
        oldBtn.Visible = false; Controls.Add(oldBtn);
        y += 26;

        foreach (string id in App.Mods)
        {
            AddModBox(Mod.Get(id), ref y);
            if (id == "cinema") AddSmBox(ref y);
        }
        if (App.Pictures) AddPictureBoxes(ref y);

        bool insecure = App.Sm;
        Controls.Add(Btn(insecure ? "Start Left 4 Dead 2 (-insecure)" : "Start Left 4 Dead 2", 12, y, 280, delegate { StartGame(insecure); }));
        Controls.Add(Lbl(insecure ? "Cinematic Mode's plugin only runs when the game starts with -insecure (this button does that)."
            : "Applies your pictures and Text Bolden first, then starts the game.", 300, y + 6, 580, Color.Gray, false));
        y += 36;
        logBox.SetBounds(12, y, 870, 150); logBox.Multiline = true; logBox.ReadOnly = true; logBox.ScrollBars = ScrollBars.Vertical;
        logBox.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom; Style(logBox); Controls.Add(logBox);
        y += 160;
        ClientSize = new Size(896, Math.Min(y, Screen.PrimaryScreen.WorkingArea.Height - 60));
        MinimumSize = new Size(912, 420);

        string saved = File.Exists(SettingsFile) ? File.ReadAllText(SettingsFile).Trim() : "";
        gameBox.Text = new Game(saved).Valid ? saved : Game.Find();
        gameBox.TextChanged += delegate { Refresh2(); };
        runTimer.Interval = 1500; runTimer.Tick += delegate { UpdateRunning(); }; runTimer.Start();
        if (!Directory.Exists(Payload)) LogLine("The 'payload' folder is missing next to the app - keep the app and its payload folder together.");
        nBuiltin = App.Pictures ? Wall.BuiltinCount(Payload) : 0;
        Refresh2();
        UpdateRunning();
        if (Ins != null && App.Pictures) try { Ins.ApplyTextStyle(false); } catch (Exception e) { LogLine("Text Bolden: " + e.Message); }
        FormClosing += delegate { if (picsChanged && Ins != null && !Game.Running) try { Ins.BuildWallpaper(); } catch (Exception) { } };
    }

    // ---------- building the window ----------
    void AddModBox(Mod m, ref int y)
    {
        var g = Group(m.Name, 12, y, 870, 84); Controls.Add(g);
        var st = new Label(); st.SetBounds(12, 22, 560, 22); st.Font = new Font(Font, FontStyle.Bold); g.Controls.Add(st); stateLabels[m.Id] = st;
        var bl = Lbl(m.Blurb, 12, 46, 570, Color.Gray, false); bl.Height = 34; g.Controls.Add(bl);
        Mod mm = m;
        var bi = Btn("Install", 590, 20, 130, delegate { Do(delegate { Ins.Install(mm); }); });
        var bt = Btn("Switch off", 728, 20, 130, delegate { Do(delegate { Ins.Switch(mm, Ins.State(mm) != ModState.On); Ins.ApplyTextStyle(false); }); });
        var bu = Btn("Uninstall", 728, 50, 130, delegate {
            string extra = mm.Id == "wall" ? "\r\n\r\nYour own pictures are kept (left4dead2\\ems\\photomode\\my_pictures)." : (mm.Id == "cinema" ? "\r\n\r\nYour recorded takes (left4dead2\\ems\\photomode) are kept." : "");
            if (Ask("Uninstall " + mm.Name + "?" + extra)) Do(delegate { Ins.Uninstall(mm); });
        });
        g.Controls.Add(bi); g.Controls.Add(bt); g.Controls.Add(bu);
        modButtons[m.Id] = new[] { bi, bt, bu };
        y += 92;
    }
    void AddSmBox(ref int y)
    {
        var smBox = Group("SourceMod + MetaMod (used by Cinematic Mode)", 12, y, 870, 62); Controls.Add(smBox);
        smLabel.SetBounds(12, 26, 420, 22); smBox.Controls.Add(smLabel);
        smToggle = Btn("Switch off", 450, 22, 190, delegate { Do(delegate { Ins.SmSwitch(!Ins.SmOn); }); }); smBox.Controls.Add(smToggle);
        smRemove = Btn("Remove SourceMod", 650, 22, 205, delegate {
            if (Ask("Remove MetaMod:Source and SourceMod completely (addons\\metamod, addons\\sourcemod, metamod.vdf)?\r\n\r\nCinematic Mode needs them; installing Cinematic Mode again puts them back."))
                Do(delegate { Ins.RemoveSourceMod(); });
        }); smBox.Controls.Add(smRemove);
        y += 70;
    }
    void AddPictureBoxes(ref int y)
    {
        var pb = Group("Wallpaper pictures (in game: HUD tab > Window pictures)", 12, y, 870, 226); Controls.Add(pb);
        pics.SetBounds(12, 24, 330, 190); Style(pics); pb.Controls.Add(pics);
        urlBox.SetBounds(352, 26, 360, 24); Style(urlBox); pb.Controls.Add(urlBox);
        pb.Controls.Add(Lbl("Paste a picture's web address (right-click the picture > Copy image address)", 352, 52, 505, Color.Gray, false));
        picButtons = new[] {
            Btn("Add from web", 720, 25, 137, delegate { AddFromWeb(); }),
            Btn("Add from my PC...", 352, 80, 160, delegate { AddFromPc(); }),
            Btn("Rename...", 520, 80, 110, delegate { RenamePic(); }),
            Btn("Remove", 638, 80, 100, delegate { RemovePic(); }),
            Btn("Up", 746, 80, 52, delegate { MovePic(-1); }),
            Btn("Down", 805, 80, 52, delegate { MovePic(1); }),
            Btn("Put my pictures in the game", 352, 186, 260, delegate { Do(delegate { Ins.BuildWallpaper(); picsChanged = false; }); }),
        };
        foreach (var b in picButtons) pb.Controls.Add(b);
        fitBox.Text = "Fit to 640 x 480 (4:3)"; fitBox.SetBounds(622, 190, 240, 22); pb.Controls.Add(fitBox);
        tips.SetToolTip(fitBox, "Cuts every picture (the built-in ones too) to 4:3 from its middle and makes it 640 x 480 - the shape of the menu windows, so it fills them without zooming in. Not stretched.");
        fitBox.CheckedChanged += delegate {
            if (loadingStyle || G == null) return;
            try { Wall.SetFit(G, fitBox.Checked); Changed(); } catch (Exception e) { LogLine(e.Message); }
        };
        picNote.SetBounds(352, 116, 505, 66); picNote.ForeColor = Color.Gray;
        picNote.Text = "Big pictures look best (1920 x 1080 or larger): small ones are enlarged and get a bit soft. Your pictures go into the game when you click 'Put my pictures in the game', Start, or close this window - with the game closed (it reads them when it starts).";
        pb.Controls.Add(picNote);
        y += 234;

        var tb = Group("Menu text: Text Bolden (also in game: HUD tab > Text Bolden)", 12, y, 870, 46); Controls.Add(tb);
        boldBox.Text = "Bold text"; boldBox.SetBounds(12, 18, 100, 20); tb.Controls.Add(boldBox);
        colBtn.Text = "Colour..."; colBtn.SetBounds(118, 14, 100, 25); colBtn.FlatStyle = FlatStyle.Flat; colBtn.ForeColor = Color.Black; tb.Controls.Add(colBtn);
        tb.Controls.Add(Lbl("Font and colour change when the game starts (close it first).", 228, 18, 470, Color.Gray, false));
        tb.Controls.Add(Btn("Apply", 760, 13, 97, delegate { SaveTextStyle(); Do(delegate { Ins.ApplyTextStyle(true); }); }));
        boldBox.CheckedChanged += delegate { if (!loadingStyle) SaveTextStyle(); };
        colBtn.Click += delegate {
            using (var cd = new ColorDialog()) { cd.Color = colBtn.BackColor; cd.FullOpen = true; if (cd.ShowDialog(this) == DialogResult.OK) { colBtn.BackColor = cd.Color; SaveTextStyle(); } }
        };
        y += 54;
    }
    static void Style(Control c) { c.BackColor = Color.FromArgb(40, 40, 46); c.ForeColor = Color.Gainsboro; }
    static Label Lbl(string t, int x, int y, int w, Color c, bool bold)
    {
        var l = new Label(); l.Text = t; l.SetBounds(x, y, w, 20); l.ForeColor = c;
        if (bold) l.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        return l;
    }
    static GroupBox Group(string t, int x, int y, int w, int h)
    {
        var g = new GroupBox(); g.Text = t.Replace("&", "&&"); /* (a single & is eaten as a shortcut mark: "PM&CM") */ g.SetBounds(x, y, w, h); g.ForeColor = Color.FromArgb(150, 190, 255); return g;
    }
    static Button Btn(string t, int x, int y, int w, EventHandler on)
    {
        var b = new Button(); b.Text = t; b.SetBounds(x, y, w, 27); b.FlatStyle = FlatStyle.Flat;
        b.BackColor = Color.FromArgb(52, 56, 66); b.ForeColor = Color.White; b.Click += on; return b;
    }
    bool Ask(string q) { return MessageBox.Show(this, q, App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes; }
    void LogLine(string s) { logBox.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + s + "\r\n"); }

    // ---------- state ----------
    void PickGame()
    {
        using (var d = new FolderBrowserDialog())
        {
            d.Description = "Pick the 'Left 4 Dead 2' folder (the one with left4dead2.exe)";
            if (d.ShowDialog(this) == DialogResult.OK) gameBox.Text = d.SelectedPath;
        }
    }
    void UpdateRunning()
    {
        bool run = Game.Running;
        runLabel.Text = run ? "Left 4 Dead 2 is running: close it to install / switch / uninstall or to put pictures in the game." : "";
        oldBtn.Visible = !run && Ins != null && Ins.HasOldVersion();
    }
    void Refresh2()
    {
        G = new Game(gameBox.Text.Trim());
        bool ok = G.Valid;
        Ins = ok ? new Installer(G, Payload) : null;
        if (Ins != null) { Ins.Log = LogLine; try { File.WriteAllText(SettingsFile, G.Base); } catch (Exception) { } }
        if (Ins != null) KeyGuard.Check(G, LogLine);   // v53: Photo Mode keys left bound -> your own binds back
        foreach (string id in App.Mods)
        {
            Mod m = Mod.Get(id);
            var l = stateLabels[m.Id]; var b = modButtons[m.Id];
            if (!ok) { l.Text = "Game folder not found"; l.ForeColor = Color.Tomato; foreach (var x in b) x.Enabled = false; continue; }
            ModState s = Ins.State(m);
            switch (s)
            {
                case ModState.On: l.Text = "Installed - ON"; l.ForeColor = Color.LightGreen; break;
                case ModState.Off: l.Text = "Installed - OFF"; l.ForeColor = Color.Gold; break;
                case ModState.Workshop: l.Text = "ON from the Steam Workshop (Install here to use the app's extras)"; l.ForeColor = Color.LightGreen; break;
                case ModState.NeedsRepair:
                    l.Text = Ins.Installed(m) ? "Needs repair (click Install)" : "Steam Workshop copy found: click Install to add its plugin";
                    l.ForeColor = Color.Tomato; break;
                default: l.Text = "Not installed"; l.ForeColor = Color.Silver; break;
            }
            bool here = Ins.Installed(m);
            b[0].Enabled = true; b[0].Text = here ? "Reinstall / update" : "Install";
            b[1].Enabled = here; b[1].Text = s == ModState.Off ? "Switch on" : "Switch off";
            b[2].Enabled = here;
        }
        if (App.Sm)
        {
            if (ok)
            {
                smLabel.Text = Ins.SmInstalled ? (Ins.SmOn ? "Installed - ON (game must start with -insecure)" : "Installed - OFF (not loaded)") : "Not installed (Cinematic Mode installs it)";
                smLabel.ForeColor = Ins.SmInstalled ? (Ins.SmOn ? Color.LightGreen : Color.Gold) : Color.Silver;
                smToggle.Enabled = smRemove.Enabled = Ins.SmInstalled; smToggle.Text = Ins.SmOn ? "Switch off" : "Switch on";
            }
            else { smLabel.Text = ""; smToggle.Enabled = smRemove.Enabled = false; }
        }
        if (App.Pictures)
        {
            pics.Items.Clear();
            if (ok)
            {
                builtinNames = Ins.BuiltinNames();
                foreach (string n in builtinNames) pics.Items.Add(n + "   (built in)");
                foreach (var p in Wall.Mine(G)) pics.Items.Add(p[1] + "   (yours)");
            }
            foreach (var b2 in picButtons) b2.Enabled = ok;
            urlBox.Enabled = ok;
            loadingStyle = true;
            if (ok) { var ts = TextStyle.Load(G); boldBox.Checked = ts.Bold; colBtn.BackColor = ts.Col; }
            boldBox.Enabled = colBtn.Enabled = ok;
            if (ok) fitBox.Checked = Wall.FitOn(G);
            fitBox.Enabled = ok;
            loadingStyle = false;
            if (ok && !Ins.Installed(Mod.Get("photo")) && !Ins.Installed(Mod.Get("cinema")) && !Ins.WorkshopOn(Mod.Get("photo")) && !Ins.WorkshopOn(Mod.Get("cinema")) && !App.Has("photo"))
                LogLineOnce("The Wallpaper Add-On needs Photo Mode or Cinematic Mode (Steam Workshop, or the Cinematic Mode / All In One app).");
        }
        if (oldBtn != null) oldBtn.Visible = ok && !Game.Running && Ins.HasOldVersion();
    }
    HashSet<string> said = new HashSet<string>();
    void LogLineOnce(string s) { if (said.Add(s)) LogLine(s); }
    void Do(Action a)
    {
        if (Ins == null) { LogLine("Pick the Left 4 Dead 2 folder first."); return; }
        Cursor = Cursors.WaitCursor;
        try { a(); }
        catch (Exception e) { LogLine("Could not do it: " + e.Message); MessageBox.Show(this, e.Message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { Cursor = Cursors.Default; Refresh2(); }
    }
    void StartGame(bool insecure)
    {
        if (Ins != null && !Game.Running && App.Pictures)
        {
            try
            {
                if (picsChanged && Ins.Installed(Mod.Get("wall"))) { Ins.BuildWallpaper(); picsChanged = false; }
                Ins.ApplyTextStyle(false);
            }
            catch (Exception e) { LogLine("Could not prepare: " + e.Message); }
        }
        Process.Start(insecure ? "steam://run/550//-insecure" : "steam://run/550");
    }

    void SaveTextStyle()
    {
        if (G == null || !G.Valid) return;
        var ts = new TextStyle(); ts.Bold = boldBox.Checked; ts.Col = colBtn.BackColor; ts.Save(G);
    }

    // ---------- pictures ----------
    int MineIndex() { int i = pics.SelectedIndex - builtinNames.Count; if (i < 0) LogLine("Pick one of your own pictures in the list first (built-in ones can't be changed)."); return i; }
    void Changed()
    {
        picsChanged = true;
        LogLine(Game.Running ? "Saved. Close the game, then click 'Put my pictures in the game' (or Start)." : "Saved. Click 'Put my pictures in the game' (or Start) when you're done.");
    }
    void AddPicture(byte[] data, string ext, string name)
    {
        using (Bitmap b = Pictures.Load(data))
        {
            if (b.Width < 8 || b.Height < 8) throw new Exception("That picture is too small.");
            if (b.Width < 900 && b.Height < 900) LogLine("Note: this picture is small (" + b.Width + " x " + b.Height + "), so it will look a bit soft when enlarged.");
        }
        LogLine("Added picture: " + Wall.AddFile(G, data, ext, name));
    }
    void AddFromPc()
    {
        using (var d = new OpenFileDialog())
        {
            d.Title = "Pick pictures for the window backgrounds";
            d.Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff;*.jfif;*.heic|All files|*.*";
            d.Multiselect = true;
            if (d.ShowDialog(this) != DialogResult.OK) return;
            Do(delegate {
                foreach (string f in d.FileNames)
                {
                    try { AddPicture(File.ReadAllBytes(f), Path.GetExtension(f).ToLowerInvariant(), Path.GetFileNameWithoutExtension(f)); }
                    catch (Exception e) { LogLine("Not added (" + Path.GetFileName(f) + "): not a picture Windows can open (" + e.Message + ")"); }
                }
                Changed();
            });
        }
    }
    void AddFromWeb()
    {
        string url = urlBox.Text.Trim();
        Uri u;
        if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) { LogLine("That isn't a web address (it should start with https://)."); return; }
        Do(delegate {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;   // TLS 1.2
            byte[] data;
            using (var wc = new WebClient())
            {
                wc.Headers[HttpRequestHeader.UserAgent] = App.Name + " (picture download)";
                wc.Headers[HttpRequestHeader.Accept] = "image/*";
                data = wc.DownloadData(u);
            }
            if (data.Length > 40 * 1024 * 1024) throw new Exception("That file is too big (over 40 MB).");
            string ext = Path.GetExtension(u.AbsolutePath).ToLowerInvariant();
            string name = Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(u.AbsolutePath));
            if (name == "") name = u.Host;
            try { AddPicture(data, ext, name); }
            catch (Exception) { throw new Exception("That link didn't give a picture (it may be a web page). Right-click the picture itself > 'Copy image address' and paste that."); }
            urlBox.Text = "";
            Changed();
        });
    }
    void RemovePic()
    {
        int i = MineIndex(); if (i < 0) return;
        if (!Ask("Remove '" + Wall.Mine(G)[i][1] + "' from your pictures?")) return;
        Do(delegate { Wall.Remove(G, i); Changed(); });
    }
    void MovePic(int d)
    {
        int i = MineIndex(); if (i < 0) return;
        int sel = pics.SelectedIndex;
        Do(delegate { Wall.Move(G, i, d); Changed(); });
        if (sel + d >= builtinNames.Count && sel + d < pics.Items.Count) pics.SelectedIndex = sel + d;
    }
    void RenamePic()
    {
        int i = MineIndex(); if (i < 0) return;
        string cur = Wall.Mine(G)[i][1];
        using (var f = new Form())
        {
            f.Text = "Rename picture"; f.ClientSize = new Size(360, 80); f.StartPosition = FormStartPosition.CenterParent; f.FormBorderStyle = FormBorderStyle.FixedDialog;
            var t = new TextBox(); t.SetBounds(10, 10, 340, 24); t.Text = cur; t.MaxLength = 28; f.Controls.Add(t);
            var ok = new Button(); ok.Text = "OK"; ok.SetBounds(270, 44, 80, 26); ok.DialogResult = DialogResult.OK; f.Controls.Add(ok); f.AcceptButton = ok;
            if (f.ShowDialog(this) != DialogResult.OK) return;
            string n = t.Text;
            Do(delegate { Wall.Rename(G, i, n); Changed(); });
        }
    }
}
