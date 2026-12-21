using System;
using System.Text.Json;

namespace Diktera.Karna
{
    /// <summary>Vad motorn säger över WebSocket: en bit text, att inspelningen är klar, att modellen är laddad.</summary>
    internal enum Motorsvarstyp
    {
        Text,
        Klar,
        Redo,
    }

    /// <summary>Ett meddelande från motorn (src/diktera/server.py), tolkat.</summary>
    internal sealed record Motorsvar(Motorsvarstyp Typ, string Text = "")
    {
        /// <summary>
        /// Tolkar ett meddelande: {"type":"commit","text":…}, {"type":"done"} eller {"type":"ready","model":…}.
        /// Null för andra typer (som motorn kan lägga till) och för det som inte går att läsa; det senare säger loggen.
        /// </summary>
        public static Motorsvar? Tolka(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var rot = doc.RootElement;
                if (rot.ValueKind != JsonValueKind.Object || !rot.TryGetProperty("type", out var typ) || typ.ValueKind != JsonValueKind.String)
                {
                    Logg.Upprepat("Motorns meddelande", "saknar type");
                    return null;
                }
                return typ.GetString() switch
                {
                    "commit" => new Motorsvar(Motorsvarstyp.Text, Strang(rot, "text")),
                    "done" => new Motorsvar(Motorsvarstyp.Klar),
                    "ready" => new Motorsvar(Motorsvarstyp.Redo, Strang(rot, "model")),
                    _ => null,
                };
            }
            catch (JsonException e)
            {
                Logg.Fel("Motorns meddelande gick inte att läsa", e);
                return null;
            }
        }

        private static string Strang(JsonElement rot, string namn) =>
            rot.TryGetProperty(namn, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }
}
