using System.Net;
using MimeKit;

namespace ScanAndGo.Infrastructure.Notifications;

public static class PasswordResetEmail
{
    public static MimeMessage Create(EmailOptions options, string recipientEmail, string token, int minutesValid)
    {
        // The token sits after the #, so browsers never send it to a server or put it in a log.
        var link = string.IsNullOrWhiteSpace(options.WebsiteUrl)
            ? null
            : $"{options.WebsiteUrl.TrimEnd('/')}/reset-password#token={Uri.EscapeDataString(token)}";

        var textLink = link is null ? string.Empty : $"Choose a new password here:\n{link}\n\nOr paste";
        var text =
            $"""
            Someone asked to reset the password of your bipmunk account.

            {(link is null ? "Paste" : textLink)} this code in the app:
            {token}

            It works once, for {minutesValid} minutes. If this was not you, ignore this email. Your password stays the same.
            """;

        var button = link is null
            ? string.Empty
            : $"""
              <p style="margin:0 0 28px"><a href="{WebUtility.HtmlEncode(link)}" style="display:inline-block;padding:16px 28px;border-radius:16px;background:#c6e04f;color:#231a15;font-weight:600;text-decoration:none">Choose a new password</a></p>
              """;
        var html =
            $"""
            <!doctype html>
            <html lang="en">
            <body style="margin:0;padding:32px 24px;background:#ffffff;color:#231a15;font:17px/1.5 system-ui,-apple-system,'Segoe UI',Roboto,sans-serif">
            <div style="max-width:480px;margin:0 auto">
            <p style="margin:0 0 28px;font-size:22px;font-weight:700">bipmunk</p>
            <h1 style="margin:0 0 8px;font-size:26px;line-height:1.25">Reset your password</h1>
            <p style="margin:0 0 24px">Someone asked to reset the password of your bipmunk account.</p>
            {button}
            <p style="margin:0 0 8px">{(link is null ? "Paste" : "Or paste")} this code in the app:</p>
            <p style="margin:0 0 28px;padding:14px 16px;border-radius:12px;background:#f5f5f1;font:15px/1.4 ui-monospace,Menlo,Consolas,monospace;word-break:break-all">{WebUtility.HtmlEncode(token)}</p>
            <p style="margin:0;color:#6a605a;font-size:15px">It works once, for {minutesValid} minutes. If this was not you, ignore this email. Your password stays the same.</p>
            </div>
            </body>
            </html>
            """;

        var message = new MimeMessage { Subject = "Reset your bipmunk password" };
        message.From.Add(new MailboxAddress(options.FromName, options.FromAddress));
        message.To.Add(MailboxAddress.Parse(recipientEmail));
        message.Body = new BodyBuilder { TextBody = text, HtmlBody = html }.ToMessageBody();
        return message;
    }
}
