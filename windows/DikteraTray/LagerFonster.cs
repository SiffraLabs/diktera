using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>
    /// Ett fönster utan ram som ritas som en enda bild med genomskinlighet per pixel (rundade hörn och mjuk skugga).
    /// Med klickaIgenom tar det aldrig fokus och släpper igenom musen (Baren); annars går det att klicka i (Cellen).
    /// </summary>
    internal class LagerFonster : Form
    {
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int ULW_ALPHA = 0x02;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;

        [StructLayout(LayoutKind.Sequential)]
        private struct PUNKT { public int x; public int y; public PUNKT(int x, int y) { this.x = x; this.y = y; } }

        [StructLayout(LayoutKind.Sequential)]
        private struct STORLEK { public int cx; public int cy; public STORLEK(int cx, int cy) { this.cx = cx; this.cy = cy; } }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLANDNING { public byte BlendOp; public byte BlendFlags; public byte SourceConstantAlpha; public byte AlphaFormat; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref PUNKT pptDst, ref STORLEK psize,
            IntPtr hdcSrc, ref PUNKT pprSrc, int crKey, ref BLANDNING pblend, int dwFlags);

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);

        private bool _klickaIgenom;
        private const int GWL_EXSTYLE = -20;
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)] [DllImport("user32.dll", SetLastError = true)] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        /// <summary>Släpper igenom musen eller inte (Baren tar emot klick bara när den har en knapp).</summary>
        // Ingen formulärdesigner används; egenskapen sätts bara i koden (WinForms-analysen WFO1000 i .NET 9 och senare).
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool KlickaIgenom
        {
            get => _klickaIgenom;
            set
            {
                if (_klickaIgenom == value) return;
                _klickaIgenom = value;
                if (!IsHandleCreated) return;
                int stil = GetWindowLong(Handle, GWL_EXSTYLE);
                stil = value ? stil | WS_EX_TRANSPARENT : stil & ~WS_EX_TRANSPARENT;
                Marshal.SetLastPInvokeError(0);
                int forra = SetWindowLong(Handle, GWL_EXSTYLE, stil);
                Svar.NollKanVaraSvar(forra, "SetWindowLong (klicka igenom)", Marshal.GetLastPInvokeError());
            }
        }

        /// <summary>Tar aldrig fokus (Baren och rutan om ny version): texten ska hamna där markören står.</summary>
        protected virtual bool AldrigFokus => _klickaIgenom;

        public LagerFonster(bool klickaIgenom)
        {
            _klickaIgenom = klickaIgenom;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            // Överst ligger alla genom WS_EX_TOPMOST nedan. Egenskapen TopMost flyttar fönstret med SetWindowPos utan
            // SWP_NOACTIVATE, och då tog Baren och rutan om ny version förgrunden en tiondels sekund när de visades;
            // den sätts bara på fönster som får ta fokus.
            if (!AldrigFokus) TopMost = true;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
                if (_klickaIgenom) cp.ExStyle |= WS_EX_TRANSPARENT;
                if (AldrigFokus) cp.ExStyle |= WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation => AldrigFokus;

        private const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE && AldrigFokus) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }

        /// <summary>Lägger bilden på skärmen med övre vänstra hörnet i pos (fysiska pixlar).</summary>
        public void Visa(Bitmap bild, Point pos, byte alfa = 255)
        {
            if (bild.PixelFormat != PixelFormat.Format32bppArgb) throw new ArgumentException("32bppArgb krävs");
            Bounds = new Rectangle(pos, bild.Size);
            IntPtr skarm = GetDC(IntPtr.Zero);
            IntPtr minne = CreateCompatibleDC(skarm);
            IntPtr hbm = IntPtr.Zero, gammal = IntPtr.Zero;
            try
            {
                hbm = bild.GetHbitmap(Color.FromArgb(0));
                gammal = SelectObject(minne, hbm);
                var storlek = new STORLEK(bild.Width, bild.Height);
                var kalla = new PUNKT(0, 0);
                var mal = new PUNKT(pos.X, pos.Y);
                var blandning = new BLANDNING { BlendOp = AC_SRC_OVER, BlendFlags = 0, SourceConstantAlpha = alfa, AlphaFormat = AC_SRC_ALPHA };
                UpdateLayeredWindow(Handle, skarm, ref mal, ref storlek, minne, ref kalla, 0, ref blandning, ULW_ALPHA);
            }
            finally
            {
                Svar.InteNoll(ReleaseDC(IntPtr.Zero, skarm), "ReleaseDC");
                if (hbm != IntPtr.Zero) { SelectObject(minne, gammal); DeleteObject(hbm); }
                DeleteDC(minne);
            }
            if (!Visible) Show();
        }

        /// <summary>
        /// Mjuk skugga under en rundad form, som CSS box-shadow: tre lådoskärpningar efter varandra ger nästan en Gauss-kurva.
        /// </summary>
        public static Bitmap Skugga(Size yta, RectangleF form, float radie, float sudd, Color farg)
        {
            var bmp = new Bitmap(yta.Width, yta.Height, PixelFormat.Format32bppArgb);
            using (var g = Utseende.Rityta(bmp))
            using (var vag = Utseende.Rundad(form, radie))
            using (var pensel = new SolidBrush(Color.FromArgb(255, farg)))
            {
                g.FillPath(pensel, vag);
            }
            var data = bmp.LockBits(new Rectangle(Point.Empty, yta), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            int w = yta.Width, h = yta.Height;
            var pix = new int[w * h];
            Marshal.Copy(data.Scan0, pix, 0, pix.Length);
            var a = new float[w * h];
            for (int i = 0; i < pix.Length; i++) a[i] = (pix[i] >> 24) & 0xff;
            // CSS: sigma = suddet / 2. Tre lådor med bredd b ger varians 3(b²-1)/12, alltså b = √(4σ²+1).
            int halv = Math.Max(1, (int)Math.Round((Math.Sqrt(sudd * sudd + 1) - 1) / 2));
            var tmp = new float[w * h];
            for (int varv = 0; varv < 3; varv++)
            {
                Lada(a, tmp, w, h, halv, true);
                Lada(tmp, a, w, h, halv, false);
            }
            int rgb = farg.ToArgb() & 0x00ffffff;
            float styrka = farg.A / 255f;
            for (int i = 0; i < pix.Length; i++)
            {
                int alfa = Math.Clamp((int)Math.Round(a[i] * styrka), 0, 255);
                pix[i] = (alfa << 24) | rgb;
            }
            Marshal.Copy(pix, 0, data.Scan0, pix.Length);
            bmp.UnlockBits(data);
            return bmp;
        }

        private static void Lada(float[] kalla, float[] mal, int w, int h, int r, bool vagrat)
        {
            int langd = vagrat ? w : h, antal = vagrat ? h : w;
            float del = 1f / (2 * r + 1);
            for (int rad = 0; rad < antal; rad++)
            {
                float summa = 0;
                for (int i = -r; i <= r; i++) summa += Hamta(kalla, w, rad, Math.Clamp(i, -1, langd), langd, vagrat);
                for (int i = 0; i < langd; i++)
                {
                    int idx = vagrat ? rad * w + i : i * w + rad;
                    mal[idx] = summa * del;
                    summa += Hamta(kalla, w, rad, i + r + 1, langd, vagrat) - Hamta(kalla, w, rad, i - r, langd, vagrat);
                }
            }
        }

        private static float Hamta(float[] a, int w, int rad, int i, int langd, bool vagrat)
        {
            if (i < 0 || i >= langd) return 0;
            return vagrat ? a[rad * w + i] : a[i * w + rad];
        }
    }
}
