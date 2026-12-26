using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Installation de battry")]
[assembly: AssemblyProduct("battry")]

// Installeur et désinstalleur de battry, pour l'utilisateur courant (sans droits administrateur).
static class Setup
{
    const string RUN_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string UNINSTALL_KEY = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\battry";

    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\battry");
    static readonly string App = Path.Combine(Folder, "battry.exe");
    static readonly string Uninstaller = Path.Combine(Folder, "uninstall.exe");
    static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "battry.lnk");

    [STAThread]
    static int Main(string[] args)
    {
        bool update = Array.IndexOf(args, "/update") >= 0;   // lancé par le widget lui-même
        bool silent = update || Array.IndexOf(args, "/silent") >= 0;
        bool uninstall = Array.IndexOf(args, "/uninstall") >= 0;
        Application.EnableVisualStyles();
        try
        {
            if (uninstall)
            {
                if (!silent && MessageBox.Show("Désinstaller battry ?", "battry", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 1;
                Uninstall();
                if (!silent) MessageBox.Show("battry a été désinstallé.", "battry");
            }
            else if (update)
            {
                // On garde le choix de l'utilisateur pour le lancement au démarrage.
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RUN_KEY))
                    Install(key != null && key.GetValue("battry") != null);
            }
            else if (silent)
            {
                Install(true);
            }
            else
            {
                bool startup;
                if (!AskInstall(out startup)) return 1;
                Install(startup);
                MessageBox.Show("battry est installé et lancé.\n\nLe widget apparaît à droite de la barre des tâches dès que ta manette est connectée.", "battry");
            }
            return 0;
        }
        catch (Exception e)
        {
            // Une mise à jour ratée ne doit pas laisser l'utilisateur sans widget.
            if (update && File.Exists(App)) Process.Start(App);
            if (!silent) MessageBox.Show("Échec : " + e.Message, "battry", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
    }

    static bool AskInstall(out bool startup)
    {
        using (var form = new Form())
        {
            form.Text = "Installation de battry";
            form.FormBorderStyle = FormBorderStyle.FixedDialog;
            form.MaximizeBox = false;
            form.MinimizeBox = false;
            form.StartPosition = FormStartPosition.CenterScreen;
            form.Font = new Font("Segoe UI", 9.5f);
            form.AutoScaleDimensions = new SizeF(96, 96);
            form.AutoScaleMode = AutoScaleMode.Dpi;
            form.ClientSize = new Size(400, 160);
            form.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            var label = new Label { Text = "Affiche la batterie de ta manette DualSense dans la barre des tâches.", Location = new Point(20, 20), Size = new Size(360, 40) };
            var check = new CheckBox { Text = "Lancer au démarrage de Windows", Checked = true, Location = new Point(22, 68), AutoSize = true };
            var install = new Button { Text = "Installer", DialogResult = DialogResult.OK, Location = new Point(182, 112), Size = new Size(96, 30) };
            var cancel = new Button { Text = "Annuler", DialogResult = DialogResult.Cancel, Location = new Point(286, 112), Size = new Size(96, 30) };
            form.Controls.AddRange(new Control[] { label, check, install, cancel });
            form.AcceptButton = install;
            form.CancelButton = cancel;

            bool ok = form.ShowDialog() == DialogResult.OK;
            startup = check.Checked;
            return ok;
        }
    }

    static void Install(bool startup)
    {
        StopWidget();
        Directory.CreateDirectory(Folder);
        using (Stream source = Assembly.GetExecutingAssembly().GetManifestResourceStream("battry.exe"))
        using (FileStream target = File.Create(App))
            source.CopyTo(target);
        File.Copy(Application.ExecutablePath, Uninstaller, true);

        // Raccourci du menu Démarrer
        Type type = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(type);
        object link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { Shortcut });
        link.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { App });
        link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);

        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RUN_KEY))
        {
            if (startup) key.SetValue("battry", "\"" + App + "\"");
            else key.DeleteValue("battry", false);
        }

        // Entrée dans Paramètres > Applications
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UNINSTALL_KEY))
        {
            key.SetValue("DisplayName", "battry");
            key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            key.SetValue("Publisher", "ToziBlaa");
            key.SetValue("DisplayIcon", App);
            key.SetValue("InstallLocation", Folder);
            key.SetValue("UninstallString", "\"" + Uninstaller + "\" /uninstall");
            key.SetValue("QuietUninstallString", "\"" + Uninstaller + "\" /uninstall /silent");
            key.SetValue("EstimatedSize", (int)((new FileInfo(App).Length + new FileInfo(Uninstaller).Length) / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        Process.Start(new ProcessStartInfo(App) { UseShellExecute = true, WorkingDirectory = Folder });
    }

    static void Uninstall()
    {
        StopWidget();
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RUN_KEY)) key.DeleteValue("battry", false);
        Registry.CurrentUser.DeleteSubKeyTree(UNINSTALL_KEY, false);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\battry", false);
        if (File.Exists(Shortcut)) File.Delete(Shortcut);
        if (File.Exists(App)) File.Delete(App);

        // Le désinstalleur ne peut pas s'effacer lui-même : cmd le fait juste après sa fermeture.
        // rmdir sans /s ne retire le dossier que s'il est vide.
        var cmd = new ProcessStartInfo("cmd.exe",
            "/c ping -n 3 127.0.0.1 >nul & del /q \"" + Uninstaller + "\" & rmdir \"" + Folder + "\"");
        cmd.CreateNoWindow = true;
        cmd.UseShellExecute = false;
        cmd.WorkingDirectory = Path.GetTempPath();
        Process.Start(cmd);
    }

    // Demande au widget de se fermer et attend qu'il libère son fichier.
    static void StopWidget()
    {
        EventWaitHandle quit;
        if (!EventWaitHandle.TryOpenExisting("battry.Quit", out quit)) return;
        using (quit) quit.Set();
        for (int i = 0; i < 50; i++)
        {
            Mutex running;
            if (!Mutex.TryOpenExisting("battry.Instance", out running)) break;
            running.Dispose();
            Thread.Sleep(100);
        }
        Thread.Sleep(200);
    }
}
