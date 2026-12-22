using System;
using Prefably.UI;
using NUnit.Framework;

namespace Prefably.Tests
{
    /// <summary>Seuils responsive du panneau (PLUGIN_DEVELOPPEMENT.md §2) : mêmes valeurs que les @media des boards PU-*.</summary>
    public class PrefablyLayoutTests
    {
        [TestCase(300f, 700f, "narrow,very-narrow,short")]
        [TestCase(340f, 900f, "narrow,very-narrow")]
        [TestCase(341f, 900f, "narrow")]
        [TestCase(360f, 900f, "narrow")]
        [TestCase(420f, 900f, "narrow")]
        [TestCase(421f, 900f, "")]
        [TestCase(480f, 940f, "")]
        [TestCase(480f, 760f, "short")]
        [TestCase(480f, 761f, "")]
        [TestCase(760f, 560f, "short,horizontal")]
        [TestCase(759f, 560f, "short")]
        [TestCase(1000f, 420f, "short,horizontal")]
        [TestCase(1000f, 561f, "short")]
        [TestCase(1200f, 1000f, "")]
        public void Classes_FollowTheBoardBreakpoints(float w, float h, string expected)
        {
            var classes = PrefablyLayout.Classes(w, h);
            classes.Sort(StringComparer.Ordinal);
            var want = expected.Length == 0 ? new string[0] : expected.Split(',');
            Array.Sort(want, StringComparer.Ordinal);
            Assert.AreEqual(string.Join(",", want), string.Join(",", classes));
        }

        [Test]
        public void MinimumWindowSize_Is300By420()
        {
            Assert.AreEqual(300f, PrefablyLayout.MinWidth);
            Assert.AreEqual(420f, PrefablyLayout.MinHeight);
        }

        [Test]
        public void ListColumns_OneInList_ManyInHorizontal()
        {
            Assert.AreEqual(1, PrefablyLayout.ListColumns(1200f, false));
            Assert.AreEqual(1, PrefablyLayout.ListColumns(300f, true));
            Assert.AreEqual(2, PrefablyLayout.ListColumns(620f, true));
            Assert.AreEqual(3, PrefablyLayout.ListColumns(800f, true));
        }
    }

    /// <summary>Coûts du composeur : barème du backend (backend/credit-costs.js), jamais celui des boards.</summary>
    public class PrefablyPricingTests
    {
        [Test]
        public void Costs_FollowTheBackendPriceList()
        {
            var p = new PrefablyPricing();
            Assert.AreEqual(3, p.CostOf(GenType.Icon, 1));
            Assert.AreEqual(3, p.CostOf(GenType.Texture, 1));
            Assert.AreEqual(5, p.CostOf(GenType.Model3D, 1));
            Assert.AreEqual(1, p.CostOf(GenType.Script, 1));
            Assert.AreEqual(75, p.Model3DHd);
        }

        [Test]
        public void Menu_TemplateIsFree_AiMenuCostsAText()
        {
            var p = new PrefablyPricing();
            Assert.AreEqual(0, p.CostOf(GenType.Menu, 1, true));
            Assert.AreEqual(1, p.CostOf(GenType.Menu, 1, false));
        }

        [Test]
        public void Audio_FollowsTheBackendPriceList()
        {
            var p = new PrefablyPricing();
            Assert.AreEqual(20, p.CostOf(GenType.Music, 1));
            Assert.AreEqual(3, p.CostOf(GenType.Sound, 1));              // 5 s : 3 tranches de 2 s
            Assert.AreEqual(1, p.CostOf(GenType.Voice, 1, false, 120));  // 120 caracteres : 1 tranche de 400
            Assert.AreEqual(2, p.CostOf(GenType.Voice, 1, false, 401));
        }

        [Test]
        public void Terrain_IsFree()
        {
            Assert.AreEqual(0, new PrefablyPricing().CostOf(GenType.Terrain, 4));
        }

        [Test]
        public void Variants_AreMultipliedAndCappedAtFour()
        {
            var p = new PrefablyPricing();
            Assert.AreEqual(20, p.CostOf(GenType.Model3D, 4));
            Assert.AreEqual(20, p.CostOf(GenType.Model3D, 9));
            Assert.AreEqual(5, p.CostOf(GenType.Model3D, 0));
        }

        [Test]
        public void Costs_FollowThePricesTheServerSends()
        {
            var p = new PrefablyPricing { Model3DPrototype = 5, ImagePerMegapixel = 4 };
            Assert.AreEqual(10, p.CostOf(GenType.Model3D, 2));
            Assert.AreEqual(8, p.CostOf(GenType.Texture, 2));
        }
    }

    public class PrefablyFormatTests
    {
        private static readonly DateTime Now = new DateTime(2026, 11, 12, 16, 0, 0);
        private string _savedLanguage;

        // Les attendus sont en français : on force la langue du plugin pour ne pas dépendre de celle de l'éditeur.
        [SetUp] public void ForceFrench() { _savedLanguage = Loc.Language; Loc.Language = "fr"; }
        [TearDown] public void RestoreLanguage() { Loc.Language = _savedLanguage; }

        [TestCase(0, "0 cr.")]
        [TestCase(240, "240 cr.")]
        [TestCase(1240, "1 240 cr.")]
        [TestCase(2000000, "2 000 000 cr.")]
        public void Credits_UseSpacesForThousands(int value, string expected)
        {
            Assert.AreEqual(expected, PrefablyFormat.Credits(value));
        }

        [Test]
        public void DayHeader_TodayYesterdayThenDate()
        {
            Assert.AreEqual("Aujourd’hui", PrefablyFormat.DayHeader(Now.AddHours(-3), Now));
            Assert.AreEqual("Hier", PrefablyFormat.DayHeader(Now.AddDays(-1), Now));
            Assert.AreEqual("9 novembre", PrefablyFormat.DayHeader(new DateTime(2026, 11, 9, 8, 0, 0), Now));
        }

        [Test]
        public void RelativeTime_ClockToday_HierYesterday()
        {
            Assert.AreEqual("14:02", PrefablyFormat.RelativeTime(new DateTime(2026, 11, 12, 14, 2, 0), Now));
            Assert.AreEqual("hier", PrefablyFormat.RelativeTime(Now.AddDays(-1), Now));
        }

        [TestCase("Assets/Prefably/Props/SM_Crate_01.fbx", ArrivalKind.Model3D)]
        [TestCase("Assets/Prefably/Props/Chest.prefab", ArrivalKind.Model3D)]
        [TestCase("Assets/Prefably/UI/Icons/ICO_Sword.png", ArrivalKind.Icon)]
        [TestCase("Assets/Prefably/Textures/T_MossyStone.png", ArrivalKind.Texture)]
        [TestCase("Assets/Scripts/Door.cs", ArrivalKind.Script)]
        [TestCase("Assets/Prefably/Menus/MainMenu/MainMenu.uxml", ArrivalKind.Menu)]
        [TestCase("Assets/Prefably/Audio/step.wav", ArrivalKind.Audio)]
        [TestCase("Assets/Docs/notes.txt", ArrivalKind.Other)]
        public void KindOf_UsesExtensionAndFolder(string path, ArrivalKind expected)
        {
            Assert.AreEqual(expected, PrefablyFormat.KindOf(path));
        }

        [Test]
        public void FolderOf_DropsTheFileName()
        {
            Assert.AreEqual("Assets/Prefably/Props", PrefablyFormat.FolderOf("Assets/Prefably/Props/SM_Crate_01.fbx"));
        }
    }

    /// <summary>Les icônes des boards sont dessinées depuis leurs chemins SVG : le parseur doit les lire tous.</summary>
    public class PrefablyIconTests
    {
        [Test]
        public void EveryIcon_ParsesToSegments()
        {
            foreach (var pair in PrefablyIconData.Paths)
            {
                var segs = SvgPath.Parse(pair.Value);
                Assert.Greater(segs.Count, 0, pair.Key);
                foreach (var s in segs)
                {
                    Assert.IsFalse(float.IsNaN(s.P1.x) || float.IsNaN(s.P1.y), pair.Key);
                    Assert.IsFalse(float.IsNaN(s.C1.x) || float.IsNaN(s.C2.x), pair.Key);
                }
            }
        }

        [Test]
        public void ThirtyIcons_AreDefined()
        {
            Assert.AreEqual(30, PrefablyIconData.Paths.Count);
        }

        [Test]
        public void RelativeCommands_AreResolved()
        {
            // "M3 3h18v18H3z" : carré 18 × 18 qui se referme.
            var segs = SvgPath.Parse("M3 3h18v18H3z");
            Assert.IsTrue(segs[0].Move);
            Assert.AreEqual(21f, segs[1].P1.x, 1e-4f);
            Assert.AreEqual(3f, segs[1].P1.y, 1e-4f);
            Assert.AreEqual(21f, segs[2].P1.y, 1e-4f);
            Assert.IsTrue(segs[segs.Count - 1].Close);
        }

        [Test]
        public void Arc_EndsAtItsEndPoint()
        {
            // « lien » : deux demi-cercles de rayon 4 entre deux points.
            var segs = SvgPath.Parse("M10 14a4 4 0 0 0 5.66 0");
            var last = segs[segs.Count - 1];
            Assert.AreEqual(15.66f, last.P1.x, 1e-3f);
            Assert.AreEqual(14f, last.P1.y, 1e-3f);
        }
    }
}
