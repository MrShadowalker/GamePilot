using System.Security.Cryptography;
using GamePilot.Core.Marketplace;

namespace GamePilot.Server;

internal sealed class CatalogSigner:IDisposable
{
    readonly ECDsa key=ECDsa.Create();
    static string Password()=>DatabaseTools.Env("GP_CATALOG_PASSWORD") is {Length:>=24} s?s:throw new InvalidOperationException();
    public static void Generate(string path)
    {
        if(!Path.IsPathFullyQualified(path)||!path.EndsWith(".pem",StringComparison.OrdinalIgnoreCase))throw new ArgumentException();
        using var signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem=signer.ExportEncryptedPkcs8PrivateKeyPem(Password(),new(PbeEncryptionAlgorithm.Aes256Cbc,HashAlgorithmName.SHA256,300000));
        using var output=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None));
        output.Write(pem);
        Console.WriteLine(SignedDocument.Fingerprint(signer.ExportSubjectPublicKeyInfo()));
    }
    public CatalogSigner(string path)
    {
        key.ImportFromEncryptedPem(File.ReadAllText(path),Password());
        if(key.ExportParameters(false).Curve.Oid.Value!=ECCurve.NamedCurves.nistP256.Oid.Value)throw new InvalidDataException();
    }
    public SignedDocument Sign(CatalogSnapshot snapshot){lock(key)return SignedDocument.Create(key,"catalog",snapshot);}
    public void Dispose()=>key.Dispose();
}
