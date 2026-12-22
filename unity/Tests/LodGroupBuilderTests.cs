using NUnit.Framework;
using UnityEngine;

namespace Prefably.Tests
{
    /// <summary>LODGroup d'un modèle optimisé : nommage Nom_LODn (convention des FBX) et seuils de transition.</summary>
    public class LodGroupBuilderTests
    {
        [TestCase("Tank_LOD0", "Tank", 0)]
        [TestCase("Tank_LOD2", "Tank", 2)]
        [TestCase("My_Model_LOD1", "My_Model", 1)]
        public void ParsesLodNames(string name, string expectedBase, int expectedLevel)
        {
            Assert.IsTrue(LodGroupBuilder.TryParseLodName(name, out string baseName, out int level));
            Assert.AreEqual(expectedBase, baseName);
            Assert.AreEqual(expectedLevel, level);
        }

        [TestCase("Tank")]
        [TestCase("Tank_LOD")]
        [TestCase("_LOD1")]
        [TestCase("TankLOD1")]
        [TestCase("")]
        public void IgnoresOtherNames(string name)
        {
            Assert.IsFalse(LodGroupBuilder.TryParseLodName(name, out _, out _));
        }

        [Test]
        public void ThreeLevelsTransitionAt50_20_5Percent()
        {
            Assert.AreEqual(new[] { 0.5f, 0.2f, 0.05f }, LodGroupBuilder.TransitionHeights(3));
            Assert.AreEqual(0, LodGroupBuilder.TransitionHeights(1).Length);
        }

        [Test]
        public void BuildsOneLodGroupFromThreeChildren()
        {
            var root = new GameObject("Tank");
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    var child = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    child.name = "Tank_LOD" + i;
                    child.transform.SetParent(root.transform, false);
                }
                Assert.IsTrue(LodGroupBuilder.HasLodChildren(root));
                Assert.AreEqual(1, LodGroupBuilder.Apply(root));
                var group = root.GetComponent<LODGroup>();
                Assert.AreEqual(3, group.lodCount);
                Assert.AreEqual(0.5f, group.GetLODs()[0].screenRelativeTransitionHeight, 0.0001f);
                Assert.AreEqual(1, group.GetLODs()[1].renderers.Length);
                Assert.AreEqual(0, LodGroupBuilder.Apply(root), "pas de second LODGroup");
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void ModelWithoutLevelsIsUntouched()
        {
            var root = new GameObject("Rock");
            try
            {
                var child = new GameObject("Rock_mesh");
                child.transform.SetParent(root.transform, false);
                Assert.IsFalse(LodGroupBuilder.HasLodChildren(root));
                Assert.AreEqual(0, LodGroupBuilder.Apply(root));
                Assert.IsNull(root.GetComponent<LODGroup>());
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
