using System.Net;
using System.Net.Mail;
using System.Threading.Channels;

namespace GamePilot.Server;

internal sealed class MailDelivery : BackgroundService
{
    record Letter(MailAddress To,string Purpose,string Token,DateTime Created);
    readonly Channel<Letter> queue=Channel.CreateBounded<Letter>(100);
    readonly string? directory;
    public MailDelivery()
    {
        if(Deployment.Cloud)return;
        directory=Path.GetFullPath(DatabaseTools.Env("GP_MAIL_DIR")??Path.Combine("local","mail"));
        if(directory.StartsWith(Path.GetFullPath("wwwroot"),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Mail directory must not be public");
        Directory.CreateDirectory(directory);
    }
    public void Enqueue(MailAddress to,string purpose,string token)
    {
        if(!queue.Writer.TryWrite(new(to,purpose,token,DateTime.UtcNow)))
            Console.Error.WriteLine("Mail queue full");
    }
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await foreach(var letter in queue.Reader.ReadAllAsync(stop))
        {
            for(int attempt=1;attempt<=3 && DateTime.UtcNow-letter.Created<TimeSpan.FromMinutes(14);attempt++)
            {
                try{await Deliver(letter,stop);break;}
                catch(Exception e) when(!stop.IsCancellationRequested){
                    Console.Error.WriteLine($"Mail attempt {attempt} failed ({e.GetType().Name})");
                    await Task.Delay(TimeSpan.FromSeconds(2*attempt),stop);
                }
            }
        }
    }
    async Task Deliver(Letter letter,CancellationToken stop)
    {
        var subject=letter.Purpose=="verify"?"验证邮箱并完成注册":"重置登录密码";
        var body=$"GamePilot · {subject}\n\n{Deployment.Origin}/#{letter.Purpose}={letter.Token}\n\n链接仅可使用一次，15 分钟内有效。若非本人操作，请忽略此邮件。";
        if(directory!=null)
        {
            foreach(var file in Directory.EnumerateFiles(directory,"gp-*.mail"))
                if(File.GetLastWriteTimeUtc(file)<DateTime.UtcNow.AddMinutes(-15) &&
                    Guid.TryParseExact(Path.GetFileNameWithoutExtension(file)[3..],"N",out _))File.Delete(file);
            var path=Path.Combine(directory,"gp-"+Guid.NewGuid().ToString("N")+".mail");
            await File.WriteAllTextAsync(path+".partial",letter.To.Address+"\n"+body,stop);
            File.Move(path+".partial",path);
            return;
        }
        var from=Deployment.Required("GP_SMTP_FROM");
        using var message=new MailMessage(from,letter.To.Address,"GamePilot · "+subject,body);
        using var smtp=new SmtpClient("smtpdm.aliyun.com",80){
            EnableSsl=true,UseDefaultCredentials=false,Credentials=new NetworkCredential(from,Deployment.Required("GP_SMTP_PASSWORD"))
        };
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await smtp.SendMailAsync(message,timeout.Token);
    }
}
