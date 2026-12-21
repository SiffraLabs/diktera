using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>
    /// Välkomstfönstret vid första start (riktning B): cellen på korall till vänster, tre steg till höger. Knappen
    /// (tryck på den, så väljs den), mikrofonen (stapeln rör sig när du pratar) och modellen (hämtas en gång, 660 MB).
    /// Stegen glider i sidled åt det håll man går; strecken överst fylls från vänster.
    /// </summary>
    internal sealed class Valkommen : RitFonster
    {
        private const float Vanster = 268, Px = Vanster + 30;
        private readonly IAppen _app;
        private int _steg, _forraSteg;
        private double _bytt = -10;
        private readonly Varde[] _streck = { new Varde(1), new Varde(0), new Varde(0) };
        private readonly Varde _niva = new Varde(0), _fyll = new Varde(0), _klar = new Varde(0);
        private readonly Timer _matare = new Timer { Interval = 33 };
        private bool _redoForra;
        private double _redoNar = -10;

        public event Action? Klar;

        public Valkommen(IAppen app) : base(680, 440, "Välkommen till Diktera")
        {
            _app = app;
            _matare.Tick += (_, _) => Mata();
            _matare.Start();
            KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
                if (_steg == 0 && e.KeyCode == Keys.F9) Tangent(TriggerMode.F9);
                if (_steg == 0 && e.KeyCode == Keys.ControlKey && (GetKeyState(0xA3) & 0x8000) != 0) Tangent(TriggerMode.RightCtrl);
                if (e.KeyCode == Keys.Enter) Fram();
            };
            KeyUp += (_, _) => { TangentNere = -1; Ror(); };
            MouseDown += (_, e) =>
            {
                if (_steg != 0) return;
                if (e.Button == MouseButtons.XButton2) Tangent(TriggerMode.Mouse5);
                if (e.Button == MouseButtons.XButton1) Tangent(TriggerMode.Mouse4);
            };
            MouseUp += (_, e) => { if (e.Button is MouseButtons.XButton1 or MouseButtons.XButton2) { TangentNere = -1; Ror(); } };
            FormClosed += (_, _) => { _app.ProvaMik(false); _matare.Stop(); Klar?.Invoke(); };
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetKeyState(int vk);

        protected override bool VillFanga => _steg == 0;

        public void Visa()
        {
            Placera();
            Show();
            Activate();
            _bytt = Klocka.Nu - 1;
            Ror();
        }

        private void Tangent(TriggerMode m)
        {
            TangentNere = (int)m;
            _app.ValjKnapp(m);
            Ror();
        }

        private void Byt(int steg)
        {
            if (steg < 0 || steg > 2 || steg == _steg) return;
            _forraSteg = _steg;
            _steg = steg;
            _bytt = Klocka.Nu;
            for (int i = 0; i < 3; i++) _streck[i].Till(i <= steg ? 1 : 0, Rorelse.Lugn);
            _app.ProvaMik(steg == 1);
            UppdateraFangar();
            Ror();
        }

        private void Fram()
        {
            if (_steg < 2) Byt(_steg + 1);
            else Close();
        }

        protected override bool RorSig() => Klocka.Nu - _bytt < 0.6 || _matare.Enabled;
        protected override bool ArDragyta(PointF p) => true;

        protected override void Rita(Graphics g)
        {
            g.Clear(Color.White);
            // Vänster: cellen på korall
            using (var vanster = new SolidBrush(Utseende.Korall)) g.FillRectangle(vanster, 0, 0, Vanster, Hh);
            var cell = new RectangleF((Vanster - 190) / 2, (Hh - 216) / 2, 190, 216);
            Ram(g, cell, 12, 2.5f, Utseende.Marin);
            Txt(g, "01", 500, 14, Utseende.Marin, cell.X + 16, cell.Y + 30);
            using (var f = F(700, 72))
            {
                float dB = Utseende.Bredd(g, "D", f);
                Utseende.Text(g, "D", f, Utseende.Marin, cell.X + 15, cell.Y + 118);
                Utseende.Text(g, "k", f, Utseende.Marin, cell.X + 15 + dB - 3, cell.Y + 118);
            }
            Txt(g, "Diktera", 400, 16, Utseende.Marin, cell.X + 16, cell.Y + 146);
            // Läget i cellen följer stegen
            string lage = _app.Redo ? "Redo" : _steg == 2 ? "Laddar" : "Kom igång";
            float lb = TxtB(g, lage, 600, 12);
            var pill = new RectangleF(cell.Right - 14 - lb - 26, cell.Y + 14, lb + 26, 24);
            Fyll(g, pill, 12, Utseende.Marin);
            using (var pe = new SolidBrush(_app.Redo ? Utseende.PrickRedo : Utseende.PrickLaddar)) g.FillEllipse(pe, pill.X + 9, pill.Y + 8.5f, 7, 7);
            Txt(g, lage, 600, 12, Color.White, pill.X + 21, pill.Y + 16.5f);

            // Stäng
            var stang = new RectangleF(B - 12 - 32, 12, 32, 32);
            Fyll(g, stang, 8, Rorelse.Blanda(Rorelse.Alfa(Utseende.Korall50, Hover("stang")), Utseende.Korall100, Tryck("stang")));
            Utseende.Ikon(g, "kryss", stang.X + 8, stang.Y + 8, 16, Rorelse.Blanda(Utseende.Dampad, Utseende.Marin, Hover("stang")));
            Mal(stang, "stang");

            // Strecken: ett per steg, fylls från vänster
            float w = B - Px - 60;
            float sb = (w - 12) / 3;
            for (int i = 0; i < 3; i++)
            {
                var r = new RectangleF(Px + i * (sb + 6), 30, sb, 4);
                Fyll(g, r, 2, Utseende.Linje);
                Fyll(g, new RectangleF(r.X, r.Y, r.Width * _streck[i].F, 4), 2, Utseende.Marin);
            }

            double t = Klocka.Nu - _bytt;
            int rikt = _steg >= _forraSteg ? 1 : -1;
            var yta = new RectangleF(Vanster, 40, B - Vanster, Hh - 40);
            double ut = 1 - Rorelse.ExpoUt(t / Rorelse.Kvick);
            if (ut > 0.01 && _forraSteg != _steg)
                Lager(g, yta, ut, (float)(-rikt * 16 * (1 - ut)), 0, lg => RitaSteg(lg, _forraSteg, false));
            double inA = Rorelse.ExpoUt((t - 0.05) / 0.3);
            Lager(g, yta, inA, (float)(rikt * 24 * (1 - inA)), 0, lg => RitaSteg(lg, _steg, true));
        }

        private void RitaSteg(Graphics g, int steg, bool aktiv)
        {
            float w = B - Px - 40;
            switch (steg)
            {
                case 0:
                {
                    Txt(g, "Välj knappen du håller in", 600, 22, Utseende.Marin, Px, 82);
                    Txt(g, "Tryck på den nu: en tangent eller musens sidoknapp.", 400, 13, Utseende.Dampad, Px, 106);
                    float x = Px;
                    var lista = new (TriggerMode M, string T)[] { (TriggerMode.F9, "F9"), (TriggerMode.RightCtrl, "Höger Ctrl"), (TriggerMode.Mouse4, "Mus 4"), (TriggerMode.Mouse5, "Mus 5") };
                    foreach (var (m, text) in lista)
                    {
                        string id = "t" + (int)m;
                        bool vald = _app.Knapp == m;
                        var v = L.Hamta("val:" + id, vald ? 1 : 0);
                        v.Till(vald ? 1 : 0, Rorelse.Normal);
                        float tb = Utseende.TangentBredd(g, text, true);
                        var r = Utseende.Tangent(g, text, x, 130, true, v.Nu, TangentNere == (int)m ? 1 : Tryck(id));
                        // Hover: kanten mörknar lite (inget lyft)
                        if (!vald && Hover(id) > 0.01) Ram(g, new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), 10, 1, Rorelse.Alfa(Utseende.Marin, Hover(id) * 0.5));
                        if (aktiv) Mal(new RectangleF(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4), id);
                        x += tb + 10;
                    }
                    Utseende.Ikon(g, "mik", Px, 192, 16, Utseende.Dampad);
                    Txt(g, "Sedan mikrofonen och den svenska modellen.", 400, 12.5f, Utseende.Dampad, Px + 24, 205);
                    if (aktiv) Knapp(g, "fram", "Fortsätt", Px, Hh - 72, true);
                    break;
                }
                case 1:
                {
                    Txt(g, "Prova mikrofonen", 600, 22, Utseende.Marin, Px, 82);
                    Txt(g, "Säg något. Stapeln ska röra sig när du pratar.", 400, 13, Utseende.Dampad, Px, 106);
                    var lista = new List<(int Id, string Namn)> { (-1, "Standard i Windows") };
                    lista.AddRange(_app.Mikrofoner());
                    int antal = Math.Min(lista.Count, 4);
                    float y = 126;
                    Ram(g, new RectangleF(Px, y, w, antal * 40), 10, 1, Utseende.Linje);
                    for (int i = 0; i < antal; i++)
                    {
                        var (id, namn) = lista[i];
                        var r = new RectangleF(Px, y + i * 40, w, 40);
                        string mid = "mik" + i;
                        bool vald = _app.MikId == id;
                        Fyll(g, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), 9, Rorelse.Alfa(Utseende.Korall50, Hover(mid)));
                        if (i > 0) { using var p = new Pen(Utseende.Linje); g.DrawLine(p, r.X, r.Y, r.Right, r.Y); }
                        Radio(g, mid, r.X + 14, r.Y + 20, vald);
                        using (var f = F(vald ? 600 : 400, 13))
                            Utseende.Text(g, Utseende.Kapa(g, namn, f, w - 60), f, Utseende.Marin, r.X + 40, r.Y + 24.5f);
                        if (aktiv) Mal(r, mid);
                    }
                    // Den stora nivåmätaren
                    float ny = y + antal * 40 + 26;
                    Niva(g, Px, ny, _niva.Nu, 24, 14);
                    if (aktiv)
                    {
                        Knapp(g, "fram", "Fortsätt", Px, Hh - 72, true);
                        Knapp(g, "bak", "Tillbaka", Px + 104, Hh - 72, false);
                    }
                    break;
                }
                case 2:
                {
                    bool redo = _app.Redo;
                    Txt(g, redo ? "Klart. Håll in och prata." : "Hämtar den svenska modellen", 600, 22, Utseende.Marin, Px, 82);
                    Txt(g, redo ? "Texten skrivs där markören står, i vilken app som helst." : "En gång, sedan körs allt i datorn. Inget ljud lämnar den.", 400, 13, Utseende.Dampad, Px, 106);
                    var spar = new RectangleF(Px, 140, w, 6);
                    Fyll(g, spar, 3, Utseende.Linje);
                    Fyll(g, new RectangleF(spar.X, spar.Y, spar.Width * (float)Math.Clamp(_fyll.Nu, 0, 1), 6), 3, Utseende.Marin);
                    string under = redo ? "Modellen är laddad." : _app.Hamtning.HasValue ? _app.HamtatText : "Läser in modellen …";
                    Txt(g, under, 400, 12.5f, Utseende.Dampad, Px, 168);
                    if (redo)
                    {
                        double a = Rorelse.ExpoUt((Klocka.Nu - _redoNar) / Rorelse.Normal);
                        var c = new RectangleF(Px, 190, 30, 30);
                        Fyll(g, c, 15, Rorelse.Alfa(Utseende.Gron, a));
                        Utseende.Bock(g, c.X + 6.5f, c.Y + 6.5f, 17, Utseende.Marin, Rorelse.ExpoUt((Klocka.Nu - _redoNar - 0.06) / 0.32), 2.4f);
                        string tangent = Fonstret_Tangent(_app.Knapp);
                        Txt(g, "Håll in", 400, 13, Rorelse.Alfa(Utseende.Dampad, a), Px + 42, 210);
                        float hx = Px + 42 + TxtB(g, "Håll in", 400, 13) + 8;
                        var tr = Utseende.Tangent(g, tangent, hx, 192, false, 0, alfa: a);
                        Txt(g, "och prata.", 400, 13, Rorelse.Alfa(Utseende.Dampad, a), tr.Right + 8, 210);
                        Txt(g, "Ikonen Dk vid klockan öppnar Diktera.", 400, 13, Rorelse.Alfa(Utseende.Dampad, a), Px + 42, 232);
                    }
                    if (aktiv)
                    {
                        Knapp(g, "fram", redo ? "Börja" : "Stäng, hämta i bakgrunden", Px, Hh - 72, true);
                        Knapp(g, "bak", "Tillbaka", Px + TxtB(g, redo ? "Börja" : "Stäng, hämta i bakgrunden", 600, 13) + 28 + 8, Hh - 72, false);
                    }
                    break;
                }
            }
        }

        private static string Fonstret_Tangent(TriggerMode m) => m switch
        {
            TriggerMode.Mouse5 => "Mus 5",
            TriggerMode.Mouse4 => "Mus 4",
            TriggerMode.RightCtrl => "Höger Ctrl",
            _ => "F9",
        };

        protected override void Klick(string id)
        {
            switch (id)
            {
                case "stang": Close(); return;
                case "fram": Fram(); return;
                case "bak": Byt(_steg - 1); return;
            }
            if (id.StartsWith('t')) { _app.ValjKnapp((TriggerMode)int.Parse(id.AsSpan(1), CultureInfo.InvariantCulture)); Ror(); }
            else if (id.StartsWith("mik", StringComparison.Ordinal))
            {
                int i = int.Parse(id.AsSpan(3), CultureInfo.InvariantCulture);
                var lista = new List<(int Id, string Namn)> { (-1, "Standard i Windows") };
                lista.AddRange(_app.Mikrofoner());
                if (i < lista.Count) { _app.ValjMik(lista[i].Id, lista[i].Namn); _app.ProvaMik(true); }
                Ror();
            }
        }

        public void FilmSteg(int steg) => Byt(steg);

        /// <summary>Nivåmätaren och hämtningen läses av 30 gånger i sekunden (filmläget anropar den själv).</summary>
        public void Mata()
        {
            float n = _app.MikNiva;
            if (n > _niva.Nu) _niva.Till(n, 0.06); else _niva.Till(n, 0.35);
            double? h = _app.Hamtning;
            _fyll.Till(_app.Redo ? 1 : h ?? 0, Rorelse.Lugn);
            if (_app.Redo && !_redoForra) { _redoNar = Klocka.Nu; _klar.Till(1, Rorelse.Lugn); }
            _redoForra = _app.Redo;
            Ror();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _matare.Dispose();
            base.Dispose(disposing);
        }
    }
}
