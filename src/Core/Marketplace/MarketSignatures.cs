using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GamePilot.Core.Marketplace;

public sealed record SignedDocument(byte[] Key,byte[] Content,byte[] Signature)
{
    static byte[] Message(string purpose,byte[] body)=>[..Encoding.ASCII.GetBytes("GamePilot."+purpose+".v1\0"),..body];
    public static string Fingerprint(byte[] key)=>Convert.ToHexString(SHA256.HashData(key));
    public static SignedDocument Create<T>(ECDsa signer,string purpose,T payload)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(payload);
        return new(signer.ExportSubjectPublicKeyInfo(),bytes,signer.SignData(Message(purpose,bytes),HashAlgorithmName.SHA256));
    }
    public T Read<T>(string purpose,string expected)
    {
        if(Key is not {Length:91} || Content==null || Signature is not {Length:64} || Fingerprint(Key)!=expected)
            throw new InvalidDataException("签名密钥不匹配");
        using var signer=ECDsa.Create();
        signer.ImportSubjectPublicKeyInfo(Key,out int used);
        if(used!=Key.Length||signer.ExportParameters(false).Curve.Oid.Value!=ECCurve.NamedCurves.nistP256.Oid.Value||
            !signer.VerifyData(Message(purpose,Content),Signature,HashAlgorithmName.SHA256))
            throw new InvalidDataException("文档签名无效");
        return JsonSerializer.Deserialize<T>(Content)??throw new InvalidDataException("签名内容为空");
    }
}

public record Rotation(Guid Developer,string Previous,string Next,DateTimeOffset Issued);
public sealed record KeyTransfer(SignedDocument Old,SignedDocument New)
{
    public static KeyTransfer Create(Guid developer,ECDsa from,ECDsa to)
    {
        var data=new Rotation(developer,SignedDocument.Fingerprint(from.ExportSubjectPublicKeyInfo()),
            SignedDocument.Fingerprint(to.ExportSubjectPublicKeyInfo()),DateTimeOffset.UtcNow);
        return new(SignedDocument.Create(from,"rotate",data),SignedDocument.Create(to,"rotate",data));
    }
    public Rotation Verify()
    {
        if(Old?.Key==null||New?.Key==null)throw new InvalidDataException();
        string first=SignedDocument.Fingerprint(Old.Key),second=SignedDocument.Fingerprint(New.Key);
        var claim=Old.Read<Rotation>("rotate",first);
        if(first==second||claim!=New.Read<Rotation>("rotate",second)||claim.Previous!=first||claim.Next!=second||
            claim.Issued<DateTimeOffset.UtcNow.AddHours(-24)||claim.Issued>DateTimeOffset.UtcNow.AddMinutes(2))
            throw new InvalidDataException("换钥证明无效或过期");
        return claim;
    }
}

public sealed record AuditReceipt(Guid Ticket,string Sha,string Fingerprint,string Digest,string Host,
    DateTimeOffset At,bool Passed,string Result);
public sealed record CatalogSnapshot(long Sequence,Guid Challenge,DateTimeOffset At,CatalogItem[] Items,string[] Revoked,Rotation[] Rotations);
