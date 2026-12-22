using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Core.Remote;

/// <summary>
/// Certificado propio de este PC. El móvil recibe su huella en el código QR y solo acepta ese certificado,
/// así que nadie de la red puede hacerse pasar por el PC. Se guarda cifrado con la cuenta de Windows (DPAPI).
/// </summary>
public sealed class RemoteIdentity : IDisposable
{
    public X509Certificate2 Certificate { get; }
    /// <summary>SHA-256 del certificado, en base64url.</summary>
    public string Fingerprint { get; }
    /// <summary>Identificador corto para encontrar este PC en la red si cambia su dirección.</summary>
    public string Id => Fingerprint[..16];

    private RemoteIdentity(X509Certificate2 certificate)
    {
        Certificate = certificate;
        Fingerprint = Base64Url(SHA256.HashData(certificate.RawData));
    }

    public static RemoteIdentity LoadOrCreate(string file)
    {
        if (File.Exists(file))
        {
            try
            {
                var pfx = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
                return new(X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet));
            }
            catch (CryptographicException ex) { Log.Error("Certificado ilegible; se crea otro y habrá que vincular de nuevo los móviles", ex); }
        }
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Switch 2 Discord Presence", key, HashAlgorithmName.SHA256);
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(30));
        var bytes = created.Export(X509ContentType.Pkcs12);
        File.WriteAllBytes(file, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
        return new(X509CertificateLoader.LoadPkcs12(bytes, null, X509KeyStorageFlags.UserKeySet));
    }

    public static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public void Dispose() => Certificate.Dispose();
}
