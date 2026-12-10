using System.Net;
using System.Net.Mail;

namespace ModelAtlas.Core;
// Separate SMTP from queue policy so permanent rejection, timeout and recovery use the same tested dispatcher.
public interface IInvitationSender
{
    Task Send(string organization, MailJob job, Uri origin, CancellationToken cancel);
}

public sealed class SmtpInvitationSender(IConfiguration config) : IInvitationSender
{
    public async Task Send(string organization, MailJob job, Uri origin, CancellationToken cancel)
    {
        using var sender = new SmtpClient(config["SmtpHost"], int.TryParse(config["SmtpPort"], out var port) ? port : 587) { EnableSsl = true };
        if (!string.IsNullOrEmpty(config["SmtpUser"])) sender.Credentials = new NetworkCredential(config["SmtpUser"], config["SmtpPassword"]);
        using var message = new MailMessage(config["SmtpFrom"] ?? "atlas@localhost", job.Email, "Architecture workspace invitation",
            "You have been invited to " + organization + ". Open " + new Uri(origin, job.Path).AbsoluteUri + " using the invited email address.");
        await sender.SendMailAsync(message, cancel);
    }
}

public sealed class InvitationMail(Repository repository, IConfiguration config, ILogger<InvitationMail> logger, IInvitationSender sender) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancel)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(cancel))
        {
            // Queue persistence and invalid relay configuration must not fault the hosted service.
            try { await Tick(cancel); }
            catch (Exception error) when (!cancel.IsCancellationRequested && error is not OutOfMemoryException)
            { logger.LogWarning("Invitation processing deferred ({Type})", error.GetType().Name); }
        }
    }

    public async Task Tick(CancellationToken cancel)
    {
        if (string.IsNullOrEmpty(config["SmtpHost"]) || !Uri.TryCreate(config["PublicUrl"], UriKind.Absolute, out var origin)) return;
        var now = DateTimeOffset.UtcNow;
        // Expired or revoked invitations cannot hold dispatch slots or send unusable links indefinitely.
        var expired = repository.Read(db => (from org in db.Organizations from m in org.Mail
            where m.Status == "Pending" && !org.Invitations.Any(i => i.Email == m.Email && i.Expires > now)
            select (Org: org.Id, m.Id)).ToArray());
        if (expired.Length > 0) repository.Write(db =>
        {
            foreach (var item in expired)
            {
                var mail = db.Organizations.Find(item.Org).Mail;
                int i = mail.FindIndex(m => m.Id == item.Id && m.Status == "Pending");
                if (i >= 0) mail[i] = mail[i] with { Status = "Expired", Failure = "Invitation expired or was revoked." };
            }
            return true;
        });
        var pending = repository.Read(db => db.Organizations.SelectMany(o => o.Mail
            .Where(m => m.Status == "Pending" && m.Next <= now).OrderBy(m => m.Next)
            .Select((m, rank) => (Org: o.Id, o.Name, Message: m, Rank: rank)))
            .OrderBy(x => x.Rank).ThenBy(x => x.Message.Next).Take(30).ToArray());
        foreach (var entry in pending)
        {
            cancel.ThrowIfCancellationRequested();
            bool sent = false, permanent = false;
            string failure = "";
            try
            {
                // Async SMTP has a separate deadline; shutdown cancellation must never consume an attempt.
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                await sender.Send(entry.Name, entry.Message, origin, deadline.Token);
                sent = true;
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { failure = "SMTP timeout"; }
            catch (Exception error) when (!cancel.IsCancellationRequested && error is not OutOfMemoryException)
            {
                permanent = error is SmtpFailedRecipientsException many ? many.InnerExceptions.All(IsPermanent) : IsPermanent(error);
                // SMTP diagnostics may contain addresses or credentials; persist only a safe classification.
                failure = error is SmtpException smtp ? "SMTP " + (int)smtp.StatusCode : "Delivery " + error.GetType().Name;
            }
            repository.Write(db =>
            {
                var mail = db.Organizations.Find(entry.Org).Mail;
                int i = mail.FindIndex(m => m.Id == entry.Message.Id);
                if (i < 0) return false;
                if (sent) mail.RemoveAt(i);
                else
                {
                    int attempts = mail[i].Attempts + 1;
                    mail[i] = mail[i] with { Attempts = attempts, Next = DateTimeOffset.UtcNow + Reliability.Backoff(attempts),
                        Status = permanent || attempts >= 8 ? "Failed" : "Pending", Failure = failure };
                    logger.LogWarning("Invitation {Job} attempt {Attempt} in {Organization}: {Failure}; {Status}",
                        mail[i].Id, attempts, entry.Org, failure, mail[i].Status);
                }
                return true;
            });
        }
    }

    static bool IsPermanent(Exception error) => error is FormatException or ArgumentException ||
        error is SmtpException smtp && (int)smtp.StatusCode is >= 500 and <= 599;
}
