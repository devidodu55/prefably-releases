using System;
using System.Collections.Generic;

namespace Prefably
{
    /// <summary>
    /// Résolution de l'état de connexion à partir des codes d'erreur du serveur.
    /// Isolée du réseau et de l'éditeur Unity pour être testable en EditMode.
    /// </summary>
    public static class ConnectionStateResolver
    {
        /// <summary>Codes pour lesquels le jeton est mort pour toujours (serveur actuel + versions antérieures).</summary>
        private static readonly HashSet<string> DefinitiveCodes = new HashSet<string>
        {
            "TOKEN_REVOKED", "TOKEN_EXPIRED", "TOKEN_INVALID", "INSTALLATION_REVOKED",
            "REVOKED", "EXPIRED", "INVALID_TOKEN", "INVALID_INSTALLATION",
        };

        /// <summary>
        /// Analyse un échec de sondage et retourne la décision à prendre.
        /// </summary>
        public sealed class PollDecision
        {
            /// <summary>Nouvel état de la connexion.</summary>
            public HubConnectionState State;
            /// <summary>Le jeton doit-il être effacé ?</summary>
            public bool ClearToken;
            /// <summary>La file des commandes doit-elle être vidée ?</summary>
            public bool ClearQueue;
            /// <summary>Délai avant le prochain sondage (secondes). -1 = backoff normal.</summary>
            public double RetrySeconds = -1;
            /// <summary>Message à journaliser.</summary>
            public string LogMessage;
            /// <summary>Type de message journalisé.</summary>
            public LogType LogType;
        }

        public enum LogType { Info, Warn, Error }

        /// <summary>
        /// Décide de l'action à entreprendre suite à un échec de sondage.
        /// </summary>
        /// <param name="status">Code HTTP (0 = pas de réponse réseau).</param>
        /// <param name="code">Code d'erreur explicite du corps de réponse, ou null.</param>
        /// <param name="message">Message d'erreur.</param>
        /// <param name="currentState">État actuel de la connexion.</param>
        /// <returns>Décision à appliquer.</returns>
        public static PollDecision Resolve(long status, string code, string message, HubConnectionState currentState)
        {
            var decision = new PollDecision
            {
                State = currentState,
                LogMessage = message ?? "erreur inconnue",
                LogType = LogType.Warn,
            };

            // Token définitivement mort : effacer le jeton, passer en NonApparie.
            if (status == 401 && DefinitiveCodes.Contains(code ?? ""))
            {
                decision.State = HubConnectionState.NotPaired;
                decision.ClearToken = true;
                decision.ClearQueue = true;
                decision.LogMessage = $"Installation révoquée ou jeton expiré ({code}).";
                decision.LogType = LogType.Error;
                return decision;
            }

            // Installation suspendue : ralentir le sondage, garder le jeton, vider la file.
            if (status == 403 && code == "INSTALLATION_SUSPENDED")
            {
                decision.RetrySeconds = 30;
                decision.State = HubConnectionState.Suspended;
                decision.ClearQueue = true;
                decision.LogMessage = "Déconnecté — reconnectez-vous dans l'app. Unity reprendra seul, sans nouveau code.";
                decision.LogType = LogType.Warn;
                return decision;
            }

            // Échec transitoire : backoff exponentiel, garder le jeton.
            decision.State = HubConnectionState.Retrying;
            decision.LogMessage = $"Serveur injoignable ({message ?? "erreur"}). Nouveau tentative automatique, le jeton est conservé.";
            decision.LogType = LogType.Warn;
            return decision;
        }

        /// <summary>
        /// Calcule le délai de backoff exponentiel (2 s → 60 s).
        /// </summary>
        public static double BackoffSeconds(double currentBackoff)
        {
            if (currentBackoff <= 0) return 2;
            return Math.Min(currentBackoff * 2, 60);
        }
    }
}
