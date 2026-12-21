using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>Det fönstren behöver av appen: inställningarna, läget och det man kan göra.</summary>
    internal interface IAppen
    {
        TriggerMode Knapp { get; }
        void ValjKnapp(TriggerMode m);
        List<(int Id, string Namn)> Mikrofoner();
        int MikId { get; }
        void ValjMik(int id, string namn);
        bool VisaBaren { get; }
        void SattVisaBaren(bool pa);
        bool Autostart { get; }
        void SattAutostart(bool pa);
        string Status { get; }
        Color StatusFarg { get; }
        string Version { get; }
        string? NyVersion { get; }
        void HamtaNyVersion();
        double? Uppdaterar { get; }   // 0–1 medan den nya versionen hämtas, null annars
        void StartaOmMotorn();
        bool MotornStartar { get; }
        void VisaLogg();
        void OppnaGithub();
        void Avsluta();
        Ordlista Ordlista { get; }
        double? Hamtning { get; }   // 0–1 medan modellen hämtas
        string HamtatText { get; }
        bool Redo { get; }
        float MikNiva { get; }      // nivån från mikrofonprovet, 0–1
        string? MikFelText { get; } // varför mikrofonen inte går att öppna, null när den går
        void ProvaMik(bool pa);
    }

    internal enum Sida { Allmant, Knappen, Mikrofon, Ordlista, Om }

    /// <summary>
    /// Inställningarna i ett eget fönster (riktning B): sidomenyn till vänster med märket överst, sidan till höger.
    /// Markeringen i menyn glider till det valda; en ny sida glider upp 10 px rad för rad. Måtten är skissens
    /// (utkast/verktyg-diktera/lagen i siffralabs), fönstret 680 × 460.
    /// </summary>
    internal sealed class Fonstret : RitFonster
    {
        private const float Meny = 192, Px = Meny + 28, Topp = 24;
        private readonly IAppen _app;
        private Sida _sida = Sida.Allmant;
        private double _sidaBytt = -10;
        private readonly Varde _menyY = new Varde(0);
        private readonly Varde _niva = new Varde(0);
        private readonly TextBox _sagt, _skrivs;
        private readonly Dictionary<string, Varde> _radHojd = new Dictionary<string, Varde>();
        private readonly Dictionary<string, double> _radNy = new Dictionary<string, double>();
        private readonly Varde _rull = new Varde(0);
        private (string Sagt, string Skrivs, int Plats)? _borttagen;
        private double _borttagenNar = -10;
        private string? _andras; // ordet som ändras (det sagda)
        private readonly Timer _matare = new Timer { Interval = 33 };
        private double _bytKnappNar = -10;

        public static readonly string[] Sidnamn = { "Allmänt", "Knappen", "Mikrofon", "Ordlista", "Om Diktera" };
        private static readonly string[] Sidikon = { "reglage", "tangent", "mik", "bok", "info" };

        public Fonstret(IAppen app) : base(680, 460, "Diktera – inställningar")
        {
            _app = app;
            _sagt = NyttFalt("Det du säger");
            _skrivs = NyttFalt("Det som skrivs");
            _sagt.Visible = _skrivs.Visible = false;
            _sagt.KeyDown += FaltTangent;
            _skrivs.KeyDown += FaltTangent;
            _sagt.TextChanged += (_, _) => Ror();
            _skrivs.TextChanged += (_, _) => Ror();
            _sagt.GotFocus += (_, _) => Ror(); _sagt.LostFocus += (_, _) => Ror();
            _skrivs.GotFocus += (_, _) => Ror(); _skrivs.LostFocus += (_, _) => Ror();
            _matare.Tick += (_, _) => Mata();
            KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    if (_andras != null) { AvbrytAndra(); e.Handled = true; return; }
                    Close();
                }
                if (_sida == Sida.Knappen) KnappNed(e.KeyCode, true);
            };
            KeyUp += (_, e) => { if (_sida == Sida.Knappen) KnappNed(e.KeyCode, false); };
            MouseDown += (_, e) =>
            {
                if (_sida != Sida.Knappen) return;
                if (e.Button == MouseButtons.XButton2) Tangent(TriggerMode.Mouse5, true);
                if (e.Button == MouseButtons.XButton1) Tangent(TriggerMode.Mouse4, true);
            };
            MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.XButton1 || e.Button == MouseButtons.XButton2) { TangentNere = -1; Ror(); }
            };
            FormClosed += (_, _) => { _app.ProvaMik(false); _matare.Stop(); };
        }

        protected override bool VillFanga => _sida == Sida.Knappen;

        public void Visa(Sida sida)
        {
            BytSida(sida, direkt: !Visible);
            if (!Visible) { Placera(); Show(); }
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        public void Uppdatera() => Ror();

        private void BytSida(Sida sida, bool direkt = false)
        {
            if (sida == _sida && !direkt) return;
            _sida = sida;
            _sidaBytt = direkt && !Visible ? Klocka.Nu - 0.05 : Klocka.Nu;
            float mal = MenyY((int)sida);
            if (direkt) _menyY.Satt(mal); else _menyY.Till(mal, Rorelse.Lugn);
            bool mik = sida == Sida.Mikrofon;
            _app.ProvaMik(mik);
            if (mik) _matare.Start(); else { _matare.Stop(); _niva.Satt(0); }
            _sagt.Visible = _skrivs.Visible = false;
            AvbrytAndra();
            _rull.Satt(0);
            if (sida == Sida.Ordlista && IsHandleCreated) BeginInvoke(new Action(() => { PlaceraFalt(); }));
            UppdateraFangar();
            Ror();
        }

        private static float MenyY(int i) => 74 + i * 36;

        protected override bool RorSig()
        {
            double t = Klocka.Nu - _sidaBytt;
            if (_sida == Sida.Ordlista && !_sagt.Visible && t > 0.18 && !Film)
            {
                _sagt.Visible = _skrivs.Visible = true;
                PlaceraFalt();
                _sagt.Focus();
            }
            return t < 0.7 || _menyY.Ror || _niva.Ror || _rull.Ror || Klocka.Nu - _borttagenNar < 5.6 || _matare.Enabled
                || Klocka.Nu - _bytKnappNar < 2.6;
        }

        protected override bool ArDragyta(PointF p) => p.Y < 60 || p.X < Meny;

        protected override void PlaceraFalt()
        {
            var r = FaltRuta();
            PlaceraFalt(_sagt, new RectangleF(r.X + KolSagt, r.Y, KolPil - KolSagt - 10, r.Height));
            PlaceraFalt(_skrivs, new RectangleF(r.X + KolSkrivs, r.Y, r.Width - KolSkrivs - 70, r.Height));
        }

        private RectangleF FaltRuta() => new RectangleF(Px, Topp + 46, B - Px - 28, 42);
        private const float KolSagt = 14, KolPil = 172, KolSkrivs = 198; // kolumnerna i fältet och listan

        // ---------- Ritningen ----------

        protected override void Rita(Graphics g)
        {
            g.Clear(Color.White);
            RitaMeny(g);
            // Stäng
            var stang = new RectangleF(B - 12 - 32, 12, 32, 32);
            Fyll(g, stang, 8, Rorelse.Blanda(Rorelse.Alfa(Utseende.Korall50, Hover("stang")), Utseende.Korall100, Tryck("stang")));
            Utseende.Ikon(g, "kryss", stang.X + 8, stang.Y + 8, 16, Rorelse.Blanda(Utseende.Dampad, Utseende.Marin, Hover("stang")));
            Mal(stang, "stang");

            double t = Klocka.Nu - _sidaBytt;
            double a = Rorelse.ExpoUt(t / Rorelse.Normal);
            var yta = new RectangleF(Meny, 0, B - Meny - 50, Hh);
            Lager(g, yta, a, 0, 0, lg =>
            {
                switch (_sida)
                {
                    case Sida.Allmant: RitaAllmant(lg); break;
                    case Sida.Knappen: RitaKnappen(lg); break;
                    case Sida.Mikrofon: RitaMikrofon(lg); break;
                    case Sida.Ordlista: RitaOrdlista(lg); break;
                    case Sida.Om: RitaOm(lg); break;
                }
            });
        }

        /// <summary>Hur långt ner rad i ligger just nu (glider upp 10 px, rad för rad med 40 ms emellan).</summary>
        private float Rad(int i)
        {
            double t = Klocka.Nu - _sidaBytt - i * 0.04;
            return (float)((1 - Rorelse.ExpoUt(t / 0.38)) * 10);
        }

        private void RitaMeny(Graphics g)
        {
            using (var menyfarg = new SolidBrush(Utseende.Korall50)) g.FillRectangle(menyfarg, 0, 0, Meny, Hh);
            // Märket
            var dk = new RectangleF(20, 20, 34, 34);
            Fyll(g, dk, 8, Utseende.Korall);
            Ram(g, dk, 8, 1.5f, Utseende.Marin);
            using (var f = F(700, 15))
            {
                float dB = Utseende.Bredd(g, "D", f), kB = Utseende.Bredd(g, "k", f);
                float x = dk.X + (dk.Width - (dB + kB - 0.6f)) / 2;
                Utseende.Text(g, "D", f, Utseende.Marin, x, dk.Y + 22.6f);
                Utseende.Text(g, "k", f, Utseende.Marin, x + dB - 0.6f, dk.Y + 22.6f);
            }
            Txt(g, "Diktera", 600, 15, Utseende.Marin, 64, 34.5f);
            using (var pe = new SolidBrush(_app.StatusFarg)) g.FillEllipse(pe, 64, 42.5f, 7, 7);
            Txt(g, _app.Status, 400, 12, Utseende.Dampad, 76, 50);

            // Markeringen glider till den valda sidan
            float my = _menyY.F;
            Fyll(g, new RectangleF(10, my, Meny - 20, 34), 8, Utseende.Korall);
            for (int i = 0; i < Sidnamn.Length; i++)
            {
                var r = new RectangleF(10, MenyY(i), Meny - 20, 34);
                string id = "sida" + i;
                bool vald = (int)_sida == i;
                if (!vald)
                {
                    // Hover: en ton, aldrig samma som markeringen
                    float h = Hover(id);
                    Fyll(g, r, 8, Rorelse.Blanda(Rorelse.Alfa(Utseende.Korall100, h), Utseende.Korall300, Tryck(id) * 0.6));
                }
                // Texten är marin där markeringen ligger, annars dämpad (följer markeringen när den glider)
                float tackt = Math.Clamp(1 - Math.Abs(my - r.Y) / 34f, 0, 1);
                var farg = Rorelse.Blanda(Utseende.Marin80, Utseende.Marin, Math.Max(tackt, Hover(id)));
                Utseende.Ikon(g, Sidikon[i], r.X + 11, r.Y + 9.5f, 15, farg);
                Txt(g, Sidnamn[i], vald ? 600 : 400, 13.5f, farg, r.X + 36, r.Y + 21.8f);
                Mal(r, id);
            }

            // Versionen längst ner
            using (var pe = new SolidBrush(Utseende.Gron)) g.FillEllipse(pe, 20, Hh - 27.5f, 7, 7);
            Txt(g, "Version " + _app.Version, 400, 12, Utseende.Dampad, 33, Hh - 20);
        }

        private void Rubrik(Graphics g, string text, string? under = null)
        {
            float d = Rad(0);
            Txt(g, text, 600, 22, Utseende.Marin, Px, Topp + 22 + d);
            if (under != null) Txt(g, under, 400, 13, Utseende.Dampad, Px, Topp + 44 + d);
        }

        private static void Grupp(Graphics g, RectangleF r)
        {
            Ram(g, r, 10, 1, Utseende.Linje);
        }

        private static void Delare(Graphics g, float x1, float x2, float y)
        {
            using var p = new Pen(Utseende.Linje, 1);
            g.DrawLine(p, x1, y, x2, y);
        }

        // --- Allmänt ---

        private void RitaAllmant(Graphics g)
        {
            Rubrik(g, "Allmänt");
            float y = Topp + 46 + Rad(1);
            float w = B - Px - 28;
            var grupp = new RectangleF(Px, y, w, 172 + 64);
            Grupp(g, grupp);
            Txt(g, "Medan du pratar", 600, 13.5f, Utseende.Marin, Px + 16, y + 26);
            Txt(g, "Det som syns på skärmen.", 400, 12.5f, Utseende.Dampad, Px + 16, y + 44);
            bool baren = _app.VisaBaren;
            Mini(g, "baren", "Baren", Px + 16, y + 58, baren, true);
            Mini(g, "ikon", "Bara ikonen", Px + 16 + 140, y + 58, !baren, false);
            Delare(g, Px, Px + w, y + 172);
            float ry = y + 172;
            Txt(g, "Starta med Windows", 600, 13.5f, Utseende.Marin, Px + 16, ry + 27);
            Txt(g, "Diktera ligger vid klockan när du loggar in.", 400, 12.5f, Utseende.Dampad, Px + 16, ry + 45);
            Vippa(g, "autostart", Px + w - 16, ry + 32, _app.Autostart);
        }

        /// <summary>Liten bild av skärmen: med baren eller bara ikonen vid klockan. Den valda har marin ram.</summary>
        private void Mini(Graphics g, string id, string text, float x, float y, bool vald, bool medBar)
        {
            var v = L.Hamta("val:" + id, vald ? 1 : 0);
            v.Till(vald ? 1 : 0, Rorelse.Normal);
            double p = v.Nu;
            float h = Hover(id);
            var r = new RectangleF(x, y, 128, 98);
            Fyll(g, r, 10, Rorelse.Alfa(Utseende.Korall50, h * (1 - p)));
            Ram(g, r, 10, Rorelse.Lerp(1, 2, p), Rorelse.Blanda(Rorelse.Blanda(Utseende.Linje, Utseende.Svag, h), Utseende.Marin, p));
            var skarm = new RectangleF(x + 8, y + 8, 112, 60);
            Fyll(g, skarm, 6, Utseende.Yta);
            // Aktivitetsfältet med ikonen vid klockan
            Fyll(g, new RectangleF(skarm.X, skarm.Bottom - 11, skarm.Width, 11), 0, Color.FromArgb(240, 246, 247, 250));
            using (var listen = new SolidBrush(Color.FromArgb(240, 246, 247, 250))) g.FillRectangle(listen, skarm.X, skarm.Bottom - 11, skarm.Width, 5);
            Fyll(g, new RectangleF(skarm.Right - 13, skarm.Bottom - 9, 7, 7), 2, Utseende.Korall);
            if (medBar)
            {
                var bar = new RectangleF(skarm.X + skarm.Width / 2 - 26, skarm.Bottom - 26, 52, 12);
                Fyll(g, bar, 6, Color.White);
                Ram(g, bar, 6, 1.5f, Utseende.Marin);
                // En liten våg i baren
                for (int i = 0; i < 7; i++)
                {
                    float hh = new[] { 3f, 5, 7, 4, 6, 3, 5 }[i];
                    Fyll(g, new RectangleF(bar.X + 14 + i * 3.4f, bar.Y + 6 - hh / 2, 1.6f, hh), 0.8f, Utseende.Marin);
                }
                Fyll(g, new RectangleF(bar.X + 3, bar.Y + 2.5f, 7, 7), 3.5f, Utseende.Korall);
            }
            float tb = TxtB(g, text, p > 0.5 ? 600 : 400, 12.5f);
            Txt(g, text, p > 0.5 ? 600 : 400, 12.5f, Rorelse.Blanda(Utseende.Dampad, Utseende.Marin, Math.Max(p, h)), x + (128 - tb) / 2, y + 87);
            Mal(r, id);
        }

        // --- Knappen ---

        private static readonly (TriggerMode Lage, string Tangent, string Text, string Ikon)[] Knappar =
        {
            (TriggerMode.Mouse5, "Mus 5", "Musens framåtknapp", "mus"),
            (TriggerMode.Mouse4, "Mus 4", "Musens bakåtknapp", "mus"),
            (TriggerMode.RightCtrl, "Höger Ctrl", "Ctrl längst ner till höger", "tangent"),
            (TriggerMode.F9, "F9", "F9 i raden överst", "tangent"),
        };

        private void RitaKnappen(Graphics g)
        {
            Rubrik(g, "Knappen", "Håll in den medan du pratar, släpp när du är klar.");
            float w = B - Px - 28;
            for (int i = 0; i < Knappar.Length; i++)
            {
                var (lage, tangent, text, ikon) = Knappar[i];
                float d = Rad(1 + i);
                var r = new RectangleF(Px, Topp + 66 + i * 62 + d, w, 54);
                string id = "knapp" + i;
                bool vald = _app.Knapp == lage;
                var v = L.Hamta("val:" + id, vald ? 1 : 0);
                v.Till(vald ? 1 : 0, Rorelse.Normal);
                double p = v.Nu;
                float h = Hover(id);
                Fyll(g, r, 10, Rorelse.Alfa(Utseende.Korall50, h * (1 - p)));
                Ram(g, r, 10, Rorelse.Lerp(1, 2, p), Rorelse.Blanda(Rorelse.Blanda(Utseende.Linje, Utseende.Svag, h), Utseende.Marin, p));
                var farg = Rorelse.Blanda(Utseende.Dampad, Utseende.Marin, Math.Max(p, h));
                Utseende.Ikon(g, ikon, r.X + 16, r.Y + 17, 20, farg);
                Txt(g, text, p > 0.5 ? 600 : 400, 13.5f, farg, r.X + 48, r.Y + 32);
                float tb = Utseende.TangentBredd(g, tangent, false, 44);
                double nere = TangentNere == (int)lage ? 1 : Tryck(id);
                Utseende.Tangent(g, tangent, r.Right - 14 - tb, r.Y + 14, false, p, nere, 44);
                Mal(r, id);
            }
            float y = Topp + 66 + 4 * 62 + 8 + Rad(5);
            Utseende.Ikon(g, "info", Px, y - 1, 16, Utseende.Dampad);
            Txt(g, "Eller tryck på knappen nu, så väljs den.", 400, 12.5f, Utseende.Dampad, Px + 24, y + 12);
            if (Klocka.Nu - _bytKnappNar < 2.5 && _bytKnappNar > 0)
            {
                double t = Klocka.Nu - _bytKnappNar;
                double a = Rorelse.ExpoUt(t / Rorelse.Normal) * (t > 2.1 ? 1 - Rorelse.ExpoUt((t - 2.1) / Rorelse.Normal) : 1);
                float sx = B - 28 - TxtB(g, "Sparat", 600, 12.5f);
                Utseende.Bock(g, sx - 22, y - 2, 18, Rorelse.Alfa(Utseende.Marin, a), Rorelse.ExpoUt((t - 0.04) / 0.32));
                Txt(g, "Sparat", 600, 12.5f, Rorelse.Alfa(Utseende.Marin, a), sx, y + 12);
            }
        }

        private void KnappNed(Keys k, bool ned)
        {
            if (k == Keys.F9) Tangent(TriggerMode.F9, ned);
            else if (k == Keys.ControlKey)
            {
                // Windows säger bara Ctrl här; om det är den högra läses av tangentbordets läge
                if (!ned) Tangent(TriggerMode.RightCtrl, false);
                else if ((GetKeyState(0xA3) & 0x8000) != 0) Tangent(TriggerMode.RightCtrl, true);
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetKeyState(int vk);

        private void Tangent(TriggerMode m, bool ned)
        {
            if (!ned) { TangentNere = -1; Ror(); return; }
            TangentNere = (int)m;
            if (_app.Knapp != m) { _app.ValjKnapp(m); _bytKnappNar = Klocka.Nu; }
            Ror();
        }

        // --- Mikrofon ---

        private void RitaMikrofon(Graphics g)
        {
            Rubrik(g, "Mikrofon", "Säg något: stapeln rör sig när mikrofonen hör dig.");
            var lista = new List<(int Id, string Namn)> { (-1, "Standard i Windows") };
            lista.AddRange(_app.Mikrofoner());
            float w = B - Px - 28;
            float y = Topp + 66 + Rad(1);
            int antal = Math.Min(lista.Count, 6);
            var grupp = new RectangleF(Px, y, w, antal * 46);
            Grupp(g, grupp);
            for (int i = 0; i < antal; i++)
            {
                var (id, namn) = lista[i];
                var r = new RectangleF(Px, y + i * 46, w, 46);
                string mid = "mik" + i;
                bool vald = _app.MikId == id;
                float h = Hover(mid);
                var bak = new RectangleF(r.X + 1, r.Y + (i == 0 ? 1 : 0), r.Width - 2, r.Height - (i == antal - 1 ? 2 : 0) - (i == 0 ? 1 : 0));
                Fyll(g, bak, i == 0 || i == antal - 1 ? 9 : 0, Rorelse.Alfa(Utseende.Korall50, h));
                if (i > 0) Delare(g, r.X, r.Right, r.Y);
                Radio(g, mid, r.X + 16, r.Y + 23, vald);
                using (var f = F(vald ? 600 : 400, 13.5f))
                {
                    string kort = Utseende.Kapa(g, namn, f, w - 46 - (vald ? 110 : 20));
                    Utseende.Text(g, kort, f, Utseende.Marin, r.X + 44, r.Y + 28);
                }
                if (vald) Niva(g, r.Right - 16 - 12 * 7 + 2, r.Y + 23, _niva.Nu);
                Mal(r, mid);
            }
            string? fel = _app.MikFelText;
            if (fel != null)
            {
                using var ff = F(400, 12.5f);
                Txt(g, Utseende.Kapa(g, fel, ff, w), 400, 12.5f, Utseende.Fel, Px, y + antal * 46 + 26);
            }
        }

        // --- Ordlista ---

        private void RitaOrdlista(Graphics g)
        {
            var ord = _app.Ordlista.Ord;
            Rubrik(g, "Ordlista");

            // Fältet: det du säger → det som skrivs, Enter lägger till
            var falt = FaltRuta();
            falt.Y += Rad(1);
            bool fokus = _sagt.Focused || _skrivs.Focused;
            var fv = L.Hamta("fokus", 0);
            fv.Till(fokus ? 1 : 0, Rorelse.Kvick);
            Fyll(g, falt, 10, Color.White);
            Ram(g, falt, 10, Rorelse.Lerp(1.5f, 2f, fv.Nu), Rorelse.Blanda(Utseende.Svag, Utseende.Marin, Math.Max(fv.Nu, 0.75)));
            Utseende.Ikon(g, "pil", falt.X + KolPil, falt.Y + 13, 16, Utseende.Dampad);
            if (Film || !_sagt.Visible)
            {
                Txt(g, _sagt.Text.Length > 0 ? _sagt.Text : "Det du säger", 400, 13.5f, _sagt.Text.Length > 0 ? Utseende.Marin : Utseende.Svag, falt.X + KolSagt, falt.Y + 26);
                Txt(g, _skrivs.Text.Length > 0 ? _skrivs.Text : "Det som skrivs", 400, 13.5f, _skrivs.Text.Length > 0 ? Utseende.Marin : Utseende.Svag, falt.X + KolSkrivs, falt.Y + 26);
            }
            bool klar = _sagt.Text.Trim().Length > 0 && _skrivs.Text.Trim().Length > 0;
            var kv = L.Hamta("klar", 0);
            kv.Till(klar ? 1 : 0, Rorelse.Normal);
            float eb = Utseende.TangentBredd(g, "Enter", false);
            Utseende.Tangent(g, "Enter", falt.Right - 8 - eb, falt.Y + 8, false, kv.Nu, alfa: 0.45 + 0.55 * kv.Nu);
            Mal(new RectangleF(falt.Right - 8 - eb, falt.Y + 8, eb, 26), "lagg");

            float hy = falt.Bottom + 10 + Rad(1);
            if (_andras != null)
                Txt(g, "Ändrar ett ord. Enter sparar, Esc avbryter.", 400, 12, Utseende.Dampad, Px + 2, hy + 10);
            else
            {
                float x = Px + 2;
                float tb = Utseende.TangentBredd(g, "Tab", false);
                using (var st = new GraphicsState2(g))
                {
                    g.TranslateTransform(x, hy);
                    g.ScaleTransform(0.8f, 0.8f);
                    Utseende.Tangent(g, "Tab", 0, 0, false, 0);
                }
                Txt(g, "byter fält.", 400, 12, Utseende.Dampad, x + tb * 0.8f + 8, hy + 14);
            }
            Txt(g, ord.Count == 1 ? "1 ord" : $"{ord.Count} ord", 400, 12, Utseende.Dampad, B - 28 - 2, hy + 14, hoger: true);

            // Listan
            float ly = hy + 30 + Rad(2);
            var omrade = new RectangleF(Px, ly, B - Px - 28, Hh - ly - 16);
            var spara = g.Save();
            g.SetClip(omrade);
            float y = ly - _rull.F;
            float total = 0;
            if (ord.Count == 0)
            {
                Txt(g, "Inga ord än. Skriv det du säger och det som ska stå i stället.", 400, 13, Utseende.Dampad, Px + 2, ly + 22);
            }
            for (int i = 0; i < ord.Count; i++)
            {
                var (sagt, skrivs) = ord[i];
                var hv = RadHojd(sagt);
                float rh = hv.F;
                if (rh < 0.5f) continue;
                var r = new RectangleF(Px, y, B - Px - 28, rh);
                string id = "ord:" + sagt;
                float h = Hover(id);
                double ny = _radNy.TryGetValue(sagt, out var n) ? Math.Clamp(1 - (Klocka.Nu - n - 0.3) / 1.2, 0, 1) : 0;
                bool andras = _andras == sagt;
                var bak = Rorelse.Blanda(Rorelse.Alfa(Utseende.Korall50, h), Utseende.Korall100, Math.Max(ny, andras ? 1 : 0));
                double alfa = Math.Clamp(rh / 36f, 0, 1);
                var st2 = g.Save();
                g.SetClip(r, CombineMode.Intersect);
                Fyll(g, new RectangleF(r.X, r.Y, r.Width, 36), 8, Rorelse.Alfa(bak, alfa));
                using (var f = F(400, 13.5f))
                    Utseende.Text(g, Utseende.Kapa(g, sagt, f, KolPil - KolSagt - 10), f, Rorelse.Alfa(Utseende.Dampad, alfa), Px + KolSagt, y + 23);
                Utseende.Ikon(g, "pil", Px + KolPil + 1, y + 11, 14, Rorelse.Alfa(Utseende.Dampad, alfa));
                using (var f = F(600, 13.5f))
                    Utseende.Text(g, Utseende.Kapa(g, skrivs, f, r.Right - (Px + KolSkrivs) - 44), f, Rorelse.Alfa(Utseende.Marin, alfa), Px + KolSkrivs, y + 23);
                // Krysset syns på raden under musen
                var x = new RectangleF(r.Right - 34, y + 5, 26, 26);
                float xh = Hover("bort:" + sagt);
                Fyll(g, x, 7, Rorelse.Alfa(Utseende.Korall100, xh));
                Utseende.Ikon(g, "kryss", x.X + 5.5f, x.Y + 5.5f, 15, Rorelse.Alfa(Rorelse.Blanda(Utseende.Dampad, Utseende.Marin, xh), Math.Max(h, xh) * alfa));
                g.Restore(st2);
                if (rh > 30 && r.Bottom > omrade.Y && r.Y < omrade.Bottom)
                {
                    var synlig = RectangleF.Intersect(r, omrade);
                    Mal(synlig, id);
                    if (Math.Max(h, xh) > 0.05) Mal(RectangleF.Intersect(x, omrade), "bort:" + sagt);
                }
                y += rh;
                total += rh;
            }
            g.Restore(spara);
            _maxRull = Math.Max(0, total - omrade.Height + 8);
            // Toning i över- och nederkant när listan går att rulla
            if (_rull.F > 1) Tona(g, new RectangleF(omrade.X, omrade.Y, omrade.Width, 14), true);
            if (_rull.F < _maxRull - 1) Tona(g, new RectangleF(omrade.X, omrade.Bottom - 14, omrade.Width, 14), false);

            // Ångra efter borttagning: glider upp nertill och går av sig själv efter 5 s
            if (_borttagen != null)
            {
                double t = Klocka.Nu - _borttagenNar;
                double inA = Rorelse.ExpoUt(t / Rorelse.Normal) * (t > 5 ? 1 - Rorelse.ExpoUt((t - 5) / Rorelse.Normal) : 1);
                if (t > 5.4) _borttagen = null;
                else
                {
                    string text = $"”{_borttagen.Value.Sagt}” är borttaget.";
                    float tb = TxtB(g, text, 400, 13) + TxtB(g, "Ångra", 600, 13) + 48;
                    var r = new RectangleF(Px + (B - Px - 28 - tb) / 2, Hh - 52 + (float)(1 - inA) * 14, tb, 36);
                    Fyll(g, r, 18, Rorelse.Alfa(Utseende.Marin, inA));
                    Txt(g, text, 400, 13, Rorelse.Alfa(Color.White, inA), r.X + 16, r.Y + 22.5f);
                    float ax = r.Right - 16 - TxtB(g, "Ångra", 600, 13);
                    float ah = Hover("angra");
                    Txt(g, "Ångra", 600, 13, Rorelse.Alfa(Rorelse.Blanda(Utseende.Korall, Color.White, ah), inA), ax, r.Y + 22.5f);
                    // Strecket dras från vänster vid hover
                    using (var p = new Pen(Rorelse.Alfa(Color.White, inA * ah), 1.5f))
                        g.DrawLine(p, ax, r.Y + 26, ax + TxtB(g, "Ångra", 600, 13) * (float)ah, r.Y + 26);
                    Mal(new RectangleF(ax - 8, r.Y, r.Right - ax + 8, r.Height), "angra");
                }
            }
        }

        private float _maxRull;

        private static void Tona(Graphics g, RectangleF r, bool uppe)
        {
            using var pe = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2),
                uppe ? Color.White : Color.FromArgb(0, 255, 255, 255), uppe ? Color.FromArgb(0, 255, 255, 255) : Color.White, 90f);
            g.FillRectangle(pe, r);
        }

        private Varde RadHojd(string sagt)
        {
            if (!_radHojd.TryGetValue(sagt, out var v)) { v = new Varde(36); _radHojd[sagt] = v; }
            return v;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_sida != Sida.Ordlista) return;
            double mal = Math.Clamp(_rull.Mal - e.Delta / 120.0 * 72, 0, _maxRull);
            _rull.Till(mal, Rorelse.Lugn);
            Ror();
        }

        private void FaltTangent(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                if (sender == _sagt && _skrivs.Text.Trim().Length == 0) { _skrivs.Focus(); return; }
                LaggTill();
            }
            else if (e.KeyCode == Keys.Escape && _andras != null)
            {
                e.Handled = e.SuppressKeyPress = true;
                AvbrytAndra();
            }
        }

        private void LaggTill()
        {
            string sagt = _sagt.Text.Trim(), skrivs = _skrivs.Text.Trim();
            if (sagt.Length == 0 || skrivs.Length == 0) { (sagt.Length == 0 ? _sagt : _skrivs).Focus(); return; }
            var ol = _app.Ordlista;
            if (_andras != null && _andras != sagt) ol.TaBort(_andras);
            bool fanns = ol.Finns(sagt);
            ol.Satt(sagt, skrivs, _andras != null ? -1 : 0);
            ol.Spara();
            var hv = RadHojd(sagt);
            if (!fanns) { hv.Satt(0); hv.Till(36, Rorelse.Lugn); }
            _radNy[sagt] = Klocka.Nu;
            _andras = null;
            _sagt.Text = _skrivs.Text = "";
            _sagt.Focus();
            if (!fanns) _rull.Till(0, Rorelse.Lugn);
            Ror();
        }

        private void AvbrytAndra()
        {
            if (_andras == null) return;
            _andras = null;
            _sagt.Text = _skrivs.Text = "";
            Ror();
        }

        // --- Om ---

        private void RitaOm(Graphics g)
        {
            Rubrik(g, "Om Diktera");
            float w = B - Px - 28;
            float y = Topp + 46 + Rad(1);
            string? ny = _app.NyVersion;
            if (ny != null)
            {
                var b = new RectangleF(Px, y, w, 62);
                Fyll(g, b, 10, Utseende.Korall100);
                double? upp = _app.Uppdaterar;
                // Rubriken mitt för knappen; under hämtningen står hur långt den kommit under rubriken
                Txt(g, $"Diktera {ny} finns", 600, 13.5f, Utseende.Marin, Px + 16, y + (upp == null ? 36 : 26));
                if (upp == null)
                {
                    Knapp(g, "hamta", "Uppdatera", Px + w - 14, y + 15, true, hoger: true);
                }
                else
                {
                    string t = upp >= 1 ? "Installerar, Diktera startar om" : $"Hämtar {(int)Math.Round(upp.Value * 100)} %";
                    Txt(g, t, 400, 12.5f, Utseende.Dampad, Px + 16, y + 44);
                    var spar = new RectangleF(Px + w - 14 - 120, y + 29, 120, 4);
                    Fyll(g, spar, 2, Utseende.Korall300);
                    Fyll(g, new RectangleF(spar.X, spar.Y, Math.Max(4, spar.Width * (float)upp.Value), 4), 2, Utseende.Marin);
                }
                y += 62 + 14;
            }
            y += Rad(2) - Rad(1);
            var grupp = new RectangleF(Px, y, w, 3 * 64);
            Grupp(g, grupp);
            // Versionen och källkoden
            Txt(g, "Version " + _app.Version, 600, 13.5f, Utseende.Marin, Px + 16, y + 28);
            float lb = TxtB(g, "Källkoden på GitHub", 400, 12.5f);
            float lh = Hover("github");
            Txt(g, "Källkoden på GitHub", 400, 12.5f, Rorelse.Blanda(Utseende.Dampad, Utseende.Marin, lh), Px + 16, y + 46);
            using (var p = new Pen(Utseende.Marin, 1.2f))
                if (lh > 0.01) g.DrawLine(p, Px + 16, y + 49.5f, Px + 16 + lb * lh, y + 49.5f);
            Mal(new RectangleF(Px + 12, y + 33, lb + 8, 20), "github");
            Delare(g, Px, Px + w, y + 64);
            // Motorn
            float my = y + 64;
            Txt(g, "Motorn", 600, 13.5f, Utseende.Marin, Px + 16, my + 28);
            string motor = _app.MotornStartar ? "Startar om …" : _app.Redo ? "Klang Pianissimo, i datorn" : "Laddar den svenska modellen";
            Txt(g, motor, 400, 12.5f, Utseende.Dampad, Px + 16, my + 46);
            var logg = Knapp(g, "logg", "Visa logg", Px + w - 14, my + 16, false, hoger: true);
            Knapp(g, "omstart", "Starta om", logg.X - 8, my + 16, false, hoger: true, av: _app.MotornStartar);
            Delare(g, Px, Px + w, my + 64);
            // Avsluta
            float ay = my + 64;
            Txt(g, "Avsluta Diktera", 600, 13.5f, Utseende.Marin, Px + 16, ay + 28);
            Txt(g, "Ikonen vid klockan försvinner.", 400, 12.5f, Utseende.Dampad, Px + 16, ay + 46);
            Knapp(g, "avsluta", "Avsluta", Px + w - 14, ay + 16, false, hoger: true);
            RitaNytt(g, ay + 64 + 26 + Rad(3) - Rad(2), w);
        }

        /// <summary>
        /// Vad de senaste versionerna gör (NYHETER.md, inbyggd), nyaste först: versionen till vänster och meningen
        /// bredvid, som en ändringslogg. Högst tre, och bara så många som ryms ovanför fönstrets nederkant.
        /// </summary>
        private void RitaNytt(Graphics g, float y, float w)
        {
            var lista = Inbyggt.Nyheter;
            if (lista.Count == 0) return;
            const float Kol = 52, RadH = 18, Mellan = 10;
            using var f = F(400, 12.5f);
            float tx = Px + 16 + Kol, tb = w - 32 - Kol, botten = Hh - 20;
            var rader = new List<(Nyhet N, List<string> R)>();
            float h = 0;
            foreach (var n in lista)
            {
                if (rader.Count == Nyheter.Antal) break;
                var r = Utseende.Radbryt(g, n.Text, f, tb);
                float nh = (rader.Count > 0 ? Mellan : 0) + r.Count * RadH;
                if (y + 22 + h + nh > botten) break;
                rader.Add((n, r));
                h += nh;
            }
            if (rader.Count == 0) return;
            Txt(g, "Nytt", 600, 11.5f, Utseende.Svag, Px + 16, y);
            float ry = y + 22;
            foreach (var (n, r) in rader)
            {
                Txt(g, n.Version, 600, 12.5f, Utseende.Marin, Px + 16, ry);
                for (int i = 0; i < r.Count; i++) Utseende.Text(g, r[i], f, Utseende.Dampad, tx, ry + i * RadH);
                ry += r.Count * RadH + Mellan;
            }
        }

        // ---------- Klick ----------

        protected override void Klick(string id)
        {
            if (id == "stang") { Close(); return; }
            if (id.StartsWith("sida", StringComparison.Ordinal)) { BytSida((Sida)int.Parse(id.AsSpan(4), CultureInfo.InvariantCulture)); return; }
            switch (id)
            {
                case "baren": _app.SattVisaBaren(true); break;
                case "ikon": _app.SattVisaBaren(false); break;
                case "autostart": _app.SattAutostart(!_app.Autostart); break;
                case "hamta": _app.HamtaNyVersion(); break;
                case "github": _app.OppnaGithub(); break;
                case "logg": _app.VisaLogg(); break;
                case "omstart": _app.StartaOmMotorn(); break;
                case "avsluta": _app.Avsluta(); break;
                case "lagg": LaggTill(); break;
                case "angra":
                    if (_borttagen != null)
                    {
                        var (s, k, plats) = _borttagen.Value;
                        _app.Ordlista.Satt(s, k, plats);
                        _app.Ordlista.Spara();
                        var hv = RadHojd(s); hv.Satt(0); hv.Till(36, Rorelse.Lugn);
                        _radNy[s] = Klocka.Nu;
                        _borttagenNar = Klocka.Nu - 5; // gå ner direkt
                    }
                    break;
            }
            if (id.StartsWith("knapp", StringComparison.Ordinal))
            {
                var m = Knappar[int.Parse(id.AsSpan(5), CultureInfo.InvariantCulture)].Lage;
                if (_app.Knapp != m) { _app.ValjKnapp(m); _bytKnappNar = Klocka.Nu; }
            }
            else if (id.StartsWith("mik", StringComparison.Ordinal))
            {
                int i = int.Parse(id.AsSpan(3), CultureInfo.InvariantCulture);
                var lista = new List<(int Id, string Namn)> { (-1, "Standard i Windows") };
                lista.AddRange(_app.Mikrofoner());
                if (i < lista.Count) _app.ValjMik(lista[i].Id, lista[i].Namn);
            }
            else if (id.StartsWith("bort:", StringComparison.Ordinal))
            {
                string s = id.Substring(5);
                var ol = _app.Ordlista;
                int plats = ol.Plats(s);
                if (plats >= 0)
                {
                    string k = ol.Ord[plats].Skrivs;
                    var hv = RadHojd(s);
                    hv.Till(0, Rorelse.Normal);
                    _borttagen = (s, k, plats);
                    _borttagenNar = Klocka.Nu;
                    // Raden fälls ihop först, sedan tas ordet bort ur filen
                    // CA2000: timern släpper sig själv i Tick (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
                    var t = new Timer { Interval = 220 };
                    t.Tick += (_, _) => { t.Stop(); t.Dispose(); ol.TaBort(s); ol.Spara(); _radHojd.Remove(s); Ror(); };
                    t.Start();
                }
            }
            else if (id.StartsWith("ord:", StringComparison.Ordinal))
            {
                string s = id.Substring(4);
                int plats = _app.Ordlista.Plats(s);
                if (plats >= 0)
                {
                    _andras = s;
                    _sagt.Text = s;
                    _skrivs.Text = _app.Ordlista.Ord[plats].Skrivs;
                    _skrivs.Focus();
                    _skrivs.SelectAll();
                }
            }
            Ror();
        }

        /// <summary>Filmläget: skriver i fälten och trycker Enter utan att fönstret visas.</summary>
        public void FilmSkriv(string sagt, string skrivs) { _sagt.Text = sagt; _skrivs.Text = skrivs; Ror(); }
        public void FilmEnter() => LaggTill();
        public void FilmSida(Sida s) => BytSida(s);
        public void FilmVisa(Sida s) { _sida = s; _sidaBytt = Klocka.Nu; _menyY.Satt(MenyY((int)s)); }

        /// <summary>Nivåmätaren och hämtningen läses av 30 gånger i sekunden (filmläget anropar den själv).</summary>
        public void Mata()
        {
            float n = _app.MikNiva;
            // Snabb uppåt, långsam nedåt, som en riktig nivåmätare
            if (n > _niva.Nu) _niva.Till(n, 0.06); else _niva.Till(n, 0.35);
            Ror();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _matare.Dispose();
                _sagt.Dispose();
                _skrivs.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>Sparar och återställer ritytans läge (using-vänligt).</summary>
    internal readonly struct GraphicsState2 : IDisposable
    {
        private readonly Graphics _g;
        private readonly GraphicsState _s;
        public GraphicsState2(Graphics g) { _g = g; _s = g.Save(); }
        public void Dispose() => _g.Restore(_s);
    }
}
