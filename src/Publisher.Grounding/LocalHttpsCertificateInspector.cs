using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Publisher.Spaces.Definitions;

namespace Publisher.Grounding;

// Read-only observation. No certificate creation, trust-store mutations,
// private-key export, custom TLS validation callback or password input.
internal static class LocalHttpsCertificateInspector
{
    internal static void RequireTrusted(LocalHttpsCertificateReference reference, string hostname)
    {
        if (!OperatingSystem.IsWindows() || hostname is not ("localhost" or "127.0.0.1"))
            throw new InvalidOperationException("Only local Windows HTTPS certificate observation is supported.");
        try
        {
            using var store = new X509Store(StoreName.My, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            var found = store.Certificates.Find(X509FindType.FindByThumbprint, reference.Value, validOnly: false);
            try
            {
                if (found.Count != 1) throw new InvalidOperationException();
                var certificate = found[0];
                if (!certificate.HasPrivateKey || !certificate.MatchesHostname(hostname, allowWildcards: false, allowCommonName: false))
                    throw new InvalidOperationException();
                using var chain = new X509Chain();
                chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
                chain.ChainPolicy.RevocationMode = X509RevocationMode.Online;
                chain.ChainPolicy.RevocationFlag = X509RevocationFlag.ExcludeRoot;
                chain.ChainPolicy.UrlRetrievalTimeout = TimeSpan.FromSeconds(3);
                if (!chain.Build(certificate)) throw new InvalidOperationException();
            }
            finally { foreach (var certificate in found) certificate.Dispose(); }
        }
        catch (Exception)
        {
            throw new InvalidOperationException("The local HTTPS binding requires an existing trusted, valid server certificate in LocalMachine/My, with a private key and a matching subject alternative name. Configure certificate trust and permissions outside Publisher.");
        }
    }
}
