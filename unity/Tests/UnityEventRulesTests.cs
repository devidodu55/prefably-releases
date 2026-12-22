using System.Collections.Generic;
using NUnit.Framework;

namespace Prefably.Tests
{
    /// <summary>Règles des événements de l'éditeur (Document 10, point 9) : mêmes chemins que backend/workflow-triggers.js.</summary>
    public class UnityEventRulesTests
    {
        [Test]
        public void Path_IsKeptOnlyUnderAssets_WithForwardSlashes()
        {
            Assert.AreEqual("Assets/Scenes/Main.unity", UnityEventRules.NormalizePath("Assets/Scenes/Main.unity"));
            Assert.AreEqual("Assets/Scenes/Main.unity", UnityEventRules.NormalizePath(@"Assets\Scenes\Main.unity"));
            Assert.AreEqual("Assets/Art", UnityEventRules.NormalizePath(" Assets/Art/ "));
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("Packages/com.unity.x/package.json")]
        [TestCase("ProjectSettings/ProjectSettings.asset")]
        [TestCase("Assets/../Library/x")]
        [TestCase("Assets//double.png")]
        [TestCase("Assets/a.png.meta")]
        [TestCase("C:/Windows/x.png")]
        public void Other_Paths_AreLeftOut(string raw)
        {
            Assert.IsNull(UnityEventRules.NormalizePath(raw));
        }

        [Test]
        public void NullPath_IsLeftOut()
        {
            Assert.IsNull(UnityEventRules.NormalizePath(null));
        }

        [Test]
        public void AddPaths_KeepsOrder_DropsDuplicatesAndForeignPaths()
        {
            var waiting = new List<string>();
            int added = UnityEventRules.AddPaths(waiting, new[] { "Assets/a.png", "Assets/a.png", "Library/x", "Assets/b.png" });
            Assert.AreEqual(2, added);
            CollectionAssert.AreEqual(new[] { "Assets/a.png", "Assets/b.png" }, waiting);
            Assert.AreEqual(1, UnityEventRules.AddPaths(waiting, new[] { "Assets/b.png", "Assets/c.png" }));
        }

        [Test]
        public void AddPaths_StopsAtTheLimit()
        {
            var waiting = new List<string>();
            var many = new List<string>();
            for (int i = 0; i < 500; i++) many.Add("Assets/f" + i + ".png");
            UnityEventRules.AddPaths(waiting, many);
            Assert.AreEqual(UnityEventRules.MaxPathsPerEvent, waiting.Count);
            Assert.AreEqual("Assets/f0.png", waiting[0]);
        }

        [Test]
        public void ACommandRunningNow_CausesEveryEvent()
        {
            Assert.IsTrue(UnityEventRules.IsCausedByHub(UnityEventRules.AssetImported, 1000, true, 0));
            Assert.IsTrue(UnityEventRules.IsCausedByHub(UnityEventRules.CompilationFinished, 1000, true, 0));
        }

        [Test]
        public void AfterACommand_FilesSettleQuickly_ACompilationTakesLonger()
        {
            long end = 1000000;
            Assert.IsTrue(UnityEventRules.IsCausedByHub(UnityEventRules.AssetImported, end + 5000, false, end));
            Assert.IsFalse(UnityEventRules.IsCausedByHub(UnityEventRules.AssetImported, end + 11000, false, end));
            Assert.IsTrue(UnityEventRules.IsCausedByHub(UnityEventRules.CompilationFinished, end + 30000, false, end));
            Assert.IsFalse(UnityEventRules.IsCausedByHub(UnityEventRules.CompilationFinished, end + 61000, false, end));
        }

        [Test]
        public void WithoutAnyCommand_NothingIsCausedByHub()
        {
            Assert.IsFalse(UnityEventRules.IsCausedByHub(UnityEventRules.SceneSaved, 5000, false, 0));
        }

        [Test]
        public void ACommandWhoseEndWasLost_StopsCountingAsRunning()
        {
            Assert.IsTrue(UnityEventRules.IsCommandRunning(1000, 0, 2000));
            Assert.IsFalse(UnityEventRules.IsCommandRunning(1000, 1500, 2000), "it ended");
            Assert.IsFalse(UnityEventRules.IsCommandRunning(1000, 0, 1000 + UnityEventRules.HubCommandMaxMs + 1), "the domain reloaded under it");
            Assert.IsFalse(UnityEventRules.IsCommandRunning(0, 0, 2000), "none ever began");
        }

        [Test]
        public void StaleEvents_AreNotSent()
        {
            Assert.IsFalse(UnityEventRules.IsStale(1000, 1000 + UnityEventRules.MaxEventAgeMs));
            Assert.IsTrue(UnityEventRules.IsStale(1000, 1000 + UnityEventRules.MaxEventAgeMs + 1));
        }

        [Test]
        public void TrimPending_DropsTheOldestFirst()
        {
            var pending = new List<int>();
            for (int i = 0; i < UnityEventRules.MaxPendingEvents + 5; i++) pending.Add(i);
            Assert.AreEqual(5, UnityEventRules.TrimPending(pending));
            Assert.AreEqual(UnityEventRules.MaxPendingEvents, pending.Count);
            Assert.AreEqual(5, pending[0]);
            Assert.AreEqual(0, UnityEventRules.TrimPending(pending));
        }
    }
}
