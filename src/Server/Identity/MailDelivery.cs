using System.Net;
using System.Net.Mail;
using System.Text.Json;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;

namespace GamePilot.Server;

internal sealed class MailDelivery : BackgroundService
{
    record Letter(string To,string Purpose,string Token);
    NpgsqlDataSource? db;
    IDataProtector? protector;
    readonly SemaphoreSlim wake=new(0,1);
    string? directory;
    public void Attach(NpgsqlDataSource database,X509Certificate2 cert)
    {
        db=database;
        var path=Deployment.Cloud?Deployment.Required("GP_MAIL_KEY_DIR"):Path.Combine("local","mail-keys");
        var keys=Directory.CreateDirectory(path);
        protector=DataProtectionProvider.Create(keys,options=>{
            options.SetApplicationName("GamePilot.Mail.v1");
            if(!Deployment.Cloud && OperatingSystem.IsWindows())options.ProtectKeysWithDpapi();
            else options.ProtectKeysWithCertificate(cert);
        }).CreateProtector("outbox");
        if(Deployment.Cloud)return;
        directory=Path.GetFullPath(DatabaseTools.Env("GP_MAIL_DIR")??Path.Combine("local","mail"));
        if(directory.StartsWith(Path.GetFullPath("wwwroot"),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Mail directory must not be public");
    }
    public byte[] Protect(string address,string purpose,string token)=>
        protector!.Protect(JsonSerializer.SerializeToUtf8Bytes(new Letter(address,purpose,token)));

    public void Signal(){try{wake.Release();}catch(SemaphoreFullException){}}

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if(db==null)return;
        while(!stop.IsCancellationRequested)
        {
            try{if(await ProcessAsync(db,stop))continue;}
            catch(Exception e) when(!stop.IsCancellationRequested){
                Console.Error.WriteLine($"Mail worker unavailable ({e.GetType().Name})");
            }
            await wake.WaitAsync(TimeSpan.FromSeconds(5),stop);
        }
    }

    async Task<bool> ProcessAsync(NpgsqlDataSource database,CancellationToken stop)
    {
        var lease=Guid.NewGuid();
        await using var claim=database.CreateCommand("SELECT * FROM gp_identity.next_mail($1)");
        claim.Parameters.AddWithValue(lease);
        Guid id;
        byte[] payload;
        int attempt;
        await using(var rows=await claim.ExecuteReaderAsync(stop))
        {
            if(!await rows.ReadAsync(stop))return false;
            (id,payload,attempt)=(rows.GetGuid(0),rows.GetFieldValue<byte[]>(1),rows.GetInt32(2));
        }
        string status="sent";
        try
        {
            var letter=JsonSerializer.Deserialize<Letter>(protector!.Unprotect(payload))!;
            await Deliver(id,letter,stop);
        }
        catch(Exception e) when(!stop.IsCancellationRequested)
        {
            status=attempt>=6?"failed":"pending";
            Console.Error.WriteLine($"Mail delivery {status} on attempt {attempt} ({e.GetType().Name})");
        }
        await using var finish=database.CreateCommand("""
            UPDATE gp_identity.outbox SET lease=NULL,status=$1,due=now()+make_interval(secs=>$2),
                payload=CASE WHEN $1='pending' THEN payload ELSE NULL END
            WHERE id=$3 AND lease=$4
            """);
        finish.Parameters.AddWithValue(status);
        finish.Parameters.AddWithValue((double)(5<<Math.Min(5,attempt-1)));
        finish.Parameters.AddWithValue(id);
        finish.Parameters.AddWithValue(lease);
        await finish.ExecuteNonQueryAsync(stop);
        return true;
    }
    async Task Deliver(Guid id,Letter letter,CancellationToken stop)
    {
        var subject=letter.Purpose=="verify"?"验证邮箱并完成注册":"重置登录密码";
        var body=$"GamePilot · {subject}\n\n{Deployment.Origin}/#{letter.Purpose}={letter.Token}\n\n链接仅可使用一次，15 分钟内有效。若非本人操作，请忽略此邮件。";
        if(directory!=null)
        {
            Directory.CreateDirectory(directory);
            foreach(var file in Directory.EnumerateFiles(directory,"gp-*.mail"))
                if(File.GetLastWriteTimeUtc(file)<DateTime.UtcNow.AddMinutes(-15) &&
                    Guid.TryParseExact(Path.GetFileNameWithoutExtension(file)[3..],"N",out _))File.Delete(file);
            var path=Path.Combine(directory,"gp-"+id.ToString("N")+".mail");
            if(File.Exists(path))return;
            await File.WriteAllTextAsync(path+".partial",letter.To+"\n"+body,stop);
            File.Move(path+".partial",path);
            return;
        }
        var from=Deployment.Required("GP_SMTP_FROM");
        using var message=new MailMessage(from,letter.To,"GamePilot · "+subject,body);
        message.Headers.Add("Message-ID","<"+id.ToString("N")+"@"+message.From!.Host+">");
        using var smtp=new SmtpClient("smtpdm.aliyun.com",80){
            EnableSsl=true,UseDefaultCredentials=false,Credentials=new NetworkCredential(from,Deployment.Required("GP_SMTP_PASSWORD"))
        };
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await smtp.SendMailAsync(message,timeout.Token);
    }
}
