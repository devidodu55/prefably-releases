using System.IO;
using NUnit.Framework;

namespace Prefably.Tests
{
    /// <summary>
    /// Audit A5 (défense en profondeur) : les commandes de LIVRAISON d'assets du plugin (create_file, import_file, import_3d_model…)
    /// refusent elles-mêmes les extensions de code et les chemins hors de Assets/, sans compter sur le serveur. Un .cs déposé dans
    /// Assets/ serait compilé puis exécuté par l'éditeur. Les outils MCP de scripts (create_script / modify_script, qui exigent une
    /// confirmation de l'utilisateur) ne passent pas par ces commandes et restent fonctionnels.
    /// </summary>
    public class CommandHandlerDeliveryTests
    {
        private static (bool success, string message, bool called) Run(string type, string payloadJson, System.Action<UnityCommand, CommandHandler.CommandCompleteCallback> handler)
        {
            bool success = true;
            string message = null;
            bool called = false;
            handler(new UnityCommand { id = "test", type = type, payloadJson = payloadJson }, (cmd, ok, msg) => { called = true; success = ok; message = msg; });
            return (success, message, called);
        }

        [TestCase("Assets/Editor/PrefablyAuditX.cs")]
        [TestCase("Assets/Editor/PrefablyAuditX.asmdef")]
        [TestCase("Assets/Plugins/PrefablyAuditX.dll")]
        [TestCase("Assets/PrefablyAuditX.sh")]
        [TestCase("Assets/PrefablyAuditX.ps1")]
        [TestCase("Assets/PrefablyAuditX.CS")]
        public void CreateFile_CodeExtension_IsRefused_AndNothingIsWritten(string path)
        {
            var result = Run("create_file", "{\"path\":\"" + path + "\",\"content\":\"class X {}\"}", CommandHandler.HandleCreateFile);
            Assert.IsTrue(result.called, "la commande répond");
            Assert.IsFalse(result.success, "un fichier de code n'est pas livré par create_file");
            Assert.IsFalse(File.Exists(Path.Combine(Directory.GetCurrentDirectory(), path)), "rien n'est écrit sur le disque");
        }

        [TestCase("../PrefablyAuditOutside.txt")]
        [TestCase("Assets/../PrefablyAuditOutside.txt")]
        public void CreateFile_PathTraversal_IsRefused_AndNothingIsWritten(string path)
        {
            var result = Run("create_file", "{\"path\":\"" + path + "\",\"content\":\"x\"}", CommandHandler.HandleCreateFile);
            Assert.IsFalse(result.success);
            Assert.IsFalse(File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "PrefablyAuditOutside.txt")));
        }

        [Test]
        public void ImportFile_CodeExtensionTarget_IsRefused_BeforeAnyDownload()
        {
            var result = Run("import_file", "{\"fileUrl\":\"http://127.0.0.1:9/never\",\"targetPath\":\"Assets/Editor/PrefablyAuditY.cs\"}", CommandHandler.HandleImportFile);
            Assert.IsTrue(result.called);
            Assert.IsFalse(result.success);
            Assert.IsFalse(File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "Assets/Editor/PrefablyAuditY.cs")));
        }
    }
}
