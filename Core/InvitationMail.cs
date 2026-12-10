using System.Net;
using System.Net.Mail;

namespace ModelAtlas.Core;
public sealed class InvitationMail(Repository repository, IConfiguration config, ILogger<InvitationMail> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancel)
    {
        if (string.IsNullOrEmpty(config["SmtpHost"]) || !Uri.TryCreate(config["PublicUrl"], UriKind.Absolute, out var origin))
            return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(cancel))
        {
            var pending = repository.Read(db => db.Organizations.SelectMany(o => o.Mail.Select(m => (Org: o.Id, o.Name, Message: m))).Take(30).ToArray());
            foreach (var entry in pending)
            {
                var mail = entry.Message;
                using var sender = new SmtpClient(config["SmtpHost"], int.TryParse(config["SmtpPort"], out var port) ? port : 587)
                {
                    EnableSsl = true
                };
                if (!string.IsNullOrEmpty(config["SmtpUser"]))
                    sender.Credentials = new NetworkCredential(config["SmtpUser"], config["SmtpPassword"]);
                try
                {
                    using var message = new MailMessage(config["SmtpFrom"] ?? "atlas@localhost", mail.Email, "Architecture workspace invitation", "You have been invited to " + entry.Name + ". Open " + new Uri(origin, mail.Path).AbsoluteUri + " using the invited email address.");
                    await sender.SendMailAsync(message, cancel);
                    repository.Write(db => db.Organizations.Find(entry.Org).Mail.RemoveAll(x => x.Id == mail.Id));
                }
                catch (Exception e)when (!cancel.IsCancellationRequested)
                {
                    logger.LogWarning("Invitation delivery deferred ({Type})", e.GetType().Name);
                }
            }
        }
    }
}
