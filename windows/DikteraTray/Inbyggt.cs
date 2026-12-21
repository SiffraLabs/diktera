using System.Collections.Generic;
using Diktera.Karna;

namespace DikteraTray
{
    /// <summary>Det som är inbyggt i den här byggda appen.</summary>
    internal static class Inbyggt
    {
        private static List<Nyhet>? _nyheter;

        /// <summary>Versionerna ur NYHETER.md (inbyggd i bygget), nyaste först.</summary>
        public static List<Nyhet> Nyheter =>
            _nyheter ??= Diktera.Karna.Nyheter.Las(typeof(Inbyggt).Assembly.GetManifestResourceStream("NYHETER.md"));
    }
}
