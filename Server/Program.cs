// ייבוא כלי הגבלת קצב בקשות למניעת הצפה
using System.Threading.RateLimiting;
// ייבוא ספריית הגשת קבצים סטטיים מתיקייה
using Microsoft.Extensions.FileProviders;

// הגדרת מרחב השמות של השרת
namespace ShadowNet.Server;

// מחלקה ראשית של שרת המערכת
public class Program
{
    // לקוח תקשורת משותף לקריאות תרגום ובינה מלאכותית עם הגבלת זמן
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(30) };

    // שם עוגיית ההתחברות המאובטחת
    private const string SessionCookieName = "shadownet_session";

    // נקודת הכניסה הראשית של השרת
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // הגבלת גודל גוף בקשה לשישים וארבעה קילובייט למניעת הצפת זיכרון
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = 64 * 1024;
        });

        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen();

        // הגדרת מדיניות CORS מאובטחת לדפדפן
        builder.Services.AddCors(options =>
        {
            options.AddPolicy("ShadowNetCors", policy =>
            {
                policy.WithOrigins("http://localhost:5000", "https://localhost:7000", "http://127.0.0.1:5000")
                      .AllowAnyHeader()
                      .AllowAnyMethod()
                      .AllowCredentials();
            });
        });

        // הוספת מנגנון הגבלת קצב בקשות להגנה מהתקפות הצפה וניחוש סיסמאות
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy("auth", context =>
            {
                string ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                });
            });

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                if (!context.Request.Path.StartsWithSegments("/api"))
                {
                    return RateLimitPartition.GetNoLimiter("static");
                }
                string ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 60,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                });
            });
        });

        string connectionString = builder.Configuration.GetConnectionString("DefaultConnection")!;
        string? envDbPassword = Environment.GetEnvironmentVariable("SHADOWNET_DB_PASSWORD")
                             ?? Environment.GetEnvironmentVariable("DB_PASSWORD");

        if (!string.IsNullOrWhiteSpace(envDbPassword) && !connectionString.Contains("Password=", StringComparison.OrdinalIgnoreCase))
        {
            connectionString = $"{connectionString.TrimEnd(';')};Password={envDbPassword}";
        }

        var app = builder.Build();
        app.UseCors("ShadowNetCors");

        // הפעלת HSTS בסביבת ייצור והפניה אוטומטית ל-HTTPS
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_HTTPS_PORT")))
        {
            app.UseHttpsRedirection();
        }

        // טיפול גלובלי בשגיאות כדי שלא יחשפו פרטי קוד או מסד נתונים למשתמשים
        app.UseExceptionHandler(errorApp =>
        {
            errorApp.Run(async context =>
            {
                context.Response.StatusCode = 500;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsJsonAsync(new { success = false, message = "Internal server error." });
            });
        });

        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        // הוספת כותרות אבטחה לכל תשובה של השרת
        app.Use(async (context, next) =>
        {
            context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
            context.Response.Headers.Append("X-Frame-Options", "DENY");
            context.Response.Headers.Append("Referrer-Policy", "no-referrer");
            context.Response.Headers.Append("Content-Security-Policy", "default-src 'self'; script-src 'self' 'unsafe-inline' https://cdnjs.cloudflare.com; style-src 'self' 'unsafe-inline' https://cdnjs.cloudflare.com https://fonts.googleapis.com; font-src 'self' https://cdnjs.cloudflare.com https://fonts.gstatic.com data:; img-src 'self' data: blob:; media-src 'self' data: blob:; connect-src 'self' http://localhost:5000 https://localhost:7000;");
            await next();
        });

        app.UseRateLimiter();

        // איתור תיקיית קבצי האתר של הלקוח והגשתם בלי שמירה במטמון
        string clientFolder = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "ShadowNet-Client"));
        if (Directory.Exists(clientFolder))
        {
            var provider = new PhysicalFileProvider(clientFolder);
            app.UseDefaultFiles(new DefaultFilesOptions
            {
                FileProvider = provider,
                DefaultFileNames = new List<string> { "index.html" }
            });

            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = provider,
                RequestPath = "",
                OnPrepareResponse = ctx =>
                {
                    ctx.Context.Response.Headers.Append("Cache-Control", "no-cache, no-store, must-revalidate");
                    ctx.Context.Response.Headers.Append("Pragma", "no-cache");
                    ctx.Context.Response.Headers.Append("Expires", "0");
                }
            });
        }

        var db = new DatabaseHelper(connectionString);
        var emailSender = new EmailService(builder.Configuration);

        try
        {
            db.InitializeTables();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ShadowNet Error] Database unavailable at startup {ex.Message}");
            return;
        }

        // יצירת מנהל הסשנים ושרת הסוקטים הטקטי בצורה מונחית עצמים
        var sessionManager = new AuthSessionManager();
        string tcpSecret = Environment.GetEnvironmentVariable("SHADOWNET_MSG_KEY")
                        ?? Environment.GetEnvironmentVariable("SHADOWNET_DB_PASSWORD")
                        ?? "ShadowNet-Tcp-Key";
        var tcpService = new TacticalTcpService(5057, new AesGcmPacketCipher(tcpSecret));
        tcpService.Start();

        // רישום נקודות הקצה לפי מחלקות תחומי אחריות נפרדות
        AdminRoutes.Map(app, db, sessionManager, tcpService);
        AuthRoutes.Map(app, db, emailSender, sessionManager, SessionCookieName);
        ChatRoutes.Map(app, db, sessionManager, tcpService, SharedHttp);

        app.Run();
    }
}
