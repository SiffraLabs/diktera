using System;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Diktera.Karna.Tests
{
    /// <summary>
    /// Varje provklass körs: den har [TestClass], minst ett [TestMethod] och går att skapa. En klass som saknar
    /// [TestClass] körs annars aldrig, utan att något säger till. Listan nedan ska ha alla klasser som slutar på Tests.
    /// </summary>
    [TestClass]
    internal sealed class ProvklasserTests
    {
        private static readonly Type[] Alla =
        {
            Kors<AppnamnTests>(), Kors<InstallningarTests>(), Kors<LoggTests>(), Kors<MotorsvarTests>(), Kors<NyheterTests>(),
            Kors<OmsamplareTests>(), Kors<OrdlistaTests>(), Kors<ProvklasserTests>(), Kors<SenasteTests>(),
            Kors<SkrivtaktTests>(), Kors<SvarTests>(), Kors<UtgavorTests>(),
        };

        private static Type Kors<T>() where T : new()
        {
            _ = new T();
            return typeof(T);
        }

        [TestMethod]
        public void VarjeProvklassHarProvOchKors()
        {
            foreach (var t in Alla)
            {
                Assert.IsNotNull(t.GetCustomAttribute<TestClassAttribute>(), t.Name + " saknar [TestClass]");
                Assert.IsTrue(t.GetMethods().Any(m => m.GetCustomAttribute<TestMethodAttribute>() != null), t.Name + " har inget [TestMethod]");
            }
        }

        [TestMethod]
        public void ListanHarAllaProvklasser()
        {
            var iAssemblyn = typeof(ProvklasserTests).Assembly.GetTypes()
                .Where(t => t.Name.EndsWith("Tests", StringComparison.Ordinal) || t.GetCustomAttribute<TestClassAttribute>() != null)
                .OrderBy(t => t.Name, StringComparer.Ordinal);
            CollectionAssert.AreEqual(iAssemblyn.ToArray(), Alla.OrderBy(t => t.Name, StringComparer.Ordinal).ToArray());
        }
    }
}
