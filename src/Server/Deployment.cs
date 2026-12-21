using System.Net.Mail;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Npgsql;

namespace GamePilot.Server;

internal static class Deployment
{
    public static bool Cloud=>DatabaseTools.Env("GP_PROFILE") switch {
        null or "" or "local"=>false, "aliyun"=>true, _=>throw new InvalidDataException("Unknown profile")
    };
    public static string Required(string key)=>DatabaseTools.Env(key) is {Length:>0} value
        ? value : throw new InvalidDataException(key+" required");
    public static string Origin=>Cloud ? "https://"+DnsName("GP_PUBLIC_HOST") : "https://127.0.0.1:5187";
    static string DnsName(string key)
    {
        string value=Required(key);
        if(Uri.CheckHostName(value)!=UriHostNameType.Dns || !value.Contains('.') ||
           !Regex.IsMatch(value,@"\A[a-z0-9.-]+\z"))throw new InvalidDataException(key);
        return value;
    }
    public static string TimelineSql=>Cloud ? "'rds-"+RecoveryId()+"'" :
        "left(pg_walfile_name(pg_current_wal_lsn()),8)";
    static string RecoveryId()
    {
        var value=Required("GP_RECOVERY_ID");
        if(!Regex.IsMatch(value,@"\A[a-z0-9_-]{8,48}\z"))throw new InvalidDataException();
        return value;
    }

    public static void Configure(NpgsqlConnectionStringBuilder cfg)
    {
        if(!Cloud)return;
        var host=DnsName("GP_PG_HOST");
        if(!host.EndsWith(".rds.aliyuncs.com",StringComparison.Ordinal))throw new InvalidDataException();
        var ca=Required("GP_PG_CA");
        if(!Path.IsPathFullyQualified(ca))throw new InvalidDataException();
        using var root=X509Certificate2.CreateFromPem(File.ReadAllText(ca));
        if(root.NotAfter<=DateTime.Now || root.NotBefore>DateTime.Now ||
            !root.Extensions.OfType<X509BasicConstraintsExtension>().Any(e=>e.CertificateAuthority))
            throw new InvalidDataException("Invalid RDS CA");
        cfg.Host=host;
        cfg.RootCertificate=ca;
        cfg.SslMode=SslMode.VerifyFull;
        cfg.ApplicationName="GamePilot.Server";
        _=RecoveryId();
    }

    public static void CheckRuntime(X509Certificate2 cert)
    {
        if(!Cloud)return;
        if(Required("GP_STORAGE")!="postgres" || Required("GP_PG_USER")!="gp_runtime" ||
           !cert.MatchesHostname(DnsName("GP_PUBLIC_HOST")) || !string.IsNullOrEmpty(DatabaseTools.Env("GP_MAIL_DIR")))
            throw new InvalidDataException("Invalid runtime profile");
        _=DatabaseTools.Config();
        if(!Path.IsPathFullyQualified(Required("GP_MAIL_KEY_DIR"))) throw new InvalidDataException();
        var from=Required("GP_SMTP_FROM");
        if(new MailAddress(from).Address!=from) throw new InvalidDataException();
        _=Required("GP_SMTP_PASSWORD");
        if(!string.IsNullOrEmpty(DatabaseTools.Env("GP_WECHAT_APP_ID")))
            _=Required("GP_WECHAT_SECRET");
    }
}
