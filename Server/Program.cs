// ייבוא מילון בטוח לעבודה מקבילית בזיכרון עבור סשנים
using System.Collections.Concurrent;
// ייבוא כלי הגבלת קצב בקשות למניעת הצפה
using System.Threading.RateLimiting;
// ייבוא ספריית הגשת קבצים סטטיים מתיקייה
using Microsoft.Extensions.FileProviders;

// הגדרת מרחב השמות של השרת
namespace ShadowNet.Server;

// מחלקה ראשית של שרת המערכת
public class Program
{
    // רשומת פרטי סשן של משתמש מחובר
    private record SessionInfo(int UserId, string Email, string Username, string FullName, DateTime ExpiresAt);

    // כתובת המנהל היחידה המורשית במערכת
    private const string AdminEmail = "28yonatan@gmail.com";

    // שם עוגיית ההתחברות המאובטחת
    private const string SessionCookieName = "shadownet_session";

    // נקודת הכניסה הראשית של השרת
    public static void Main(string[] args)
    {
        // יצירת בנאי אפליקציית האינטרנט
        var builder = WebApplication.CreateBuilder(args);

        // הגבלת גודל גוף בקשה לשישים וארבעה קילובייט למניעת הצפת זיכרון
        builder.WebHost.ConfigureKestrel(options =>
        {
            // קביעת תקרה מקסימלית לגודל בקשה נכנסת
            options.Limits.MaxRequestBodySize = 64 * 1024;
        });

        // הוספת שירותי תיעוד API למצב פיתוח
        builder.Services.AddEndpointsApiExplorer();
        // הוספת מחולל מסמכי Swagger
        builder.Services.AddSwaggerGen();

        // הוספת מנגנון הגבלת קצב בקשות להגנה מהתקפות הצפה וניחוש סיסמאות
        builder.Services.AddRateLimiter(options =>
        {
            // החזרת קוד שגיאה 429 כאשר נחסמת הצפה
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // מדיניות מגבילה לנתיבי אימות והתחברות לפי כתובת IP
            options.AddPolicy("auth", context =>
            {
                // שליפת כתובת ה-IP של הפונה
                string ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                // הגבלה לעשר בקשות בדקה לכל כתובת
                return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
                {
                    // כמות בקשות מותרת בחלון זמן
                    PermitLimit = 10,
                    // משך חלון הזמן לדקה אחת
                    Window = TimeSpan.FromMinutes(1),
                    // חסימה מיידית ללא תור המתנה
                    QueueLimit = 0
                });
            });

            // מגבלה כללית לכל השרת של שישים בקשות בדקה לכל כתובת
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                // שליפת כתובת ה-IP של המשתמש
                string ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                // הגבלת קצב גלובלית
                return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
                {
                    // כמות בקשות כללית מותרת בדקה
                    PermitLimit = 60,
                    // משך החלון לדקה אחת
                    Window = TimeSpan.FromMinutes(1),
                    // ללא המתנה בתור
                    QueueLimit = 0
                });
            });
        });

        // קריאת מחרוזת החיבור למסד הנתונים מההגדרות
        string connectionString = builder.Configuration.GetConnectionString("DefaultConnection")!;
        // קריאת סיסמת המסד ממשתנה סביבה בלבד בלי לחשוף בקוד
        string? envDbPassword = Environment.GetEnvironmentVariable("SHADOWNET_DB_PASSWORD")
                             ?? Environment.GetEnvironmentVariable("DB_PASSWORD");

        // הוספת סיסמת משתנה הסביבה למחרוזת החיבור אם אינה מופיעה
        if (!string.IsNullOrWhiteSpace(envDbPassword) && !connectionString.Contains("Password=", StringComparison.OrdinalIgnoreCase))
        {
            // שרשור הסיסמה למחרוזת החיבור
            connectionString = $"{connectionString.TrimEnd(';')};Password={envDbPassword}";
        }

        // בניית אפליקציית השרת
        var app = builder.Build();

        // טיפול גלובלי בשגיאות כדי שלא יחשפו פרטי קוד או מסד נתונים למשתמשים
        app.UseExceptionHandler(errorApp =>
        {
            // הגדרת תגובה אחידה ובטוחה לכל תקלה לא צפויה
            errorApp.Run(async context =>
            {
                // החזרת קוד תקלה כללי
                context.Response.StatusCode = 500;
                // החזרת תשובה בפורמט JSON
                context.Response.ContentType = "application/json";
                // שליחת הודעה כללית בלי לחשוף שורות קוד
                await context.Response.WriteAsJsonAsync(new { success = false, message = "Internal server error." });
            });
        });

        // הפעלת דף Swagger במצב פיתוח בלבד
        if (app.Environment.IsDevelopment())
        {
            // הפעלת ממשק Swagger
            app.UseSwagger();
            // הפעלת תצוגת הדפדפן של Swagger
            app.UseSwaggerUI();
        }

        // הוספת כותרות אבטחה לכל תשובה של השרת
        app.Use(async (context, next) =>
        {
            // מניעת זיהוי שגוי של סוג קובץ בדפדפן
            context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
            // חסימת הצגת האתר בתוך מסגרת חיצונית
            context.Response.Headers.Append("X-Frame-Options", "DENY");
            // מניעת הדלפת כתובת מקור בקישורים
            context.Response.Headers.Append("Referrer-Policy", "no-referrer");
            // המשך לטיפול בבקשה
            await next();
        });

        // הפעלת שכבת הגבלת קצב הבקשות
        app.UseRateLimiter();

        // איתור תיקיית קבצי האתר של הלקוח
        string clientFolder = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "ShadowNet-Client"));
        // בדיקה שתיקיית הלקוח קיימת
        if (Directory.Exists(clientFolder))
        {
            // יצירת ספק קבצים פיזי מהתיקייה
            var provider = new PhysicalFileProvider(clientFolder);

            // הגדרת דף כניסה כברירת מחדל
            app.UseDefaultFiles(new DefaultFilesOptions
            {
                // שימוש בספק הקבצים של הלקוח
                FileProvider = provider,
                // רשימת קבצי ברירת המחדל שמפנה לדף ההתחברות המסודר
                DefaultFileNames = new List<string> { "index.html" }
            });

            // הגשת קבצים סטטיים בלי שמירה במטמון
            app.UseStaticFiles(new StaticFileOptions
            {
                // שימוש בספק הקבצים
                FileProvider = provider,
                // נתיב שורש ריק
                RequestPath = "",
                // הגדרת כותרות ביטול מטמון לכל קובץ
                OnPrepareResponse = ctx =>
                {
                    // איסור שמירה במטמון
                    ctx.Context.Response.Headers.Append("Cache-Control", "no-cache, no-store, must-revalidate");
                    // תמיכה לאחור בביטול מטמון
                    ctx.Context.Response.Headers.Append("Pragma", "no-cache");
                    // תאריך תפוגה מיידי
                    ctx.Context.Response.Headers.Append("Expires", "0");
                }
            });
        }

        // יצירת מופע גישה למסד הנתונים
        var db = new DatabaseHelper(connectionString);
        // יצירת מופע שירות שליחת מיילים
        var emailSender = new EmailService(builder.Configuration);

        // אתחול טבלאות המסד בעליית השרת עם הגנה מקריסה אם המסד כבוי
        try
        {
            // יצירת או אימות הטבלאות במסד הנתונים
            db.InitializeTables();
        }
        catch (Exception ex)
        {
            // הדפסת הודעה ברורה ועצירה נקייה בלי קריסה פתאומית
            Console.WriteLine($"[ShadowNet Error] Database unavailable at startup {ex.Message}");
            return;
        }

        // מילון בזיכרון לשמירת סשנים פעילים של משתמשים מחוברים
        var activeSessions = new ConcurrentDictionary<string, SessionInfo>();
        // מילון למעקב אחר ניסיונות כניסה כושלים ונעילה זמנית של חשבונות
        var failedLogins = new ConcurrentDictionary<string, (int Count, DateTime LockUntil)>();

        // פונקציית עזר לניקוי סשנים שפג תוקפם כדי שהזיכרון לא יתמלא
        void CleanupExpiredSessions()
        {
            // שמירת השעה הנוכחית
            DateTime now = DateTime.UtcNow;
            // מעבר על כל הסשנים ומחיקת אלו שפג תוקפם
            foreach (var item in activeSessions)
            {
                // בדיקה אם התוקף פג
                if (item.Value.ExpiresAt <= now)
                {
                    // הסרה מהמילון
                    activeSessions.TryRemove(item.Key, out _);
                }
            }
        }

        // פונקציית עזר לניתוק מיידי של כל הסשנים הפעילים של משתמש מסוים
        void InvalidateUserSessions(string targetEmail)
        {
            // בדיקה שהאימייל תקין
            if (string.IsNullOrWhiteSpace(targetEmail))
            {
                // אין מה לנקות
                return;
            }

            // מעבר על כל הסשנים והסרת כל חיבור ששייך לאותו אימייל
            foreach (var item in activeSessions)
            {
                // השוואת אימייל בלי תלות באותיות גדולות או קטנות
                if (string.Equals(item.Value.Email, targetEmail, StringComparison.OrdinalIgnoreCase))
                {
                    // מחיקת הסשן מהזיכרון
                    activeSessions.TryRemove(item.Key, out _);
                }
            }
        }

        // פונקציית עזר לשליפת סשן תקף מתוך העוגייה
        SessionInfo? GetSession(HttpContext ctx)
        {
            // ניסיון לקרוא את העוגייה מהבקשה
            if (!ctx.Request.Cookies.TryGetValue(SessionCookieName, out string? token) || string.IsNullOrWhiteSpace(token))
            {
                // אין עוגייה תקינה
                return null;
            }

            // חיפוש הטוקן במילון הסשנים הפעילים
            if (!activeSessions.TryGetValue(token, out SessionInfo? session))
            {
                // הסשן לא קיים או שפג
                return null;
            }

            // בדיקה שהסשן לא פג תוקף
            if (session.ExpiresAt <= DateTime.UtcNow)
            {
                // מחיקת סשן שפג תוקפו
                activeSessions.TryRemove(token, out _);
                // החזרת ריק
                return null;
            }

            // החזרת פרטי הסשן הפעיל
            return session;
        }

        // פונקציית עזר שבודקת האם המחובר הוא מנהל המערכת
        bool IsAdminSession(HttpContext ctx)
        {
            // שליפת הסשן של הבקשה
            SessionInfo? session = GetSession(ctx);
            // בדיקה שהסשן קיים והאימייל תואם בדיוק למנהל
            return session != null && string.Equals(session.Email, AdminEmail, StringComparison.OrdinalIgnoreCase);
        }

        // בדיקת תקינות השרת
        app.MapGet("/api/health", () =>
        {
            // החזרת מצב תקין
            return Results.Ok(new { status = "online", project = "ShadowNet" });
        });

        // בדיקת זהות המשתמש המחובר מתוך העוגייה המאובטחת
        app.MapGet("/api/auth/me", (HttpContext ctx) =>
        {
            // שליפת הסשן הפעיל
            SessionInfo? session = GetSession(ctx);
            // אם המשתמש אינו מחובר
            if (session == null)
            {
                // החזרת שגיאת הרשאה
                return Results.Json(new { authenticated = false }, statusCode: 401);
            }

            // החזרת פרטי המשתמש הבסיסיים בלי סיסמאות
            return Results.Ok(new
            {
                // אינדיקציה שהמשתמש מחובר
                authenticated = true,
                // מזהה המשתמש
                userId = session.UserId,
                // אימייל המשתמש
                email = session.Email,
                // כינוי המשתמש
                username = session.Username,
                // שם מלא
                fullName = session.FullName,
                // האם זה המנהל
                isAdmin = string.Equals(session.Email, AdminEmail, StringComparison.OrdinalIgnoreCase)
            });
        });

        // התנתקות מהמערכת ומחיקת העוגייה והסשן
        app.MapPost("/api/auth/logout", (HttpContext ctx) =>
        {
            // בדיקה אם קיימת עוגייה ומחיקתה מהזיכרון
            if (ctx.Request.Cookies.TryGetValue(SessionCookieName, out string? token) && !string.IsNullOrWhiteSpace(token))
            {
                // הסרת הטוקן מהמילון
                activeSessions.TryRemove(token, out _);
            }

            // מחיקת העוגייה מהדפדפן
            ctx.Response.Cookies.Delete(SessionCookieName);
            // החזרת תשובת הצלחה
            return Results.Ok(new { success = true });
        });

        // שליפת אנשי קשר לצאט עבור משתמש מחובר בלבד בלי לחשוף אימיילים
        app.MapGet("/api/contacts", (HttpContext ctx) =>
        {
            // בדיקה שהמשתמש מחובר
            SessionInfo? session = GetSession(ctx);
            // אם לא מחובר מחזירים שגיאת 401
            if (session == null)
            {
                // דחיית גישה לא מורשית
                return Results.Json(new { success = false, message = "Authentication required." }, statusCode: 401);
            }

            // שליפת רשימת אנשי הקשר המצומצמת והבטוחה
            var contacts = db.GetChatContacts(session.Email);
            // החזרת הרשימה
            return Results.Ok(contacts);
        });

        // שליפת כל המשתמשים למנהל המערכת בלבד
        app.MapGet("/api/users", (HttpContext ctx) =>
        {
            // בדיקה מחמירה שהמנהל מחובר עם עוגייה תקפה
            if (!IsAdminSession(ctx))
            {
                // חסימת גישה לכל מי שאינו מנהל
                return Results.Json(new { success = false, message = "Admin access required." }, statusCode: 403);
            }

            // שליפת רשימת המשתמשים בלי סיסמאות
            var usersList = db.GetAllUsers();
            // החזרת הרשימה
            return Results.Ok(usersList);
        });

        // מחיקת משתמש לפי מזהה למנהל המערכת בלבד
        app.MapDelete("/api/users/{id:int}", (int id, HttpContext ctx) =>
        {
            // בדיקת הרשאת מנהל בצד השרת
            if (!IsAdminSession(ctx))
            {
                // חסימת גישה למי שאינו מנהל
                return Results.Json(new { success = false, message = "Admin access required." }, statusCode: 403);
            }

            // שליפת פרטי הסשן של המנהל
            SessionInfo? adminSession = GetSession(ctx);
            // מניעת מחיקה עצמית של המנהל בטעות
            if (adminSession != null && adminSession.UserId == id)
            {
                // החזרת שגיאה על ניסיון מחיקה עצמית
                return Results.BadRequest(new { success = false, message = "Cannot delete active admin account." });
            }

            // שליפת אימייל המשתמש לפני המחיקה לצורך ביטול הסשנים שלו
            string? deletedEmail = db.GetUserEmailById(id);
            // מחיקת המשתמש ממסד הנתונים
            db.DeleteUser(id);
            // ניתוק מיידי של כל הסשנים הפעילים של המשתמש שנמחק
            if (!string.IsNullOrWhiteSpace(deletedEmail))
            {
                // הסרת כל הסשנים של המשתמש
                InvalidateUserSessions(deletedEmail);
            }
            // החזרת אישור מחיקה
            return Results.Ok(new { success = true, message = "User deleted successfully." });
        });

        // עדכון שם מלא וכינוי של משתמש למנהל המערכת בלבד
        app.MapPut("/api/users/{id:int}", (int id, UpdateUserNameRequest req, HttpContext ctx) =>
        {
            // בדיקת הרשאת מנהל בצד השרת
            if (!IsAdminSession(ctx))
            {
                // חסימת גישה למי שאינו מנהל
                return Results.Json(new { success = false, message = "Admin access required." }, statusCode: 403);
            }

            // ניקוי רווחים מהשם המלא ומשם המשתמש
            string fullName = (req.FullName ?? "").Trim();
            string username = (req.Username ?? "").Trim();

            // בדיקת תקינות השמות למניעת הזרקת תווים מסוכנים
            if (!SecurityHelper.IsValidDisplayName(fullName) || !SecurityHelper.IsValidDisplayName(username))
            {
                // החזרת שגיאת קלט ברורה
                return Results.BadRequest(new { success = false, message = "Names must be 2 to 50 valid characters." });
            }

            // עדכון השמות במסד הנתונים
            bool updated = db.UpdateUserNames(id, fullName, username);
            // אם המשתמש לא נמצא במסד
            if (!updated)
            {
                // החזרת שגיאת לא נמצא
                return Results.NotFound(new { success = false, message = "User not found." });
            }

            // החזרת אישור עדכון
            return Results.Ok(new { success = true, message = "User updated successfully." });
        });

        // הרשמה שלב 1 שליחת קוד אימות למייל עם הגבלת קצב
        app.MapPost("/api/auth/register-send-code", (ResetSendCodeRequest req) =>
        {
            // בדיקה שהוזנה כתובת אימייל תקינה
            if (!SecurityHelper.IsValidEmail(req.Email))
            {
                // דחיית אימייל לא תקין
                return Results.BadRequest(new { success = false, message = "Valid email address is required." });
            }

            // ניקוי והמרה לאותיות קטנות
            string email = req.Email.Trim().ToLower();

            // בדיקה האם המשתמש כבר קיים במערכת
            if (db.UserExists(email))
            {
                // החזרת הודעה ברורה שהחשבון כבר קיים
                return Results.BadRequest(new { success = false, message = "An account with this email already exists." });
            }

            // הגרלת קוד אימות בן שש ספרות
            string code = SecurityHelper.GenerateOtpCode();
            // שמירת הקוד במסד הנתונים
            db.SaveVerificationCode(email, code, "register");
            // שליחת הקוד למייל
            emailSender.SendCode(email, "Registration Verification Code", code, "Account Registration");
            // החזרת תשובת הצלחה
            return Results.Ok(new { success = true, email = email, message = "Verification code sent." });
        }).RequireRateLimiting("auth");

        // הרשמה שלב 2 בדיקת קוד האימות שהוזן
        app.MapPost("/api/auth/verify-register-code", (OtpVerifyRequest req) =>
        {
            // בדיקה שנשלחו אימייל תקין וקוד
            if (!SecurityHelper.IsValidEmail(req.Email) || string.IsNullOrWhiteSpace(req.Code))
            {
                // החזרת שגיאה על נתונים חסרים
                return Results.BadRequest(new { success = false, message = "Valid email and verification code are required." });
            }

            // ניקוי האימייל
            string email = req.Email.Trim().ToLower();
            // ניקוי הקוד
            string code = req.Code.Trim();

            // בדיקת הקוד במסד כולל ספירת ניסיונות כושלים
            if (!db.IsCodeValid(email, code, "register"))
            {
                // דחיית קוד שגוי או פג תוקף
                return Results.BadRequest(new { success = false, message = "Invalid or expired verification code." });
            }

            // החזרת אישור אימות
            return Results.Ok(new { success = true, message = "Email verified successfully." });
        }).RequireRateLimiting("auth");

        // הרשמה שלב 3 סיום הרשמה ושמירת המשתמש החדש
        app.MapPost("/api/auth/register-complete", (RegisterCompleteRequest req) =>
        {
            // בדיקת תקינות אימייל בצד השרת
            if (!SecurityHelper.IsValidEmail(req.Email))
            {
                // דחיית אימייל לא תקין
                return Results.BadRequest(new { success = false, message = "Valid email address is required." });
            }

            // בדיקה שהקוד לא ריק
            if (string.IsNullOrWhiteSpace(req.Code))
            {
                // דחיית קוד חסר
                return Results.BadRequest(new { success = false, message = "Verification code is required." });
            }

            // בדיקת חוזק הסיסמה בצד השרת
            if (!SecurityHelper.IsValidPassword(req.Password))
            {
                // דחיית סיסמה חלשה
                return Results.BadRequest(new { success = false, message = "Password must be at least 8 characters with letters and digits or symbols." });
            }

            // ניקוי האימייל
            string email = req.Email.Trim().ToLower();
            // ניקוי הקוד
            string code = req.Code.Trim();

            // קביעת שם משתמש תקין ובדיקתו
            string rawUsername = string.IsNullOrWhiteSpace(req.Username) ? email.Split('@')[0] : req.Username.Trim();
            // קביעת שם מלא תקין ובדיקתו
            string rawFullName = string.IsNullOrWhiteSpace(req.FullName) ? rawUsername : req.FullName.Trim();

            // בדיקה שאין תווים מסוכנים בשם המשתמש או בשם המלא
            if (!SecurityHelper.IsValidDisplayName(rawUsername) || !SecurityHelper.IsValidDisplayName(rawFullName))
            {
                // דחיית שם לא תקין
                return Results.BadRequest(new { success = false, message = "Username and full name must be 2 to 50 valid characters." });
            }

            // בדיקה כפולה שהאימייל עדיין לא רשום
            if (db.UserExists(email))
            {
                // החזרת שגיאה על כפילות
                return Results.BadRequest(new { success = false, message = "An account with this email already exists." });
            }

            // אימות הקוד ופסילתו לשימוש חוזר
            if (!db.ConsumeCode(email, code, "register"))
            {
                // דחיית קוד שגוי או שפג תוקפו
                return Results.BadRequest(new { success = false, message = "Verification code is invalid or expired." });
            }

            // גיבוב הסיסמה בצורה מאובטחת עם מלח אקראי
            string hash = SecurityHelper.HashPassword(req.Password);
            // יצירת המשתמש במסד הנתונים
            db.CreateUser(email, hash, rawUsername, rawFullName);
            // החזרת אישור יצירת חשבון
            return Results.Ok(new { success = true, message = "Account created successfully. You can now log in." });
        }).RequireRateLimiting("auth");

        // התחברות למערכת ויצירת עוגיית סשן מאובטחת
        app.MapPost("/api/auth/login", (UserRequest req, HttpContext ctx) =>
        {
            // בדיקה שנמסרו אימייל וסיסמה
            if (!SecurityHelper.IsValidEmail(req.Email) || string.IsNullOrEmpty(req.Password))
            {
                // החזרת שגיאת קלט
                return Results.BadRequest(new { success = false, message = "Valid email and password are required." });
            }

            // ניקוי האימייל
            string email = req.Email.Trim().ToLower();

            // בדיקה האם החשבון נעול זמנית עקב ריבוי ניסיונות שגויים
            if (failedLogins.TryGetValue(email, out var failInfo) && failInfo.LockUntil > DateTime.UtcNow)
            {
                // חסימה זמנית לחמש דקות
                return Results.Json(new { success = false, message = "Account temporarily locked. Try again in 5 minutes." }, statusCode: 429);
            }

            // שליפת המשתמש ממסד הנתונים
            var user = db.GetUserByEmail(email);

            // אם המשתמש לא קיים מבצעים חישוב דמה להשוואת זמנים
            if (user == null)
            {
                // מניעת גילוי חשבונות קיימים לפי מהירות תשובת השרת
                SecurityHelper.RunDummyHashCheck();
            }

            // בדיקה שהמשתמש קיים והסיסמה תואמת בבדיקה מאובטחת
            if (user != null && SecurityHelper.VerifyPassword(req.Password, user.PasswordHash, out bool needsUpgrade))
            {
                // איפוס מונה הניסיונות השגויים בהתחברות מוצלחת
                failedLogins.TryRemove(email, out _);
                // ניקוי סשנים ישנים שפג תוקפם לשמירה על הזיכרון
                CleanupExpiredSessions();

                // שדרוג אוטומטי אם החשבון נשמר בעבר בשיטה הישנה
                if (needsUpgrade)
                {
                    // חישוב גיבוב חדש ומאובטח ושמירתו
                    db.UpdatePassword(user.Email, SecurityHelper.HashPassword(req.Password));
                }

                // עדכון זמן כניסה אחרון
                db.UpdateLastLogin(user.Id);

                // יצירת מפתח סשן אקראי לחיבור הנוכחי
                string token = SecurityHelper.GenerateSessionToken();
                // שמירת פרטי הסשן בזיכרון עם תוקף של שעתיים
                activeSessions[token] = new SessionInfo(
                    user.Id,
                    user.Email,
                    user.Username,
                    user.FullName,
                    DateTime.UtcNow.AddHours(2)
                );

                // הגדרת אפשרויות עוגיית האבטחה
                var cookieOptions = new CookieOptions
                {
                    // חסימת גישת קוד בדפדפן לעוגייה להגנה מפני XSS
                    HttpOnly = true,
                    // שליחת העוגייה רק מאותו אתר להגנה מפני CSRF
                    SameSite = SameSiteMode.Strict,
                    // דרישת חיבור מאובטח אם הגלישה היא ב-HTTPS
                    Secure = ctx.Request.IsHttps,
                    // תוקף של שעתיים לעוגייה
                    Expires = DateTimeOffset.UtcNow.AddHours(2)
                };

                // הצמדת העוגייה לתשובה של השרת
                ctx.Response.Cookies.Append(SessionCookieName, token, cookieOptions);

                // החזרת פרטי המשתמש הבסיסיים בלי שום Hash של סיסמה
                return Results.Ok(new
                {
                    // הצלחה
                    success = true,
                    // הודעת התחברות
                    message = "Logged in successfully to ShadowNet.",
                    // מזהה משתמש
                    userId = user.Id,
                    // כתובת אימייל
                    email = user.Email,
                    // שם משתמש
                    username = user.Username,
                    // שם מלא
                    fullName = user.FullName,
                    // ציון האם הוא מנהל
                    isAdmin = string.Equals(user.Email, AdminEmail, StringComparison.OrdinalIgnoreCase)
                });
            }

            // רישום ניסיון כניסה שגוי ונעילת החשבון לחמש דקות בניסיון החמישי
            failedLogins.AddOrUpdate(
                email,
                _ => (1, DateTime.MinValue),
                (_, current) =>
                {
                    // העלאת מונה הניסיונות הכושלים
                    int nextCount = current.LockUntil > DateTime.UtcNow ? current.Count : current.Count + 1;
                    // קביעת זמן נעילה אם הגיע לחמישה ניסיונות
                    DateTime nextLock = nextCount >= 5 ? DateTime.UtcNow.AddMinutes(5) : DateTime.MinValue;
                    // החזרת המצב המעודכן
                    return (nextCount >= 5 ? 0 : nextCount, nextLock);
                }
            );

            // החזרת שגיאת 401 אחידה אם האימייל או הסיסמה שגויים
            return Results.Json(new { success = false, message = "Invalid email or password." }, statusCode: 401);
        }).RequireRateLimiting("auth");

        // איפוס סיסמה שלב 1 שליחת קוד אימות בלי לחשוף אם האימייל קיים
        app.MapPost("/api/auth/reset-send-code", (ResetSendCodeRequest req) =>
        {
            // בדיקת תקינות פורמט האימייל
            if (!SecurityHelper.IsValidEmail(req.Email))
            {
                // החזרת שגיאת קלט
                return Results.BadRequest(new { success = false, message = "Valid email address is required." });
            }

            // ניקוי האימייל
            string email = req.Email.Trim().ToLower();

            // שליחת קוד רק אם החשבון באמת קיים במערכת
            if (db.UserExists(email))
            {
                // הגרלת קוד אימות חדש
                string code = SecurityHelper.GenerateOtpCode();
                // שמירת הקוד במסד הנתונים
                db.SaveVerificationCode(email, code, "reset");
                // שליחת הקוד למייל
                emailSender.SendCode(email, "Password Reset Code", code, "Password Reset");
            }

            // החזרת תשובה זהה תמיד כדי למנוע ניחוש כתובות רשומות
            return Results.Ok(new { success = true, email = email, message = "If an account exists for this email, a verification code was sent." });
        }).RequireRateLimiting("auth");

        // איפוס סיסמה שלב 2 בדיקת קוד האימות
        app.MapPost("/api/auth/verify-reset-code", (OtpVerifyRequest req) =>
        {
            // בדיקה שנשלחו אימייל תקין וקוד
            if (!SecurityHelper.IsValidEmail(req.Email) || string.IsNullOrWhiteSpace(req.Code))
            {
                // החזרת שגיאה
                return Results.BadRequest(new { success = false, message = "Valid email and verification code are required." });
            }

            // ניקוי האימייל והקוד
            string email = req.Email.Trim().ToLower();
            string code = req.Code.Trim();

            // בדיקת הקוד במסד הנתונים
            if (!db.IsCodeValid(email, code, "reset"))
            {
                // דחיית קוד שגוי או פג תוקף
                return Results.BadRequest(new { success = false, message = "Invalid or expired verification code." });
            }

            // החזרת הצלחה
            return Results.Ok(new { success = true, message = "Code verified successfully." });
        }).RequireRateLimiting("auth");

        // איפוס סיסמה שלב 3 שמירת סיסמה חדשה עם חובת קוד אימות תקין
        app.MapPost("/api/auth/reset-password", (ResetWithOtpRequest req) =>
        {
            // בדיקה שנמסרו אימייל תקין וקוד אימות חובה
            if (!SecurityHelper.IsValidEmail(req.Email) || string.IsNullOrWhiteSpace(req.Code))
            {
                // חסימה מיידית אם חסר אימייל או קוד אימות
                return Results.BadRequest(new { success = false, message = "Valid email and verification code are required." });
            }

            // בדיקת חוזק הסיסמה החדשה בצד השרת
            if (!SecurityHelper.IsValidPassword(req.NewPassword))
            {
                // דחיית סיסמה חלשה מדי
                return Results.BadRequest(new { success = false, message = "Password must be at least 8 characters with letters and digits or symbols." });
            }

            // ניקוי האימייל
            string email = req.Email.Trim().ToLower();

            // אימות קוד החובה ופסילתו המיידית משימוש חוזר
            if (!db.ConsumeCode(email, req.Code.Trim(), "reset"))
            {
                // דחיית האיפוס אם הקוד אינו תקין
                return Results.BadRequest(new { success = false, message = "Invalid or expired verification code." });
            }

            // הצפנת הסיסמה החדשה בגיבוב חזק עם מלח
            string newHash = SecurityHelper.HashPassword(req.NewPassword);
            // עדכון הסיסמה במסד הנתונים
            db.UpdatePassword(email, newHash);
            // ביטול מיידי של כל הסשנים הפעילים של המשתמש לאחר איפוס סיסמה
            InvalidateUserSessions(email);
            // החזרת אישור עדכון
            return Results.Ok(new { success = true, message = "Password updated successfully. You can now log in." });
        }).RequireRateLimiting("auth");

        // שליחה חוזרת של קוד אימות למטרות מורשות בלבד
        app.MapPost("/api/auth/resend-code", (ResendRequest req) =>
        {
            // בדיקת תקינות כתובת האימייל
            if (!SecurityHelper.IsValidEmail(req.Email))
            {
                // דחיית אימייל לא תקין
                return Results.BadRequest(new { success = false, message = "Valid email address is required." });
            }

            // ניקוי האימייל והמטרה
            string email = req.Email.Trim().ToLower();
            string purpose = (req.Purpose ?? "").Trim().ToLower();

            // חסימת כל מטרה שאינה הרשמה או איפוס סיסמה למניעת הזרקות והצפות
            if (purpose != "register" && purpose != "reset")
            {
                // החזרת שגיאה על מטרה לא חוקית
                return Results.BadRequest(new { success = false, message = "Invalid verification purpose." });
            }

            // בדיקה לוגית לפי מטרה למניעת שליחת ספאם
            bool exists = db.UserExists(email);
            // בהרשמה שולחים רק אם האימייל עדיין לא קיים ובאיפוס רק אם הוא קיים
            if ((purpose == "register" && !exists) || (purpose == "reset" && exists))
            {
                // הגרלת קוד חדש
                string code = SecurityHelper.GenerateOtpCode();
                // שמירת הקוד
                db.SaveVerificationCode(email, code, purpose);
                // בחירת תיאור קבוע ובטוח למייל
                string actionLabel = purpose == "register" ? "Account Registration" : "Password Reset";
                // שליחת הקוד למייל
                emailSender.SendCode(email, "New Verification Code", code, actionLabel);
            }

            // החזרת תשובה אחידה ונקייה
            return Results.Ok(new { success = true, email = email, message = "Verification code sent if eligible." });
        }).RequireRateLimiting("auth");

        // הפעלת השרת והאזנה לבקשות
        app.Run();
    }
}
