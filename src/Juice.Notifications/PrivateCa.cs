using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Juice.Notifications
{
    /// <summary>Trusts a private CA for one HTTP handler's server certificates, instead of the system's roots; nothing else in the process.</summary>
    internal static class PrivateCa
    {
        /// <summary>Whether the file can be read as a CA, for checks at start.</summary>
        public static bool Readable(string caFile)
        {
            try
            {
                using var probe = Trust(new SocketsHttpHandler(), caFile);
                return true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or CryptographicException)
            {
                return false;
            }
        }

        public static SocketsHttpHandler Trust(SocketsHttpHandler handler, string caFile)
        {
            var policy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
            policy.CustomTrustStore.ImportFromPemFile(caFile);
            if (policy.CustomTrustStore.Count == 0)
            {
                throw new InvalidOperationException($"'{caFile}' holds no PEM certificate.");
            }
            handler.SslOptions.CertificateChainPolicy = policy;
            return handler;
        }
    }
}
