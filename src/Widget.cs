using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("battry")]
[assembly: AssemblyProduct("battry")]

namespace BatterieWidget
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, "battry.Instance", out first))
            {
                if (!first) return;
                Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); // net sur les écrans mis à l'échelle
                Application.EnableVisualStyles();
                using (var quit = new EventWaitHandle(false, EventResetMode.ManualReset, "battry.Quit"))
                {
                    quit.Reset();
                    Application.Run(new Controller(quit));
                }
            }
        }
    }

    /// <summary>Interroge les périphériques et garde le widget à sa place.</summary>
    class Controller : ApplicationContext
    {
        const int TICK_MS = 500;
        const int READ_EVERY_TICKS = 6;   // 3 secondes

        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly EventWaitHandle quit;
        readonly TaskbarWidget widget = new TaskbarWidget();
        List<DeviceStatus> latest;
        volatile bool reading;
        int ticks, misses;
        System.Threading.Timer updates;

        public Controller(EventWaitHandle quitSignal)
        {
            quit = quitSignal;
            widget.QuitRequested += Stop;
            widget.RefreshRequested += ReadDevices;
            timer.Interval = TICK_MS;
            timer.Tick += OnTick;
            timer.Start();
            ReadDevices();
            // Mise à jour : 10 secondes après le lancement, puis toutes les heures.
            updates = new System.Threading.Timer(delegate { Updater.Check(); }, null, TimeSpan.FromSeconds(10), TimeSpan.FromHours(1));
        }

        void OnTick(object sender, EventArgs e)
        {
            if (quit.WaitOne(0)) { Stop(); return; }
            if (++ticks % READ_EVERY_TICKS == 0) ReadDevices();

            List<DeviceStatus> result = Interlocked.Exchange(ref latest, null);
            if (result != null)
            {
                // Une lecture ratée isolée ne doit pas faire clignoter le widget.
                if (result.Count > 0) { misses = 0; widget.Devices = result; }
                else if (++misses >= 2) widget.Devices = result;
            }
            widget.Update();
        }

        void ReadDevices()
        {
            if (reading) return;
            reading = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { latest = DualSense.Read(); }
                catch (Exception) { latest = new List<DeviceStatus>(); }
                finally { reading = false; }
            });
        }

        void Stop()
        {
            timer.Stop();
            updates.Dispose();
            widget.Close();
            ExitThread();
        }
    }

    /// <summary>Fenêtre transparente posée sur la barre des tâches, à gauche des icônes système.</summary>
    class TaskbarWidget : NativeWindow
    {
        public const string SETTINGS_KEY = @"Software\battry";
        const string RUN_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public List<DeviceStatus> Devices = new List<DeviceStatus>();
        public event Action QuitRequested;
        public event Action RefreshRequested;

        IntPtr taskbar;
        bool visible, hover, dragging, tracking;
        int offset, dragStartX, dragStartOffset;
        string lastDrawn;
        ContextMenuStrip menu;

        public TaskbarWidget()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SETTINGS_KEY))
                if (key != null) offset = (int)key.GetValue("Offset", 0);
        }

        public void Close()
        {
            if (Handle != IntPtr.Zero) DestroyHandle();
            visible = false;
        }

        /// <summary>Affiche, déplace, redessine ou masque selon l'état courant.</summary>
        public void Update()
        {
            IntPtr bar = Native.FindWindow("Shell_TrayWnd", null);
            if (Devices.Count == 0 || bar == IntPtr.Zero || FullScreenAppOn(bar)) { Hide(); return; }

            // L'explorateur a pu redémarrer : la fenêtre est alors à recréer.
            if (Handle == IntPtr.Zero || bar != taskbar)
            {
                Close();
                taskbar = bar;
                var cp = new CreateParams();
                cp.Style = unchecked((int)0x80000000);        // WS_POPUP
                cp.ExStyle = 0x00080000 | 0x80 | 0x08000000;  // LAYERED, TOOLWINDOW, NOACTIVATE
                cp.Parent = bar;                              // propriétaire : reste au-dessus de la barre
                CreateHandle(cp);
                Native.SetWindowLongPtr(Handle, -8, bar);     // le propriétaire doit être réaffirmé après création
                lastDrawn = null;
            }
            Draw();
            if (!visible)
            {
                Native.ShowWindow(Handle, 4); // sans prendre le focus
                visible = true;
            }
            // HWND_TOPMOST sans déplacer, redimensionner ni activer : repasse devant la barre.
            Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x200);
        }

        void Hide()
        {
            if (visible && Handle != IntPtr.Zero) Native.ShowWindow(Handle, 0);
            visible = false;
        }

        static bool FullScreenAppOn(IntPtr bar)
        {
            IntPtr front = Native.GetForegroundWindow();
            if (front == IntPtr.Zero || front == bar) return false;
            var name = new StringBuilder(64);
            Native.GetClassName(front, name, name.Capacity);
            string c = name.ToString();
            if (c == "Progman" || c == "WorkerW" || c.StartsWith("Shell_")) return false;
            Native.RECT r;
            if (!Native.GetWindowRect(front, out r)) return false;
            Rectangle screen = Screen.FromHandle(bar).Bounds;
            return r.Left <= screen.Left && r.Top <= screen.Top && r.Right >= screen.Right && r.Bottom >= screen.Bottom;
        }

        static bool LightTheme()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return key != null && (int)key.GetValue("SystemUsesLightTheme", 0) == 1;
        }

        void Draw()
        {
            Native.RECT bar, notify;
            Native.GetWindowRect(taskbar, out bar);
            IntPtr tray = Native.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            int right = tray != IntPtr.Zero && Native.GetWindowRect(tray, out notify) ? notify.Left : bar.Right;

            uint dpi = Native.GetDpiForWindow(taskbar);
            float k = (dpi == 0 ? 96 : dpi) / 96f;
            bool light = LightTheme();

            var signature = new StringBuilder();
            signature.Append(bar.Top).Append('|').Append(bar.Bottom).Append('|').Append(right).Append('|')
                     .Append(offset).Append('|').Append(k).Append('|').Append(light).Append('|').Append(hover);
            foreach (DeviceStatus d in Devices)
                signature.Append('|').Append(d.Percent).Append(d.Charging);
            if (signature.ToString() == lastDrawn) return;
            lastDrawn = signature.ToString();

            Color ink = light ? Color.FromArgb(27, 27, 27) : Color.White;
            Color track = light ? Color.FromArgb(55, 0, 0, 0) : Color.FromArgb(70, 255, 255, 255);
            Color green = light ? Color.FromArgb(15, 123, 15) : Color.FromArgb(108, 203, 95);
            Color red = light ? Color.FromArgb(196, 43, 28) : Color.FromArgb(255, 107, 107);

            using (var font = new Font("Segoe UI", 13f * k, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                var format = StringFormat.GenericTypographic;
                var texts = new List<string>();
                var widths = new List<int>();
                int total = 0;
                using (var probe = new Bitmap(1, 1))
                using (Graphics g = Graphics.FromImage(probe))
                    foreach (DeviceStatus d in Devices)
                    {
                        string text = d.Percent < 0 ? "?" : d.Percent + " %";
                        float textWidth = g.MeasureString(text, font, 1000, format).Width;
                        int w = (int)Math.Ceiling((8 + 22 + 7 + 8) * k + textWidth + (d.Charging ? 12 * k : 0));
                        texts.Add(text);
                        widths.Add(w);
                        total += w;
                    }

                int height = (int)(40 * k);
                using (var bitmap = new Bitmap(total, height, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics g = Graphics.FromImage(bitmap))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                        // Un fond presque invisible pour que toute la zone réagisse à la souris.
                        int alpha = hover ? (light ? 120 : 25) : 1;
                        using (var back = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
                        using (GraphicsPath shape = Rounded(new RectangleF(0, 0, total, height), 4 * k))
                            g.FillPath(back, shape);

                        float x = 0;
                        for (int i = 0; i < Devices.Count; i++)
                        {
                            DeviceStatus d = Devices[i];
                            bool low = d.Percent >= 0 && d.Percent <= 15 && !d.Charging;
                            Color accent = low ? red : green;
                            Color textColor = d.Charging ? green : low ? red : ink;

                            float iconX = x + 8 * k;
                            float iconY = (height - 21 * k) / 2f;
                            Glyph.Gamepad(g, iconX, iconY, 22 * k, ink);

                            var gauge = new RectangleF(iconX, iconY + 18 * k, 22 * k, 3 * k);
                            using (var brush = new SolidBrush(track))
                            using (GraphicsPath shape = Rounded(gauge, 1.5f * k))
                                g.FillPath(brush, shape);
                            if (d.Percent > 0)
                            {
                                var level = new RectangleF(gauge.X, gauge.Y, Math.Max(3 * k, gauge.Width * d.Percent / 100f), gauge.Height);
                                using (var brush = new SolidBrush(accent))
                                using (GraphicsPath shape = Rounded(level, 1.5f * k))
                                    g.FillPath(brush, shape);
                            }

                            float textX = iconX + 29 * k;
                            SizeF size = g.MeasureString(texts[i], font, 1000, format);
                            using (var brush = new SolidBrush(textColor))
                                g.DrawString(texts[i], font, brush, textX, (height - size.Height) / 2f, format);

                            if (d.Charging) Bolt(g, textX + size.Width + 3 * k, height / 2f - 7 * k, k, green);
                            x += widths[i];
                        }
                    }
                    Push(bitmap, right - total - offset, bar.Top + (bar.Bottom - bar.Top - height) / 2);
                }
            }
        }

        static void Bolt(Graphics g, float x, float y, float k, Color color)
        {
            var points = new[]
            {
                new PointF(x + 5 * k, y), new PointF(x, y + 8 * k), new PointF(x + 4 * k, y + 8 * k),
                new PointF(x + 3 * k, y + 14 * k), new PointF(x + 9 * k, y + 5 * k), new PointF(x + 5 * k, y + 5 * k)
            };
            using (var brush = new SolidBrush(color)) g.FillPolygon(brush, points);
        }

        static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        void Push(Bitmap bitmap, int x, int y)
        {
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            IntPtr memory = Native.CreateCompatibleDC(screen);
            IntPtr hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            IntPtr old = Native.SelectObject(memory, hBitmap);
            var position = new Point(x, y);
            var size = new Size(bitmap.Width, bitmap.Height);
            var source = Point.Empty;
            var blend = new Native.BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            Native.UpdateLayeredWindow(Handle, screen, ref position, ref size, memory, ref source, 0, ref blend, 2);
            Native.SelectObject(memory, old);
            Native.DeleteObject(hBitmap);
            Native.DeleteDC(memory);
            Native.ReleaseDC(IntPtr.Zero, screen);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x21: // WM_MOUSEACTIVATE : ne jamais voler le focus
                    m.Result = new IntPtr(3);
                    return;
                case 0x200: // déplacement souris
                    if (!tracking)
                    {
                        var track = new Native.TRACKMOUSEEVENT { cbSize = Marshal.SizeOf(typeof(Native.TRACKMOUSEEVENT)), dwFlags = 2, hwndTrack = Handle };
                        tracking = Native.TrackMouseEvent(ref track);
                        hover = true;
                        Draw();
                    }
                    if (dragging)
                    {
                        offset = Math.Max(0, dragStartOffset + dragStartX - Cursor.Position.X);
                        Draw();
                    }
                    break;
                case 0x2A3: // la souris quitte le widget
                    tracking = false;
                    hover = false;
                    Draw();
                    break;
                case 0x201: // clic gauche : on peut faire glisser
                    dragging = true;
                    dragStartX = Cursor.Position.X;
                    dragStartOffset = offset;
                    Native.SetCapture(Handle);
                    break;
                case 0x202:
                    if (dragging)
                    {
                        dragging = false;
                        Native.ReleaseCapture();
                        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SETTINGS_KEY))
                            key.SetValue("Offset", offset);
                    }
                    break;
                case 0x205: // clic droit
                    ShowMenu();
                    break;
            }
            base.WndProc(ref m);
        }

        void ShowMenu()
        {
            if (menu != null) menu.Dispose();
            menu = new ContextMenuStrip();
            foreach (DeviceStatus d in Devices)
            {
                string line = d.Name + " : " + (d.Percent < 0 ? "?" : d.Percent + " %") + " (" + d.Connection + (d.Charging ? ", en charge" : "") + ")";
                menu.Items.Add(line).Enabled = false;
            }
            menu.Items.Add("battry " + Updater.Current).Enabled = false;
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Actualiser", null, delegate { if (RefreshRequested != null) RefreshRequested(); });

            var startup = new ToolStripMenuItem("Lancer au démarrage de Windows");
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RUN_KEY))
                startup.Checked = key != null && key.GetValue("battry") != null;
            startup.Click += delegate
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RUN_KEY))
                {
                    if (startup.Checked) key.DeleteValue("battry", false);
                    else key.SetValue("battry", "\"" + Application.ExecutablePath + "\"");
                }
            };
            menu.Items.Add(startup);
            menu.Items.Add("Quitter", null, delegate { if (QuitRequested != null) QuitRequested(); });

            Native.SetForegroundWindow(Handle); // pour que le menu se ferme au clic ailleurs
            menu.Show(Cursor.Position, ToolStripDropDownDirection.AboveLeft);
        }
    }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)] public struct TRACKMOUSEEVENT { public int cbSize, dwFlags; public IntPtr hwndTrack; public int dwHoverTime; }

        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string className, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder name, int max);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int command);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr SetCapture(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT e);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")]
        public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, ref Point position, ref Size size, IntPtr source, ref Point sourcePoint, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    }
}
