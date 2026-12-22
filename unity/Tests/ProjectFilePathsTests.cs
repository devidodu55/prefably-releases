using System;
using System.IO;
using NUnit.Framework;

namespace Prefably.Tests
{
    /// <summary>Chemins des outils « fichiers du projet » (Document 10, point 15) : mêmes règles que backend/project-files.js.</summary>
    public class ProjectFilePathsTests
    {
        [Test]
        public void RelativePath_IsReadAsUnderAssets()
        {
            Assert.AreEqual("Assets/Data/items.json", ProjectFilePaths.Normalize("Assets/Data/items.json", false));
            Assert.AreEqual("Assets/Data/items.json", ProjectFilePaths.Normalize("Data/items.json", false));
            Assert.AreEqual("Assets/Data/sub/items.json", ProjectFilePaths.Normalize("Data\\sub\\items.json", false));
            Assert.AreEqual("Assets/Data/items.json", ProjectFilePaths.Normalize("Assets//Data///items.json/", false));
            Assert.AreEqual("Assets", ProjectFilePaths.Normalize("", true));
        }

        [TestCase("../secret.json")]
        [TestCase("Assets/../ProjectSettings/x.json")]
        [TestCase("Assets/./a.json")]
        [TestCase("C:\\Windows\\win.ini")]
        [TestCase("/etc/passwd")]
        [TestCase("~/x.json")]
        [TestCase("Packages/com.x/package.json")]
        [TestCase("ProjectSettings/ProjectSettings.asset")]
        [TestCase("Library/x.json")]
        [TestCase("Assets/a<b>.json")]
        [TestCase("")]
        [TestCase("Assets")]
        public void Unsafe_OrIncomplete_PathIsRefused(string raw)
        {
            Assert.Throws<ArgumentException>(() => ProjectFilePaths.Normalize(raw, false));
        }

        [Test]
        public void OnlyTextFiles_AreReadOrWritten()
        {
            Assert.IsTrue(ProjectFilePaths.IsTextFile("Assets/a.JSON"));
            Assert.IsTrue(ProjectFilePaths.IsTextFile("Assets/Scripts/A.cs"));
            Assert.IsFalse(ProjectFilePaths.IsTextFile("Assets/rock.png"));
            Assert.IsFalse(ProjectFilePaths.IsTextFile("Assets/Main.unity"));
            Assert.IsFalse(ProjectFilePaths.IsTextFile("Assets/noextension"));
            Assert.IsFalse(ProjectFilePaths.IsTextFile(null));
        }

        [Test]
        public void FullPath_MustStayInsideAssets()
        {
            string root = Path.Combine(Path.GetTempPath(), "ash-project-test");
            Assert.AreEqual(Path.GetFullPath(Path.Combine(root, "Assets", "a.json")), ProjectFilePaths.ToFullPath("Assets/a.json", root));
            Assert.Throws<ArgumentException>(() => ProjectFilePaths.ToFullPath("Assets/../Library/x.json", root));
            Assert.Throws<ArgumentException>(() => ProjectFilePaths.ToFullPath("AssetsEvil/a.json", root));
        }

        [Test]
        public void Pattern_IsAFileNameWithStarAndQuestionMark()
        {
            var json = ProjectFilePaths.PatternToRegex("*.json");
            Assert.IsTrue(json.IsMatch("items.json"));
            Assert.IsTrue(json.IsMatch("ITEMS.JSON"));
            Assert.IsFalse(json.IsMatch("items.json.bak"));
            var numbered = ProjectFilePaths.PatternToRegex("item_??.txt");
            Assert.IsTrue(numbered.IsMatch("item_01.txt"));
            Assert.IsFalse(numbered.IsMatch("item_1.txt"));
            Assert.IsNull(ProjectFilePaths.PatternToRegex(""));
            Assert.Throws<ArgumentException>(() => ProjectFilePaths.PatternToRegex("../*.json"));
        }
    }
}
