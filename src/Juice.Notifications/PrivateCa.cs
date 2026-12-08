using System.Security.Cryptography.X509Certificates;

namespace Juice.Notifications
{
    /// <summary>Trusts a private CA for one HTTP handler's server certificates, instead of the system's roots; nothing else in the process.</summary>
    internal static class PrivateCa
    {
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
