using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DiscoverInternals]
[assembly: DoNotParallelize]

namespace Diktera.Karna.Tests
{
    /// <summary>Fångar loggens rader under ett prov och kopplar bort dem efteråt.</summary>
    internal sealed class Loggen : IDisposable
    {
        public List<string> Rader { get; } = new List<string>();

        public Loggen()
        {
            Logg.Nollstall();
            Logg.Koppla(Rader.Add);
        }

        public void Dispose()
        {
            Logg.Koppla(null);
            Logg.Nollstall();
        }
    }

    /// <summary>En tom mapp för ett prov, som tas bort efteråt.</summary>
    internal sealed class Mapp : IDisposable
    {
        public string Vag { get; } = Directory.CreateTempSubdirectory("diktera-prov-").FullName;

        public string Fil(string namn) => Path.Combine(Vag, namn);

        public void Dispose() => Directory.Delete(Vag, recursive: true);
    }

    internal static class Forradet
    {
        /// <summary>Förrådets rot: mappen med global.json, uppåt från provets bin-mapp.</summary>
        public static string Rot()
        {
            var mapp = new DirectoryInfo(AppContext.BaseDirectory);
            while (mapp != null && !File.Exists(Path.Combine(mapp.FullName, "global.json"))) mapp = mapp.Parent;
            Assert.IsNotNull(mapp, "global.json finns inte ovanför " + AppContext.BaseDirectory);
            return mapp.FullName;
        }
    }
}
