using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Diktera.Karna
{
    /// <summary>
    /// Ordlistan (replacements.json): det du säger och det som skrivs i stället. Ordningen i filen är listans ordning,
    /// nyaste överst. Motorn läser om filen av sig själv när den ändras. Går filen inte att läsa eller spara säger
    /// loggen varför, och <see cref="Ladda"/> och <see cref="Spara"/> svarar false.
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

        public bool Ladda()
        {
            Ord.Clear();
            if (!File.Exists(_fil)) return true;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(_fil, Encoding.UTF8));
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    Logg.Upprepat("Ordlistan " + _fil, "är inte ett JSON-objekt");
                    return false;
                }
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String) Ord.Add((p.Name, p.Value.GetString() ?? ""));
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                Logg.Fel("Ordlistan gick inte att läsa", e);
                return false;
            }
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

        /// <summary>Skriver hela listan till en ny fil och byter sedan ut den gamla, så att motorn aldrig läser en halv fil.</summary>
        public bool Spara()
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
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Logg.Fel("Ordlistan gick inte att spara", e);
                return false;
            }
        }
    }
}
