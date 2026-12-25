using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DesktopTranslator
{
    public sealed class CapturedScreen : IDisposable
    {
        public Bitmap Image { get; private set; }
        public Rectangle Bounds { get; private set; }

        public CapturedScreen(Bitmap image, Rectangle bounds)
        {
            Image = image;
            Bounds = bounds;
        }

        public void Dispose()
        {
            if (Image != null)
            {
                Image.Dispose();
                Image = null;
            }
        }
    }

    public sealed class MonitorChoice
    {
        public string Target;
        public string DisplayName;
        public string DeviceName;
        public Rectangle Bounds;
        public bool IsPrimary;
    }

    public static class MonitorManager
    {
        // Стабильный список реально подключённых мониторов в порядке слева-направо.
        public static List<MonitorChoice> GetChoices()
        {
            var result = new List<MonitorChoice>();
            var screens = Screen.AllScreens.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).ToList();
            for (int i = 0; i < screens.Count; i++)
            {
                Screen s = screens[i];
                result.Add(new MonitorChoice
                {
                    Target = "monitor:" + s.DeviceName,
                    DeviceName = s.DeviceName,
                    DisplayName = "Монитор " + (i + 1) + " — " + s.Bounds.Width + "×" + s.Bounds.Height +
                                  (s.Primary ? " (основной)" : ""),
                    Bounds = s.Bounds,
                    IsPrimary = s.Primary
                });
            }
            return result;
        }

        public static Screen ResolveTarget(string target)
        {
            if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase)) return null;
            if (string.IsNullOrWhiteSpace(target) || string.Equals(target, "current", StringComparison.OrdinalIgnoreCase))
                return Screen.FromPoint(Cursor.Position);
            if (target.StartsWith("monitor:", StringComparison.OrdinalIgnoreCase))
            {
                string device = target.Substring("monitor:".Length);
                foreach (Screen s in Screen.AllScreens)
                    if (string.Equals(s.DeviceName, device, StringComparison.OrdinalIgnoreCase)) return s;
                AppLog.Warn("Configured monitor is not connected: " + device + "; using current monitor");
                return Screen.FromPoint(Cursor.Position);
            }
            return Screen.FromPoint(Cursor.Position);
        }
    }

    public sealed class ScreenCaptureService
    {
        public void WaitForComposition()
        {
            try { NativeMethods.DwmFlush(); } catch { }
            Thread.Sleep(70);
        }

        public Bitmap CaptureRectangle(Rectangle bounds)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) throw new ArgumentException("Пустая область захвата.");
            var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb);
            try
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    try
                    {
                        g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size,
                            CopyPixelOperation.SourceCopy | CopyPixelOperation.CaptureBlt);
                    }
                    catch
                    {
                        g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
                    }
                }
                return bmp;
            }
            catch
            {
                bmp.Dispose();
                throw;
            }
        }

        public Bitmap CaptureVirtualDesktop()
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            return CaptureRectangle(vs);
        }

        public List<CapturedScreen> CaptureFullScreen(string target)
        {
            var result = new List<CapturedScreen>();
            try
            {
                if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (Screen screen in Screen.AllScreens.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top))
                        result.Add(new CapturedScreen(CaptureRectangle(screen.Bounds), screen.Bounds));
                }
                else
                {
                    Screen screen = MonitorManager.ResolveTarget(target);
                    result.Add(new CapturedScreen(CaptureRectangle(screen.Bounds), screen.Bounds));
                }
                return result;
            }
            catch
            {
                foreach (var r in result) r.Dispose();
                throw;
            }
        }

        // Возвращает вырезанную область из замороженного кадра. Overlay не попадает в снимок,
        // потому что кадр снят до его показа.
        public bool TryPickRegion(out Bitmap region, out Rectangle screenRect)
        {
            region = null;
            screenRect = Rectangle.Empty;
            // Даём DWM скрыть закрытое окно перевода до захвата, чтобы оно не попало в кадр.
            WaitForComposition();
            Rectangle virtualScreen = SystemInformation.VirtualScreen;
            IntPtr previousForeground = NativeMethods.GetForegroundWindow();
            using (Bitmap frozen = CaptureVirtualDesktop())
            using (var overlay = new ScreenCaptureOverlay(frozen, virtualScreen))
            {
                DialogResult dr = overlay.ShowDialog();
                if (dr != DialogResult.OK || overlay.Selection.Width < 4 || overlay.Selection.Height < 4)
                    return false;
                Rectangle sel = overlay.Selection;
                sel.Intersect(new Rectangle(0, 0, frozen.Width, frozen.Height));
                if (sel.Width < 4 || sel.Height < 4) return false;
                region = frozen.Clone(sel, PixelFormat.Format32bppPArgb);
                screenRect = new Rectangle(virtualScreen.Left + sel.Left, virtualScreen.Top + sel.Top, sel.Width, sel.Height);
            }
            if (previousForeground != IntPtr.Zero)
            {
                try { NativeMethods.SetForegroundWindow(previousForeground); } catch { }
            }
            return true;
        }
    }

    internal sealed class ScreenCaptureOverlay : Form
    {
        private readonly Bitmap _frozen;
        private readonly Rectangle _virtualScreen;
        private bool _dragging;
        private Point _start;
        private Point _current;
        private Rectangle _selection;

        private static readonly Color Accent = Color.FromArgb(82, 156, 255);
        private static readonly Font HintFont = new Font("Segoe UI", 10f, FontStyle.Regular);
        private static readonly Font SizeFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);

        public Rectangle Selection { get { return _selection; } }

        public ScreenCaptureOverlay(Bitmap frozen, Rectangle virtualScreen)
        {
            _frozen = frozen;
            _virtualScreen = virtualScreen;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = virtualScreen;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = Color.Black;
            Cursor = Cursors.Cross;
            Text = "Desktop Translator — выбор области";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds = _virtualScreen;
            Activate();
            Focus();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            Bounds = _virtualScreen;
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                DialogResult = DialogResult.Cancel;
                Close();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                _start = e.Location;
                _current = e.Location;
                _selection = Rectangle.Empty;
                Capture = true;
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                _current = e.Location;
                _selection = Normalize(_start, _current);
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_dragging || e.Button != MouseButtons.Left) return;
            _dragging = false;
            Capture = false;
            _current = e.Location;
            _selection = Normalize(_start, _current);
            _selection.Intersect(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
            if (_selection.Width >= 4 && _selection.Height >= 4)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
            else
            {
                _selection = Rectangle.Empty;
                Invalidate();
            }
        }

        private static Rectangle Normalize(Point a, Point b)
        {
            int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
            return new Rectangle(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(_frozen, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height),
                0, 0, _frozen.Width, _frozen.Height, GraphicsUnit.Pixel);

            using (var dim = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
            {
                if (_selection.Width > 0 && _selection.Height > 0)
                {
                    g.FillRectangle(dim, 0, 0, ClientSize.Width, _selection.Top);
                    g.FillRectangle(dim, 0, _selection.Bottom, ClientSize.Width, ClientSize.Height - _selection.Bottom);
                    g.FillRectangle(dim, 0, _selection.Top, _selection.Left, _selection.Height);
                    g.FillRectangle(dim, _selection.Right, _selection.Top, ClientSize.Width - _selection.Right, _selection.Height);
                    g.DrawImage(_frozen, _selection, _selection, GraphicsUnit.Pixel);
                    using (var pen = new Pen(Accent, 2f))
                        g.DrawRectangle(pen, _selection.X, _selection.Y, _selection.Width, _selection.Height);
                    DrawSizeLabel(g, _selection);
                }
                else
                {
                    g.FillRectangle(dim, 0, 0, ClientSize.Width, ClientSize.Height);
                }
            }
            DrawHint(g);
        }

        private void DrawHint(Graphics g)
        {
            string hint = "Выделите область мышью.  Esc или правая кнопка — отмена";
            Rectangle monitor = Screen.FromPoint(Cursor.Position).Bounds;
            int left = monitor.Left - _virtualScreen.Left;
            int top = monitor.Top - _virtualScreen.Top;
            Size size = TextRenderer.MeasureText(hint, HintFont);
            var box = new Rectangle(left + Math.Max(8, (monitor.Width - size.Width) / 2 - 18), top + 18, size.Width + 36, size.Height + 16);
            using (var bg = new SolidBrush(Color.FromArgb(215, 25, 25, 28)))
                g.FillRectangle(bg, box);
            using (var border = new Pen(Color.FromArgb(120, 120, 130)))
                g.DrawRectangle(border, box.X, box.Y, box.Width - 1, box.Height - 1);
            TextRenderer.DrawText(g, hint, HintFont, box, Color.FromArgb(240, 240, 240),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private void DrawSizeLabel(Graphics g, Rectangle sel)
        {
            string label = sel.Width + " × " + sel.Height;
            Size size = TextRenderer.MeasureText(label, SizeFont);
            int x = sel.Left;
            int y = sel.Top - size.Height - 10;
            if (y < 2) y = sel.Bottom + 8;
            if (x + size.Width + 16 > ClientSize.Width) x = Math.Max(2, ClientSize.Width - size.Width - 18);
            if (x < 2) x = 2;
            var box = new Rectangle(x, y, size.Width + 16, size.Height + 8);
            using (var bg = new SolidBrush(Color.FromArgb(230, 30, 30, 34)))
                g.FillRectangle(bg, box);
            using (var pen = new Pen(Accent))
                g.DrawRectangle(pen, box.X, box.Y, box.Width - 1, box.Height - 1);
            TextRenderer.DrawText(g, label, SizeFont, box, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // _frozen принадлежит ScreenCaptureService и освобождается вызывающим кодом.
            }
            base.Dispose(disposing);
        }
    }
}
