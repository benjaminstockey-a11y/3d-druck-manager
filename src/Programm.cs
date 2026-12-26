using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DruckManager
{
    public static class Programm
    {
        public const string Name = "3D-Druck-Manager";      // intern: Ordner, EXE, Autostart – bleibt, damit Daten und Updates weiterlaufen
        public const string Anzeige = "Ben's 3D Studio";    // sichtbarer Name
        public static string Version { get { return AppVersion.Wert; } }
        static string InstallOrdner { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name); } }
        static string InstallExe { get { return Path.Combine(InstallOrdner, Name + ".exe"); } }
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string UninstKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\3D-Druck-Manager";

        static Icon icon;
        public static Icon AppIcon()
        {
            if (icon == null) { try { icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { icon = SystemIcons.Application; } }
            return icon;
        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Design.FensterBeobachten();
            bool tray = Array.IndexOf(args, "--tray") >= 0;

            if (Array.IndexOf(args, "--deinstallieren") >= 0) { Deinstallieren(); return; }

            // nicht aus dem Installationsordner gestartet -> installieren
            string hier = Application.ExecutablePath;
            if (!string.Equals(Path.GetFullPath(hier), Path.GetFullPath(InstallExe), StringComparison.OrdinalIgnoreCase) && Array.IndexOf(args, "--portabel") < 0)
            {
                if (Installieren(hier, Array.IndexOf(args, "--still") >= 0)) return;
            }

            bool erster;
            using (var mutex = new Mutex(true, "3D-Druck-Manager-Einzel", out erster))
            {
                var zeigen = new EventWaitHandle(false, EventResetMode.AutoReset, "3D-Druck-Manager-Zeigen");
                if (!erster) { zeigen.Set(); return; }

                var bib = new Bibliothek();
                bib.Laden();
                var fenster = new Hauptfenster(bib, tray);

                // Bibliothek im Hintergrund abgleichen, dann Analyse + Ueberwachung starten
                var t = new Thread(() =>
                {
                    try { bib.Abgleichen(); bib.Speichern(); } catch (Exception) { }
                    bib.Starten();
                    try { fenster.BeginInvoke(new Action(() => bib.UeberwachungAn())); } catch (Exception) { bib.UeberwachungAn(); }
                    try { bib.BibliothekBeobachten(); } catch (Exception) { }
                    try { bib.SlicerBeobachten(); } catch (Exception) { }
                    bib.DownloadsJetztPruefen();
                });
                t.IsBackground = true;
                bool gestartet = false;
                fenster.HandleCreated += (s, a) => { if (!gestartet) { gestartet = true; t.Start(); } };

                // zweiter Start zeigt das Fenster
                var w = new Thread(() =>
                {
                    while (true)
                    {
                        zeigen.WaitOne();
                        try { fenster.BeginInvoke(new Action(fenster.Zeigen)); } catch (Exception) { }
                    }
                });
                w.IsBackground = true; w.Start();

                Application.Run(fenster);
                GC.KeepAlive(mutex);
            }
        }

        // ---------------------------------------------------------------- Setup
        static bool Installieren(string quelle, bool still)
        {
            bool update = File.Exists(InstallExe);
            string frage = update
                ? "Der 3D-Druck-Manager ist schon installiert. Mit dieser Version aktualisieren?"
                : Anzeige + " installieren?\n\n• Symbol auf dem Desktop und im Startmenü\n• startet mit Windows im Hintergrund und übernimmt neue 3D-Dateien aus Downloads\n• Sammlung: Desktop\\3D-Druck Sammlung";
            var r = (update && still) ? DialogResult.Yes : MessageBox.Show(frage, Anzeige + " " + Version, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return true;
            if (r == DialogResult.No) return false;    // ohne Installation starten
            try
            {
                // laufende Version beenden
                foreach (var p in Process.GetProcessesByName(Name))
                {
                    if (p.Id == Process.GetCurrentProcess().Id) continue;
                    try { p.Kill(); p.WaitForExit(5000); } catch (Exception) { }
                }
                Directory.CreateDirectory(InstallOrdner);
                File.Copy(quelle, InstallExe, true);

                // alte Verknuepfungen mit dem frueheren Namen entfernen
                try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk")); } catch (Exception) { }
                try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk")); } catch (Exception) { }
                Verknuepfung(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Anzeige + ".lnk"), InstallExe, "");
                string start = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Anzeige + ".lnk");
                Verknuepfung(start, InstallExe, "");
                SymbolCacheErneuern();

                using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.SetValue(Name, "\"" + InstallExe + "\" --tray");
                using (var k = Registry.CurrentUser.CreateSubKey(UninstKey))
                {
                    k.SetValue("DisplayName", Anzeige);
                    k.SetValue("DisplayVersion", Version);
                    k.SetValue("DisplayIcon", InstallExe);
                    k.SetValue("Publisher", "Privat");
                    k.SetValue("InstallLocation", InstallOrdner);
                    k.SetValue("UninstallString", "\"" + InstallExe + "\" --deinstallieren");
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                }
                Process.Start(new ProcessStartInfo(InstallExe) { UseShellExecute = true, WorkingDirectory = InstallOrdner });
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Installation fehlgeschlagen:\n" + ex.Message, Anzeige, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        public static bool Autostart
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(Name) != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(Name, "\"" + Application.ExecutablePath + "\" --tray");
                    else if (k.GetValue(Name) != null) k.DeleteValue(Name);
                }
            }
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll")]
        static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        // Windows merkt sich Programmsymbole; nach neuem Symbol den Zwischenspeicher auffrischen
        static void SymbolCacheErneuern()
        {
            try
            {
                // auch an die Taskleiste angeheftete Verknuepfung neu schreiben, damit sie das neue Symbol holt
                string pins = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
                if (Directory.Exists(pins))
                    foreach (var alt in new[] { Name + ".lnk", Anzeige + ".lnk" })
                    {
                        string pl = Path.Combine(pins, alt);
                        if (File.Exists(pl)) { Verknuepfung(pl, InstallExe, ""); File.SetLastWriteTime(pl, DateTime.Now); }
                    }
            }
            catch (Exception) { }
            try { Process.Start(new ProcessStartInfo("ie4uinit.exe", "-show") { CreateNoWindow = true, UseShellExecute = false }); } catch (Exception) { }
            try { SHChangeNotify(0x08000000, 0x1000, IntPtr.Zero, IntPtr.Zero); } catch (Exception) { }   // SHCNE_ASSOCCHANGED, SHCNF_FLUSH
        }

        static void Verknuepfung(string lnk, string ziel, string args)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object sh = Activator.CreateInstance(t);
                object l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                Type lt = l.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, l, new object[] { ziel });
                lt.InvokeMember("Arguments", BindingFlags.SetProperty, null, l, new object[] { args });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, l, new object[] { Path.GetDirectoryName(ziel) });
                lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, l, new object[] { ziel + ",0" });
                lt.InvokeMember("Description", BindingFlags.SetProperty, null, l, new object[] { "3D-Druck-Dateien verwalten, Kosten berechnen, im Slicer öffnen" });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, l, null);
            }
            catch (Exception) { }
        }

        static void Deinstallieren()
        {
            if (MessageBox.Show(Anzeige + " deinstallieren?\n\nDeine Sammlung (Desktop\\3D-Druck Sammlung) bleibt erhalten.", Anzeige, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            foreach (var p in Process.GetProcessesByName(Name)) { if (p.Id != Process.GetCurrentProcess().Id) try { p.Kill(); } catch (Exception) { } }
            try { using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) if (k.GetValue(Name) != null) k.DeleteValue(Name); } catch (Exception) { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstKey, false); } catch (Exception) { }
            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk")); } catch (Exception) { }
            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk")); } catch (Exception) { }
            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Anzeige + ".lnk")); } catch (Exception) { }
            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Anzeige + ".lnk")); } catch (Exception) { }
            // Programmordner nach dem Beenden loeschen
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", "/c timeout /t 2 /nobreak >nul & rmdir /s /q \"" + InstallOrdner + "\"") { CreateNoWindow = true, UseShellExecute = false });
            }
            catch (Exception) { }
            MessageBox.Show(Anzeige + " wurde entfernt.", Anzeige);
        }
    }
}
