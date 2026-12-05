// ייבוא מחלקות לניהול כתובות ואישורי רשת
using System.Net;
// ייבוא ספריית הדואר הרשמית לשליחת מיילים
using System.Net.Mail;
// ייבוא ספריית קידוד הטקסט
using System.Text;

// הגדרת מרחב השמות של השרת
namespace ShadowNet.Server;

// מחלקת שירות לשליחת קודי אימות באימייל המממשת את הממשק
public class EmailService : INotificationService
{
    // משתנה לקריאת הגדרות מתוך קובץ ההגדרות
    private readonly IConfiguration _config;

    // בנאי שמקבל את הגדרות השרת ושומר אותן
    public EmailService(IConfiguration config)
    {
        // שמירת אובייקט ההגדרות
        _config = config;
    }

    // פונקציה ראשית לשליחת קוד אימות מעוצב למייל
    public bool SendCode(string toEmail, string subject, string otpCode, string action)
    {
        // קריאת הגדרות שרת הדואר מקובץ ההגדרות
        var smtp = _config.GetSection("SmtpSettings");
        // כתובת שרת הדואר היוצא
        string host = smtp["Host"] ?? "smtp.gmail.com";
        // פורט התקשורת המאובטח
        int port = int.TryParse(smtp["Port"], out int p) ? p : 587;
        // כתובת השולח של המערכת
        string senderEmail = smtp["SenderEmail"] ?? "shadownet.security@gmail.com";
        // שם המשתמש להתחברות לשרת הדואר
        string username = smtp["Username"] ?? "";
        // קריאת סיסמת השרת ממשתנה סביבה בלבד ללא חשיפה בקוד
        string password = Environment.GetEnvironmentVariable("SHADOWNET_SMTP_PASSWORD")
                       ?? Environment.GetEnvironmentVariable("SMTP_PASSWORD")
                       ?? smtp["Password"]
                       ?? "";

        // דילוג מסודר אם לא הוגדרו פרטי שרת דואר בסביבת פיתוח
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            // הדפסת הודעה לקונסול שהשליחה דולגה
            Console.WriteLine("[Email Service] SMTP credentials not set, skipping real send.");
            // החזרת אמת להמשך עבודה תקין
            return true;
        }

        try
        {
            // פתיחת חיבור לקוח מול שרת הדואר עם הגבלת זמן המתנה
            using var client = new SmtpClient(host, port)
            {
                // העברת שם המשתמש והסיסמה
                Credentials = new NetworkCredential(username, password),
                // הפעלת הצפנת תקשורת מאובטחת
                EnableSsl = true,
                // הגבלת זמן המתנה לעשר שניות
                Timeout = 10000
            };

            // קידוד הטקסט למניעת הזרקת קוד לתוך הודעת המייל
            string safeAction = WebUtility.HtmlEncode(action);
            // קידוד קוד האימות לביטחון מלא
            string safeOtp = WebUtility.HtmlEncode(otpCode);

            // בניית תבנית אימייל נקייה מודרנית ויוקרתית על רקע בהיר
            string htmlContent = $@"
<!DOCTYPE html>
<html lang=""en"">
<head>
<meta charset=""UTF-8"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1.0"">
<title>ShadowNet Verification Code</title>
</head>
<body style=""margin:0; padding:0; background-color:#E6EFEA; font-family:-apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif; color:#0F0F0F;"">
  <table role=""presentation"" width=""100%"" cellspacing=""0"" cellpadding=""0"" style=""background-color:#E6EFEA; background:linear-gradient(135deg, #D9EAE4 0%, #F1F3EA 52%, #DCE9E4 100%); padding:44px 16px;"">
    <tr>
      <td align=""center"">
        <table role=""presentation"" width=""100%"" cellspacing=""0"" cellpadding=""0"" style=""max-width:480px; background-color:#ffffff; border:1px solid #ECEEEF; border-radius:18px; overflow:hidden;"">
          <tr>
            <td style=""height:4px; background-color:#0F0F0F; font-size:0; line-height:0;"">&nbsp;</td>
          </tr>
          <tr>
            <td style=""padding:32px 32px 0 32px; text-align:left;"">
              <div style=""font-size:19px; font-weight:800; letter-spacing:-0.4px; color:#0F0F0F;"">
                ShadowNet
              </div>
              <h1 style=""margin:20px 0 8px 0; font-size:22px; font-weight:700; letter-spacing:-0.4px; color:#0F0F0F;"">
                {safeAction}
              </h1>
              <p style=""margin:0; font-size:14px; line-height:1.6; color:#6B7280;"">
                Enter the verification code below to continue. For your security, this code will expire in <strong style=""color:#0F0F0F;"">5 minutes</strong>.
              </p>
            </td>
          </tr>
          <tr>
            <td style=""padding:24px 32px;"">
              <div style=""background-color:#F9FAFB; border:1px solid #E5E7EB; border-radius:12px; padding:18px 24px; text-align:center;"">
                <span style=""font-family:'SF Mono', 'Cascadia Code', Consolas, 'Courier New', monospace; font-size:32px; font-weight:700; letter-spacing:10px; color:#0F0F0F;"">
                  {safeOtp}
                </span>
              </div>
            </td>
          </tr>
          <tr>
            <td style=""padding:0 32px 30px 32px; text-align:left;"">
              <p style=""margin:0; font-size:13px; line-height:1.6; color:#6B7280;"">
                Never share this code with anyone. If you did not request this, you can safely ignore this email.
              </p>
            </td>
          </tr>
          <tr>
            <td style=""background-color:#FAFAFA; padding:16px 32px; border-top:1px solid #ECEEEF; text-align:left;"">
              <p style=""margin:0; font-size:12px; color:#9CA3AF;"">
                ShadowNet Security &bull; Automated verification message
              </p>
            </td>
          </tr>
        </table>
      </td>
    </tr>
  </table>
</body>
</html>";

            // יצירת אובייקט הודעת הדואר האלקטרוני
            var mail = new MailMessage
            {
                // הגדרת כתובת השולח ושם התצוגה
                From = new MailAddress(senderEmail, "ShadowNet", Encoding.UTF8),
                // הגדרת נושא ההודעה
                Subject = $"ShadowNet - {subject}",
                // הצמדת תוכן ההודעה המעוצב
                Body = htmlContent,
                // סימון שהתוכן כתוב בפורמט HTML
                IsBodyHtml = true,
                // קידוד תוכן ההודעה
                BodyEncoding = Encoding.UTF8
            };

            // הוספת כתובת הנמען להודעה
            mail.To.Add(toEmail);
            // שליחת המייל דרך השרת המאובטח
            client.Send(mail);
            // הדפסת הודעת אישור כללית לקונסול בלי לחשוף כתובת אימייל
            Console.WriteLine("[Email Service] Verification code dispatched.");
            // החזרת אמת כי השליחה הצליחה
            return true;
        }
        catch (Exception ex)
        {
            // הדפסת שגיאה נקייה במקרה של תקלה בשליחה
            Console.WriteLine($"[Email Error] Failed to send email {ex.Message}");
            // החזרת שקר כי השליחה נכשלה
            return false;
        }
    }
}
