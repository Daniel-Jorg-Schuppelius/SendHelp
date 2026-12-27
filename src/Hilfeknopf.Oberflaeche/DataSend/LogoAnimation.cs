#nullable disable
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Hilfeknopf.Oberflaeche {
    /// <summary>
    /// Bewegt das Logo über der Navigation wie das orange animiert.svg aus Edition 8: Der äußere Ring dreht sich in 7,2 Sekunden,
    /// der innere gegenläufig in 10,8 Sekunden, der Kern steht. Maße und Farben gelten für die Zeichenfläche 200 × 200.
    /// </summary>
    internal sealed class LogoAnimation : IDisposable {
        private const double OuterSeconds = 7.2;
        private const double InnerSeconds = 10.8;

        private readonly Control host;
        private readonly Func<Rectangle> bounds;
        private readonly Image logo;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 40 };
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private Bitmap core;

        public LogoAnimation(Control host, Image logo, Func<Rectangle> bounds) {
            this.host = host;
            this.logo = logo;
            this.bounds = bounds;
            timer.Tick += Timer_Tick;
        }

        // In einer Remotesitzung kostet jedes Bild Leitung; wer Animationen in Windows abschaltet, meint auch diese.
        private static bool MotionAllowed {
            get {
                bool enabled = true;
                return !SystemInformation.TerminalServerSession
                    && (!SystemParametersInfo(0x1042, 0, ref enabled, 0) || enabled); // SPI_GETCLIENTAREAANIMATION
            }
        }

        private void Timer_Tick(object sender, EventArgs e) {
            Form form = host.FindForm();
            if (!host.Visible || form == null || form.WindowState == FormWindowState.Minimized || !MotionAllowed) {
                timer.Stop(); // Das nächste Zeichnen startet sie wieder.
                return;
            }
            host.Invalidate(bounds());
        }

        public void Paint(Graphics g) {
            Rectangle area = bounds();
            if (core == null || core.Width != area.Width) {
                core?.Dispose();
                core = CreateCore(area.Width);
            }

            bool moving = MotionAllowed;
            double seconds = moving ? clock.Elapsed.TotalSeconds : 0;
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(core, area);
            g.TranslateTransform(area.X + area.Width / 2f, area.Y + area.Height / 2f);
            g.ScaleTransform(area.Width / 200f, area.Height / 200f);
            DrawRing(g, Color.FromArgb(0xFF, 0x8A, 0x00), 14f, 92f, 4, -78f, 66f, seconds / OuterSeconds);
            DrawRing(g, Color.FromArgb(0xFF, 0xBE, 0x60), 7f, 75f, 6, -20f, 40f, -seconds / InnerSeconds);
            g.Restore(state);

            if (moving && !timer.Enabled) {
                timer.Start();
            }
        }

        private static void DrawRing(Graphics g, Color color, float width, float radius, int parts, float start, float sweep, double turns) {
            float angle = start + (float)(turns % 1 * 360);
            using (var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
                for (int i = 0; i < parts; i++) {
                    g.DrawArc(pen, -radius, -radius, 2 * radius, 2 * radius, angle + i * 360f / parts, sweep);
                }
            }
        }

        // Der Kern stammt aus dem Programmsymbol; der Schnitt liegt in der Lücke zwischen Kern und Ringen.
        private Bitmap CreateCore(int size) {
            var result = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(result))
            using (var circle = new GraphicsPath()) {
                float radius = size * 0.33f;
                circle.AddEllipse(size / 2f - radius, size / 2f - radius, 2 * radius, 2 * radius);
                g.SetClip(circle);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(logo, new Rectangle(0, 0, size, size));
            }
            return result;
        }

        public void Dispose() {
            timer.Dispose();
            core?.Dispose();
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint param, [MarshalAs(UnmanagedType.Bool)] ref bool value, uint flags);
    }
}
