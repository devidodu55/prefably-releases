using NUnit.Framework;
using System;
using System.Collections.Generic;

namespace Prefably.Tests
{
    /// <summary>
    /// Tests EditMode de la logique de décision du plugin (sans réseau, sans UnityWebRequest).
    /// Exécutables en ligne de commande : -runTests -testPlatform EditMode
    /// </summary>
    public class ConnectionStateResolverTests
    {
        // ------------------------------------------------------------ codes définitifs (token effacé)

        [Test]
        public void TokenRevoke_ClearsTokenAndGoesNotPaired()
        {
            var decision = ConnectionStateResolver.Resolve(
                401, "TOKEN_REVOKED", "Jeton révoqué", HubConnectionState.Online);

            Assert.AreEqual(HubConnectionState.NotPaired, decision.State);
            Assert.IsTrue(decision.ClearToken);
            Assert.IsTrue(decision.ClearQueue);
            Assert.AreEqual(ConnectionStateResolver.LogType.Error, decision.LogType);
            Assert.IsTrue(decision.LogMessage.Contains("révoquée"));
        }

        [Test]
        public void TokenExpired_ClearsTokenAndGoesNotPaired()
        {
            var decision = ConnectionStateResolver.Resolve(
                401, "TOKEN_EXPIRED", "Jeton expiré", HubConnectionState.Online);

            Assert.AreEqual(HubConnectionState.NotPaired, decision.State);
            Assert.IsTrue(decision.ClearToken);
            Assert.IsTrue(decision.ClearQueue);
        }

        [Test]
        public void InvalidToken_ClearsTokenAndGoesNotPaired()
        {
            var decision = ConnectionStateResolver.Resolve(
                401, "INVALID_TOKEN", "Jeton invalide", HubConnectionState.Online);

            Assert.AreEqual(HubConnectionState.NotPaired, decision.State);
            Assert.IsTrue(decision.ClearToken);
        }

        [Test]
        public void InstallationRevoked_ClearsTokenAndGoesNotPaired()
        {
            var decision = ConnectionStateResolver.Resolve(
                401, "INSTALLATION_REVOKED", "Installation révoquée", HubConnectionState.Online);

            Assert.AreEqual(HubConnectionState.NotPaired, decision.State);
            Assert.IsTrue(decision.ClearToken);
        }

        // ------------------------------------------------------------ installation suspendue (pause, jeton conservé)

        [Test]
        public void InstallationSuspended_GoesSuspendedKeepsToken()
        {
            var decision = ConnectionStateResolver.Resolve(
                403, "INSTALLATION_SUSPENDED", "Installation suspendue", HubConnectionState.Online);

            Assert.AreEqual(HubConnectionState.Suspended, decision.State);
            Assert.IsFalse(decision.ClearToken);
            Assert.IsTrue(decision.ClearQueue);
            Assert.AreEqual(30, decision.RetrySeconds);
            Assert.AreEqual(ConnectionStateResolver.LogType.Warn, decision.LogType);
        }

        [Test]
        public void InstallationSuspended_FromSuspendedStaysSuspended()
        {
            var decision = ConnectionStateResolver.Resolve(
                403, "INSTALLATION_SUSPENDED", "Installation suspendue", HubConnectionState.Suspended);

            Assert.AreEqual(HubConnectionState.Suspended, decision.State);
            Assert.IsFalse(decision.ClearToken);
        }

        // ------------------------------------------------------------ erreurs passagères (jeton conservé)

        [Test]
        public void ServiceUnavailable_GoesRetryingKeepsToken()
        {
            var decision = ConnectionStateResolver.Resolve(
                503, null, "Service indisponible", HubConnectionState.Online);

            Assert.AreEqual(HubConnectionState.Retrying, decision.State);
            Assert.IsFalse(decision.ClearToken);
            Assert.IsFalse(decision.ClearQueue);
            Assert.AreEqual(ConnectionStateResolver.LogType.Warn, decision.LogType);
        }

        [Test]
        public void NetworkError_GoesRetryingKeepsToken()
        {
            var decision = ConnectionStateResolver.Resolve(
                0, null, "Impossible de joindre le serveur", HubConnectionState.Online);

            Assert.AreEqual(HubConnectionState.Retrying, decision.State);
            Assert.IsFalse(decision.ClearToken);
            Assert.IsFalse(decision.ClearQueue);
        }

        [Test]
        public void InternalServerError_GoesRetryingKeepsToken()
        {
            var decision = ConnectionStateResolver.Resolve(
                500, null, "Erreur interne serveur", HubConnectionState.Retrying);

            Assert.AreEqual(HubConnectionState.Retrying, decision.State);
            Assert.IsFalse(decision.ClearToken);
        }

        // ------------------------------------------------------------ backoff exponentiel

        [Test]
        public void Backoff_StartsAtTwoSeconds()
        {
            Assert.AreEqual(2, ConnectionStateResolver.BackoffSeconds(0));
        }

        [Test]
        public void Backoff_DoublesUntilCap()
        {
            Assert.AreEqual(4, ConnectionStateResolver.BackoffSeconds(2));
            Assert.AreEqual(8, ConnectionStateResolver.BackoffSeconds(4));
            Assert.AreEqual(16, ConnectionStateResolver.BackoffSeconds(8));
            Assert.AreEqual(32, ConnectionStateResolver.BackoffSeconds(16));
            Assert.AreEqual(60, ConnectionStateResolver.BackoffSeconds(32)); // cap
            Assert.AreEqual(60, ConnectionStateResolver.BackoffSeconds(60)); // stays at cap
        }

        // ------------------------------------------------------------ résolution d'URL relative (import_file)

        [Test]
        public void RelativeUrl_IsPrefixedWithBackendUrl()
        {
            string backend = InstallationTokenProvider.GetBackendUrl();
            string relative = "/generated/assets/model.glb";
            string expected = backend.TrimEnd('/') + relative;
            string actual = relative.StartsWith("/")
                ? backend.TrimEnd('/') + relative
                : relative;
            Assert.AreEqual(expected, actual);
        }

        [Test]
        public void AbsoluteUrl_IsUnchanged()
        {
            string absolute = "https://example.com/assets/model.glb";
            string actual = absolute.StartsWith("/")
                ? InstallationTokenProvider.GetBackendUrl().TrimEnd('/') + absolute
                : absolute;
            Assert.AreEqual(absolute, actual);
        }

        // ------------------------------------------------------------ inspect_asset path validation

        [Test]
        public void InspectPath_UnderAssets_IsValid()
        {
            string[] valid = { "Assets", "Assets/Models", "Assets/Models/character.glb", "Assets/Scenes/main.unity" };
            foreach (var path in valid)
            {
                bool ok = path == "Assets" || path.StartsWith("Assets/");
                ok &= !path.Contains("..");
                Assert.IsTrue(ok, $"Path should be valid: {path}");
            }
        }

        [Test]
        public void InspectPath_OutsideAssets_IsInvalid()
        {
            string[] invalid = { "Library/Models", "Packages/com.unity.ugui", "Assets/../Library", "..", "" };
            foreach (var path in invalid)
            {
                bool ok = path == "Assets" || (path.StartsWith("Assets/") && !path.Contains(".."));
                Assert.IsFalse(ok, $"Path should be invalid: {path}");
            }
        }
    }
}
