using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>Lägena som Baren visar. Dold betyder att den glider ner och försvinner.</summary>
    internal enum BarLage { Dold, Laddar, Spelar, Skriver, Klart, IngenMik, Motorn, Fel }

    /// <summary>
    /// Baren: en kapsel mitt ovanför Aktivitetsfältet som säger vilket läge Diktera är i, utan att man läser
    /// (riktning B i skisserna). Ett läge, en form: vågen när du pratar, en prickad linje när texten
    /// skrivs, en bock med antal ord när det är klart, en marin kapsel med knappen som löser det när något är fel.
    ///
    /// Samma kapsel byter innehåll i stället för att nya rutor poppar upp: bredden och färgen glider, det gamla
    /// innehållet tonas bort på 0,12 s och det nya glider upp 6 px på 0,2 s. Vågen rullar jämnt åt vänster (nivåerna
    /// kommer två och två var tionde sekund och släpps ut en i taget) och lägger sig som prickar när du släpper.
    /// In: glider upp 14 px; ut: samma kurva tillbaka ner. Tar aldrig fokus, och släpper igenom musen utom när den
    /// har en knapp.
    /// </summary>
    internal sealed class Baren : LagerFonster
    {
        public const int Staplar = 24;
        public const float H = 46, Radie = 23;
        private const float MargSida = 26, MargTopp = 18, MargBotten = 34, Glid = 14;
        private const float VagBredd = Staplar * 6 - 3, PrickBredd = 150;
        private static readonly Color SkuggFarg = Color.FromArgb(46, 0x06, 0x1a, 0x46); // .18

        public event Action<BarLage>? KnappKlickad;
        public event Action<BarLage>? Bytt; // för loggen

        // Det som visas
        public string Tangent = "F9";
        public TimeSpan Tid;
        public double? Framsteg;           // hämtningen 0–1, null när modellen läses in från disken
        public string Hamtat = "";         // "312 av 660 MB"
        public int Ord;
        public string App = "";
        // Ingen formulärdesigner används; egenskapen sätts bara i koden (WinForms-analysen WFO1000 i .NET 9 och senare).
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public MikBesked Besked { get; set; } = new MikBesked(MikFel.IngenMik, 0); // vad som är fel med mikrofonen i läget IngenMik

        private BarLage _lage = BarLage.Dold, _forra = BarLage.Dold;
        private double _bytt;
        private readonly Varde _in = new Varde(0), _bredd = new Varde(200), _marin = new Varde(0), _prick = new Varde(0);
        private readonly Varde _fyll = new Varde(0), _hover = new Varde(0), _tryck = new Varde(0);
        private float _skala = 1f;
        private Screen? _skarm;
        private RectangleF _knapp; // i bildens pixlar
        private readonly Takt _takt;
        private readonly System.Windows.Forms.Timer _stang = new System.Windows.Forms.Timer();

        // Vågen: nivåerna släpps ut en var 50:e ms, så att den rullar jämnt
        private readonly Queue<float> _ko = new Queue<float>();
        private readonly float[] _niva = new float[Staplar + 2];
        private double _senastSteg;

        public Baren() : base(klickaIgenom: true)
        {
            Text = "Diktera-baren";
            _takt = new Takt(Ruta);
            _stang.Tick += (_, _) => { _stang.Stop(); Byt(BarLage.Dold); };
            MouseMove += (_, e) =>
            {
                bool over = _knapp.Contains(e.Location);
                _hover.Till(over ? 1 : 0, Rorelse.Kvick);
                Cursor = over ? Cursors.Hand : Cursors.Default;
                _takt.Starta();
            };
            MouseLeave += (_, _) => { _hover.Till(0, Rorelse.Kvick); _tryck.Till(0, Rorelse.Kvick); _takt.Starta(); };
            MouseDown += (_, e) => { if (_knapp.Contains(e.Location)) { _tryck.Till(1, 0.06); _takt.Starta(); } };
            MouseUp += (_, e) =>
            {
                _tryck.Till(0, Rorelse.Kvick);
                _takt.Starta();
                if (e.Button == MouseButtons.Left && _knapp.Contains(e.Location)) KnappKlickad?.Invoke(_lage);
            };
        }

        protected override bool AldrigFokus => true;

        /// <summary>Filmläget: musen över knappen eller inte.</summary>
        public void FilmHover(bool over) => _hover.Till(over ? 1 : 0, Rorelse.Kvick);

        public BarLage Lage => _lage;

        public static bool HarKnapp(BarLage l) => l == BarLage.IngenMik || l == BarLage.Motorn;
        private static bool ArMarin(BarLage l) => l == BarLage.IngenMik || l == BarLage.Motorn || l == BarLage.Fel;
        private static bool ArVag(BarLage l) => l == BarLage.Spelar || l == BarLage.Skriver;

        /// <summary>Byter läge. Klart står 1,5 s och Fel 5 s, sedan glider Baren ner av sig själv.</summary>
        public void Byt(BarLage lage)
        {
            _stang.Stop();
            if (lage != _lage || _in.Mal != 1) Bytt?.Invoke(lage);
            if (lage == BarLage.Klart) { _stang.Interval = 1500 + 400; _stang.Start(); }
            if (lage == BarLage.Fel) { _stang.Interval = 5000; _stang.Start(); }
            if (lage == _lage && _in.Mal == 1) { Uppdatera(); return; }

            if (lage == BarLage.Dold)
            {
                _in.Till(0, Rorelse.Normal);
                KlickaIgenom = true;
                _takt.Starta();
                return;
            }

            bool franDold = _lage == BarLage.Dold || _in.Nu < 0.05;
            if (lage == BarLage.Spelar && !(ArVag(_lage) && !franDold)) TomVag();
            _forra = franDold ? BarLage.Dold : _lage;
            _lage = lage;
            _bytt = Klocka.Nu;
            float mal = MalBredd(lage);
            if (franDold)
            {
                _skarm = Screen.FromPoint(Cursor.Position);
                _skala = Skarmar.Skala(_skarm);
                _bredd.Satt(mal);
                _marin.Satt(ArMarin(lage) ? 1 : 0);
                _prick.Satt(lage == BarLage.Skriver ? 1 : 0);
                _fyll.Satt(Framsteg ?? 0);
            }
            else
            {
                _bredd.Till(mal, Rorelse.Lugn);
                _marin.Till(ArMarin(lage) ? 1 : 0, Rorelse.Normal);
                // Prickarna växer bara tillbaka till en våg när en ny inspelning börjar, aldrig medan de tonas bort
                if (ArVag(lage)) _prick.Till(lage == BarLage.Skriver ? 1 : 0, Rorelse.Lugn);
                if (Framsteg.HasValue) _fyll.Till(Framsteg.Value, Rorelse.Lugn);
            }
            _in.Till(1, Rorelse.Normal);
            KlickaIgenom = !HarKnapp(lage);
            _hover.Satt(0);
            _takt.Starta();
        }

        /// <summary>Uppdaterar det som visas i samma läge (tiden, hämtningen) och låter bredden följa med.</summary>
        public void Uppdatera()
        {
            if (_lage == BarLage.Dold) return;
            if (_lage == BarLage.Laddar && Framsteg.HasValue) _fyll.Till(Framsteg.Value, Rorelse.Lugn);
            float mal = MalBredd(_lage);
            if (Math.Abs(mal - _bredd.Mal) > 0.5) _bredd.Till(mal, Rorelse.Normal);
            _takt.Starta();
        }

        public void NyNiva(float n)
        {
            lock (_ko) _ko.Enqueue(Math.Clamp(n, 0f, 1f));
        }

        private void TomVag()
        {
            lock (_ko) _ko.Clear();
            Array.Clear(_niva, 0, _niva.Length);
            _senastSteg = Klocka.Nu;
        }

        /// <summary>Släpper ut en nivå var 50:e ms. Filmläget anropar den själv med sin egen klocka.</summary>
        public void StegaVag()
        {
            double nu = Klocka.Nu;
            lock (_ko)
            {
                // Hinner kön växa (datorn var upptagen) hoppar vi fram, så att vågen inte släpar efter rösten
                while (_ko.Count > 4) _ko.Dequeue();
                while (nu - _senastSteg >= 0.05 && _ko.Count > 0)
                {
                    Array.Copy(_niva, 1, _niva, 0, _niva.Length - 1);
                    _niva[_niva.Length - 1] = _ko.Dequeue();
                    _senastSteg = Math.Max(_senastSteg + 0.05, nu - 0.05);
                }
            }
        }

        /// <summary>Rör sig något just nu (för filmläget och takten)?</summary>
        public bool Ror => _in.Ror || _bredd.Ror || _marin.Ror || _prick.Ror || _fyll.Ror || _hover.Ror || _tryck.Ror
            || Klocka.Nu - _bytt < 0.6;

        /// <summary>Genomskinligheten just nu (fönstret får den av Windows; filmläget lägger på den själv).</summary>
        public double Alfa => Math.Clamp(_in.Nu, 0, 1);

        public bool Synlig => !(_in.Mal == 0 && !_in.Ror) && _lage != BarLage.Dold;

        private bool Ruta()
        {
            if (_in.Mal == 0 && !_in.Ror)
            {
                Hide();
                _lage = BarLage.Dold;
                return false;
            }
            if (_lage == BarLage.Spelar) StegaVag();
            RitaPaSkarm();
            // Vågen, prickarna och glansen rör sig hela tiden
            return Ror || _lage == BarLage.Spelar || _lage == BarLage.Skriver || (_lage == BarLage.Laddar && !Framsteg.HasValue);
        }

        private void RitaPaSkarm()
        {
            var skarm = _skarm ?? Skarmar.Huvud;
            using var bild = Rita(_skala, out var knapp);
            _knapp = knapp;
            var yta = skarm.WorkingArea;
            int x = yta.Left + (yta.Width - bild.Width) / 2;
            int y = yta.Bottom - (int)Math.Round((16 + H + MargTopp) * _skala);
            byte alfa = (byte)Math.Round(255 * Math.Clamp(_in.Nu, 0, 1));
            Visa(bild, new Point(x, y), alfa);
        }

        /// <summary>Var kapseln sitter i bilden från Rita (i bildens pixlar), för filmläget.</summary>
        public static PointF KapselHorn(float s) => new PointF(MargSida * s, MargTopp * s);

        // ---------- Mått ----------

        private float MalBredd(BarLage l)
        {
            using var g = Graphics.FromHwnd(IntPtr.Zero);
            return InnehallBredd(g, l);
        }

        private float InnehallBredd(Graphics g, BarLage l)
        {
            using var f14 = Utseende.Typsnitt(500, 14);
            using var f14n = Utseende.Typsnitt(400, 14);
            using var f13 = Utseende.Typsnitt(400, 13);
            using var f125 = Utseende.Typsnitt(600, 12.5f);
            float T(string s, Font f) => Utseende.Bredd(g, s, f);
            const float start = 8 + 30 + 12, slut = 18;
            switch (l)
            {
                case BarLage.Spelar:
                    // Tiden får plats för 10:00, så att bredden står still medan sekunderna går
                    return start + VagBredd + 12 + T("00:00", f14n) + 10 + Utseende.TangentBredd(g, Tangent, false) + 10;
                case BarLage.Skriver:
                    return start + PrickBredd + 12 + T("Skriver", f14n) + slut;
                case BarLage.Klart:
                    return start + T(OrdText(), f14) + (App.Length > 0 ? 5 + T(AppText(), f13) : 0) + slut;
                case BarLage.Laddar:
                    return start + T(LaddarRubrik(), f14) + (Hamtat.Length > 0 ? 5 + T("000 av 000 MB", f13) : 0) + slut;
                case BarLage.IngenMik:
                    return start + T(Besked.Rubrik, f14) + (Besked.Liten.Length > 0 ? 5 + T(Besked.Liten, f13) : 0) + 14 + T(Besked.Knapp, f125) + 22 + 9;
                case BarLage.Motorn:
                    return start + T("Motorn svarar inte", f14) + 14 + T("Starta om", f125) + 22 + 9;
                case BarLage.Fel:
                    return start + T("Texten ligger i Urklipp", f14) + 5 + T("Ctrl+V", f13) + slut;
            }
            return 200;
        }

        private string TidText() => $"{(int)Tid.TotalMinutes}:{Tid.Seconds:00}";
        private string OrdText() => Ord == 1 ? "1 ord" : $"{Ord} ord";
        private string AppText() => "i " + App;
        private string LaddarRubrik() => Framsteg.HasValue ? "Hämtar svenska modellen" : "Laddar svenska modellen";

        // ---------- Ritning ----------

        private static readonly Dictionary<float, Bitmap> _skuggor = new Dictionary<float, Bitmap>();

        /// <summary>Skuggan (0 8px 24px) för en kapsel i höjden H, skuren i tre delar: ändarna och en mitt som sträcks.</summary>
        private static Bitmap Skugga(float s)
        {
            if (_skuggor.TryGetValue(s, out var b)) return b;
            float w = 2 * MargSida + 2 * Radie + 40, h = MargTopp + H + MargBotten;
            int pw = (int)Math.Ceiling(w * s), ph = (int)Math.Ceiling(h * s);
            var form = new RectangleF(MargSida * s, (MargTopp + 8) * s, (2 * Radie + 40) * s, H * s);
            b = Skugga(new Size(pw, ph), form, Radie * s, 24 * s, SkuggFarg);
            _skuggor[s] = b;
            return b;
        }

        public Bitmap Rita(float s, out RectangleF knapp)
        {
            float bredd = (float)Math.Round(_bredd.Nu, 2);
            float hela = bredd + 2 * MargSida;
            int pw = (int)Math.Ceiling(hela * s), ph = (int)Math.Ceiling((MargTopp + H + MargBotten + Glid) * s);
            // CA2000: bilden går till den som ritar, som släpper den med using (https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000)
            var bmp = new Bitmap(pw, ph, PixelFormat.Format32bppArgb);
            using var g = Utseende.Rityta(bmp);
            float glid = (float)((1 - Math.Clamp(_in.Nu, 0, 1)) * Glid);

            // Skuggan, i tre delar så att den följer bredden
            var sk = Skugga(s);
            int dy = (int)Math.Round(glid * s);
            int kant = (int)Math.Ceiling((MargSida + Radie + 6) * s);
            int mitten = sk.Width - 2 * kant;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(sk, new Rectangle(0, dy, kant, sk.Height), new Rectangle(0, 0, kant, sk.Height), GraphicsUnit.Pixel);
            g.DrawImage(sk, new Rectangle(pw - kant, dy, kant, sk.Height), new Rectangle(sk.Width - kant, 0, kant, sk.Height), GraphicsUnit.Pixel);
            if (pw - 2 * kant > 0)
                g.DrawImage(sk, new Rectangle(kant, dy, pw - 2 * kant, sk.Height), new Rectangle(kant, 0, Math.Max(1, mitten), sk.Height), GraphicsUnit.Pixel);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            g.ScaleTransform(s, s);
            g.TranslateTransform(MargSida, MargTopp + glid);
            var kapsel = new RectangleF(0, 0, bredd, H);
            double marin = Math.Clamp(_marin.Nu, 0, 1);
            using (var v = Utseende.Rundad(kapsel, Radie))
            using (var pe = new SolidBrush(Rorelse.Blanda(Color.White, Utseende.Marin, marin)))
                g.FillPath(pe, v);

            double t = Klocka.Nu - _bytt;
            // Det gamla går först (0,1 s), det nya kommer efter (från 0,08 s), så att två texter aldrig ligger på varandra
            double ut = _forra == BarLage.Dold ? 0 : 1 - Rorelse.ExpoUt(t / 0.1);
            double inA = _forra == BarLage.Dold ? 1 : Rorelse.ExpoUt((t - 0.08) / Rorelse.Normal);

            // Hämtningen fyller kapseln från vänster; medan modellen läses in går en glans över den
            if (_lage == BarLage.Laddar || (_forra == BarLage.Laddar && ut > 0))
            {
                double a = _lage == BarLage.Laddar ? 1 : ut;
                using var v = Utseende.Rundad(kapsel, Radie);
                var klipp = g.Save();
                g.SetClip(v, CombineMode.Intersect);
                if (Framsteg.HasValue)
                {
                    using var pe = new SolidBrush(Rorelse.Alfa(Utseende.Korall100, a));
                    g.FillRectangle(pe, 0, 0, (float)(bredd * Math.Clamp(_fyll.Nu, 0, 1)), H);
                }
                else
                {
                    double fas = (Klocka.Nu % 1.8) / 1.8;
                    float mitt = (float)(-90 + (bredd + 180) * Rorelse.Mjuk(fas));
                    var r = new RectangleF(mitt - 90, 0, 180, H);
                    using var pe = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y, r.Width + 2, r.Height), Color.Transparent, Color.Transparent, 0f);
                    pe.InterpolationColors = new ColorBlend
                    {
                        Colors = new[] { Color.FromArgb(0, Utseende.Korall100), Rorelse.Alfa(Utseende.Korall100, a), Color.FromArgb(0, Utseende.Korall100) },
                        Positions = new[] { 0f, 0.5f, 1f }
                    };
                    g.FillRectangle(pe, r);
                }
                g.Restore(klipp);
            }

            // Ramen på den vita kapseln (2 px marin), tonas bort när kapseln blir marin
            if (marin < 1)
            {
                using var yttre = Utseende.Rundad(new RectangleF(-2, -2, bredd + 4, H + 4), Radie + 2);
                using var inre = Utseende.Rundad(kapsel, Radie);
                using var reg = new Region(yttre);
                reg.Exclude(inre);
                using var pe = new SolidBrush(Rorelse.Alfa(Utseende.Marin, 1 - marin));
                g.FillRegion(pe, reg);
            }

            knapp = RectangleF.Empty;
            // Innehållet klipps till kapseln, så att inget sticker ut när den krymper
            using var kapselVag = Utseende.Rundad(kapsel, Radie);
            var fore = g.Save();
            g.SetClip(kapselVag, CombineMode.Intersect);
            bool vagKvar = ArVag(_lage) && (ArVag(_forra) || _forra == BarLage.Dold);
            if (vagKvar)
            {
                // Spelar in och Skriver delar ikonen och vågen; bara slutet byts
                RitaDk(g, Utseende.Korall, 1, 0);
                RitaVag(g);
                if (ArVag(_forra) && ut > 0.001) RitaSlut(g, _forra, ut, bredd, 0);
            }
            else if (_forra != BarLage.Dold && ut > 0.001)
            {
                RitaInnehall(g, _forra, ut, 0, bredd, false);
            }
            if (inA > 0.001) RitaInnehall(g, _lage, inA, (float)((1 - inA) * 6), bredd, vagKvar);
            g.Restore(fore);

            var kk = KnappRuta(g, _lage, bredd);
            if (!kk.IsEmpty)
                knapp = new RectangleF((kk.X + MargSida) * s, (kk.Y + MargTopp + glid) * s, kk.Width * s, kk.Height * s);
            return bmp;
        }

        private static void RitaDk(Graphics g, Color bakgrund, double a, float upp)
        {
            using (var pe = new SolidBrush(Rorelse.Alfa(bakgrund, a)))
                g.FillEllipse(pe, 8, 8 + upp, 30, 30);
            using var f = Utseende.Typsnitt(700, 13);
            float dB = Utseende.Bredd(g, "D", f), kB = Utseende.Bredd(g, "k", f);
            float x = 8 + (30 - (dB + kB - 0.5f)) / 2;
            var farg = Rorelse.Alfa(Utseende.Marin, a);
            Utseende.Text(g, "D", f, farg, x, 27.6f + upp);
            Utseende.Text(g, "k", f, farg, x + dB - 0.5f, 27.6f + upp);
        }

        /// <summary>Vågen och prickarna är samma staplar: när texten skrivs krymper de till prickar som går i sidled.</summary>
        private void RitaVag(Graphics g, double alfa = 1)
        {
            double p = Math.Clamp(_prick.Nu, 0, 1);
            float x0 = 8 + 30 + 12;
            float omrade = Rorelse.Lerp(VagBredd, PrickBredd, p);
            // Mellan två nivåer glider vågen ett steg åt vänster, så att den rullar i stället för att hoppa
            double steg = _lage == BarLage.Spelar ? Math.Clamp((Klocka.Nu - _senastSteg) / 0.05, 0, 1) : 1;
            // Prickarna går åt vänster, ett steg (6 px) på 0,3 s
            float drift = (float)(p * ((Klocka.Nu / 0.3) % 1.0) * 6);
            var spara = g.Save();
            g.SetClip(new RectangleF(x0 - 2, 0, omrade + 4, H), CombineMode.Intersect);
            int antal = _niva.Length;
            for (int franHoger = 0; franHoger < antal + 4; franHoger++)
            {
                int idx = _niva.Length - 1 - franHoger;
                float niva = idx >= 0 ? _niva[idx] : 0f;
                float x = x0 + omrade - 3 - (franHoger - 1) * 6 - (float)(steg * 6) - drift;
                if (x < x0 - 6 || x > x0 + omrade + 3) continue;
                float h = Rorelse.Lerp(3 + niva * 24, 2.8f, p);
                float w = Rorelse.Lerp(3, 2.8f, p);
                // Kanterna tonas, så att staplar och prickar kommer och går mjukt
                float kantA = Math.Clamp(Math.Min(x - (x0 - 3), x0 + omrade - x) / 14f, 0, 1);
                double a = alfa * kantA * Rorelse.Lerp(1, 0.62f, p);
                if (a <= 0.01) continue;
                using var pe = new SolidBrush(Rorelse.Alfa(Utseende.Marin, a));
                using var v = Utseende.Rundad(new RectangleF(x + (3 - w) / 2, H / 2 - h / 2, w, h), w / 2);
                g.FillPath(pe, v);
            }
            g.Restore(spara);
        }

        /// <summary>Slutet av kapseln: tiden och tangenten i Spelar in, ordet i Skriver.</summary>
        private void RitaSlut(Graphics g, BarLage l, double a, float bredd, float upp)
        {
            using var f14n = Utseende.Typsnitt(400, 14);
            float x = 8 + 30 + 12 + Rorelse.Lerp(VagBredd, PrickBredd, Math.Clamp(_prick.Nu, 0, 1)) + 12;
            if (l == BarLage.Spelar)
            {
                Utseende.Text(g, TidText(), f14n, Rorelse.Alfa(Utseende.Dampad, a), x, 28 + upp);
                float tb = Utseende.TangentBredd(g, Tangent, false);
                Utseende.Tangent(g, Tangent, bredd - 10 - tb, 10 + upp, false, 0, alfa: a);
            }
            else if (l == BarLage.Skriver)
            {
                Utseende.Text(g, "Skriver", f14n, Rorelse.Alfa(Utseende.Dampad, a), x, 28 + upp);
            }
        }

        private void RitaInnehall(Graphics g, BarLage l, double a, float upp, float bredd, bool vagRitad)
        {
            using var f14 = Utseende.Typsnitt(500, 14);
            using var f13 = Utseende.Typsnitt(400, 13);
            var marin = Rorelse.Alfa(Utseende.Marin, a);
            var dampad = Rorelse.Alfa(Utseende.Dampad, a);
            float x = 8 + 30 + 12;
            switch (l)
            {
                case BarLage.Spelar:
                case BarLage.Skriver:
                    if (!vagRitad) { RitaDk(g, Utseende.Korall, a, upp); RitaVag(g, a); }
                    RitaSlut(g, l, a, bredd, upp);
                    break;
                case BarLage.Klart:
                {
                    using (var pe = new SolidBrush(Rorelse.Alfa(Utseende.Gron, a)))
                        g.FillEllipse(pe, 8, 8 + upp, 30, 30);
                    // Bocken dras med pennan, och antalet räknas upp och bromsar in
                    double del = Rorelse.ExpoUt((Klocka.Nu - _bytt - 0.06) / 0.32);
                    Utseende.Bock(g, 8 + 6.5f, 8 + 6.5f + upp, 17, marin, del, 2.4f);
                    double rakna = Rorelse.ExpoUt((Klocka.Nu - _bytt) / Rorelse.Lugn);
                    int n = (int)Math.Round(Ord * rakna);
                    Utseende.Text(g, n == 1 ? "1 ord" : $"{n} ord", f14, marin, x, 28 + upp);
                    if (App.Length > 0)
                        Utseende.Text(g, AppText(), f13, dampad, x + Utseende.Bredd(g, OrdText(), f14) + 5, 28 + upp);
                    break;
                }
                case BarLage.Laddar:
                    RitaDk(g, Utseende.PrickLaddar, a, upp);
                    Utseende.Text(g, LaddarRubrik(), f14, marin, x, 28 + upp);
                    if (Hamtat.Length > 0)
                        Utseende.Text(g, Hamtat, f13, dampad, x + Utseende.Bredd(g, LaddarRubrik(), f14) + 5, 28 + upp);
                    break;
                case BarLage.IngenMik:
                case BarLage.Motorn:
                case BarLage.Fel:
                {
                    using (var pe = new SolidBrush(Rorelse.Alfa(Utseende.Korall, a)))
                        g.FillEllipse(pe, 8, 8 + upp, 30, 30);
                    using var f15 = Utseende.Typsnitt(700, 15);
                    float ub = Utseende.Bredd(g, "!", f15);
                    Utseende.Text(g, "!", f15, marin, 8 + (30 - ub) / 2, 28.4f + upp);
                    string rubrik = l == BarLage.IngenMik ? Besked.Rubrik : l == BarLage.Motorn ? "Motorn svarar inte" : "Texten ligger i Urklipp";
                    string liten = l == BarLage.IngenMik ? Besked.Liten : l == BarLage.Fel ? "Ctrl+V" : "";
                    Utseende.Text(g, rubrik, f14, Rorelse.Alfa(Color.White, a), x, 28 + upp);
                    if (liten.Length > 0)
                        Utseende.Text(g, liten, f13, Rorelse.Alfa(Color.FromArgb(184, 255, 255, 255), a), x + Utseende.Bredd(g, rubrik, f14) + 5, 28 + upp);
                    if (HarKnapp(l))
                    {
                        var r = KnappRuta(g, l, bredd);
                        r.Y += upp;
                        // Hover: ljusare korall; tryck: mörkare. Ingen lyft, ingen skala.
                        var farg = Rorelse.Blanda(Rorelse.Blanda(Utseende.Korall, Utseende.Korall300, _hover.Nu), Color.FromArgb(0xf0, 0x95, 0x8d), _tryck.Nu);
                        using (var v = Utseende.Rundad(r, 9))
                        using (var pe = new SolidBrush(Rorelse.Alfa(farg, a)))
                            g.FillPath(pe, v);
                        using var f125 = Utseende.Typsnitt(600, 12.5f);
                        Utseende.Text(g, KnappText(l), f125, marin, r.X + 11, r.Y + 18.6f);
                    }
                    break;
                }
            }
        }

        private string KnappText(BarLage l) => l == BarLage.IngenMik ? Besked.Knapp : "Starta om";

        private RectangleF KnappRuta(Graphics g, BarLage l, float bredd)
        {
            if (!HarKnapp(l)) return RectangleF.Empty;
            using var f125 = Utseende.Typsnitt(600, 12.5f);
            float kb = Utseende.Bredd(g, KnappText(l), f125) + 22;
            return new RectangleF(bredd - 9 - kb, 9, kb, 28);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _takt.Dispose();
                _stang.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class Skarmar
    {
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point pt, uint dwFlags);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

        /// <summary>Skärmens skalning (1,0 vid 100 %, 1,5 vid 150 % …).</summary>
        public static float Skala(Screen skarm)
        {
            try
            {
                var mitt = new Point(skarm.Bounds.Left + skarm.Bounds.Width / 2, skarm.Bounds.Top + skarm.Bounds.Height / 2);
                IntPtr mon = MonitorFromPoint(mitt, 2);
                if (Svar.Hr(GetDpiForMonitor(mon, 0, out uint dx, out _), "GetDpiForMonitor") && dx > 0) return dx / 96f;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { Logg.Fel("Skärmens skalning, 100 % gäller", e); }
            return 1f;
        }

        /// <summary>Huvudskärmen, eller den första skärmen när Windows inte säger vilken som är huvudskärm.</summary>
        public static Screen Huvud => Screen.PrimaryScreen ?? Screen.AllScreens[0];

        public static void TillForgrunden(IntPtr hwnd) => SetForegroundWindow(hwnd);
    }
}
