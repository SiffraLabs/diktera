using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DikteraTray
{
    /// <summary>
    /// Ordlistan (replacements.json): det du säger och det som skrivs i stället. Ordningen i filen är listans ordning,
    /// nyaste överst. Motorn läser om filen av sig själv när den ändras.
    /// </summary>
    internal sealed class Ordlista
    {
        private readonly string _fil;
        public List<(string Sagt, string Skrivs)> Ord { get; } = new List<(string, string)>();

        public Ordlista(string fil)
        {
            _fil = fil;
            Ladda();
        }

        public void Ladda()
        {
            Ord.Clear();
            try
            {
                if (!File.Exists(_fil)) return;
                using var doc = JsonDocument.Parse(File.ReadAllText(_fil, Encoding.UTF8));
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String) Ord.Add((p.Name, p.Value.GetString() ?? ""));
            }
            catch { }
        }

        public int Plats(string sagt) => Ord.FindIndex(o => string.Equals(o.Sagt, sagt, StringComparison.OrdinalIgnoreCase));
        public bool Finns(string sagt) => Plats(sagt) >= 0;

        /// <summary>Lägger till eller ändrar. plats: 0 överst, −1 där ordet redan står (annars överst).</summary>
        public void Satt(string sagt, string skrivs, int plats)
        {
            int i = Plats(sagt);
            if (i >= 0)
            {
                if (plats < 0) { Ord[i] = (sagt, skrivs); return; }
                Ord.RemoveAt(i);
            }
            Ord.Insert(Math.Clamp(plats < 0 ? 0 : plats, 0, Ord.Count), (sagt, skrivs));
        }

        public void TaBort(string sagt)
        {
            int i = Plats(sagt);
            if (i >= 0) Ord.RemoveAt(i);
        }

        public void Spara()
        {
            try
            {
                using var ms = new MemoryStream();
                using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
                {
                    w.WriteStartObject();
                    foreach (var (s, k) in Ord) w.WriteString(s, k);
                    w.WriteEndObject();
                }
                string tmp = _fil + ".ny";
                File.WriteAllBytes(tmp, ms.ToArray());
                File.Move(tmp, _fil, overwrite: true);
            }
            catch { }
        }
    }
}
