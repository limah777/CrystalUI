using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace CrystalUI
{
    public class Pin
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string Target { get; set; }
        public string Aumid { get; set; }
        public string Args { get; set; }
    }

    public class Config
    {
        public List<Pin> Pins { get; set; }

        public int StyleVersion { get; set; }

        // appearance (tokens: Design System v1.0)
        public string Style { get; set; }          // dock (macOS-like: magnification, free corners) | bar (compact, Windows blur)
        public int Magnify { get; set; }           // dock: hover magnification 0..100
        public int Opacity { get; set; }           // glass opacity, 30..100 (token opacity.bar = 60)
        public string Blur { get; set; }           // none | soft | strong
        public int CornerRadius { get; set; }      // 0..24 (token radius.bar = 16)
        public string Accent { get; set; }         // ice | amber | mint
        public bool ShowBorder { get; set; }
        public string Indicator { get; set; }      // line | dot | none

        // behaviour
        public bool Animations { get; set; }
        public bool HoverZoom { get; set; }
        public bool BounceOnLaunch { get; set; }
        public string AutoHide { get; set; }       // never | maximized | always

        // layout
        public string Position { get; set; }       // bottom | top
        public int IconSize { get; set; }          // 20..40
        public int EdgeGap { get; set; }           // 0..32
        public bool FullWidth { get; set; }
        public string AppsAlign { get; set; }      // center | left (full width)

        // elements
        public bool ShowSearch { get; set; }
        public bool ShowTray { get; set; }
        public bool ShowNetwork { get; set; }
        public bool ShowVolume { get; set; }
        public bool ShowBattery { get; set; }
        public bool ShowClock { get; set; }
        public bool ChipMedia { get; set; }
        public bool ChipCpu { get; set; }
        public string AiUsage { get; set; }
        public bool ShowDate { get; set; }

        public string Language { get; set; }       // auto | en | pt

        // start menu
        public bool CustomStart { get; set; }      // the start button opens CrystalUI's own menu
        public bool WinKeyStart { get; set; }      // ... and so does the Windows key
        public List<Pin> StartPins { get; set; }   // null = not set up yet (seeded from the taskbar pins)

        // the rest of Windows
        public bool AltTab { get; set; }
        public bool VolumeOsd { get; set; }
        public bool Widgets { get; set; }
        public string WidgetSide { get; set; }     // right | left
        public bool WidgetClock { get; set; }
        public bool WidgetMedia { get; set; }
        public bool WidgetSystem { get; set; }
        public bool WidgetWeather { get; set; }
        public string WeatherPlace { get; set; }
        public double WeatherLat { get; set; }
        public double WeatherLon { get; set; }

        // system
        public bool HideTaskbar { get; set; }
        public bool ReserveSpace { get; set; }
        public bool PinsImported { get; set; }
        public bool SetupDone { get; set; }

        public const int CurrentStyle = 3;

        public Config()
        {
            Pins = new List<Pin>();
            HideTaskbar = true;
            ReserveSpace = false;
            CustomStart = true;
            WinKeyStart = true;
            Language = "auto";
            AltTab = VolumeOsd = true;
            Widgets = WidgetClock = WidgetMedia = WidgetSystem = WidgetWeather = true;
            WidgetSide = "right";
            ResetLook();
            ShowSearch = ShowTray = ShowNetwork = ShowVolume = ShowBattery = ShowClock = ShowDate = true;
            ChipMedia = true;
            AiUsage = "off";
        }

        public void ResetLook()
        {
            Style = "dock";
            Magnify = 60;
            Opacity = 70;
            Blur = "strong";
            CornerRadius = 20;
            Accent = "ice";
            ShowBorder = true;
            Indicator = "dot";
            Animations = true;
            HoverZoom = true;
            BounceOnLaunch = true;
            AutoHide = "never";
            Position = "bottom";
            IconSize = 44;
            EdgeGap = 8;
            FullWidth = false;
            AppsAlign = "center";
        }

        void Normalize()
        {
            if (AiUsage != "claude" && AiUsage != "chatgpt") AiUsage = "off";
            if (Pins == null) Pins = new List<Pin>();
            if (StyleVersion < CurrentStyle)
            {
                // old config from v1/v2: keep what still makes sense, reset the look
                string pos = Position, hide = AutoHide, accent = Accent, blur = Blur; bool full = FullWidth;
                int opacity = Opacity;
                ResetLook();
                if (pos == "top") Position = "top";
                if (hide == "maximized" || hide == "always") AutoHide = hide;
                if (StyleVersion == 2)
                {
                    // v2 users keep their glass choices; the dock becomes the default style
                    if (accent != null) Accent = accent;
                    if (blur != null) Blur = blur;
                    if (opacity > 0) Opacity = Math.Max(opacity, 55);
                }
                FullWidth = full;
                StyleVersion = CurrentStyle;
            }
            if (Language != "en" && Language != "pt") Language = "auto";
            if (Style != "bar") Style = "dock";
            if (Style == "dock") FullWidth = false; // a dock floats
            if (Blur != "none" && Blur != "soft") Blur = "strong";
            Magnify = Clamp(Magnify, 0, 100);
            if (Accent != "amber" && Accent != "mint") Accent = "ice";
            if (Indicator != "dot" && Indicator != "none") Indicator = "line";
            if (Position != "top") Position = "bottom";
            if (AutoHide != "maximized" && AutoHide != "always") AutoHide = "never";
            if (AppsAlign != "left") AppsAlign = "center";
            if (WidgetSide != "left") WidgetSide = "right";
            Opacity = Clamp(Opacity == 0 ? 60 : Opacity, 30, 100);
            CornerRadius = Clamp(CornerRadius, 0, 32);
            IconSize = Clamp(IconSize == 0 ? 44 : IconSize, 20, 72);
            EdgeGap = Clamp(EdgeGap, 0, 32);
        }

        public bool UsesLayeredWindow { get { return Style == "dock"; } }

        static int Clamp(int v, int min, int max) { return v < min ? min : v > max ? max : v; }

        // storage
        public static string Dir
        {
            get
            {
                var d = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrystalUI");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        static string FilePath { get { return System.IO.Path.Combine(Dir, "config.json"); } }

        public static void MigrateFromWinLima()
        {
            try
            {
                var old = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinLima");
                if (!Directory.Exists(old)) return;
                var oldCfg = System.IO.Path.Combine(old, "config.json");
                if (File.Exists(oldCfg) && !File.Exists(FilePath)) File.Copy(oldCfg, FilePath);
                var oldState = System.IO.Path.Combine(old, "taskbar_state.txt");
                var newState = System.IO.Path.Combine(Dir, "taskbar_state.txt");
                if (File.Exists(oldState) && !File.Exists(newState)) File.Move(oldState, newState);
            }
            catch (Exception ex) { Log.Write("migrate: " + ex.Message); }
        }

        public static Config Load()
        {
            Config c = null;
            try
            {
                if (File.Exists(FilePath))
                    c = new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(FilePath, Encoding.UTF8));
            }
            catch (Exception ex) { Log.Write("config load: " + ex.Message); }
            if (c == null) c = new Config();
            c.Normalize();
            return c;
        }

        public void Save()
        {
            try
            {
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this), Encoding.UTF8);
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch (Exception ex) { Log.Write("config save: " + ex.Message); }
        }
    }

    internal static class Log
    {
        public static void Write(string msg)
        {
            try
            {
                var path = System.IO.Path.Combine(Config.Dir, "crystalui.log");
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 256 * 1024) fi.Delete();
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + msg + Environment.NewLine);
            }
            catch { }
        }
    }
}
