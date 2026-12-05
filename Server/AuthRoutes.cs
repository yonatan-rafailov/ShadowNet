namespace ShadowNet.Server;

// מחלקה לניהול נקודות הקצה של הזדהות הרשמה ואיפוס סיסמה
public static class AuthRoutes
{
    public static void Map(
        WebApplication app,
        DatabaseHelper db,
        EmailService emailSender,
        AuthSessionManager sessionManager,
        string sessionCookieName)
    {
        // בדיקת זהות המשתמש המחובר מתוך העוגייה המאובטחת
        app.MapGet("/api/auth/me", (HttpContext ctx) =>
        {
            SessionInfo? session = sessionManager.GetSession(ctx);
            if (session == null)
            {
                return Results.Json(new { authenticated = false }, statusCode: 401);
            }

            return Results.Ok(new
            {
                authenticated = true,
                userId = session.UserId,
                email = session.Email,
                username = session.Username,
                fullName = session.FullName,
                role = session.Role,
                isAdmin = string.Equals(session.Role, "admin", StringComparison.OrdinalIgnoreCase),
                chatUnlocked = session.ChatUnlocked
            });
        });

        // שליחת קוד אימות בן שש ספרות לפני פתיחת הצאט מהאדמין
        app.MapPost("/api/auth/chat-send-code", (HttpContext ctx) =>
        {
            SessionInfo? session = sessionManager.GetSession(ctx);
            if (session == null)
            {
                return Results.Json(new { success = false, message = "Authentication required." }, statusCode: 401);
            }

            if (!db.CanSendOtp(session.Email, "chat", out string chatOtpErr))
            {
                return Results.Json(new { success = false, message = chatOtpErr }, statusCode: 429);
            }
            string code = SecurityHelper.GenerateOtpCode();
            db.SaveVerificationCode(session.Email, code, "chat");
            bool sent = emailSender.SendCode(session.Email, "Chat Access Code", code, "Secure Chat Access");
            if (!sent)
            {
                return Results.Json(new { success = false, message = "Failed to send verification email. Please try again later." }, statusCode: 500);
            }
            return Results.Ok(new { success = true, email = session.Email, message = "Chat access code sent to your email." });
        }).RequireRateLimiting("auth");

        // אימות קוד הגישה לצאט ופתיחת הדשבורד בסשן הפעיל
        app.MapPost("/api/auth/verify-chat-code", (OtpVerifyRequest req, HttpContext ctx) =>
        {
            SessionInfo? session = sessionManager.GetSession(ctx);
            if (session == null)
            {
                return Results.Json(new { success = false, message = "Authentication required." }, statusCode: 401);
            }

            if (string.IsNullOrWhiteSpace(req.Code))
            {
                return Results.BadRequest(new { success = false, message = "Verification code is required." });
            }

            var (chatOk, chatLeft) = db.ConsumeCodeWithAttempts(session.Email, req.Code.Trim(), "chat");
            if (!chatOk)
            {
                string errMsg = chatLeft > 0
                    ? $"Invalid code. {chatLeft} attempt{(chatLeft == 1 ? "" : "s")} remaining."
                    : "Code locked after 3 failed attempts. Please click Resend code.";
                return Results.BadRequest(new { success = false, attemptsLeft = chatLeft, locked = (chatLeft == 0), message = errMsg });
            }

            sessionManager.UnlockChat(ctx);
            return Results.Ok(new { success = true, message = "Chat unlocked." });
        }).RequireRateLimiting("auth");

        // התנתקות מהמערכת ומחיקת העוגייה והסשן
        app.MapPost("/api/auth/logout", (HttpContext ctx) =>
        {
            sessionManager.RemoveFromContext(ctx);
            ctx.Response.Cookies.Delete(sessionCookieName);
            return Results.Ok(new { success = true });
        });

        // הרשמה שלב 1 שליחת קוד אימות למייל עם הגבלת קצב
        app.MapPost("/api/auth/register-send-code", (ResetSendCodeRequest req) =>
        {
            if (!SecurityHelper.IsValidEmail(req.Email))
            {
                return Results.BadRequest(new { success = false, message = "Valid email address is required." });
            }

            string email = req.Email.Trim().ToLower();
            if (db.UserExists(email))
            {
                return Results.BadRequest(new { success = false, message = "An account with this email already exists." });
            }

            if (!db.CanSendOtp(email, "register", out string regOtpErr))
            {
                return Results.Json(new { success = false, message = regOtpErr }, statusCode: 429);
            }
            string code = SecurityHelper.GenerateOtpCode();
            db.SaveVerificationCode(email, code, "register");
            bool sent = emailSender.SendCode(email, "Registration Verification Code", code, "Account Registration");
            if (!sent)
            {
                return Results.Json(new { success = false, message = "Failed to send verification email. Please try again later." }, statusCode: 500);
            }
            return Results.Ok(new { success = true, email = email, message = "Verification code sent." });
        }).RequireRateLimiting("auth");

        // הרשמה שלב 2 בדיקת קוד האימות שהוזן
        app.MapPost("/api/auth/verify-register-code", (OtpVerifyRequest req) =>
        {
            if (!SecurityHelper.IsValidEmail(req.Email) || string.IsNullOrWhiteSpace(req.Code))
            {
                return Results.BadRequest(new { success = false, message = "Valid email and verification code are required." });
            }

            string email = req.Email.Trim().ToLower();
            string code = req.Code.Trim();
            if (!db.IsCodeValid(email, code, "register"))
            {
                return Results.BadRequest(new { success = false, message = "Invalid or expired verification code." });
            }

            return Results.Ok(new { success = true, message = "Email verified successfully." });
        }).RequireRateLimiting("auth");

        // הרשמה שלב 3 סיום הרשמה ושמירת המשתמש החדש
        app.MapPost("/api/auth/register-complete", (RegisterCompleteRequest req) =>
        {
            if (!SecurityHelper.IsValidEmail(req.Email))
            {
                return Results.BadRequest(new { success = false, message = "Valid email address is required." });
            }

            if (string.IsNullOrWhiteSpace(req.Code))
            {
                return Results.BadRequest(new { success = false, message = "Verification code is required." });
            }

            if (!SecurityHelper.IsValidPassword(req.Password))
            {
                return Results.BadRequest(new { success = false, message = "Password must be at least 8 characters with letters and digits or symbols." });
            }

            string email = req.Email.Trim().ToLower();
            string code = req.Code.Trim();
            string rawUsername = string.IsNullOrWhiteSpace(req.Username) ? email.Split('@')[0] : req.Username.Trim();
            string rawFullName = string.IsNullOrWhiteSpace(req.FullName) ? rawUsername : req.FullName.Trim();

            if (!SecurityHelper.IsValidDisplayName(rawUsername) || !SecurityHelper.IsValidDisplayName(rawFullName))
            {
                return Results.BadRequest(new { success = false, message = "Username and full name must be 2 to 50 valid characters." });
            }

            if (db.UserExists(email))
            {
                return Results.BadRequest(new { success = false, message = "An account with this email already exists." });
            }

            if (!db.ConsumeCode(email, code, "register"))
            {
                return Results.BadRequest(new { success = false, message = "Verification code is invalid or expired." });
            }

            string hash = SecurityHelper.HashPassword(req.Password);
            db.CreateUser(email, hash, rawUsername, rawFullName);
            return Results.Ok(new { success = true, message = "Account created successfully. You can now log in." });
        }).RequireRateLimiting("auth");

        // התחברות למערכת ויצירת עוגיית סשן מאובטחת
        app.MapPost("/api/auth/login", (UserRequest req, HttpContext ctx) =>
        {
            if (!SecurityHelper.IsValidEmail(req.Email) || string.IsNullOrEmpty(req.Password))
            {
                return Results.BadRequest(new { success = false, message = "Valid email and password are required." });
            }

            string email = req.Email.Trim().ToLower();
            string clientIp = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            if (sessionManager.IsLockedOut(email, out _, clientIp))
            {
                return Results.Json(new { success = false, message = "Account temporarily locked. Try again in 5 minutes." }, statusCode: 429);
            }

            var user = db.GetUserByEmail(email);
            if (user == null)
            {
                SecurityHelper.RunDummyHashCheck();
            }

            if (user != null && SecurityHelper.VerifyPassword(req.Password, user.PasswordHash, out bool needsUpgrade))
            {
                sessionManager.ClearFailures(email, clientIp);
                if (needsUpgrade)
                {
                    db.UpdatePassword(user.Email, SecurityHelper.HashPassword(req.Password));
                }

                bool isAdminUser = string.Equals(user.Role, "admin", StringComparison.OrdinalIgnoreCase);
                if (isAdminUser)
                {
                    db.UpdateLastLogin(user.Id);
                    var (token, _) = sessionManager.CreateSession(user.Id, user.Email, user.Username, user.FullName, user.Role, false);
                    var cookieOptions = new CookieOptions
                    {
                        HttpOnly = true,
                        SameSite = SameSiteMode.Strict,
                        Secure = ctx.Request.IsHttps,
                        Expires = DateTimeOffset.UtcNow.AddHours(2)
                    };
                    ctx.Response.Cookies.Append(sessionCookieName, token, cookieOptions);

                    return Results.Ok(new
                    {
                        success = true,
                        requireOtp = false,
                        message = "Logged in to Admin Console.",
                        userId = user.Id,
                        email = user.Email,
                        username = user.Username,
                        fullName = user.FullName,
                        isAdmin = true
                    });
                }

                string otpCode = SecurityHelper.GenerateOtpCode();
                db.SaveVerificationCode(user.Email, otpCode, "login");
                bool sent = emailSender.SendCode(user.Email, "Login Verification Code", otpCode, "Two-Factor Login");
                if (!sent)
                {
                    return Results.Json(new { success = false, message = "Failed to send verification email. Please try again later." }, statusCode: 500);
                }

                return Results.Ok(new
                {
                    success = true,
                    requireOtp = true,
                    email = user.Email,
                    message = "Verification code sent to your email."
                });
            }

            sessionManager.RecordFailure(email, clientIp);
            return Results.Json(new { success = false, message = "Invalid email or password." }, statusCode: 401);
        }).RequireRateLimiting("auth");

        // התחברות שלב 2 אימות קוד דו שלבי ופתיחת סשן מאובטח
        app.MapPost("/api/auth/verify-login-code", (OtpVerifyRequest req, HttpContext ctx) =>
        {
            if (!SecurityHelper.IsValidEmail(req.Email) || string.IsNullOrWhiteSpace(req.Code))
            {
                return Results.BadRequest(new { success = false, message = "Valid email and verification code are required." });
            }

            string email = req.Email.Trim().ToLower();
            string code = req.Code.Trim();
            var (loginOk, loginLeft) = db.ConsumeCodeWithAttempts(email, code, "login");
            if (!loginOk)
            {
                string errMsg = loginLeft > 0
                    ? $"Invalid code. {loginLeft} attempt{(loginLeft == 1 ? "" : "s")} remaining."
                    : "Code locked after 3 failed attempts. Please click Resend code.";
                return Results.BadRequest(new { success = false, attemptsLeft = loginLeft, locked = (loginLeft == 0), message = errMsg });
            }

            var user = db.GetUserByEmail(email);
            if (user == null)
            {
                return Results.Json(new { success = false, message = "Account not found." }, statusCode: 401);
            }

            db.UpdateLastLogin(user.Id);
            bool isAdminUser = string.Equals(user.Role, "admin", StringComparison.OrdinalIgnoreCase);
            var (token, _) = sessionManager.CreateSession(user.Id, user.Email, user.Username, user.FullName, user.Role, !isAdminUser);

            var cookieOptions = new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Secure = ctx.Request.IsHttps,
                Expires = DateTimeOffset.UtcNow.AddHours(2)
            };
            ctx.Response.Cookies.Append(sessionCookieName, token, cookieOptions);

            return Results.Ok(new
            {
                success = true,
                message = "Two-factor verification complete.",
                userId = user.Id,
                email = user.Email,
                username = user.Username,
                fullName = user.FullName,
                isAdmin = isAdminUser
            });
        }).RequireRateLimiting("auth");

        // איפוס סיסמה שלב 1 שליחת קוד אימות בלי לחשוף אם האימייל קיים
        app.MapPost("/api/auth/reset-send-code", (ResetSendCodeRequest req) =>
        {
            if (!SecurityHelper.IsValidEmail(req.Email))
            {
                return Results.BadRequest(new { success = false, message = "Valid email address is required." });
            }

            string email = req.Email.Trim().ToLower();
            if (db.UserExists(email))
            {
                if (!db.CanSendOtp(email, "reset", out string resetOtpErr))
                {
                    return Results.Json(new { success = false, message = resetOtpErr }, statusCode: 429);
                }
                string code = SecurityHelper.GenerateOtpCode();
                db.SaveVerificationCode(email, code, "reset");
                bool sent = emailSender.SendCode(email, "Password Reset Code", code, "Password Reset");
                if (!sent)
                {
                    return Results.Json(new { success = false, message = "Failed to send verification email. Please try again later." }, statusCode: 500);
                }
            }

            return Results.Ok(new { success = true, email = email, message = "If an account exists for this email, a verification code was sent." });
        }).RequireRateLimiting("auth");

        // איפוס סיסמה שלב 2 בדיקת קוד האימות
        app.MapPost("/api/auth/verify-reset-code", (OtpVerifyRequest req) =>
        {
            if (!SecurityHelper.IsValidEmail(req.Email) || string.IsNullOrWhiteSpace(req.Code))
            {
                return Results.BadRequest(new { success = false, message = "Valid email and verification code are required." });
            }

            string email = req.Email.Trim().ToLower();
            string code = req.Code.Trim();
            if (!db.IsCodeValid(email, code, "reset"))
            {
                return Results.BadRequest(new { success = false, message = "Invalid or expired verification code." });
            }

            return Results.Ok(new { success = true, message = "Code verified successfully." });
        }).RequireRateLimiting("auth");

        // איפוס סיסמה שלב 3 שמירת סיסמה חדשה עם חובת קוד אימות תקין
        app.MapPost("/api/auth/reset-password", (ResetWithOtpRequest req) =>
        {
            if (!SecurityHelper.IsValidEmail(req.Email) || string.IsNullOrWhiteSpace(req.Code))
            {
                return Results.BadRequest(new { success = false, message = "Valid email and verification code are required." });
            }

            if (!SecurityHelper.IsValidPassword(req.NewPassword))
            {
                return Results.BadRequest(new { success = false, message = "Password must be at least 8 characters with letters and digits or symbols." });
            }

            string email = req.Email.Trim().ToLower();
            if (!db.ConsumeCode(email, req.Code.Trim(), "reset"))
            {
                return Results.BadRequest(new { success = false, message = "Invalid or expired verification code." });
            }

            string newHash = SecurityHelper.HashPassword(req.NewPassword);
            db.UpdatePassword(email, newHash);
            sessionManager.RevokeByEmail(email);
            return Results.Ok(new { success = true, message = "Password updated successfully. You can now log in." });
        }).RequireRateLimiting("auth");

        // שליחה חוזרת של קוד אימות למטרות מורשות בלבד
        app.MapPost("/api/auth/resend-code", (ResendRequest req) =>
        {
            if (!SecurityHelper.IsValidEmail(req.Email))
            {
                return Results.BadRequest(new { success = false, message = "Valid email address is required." });
            }

            string email = req.Email.Trim().ToLower();
            string purpose = (req.Purpose ?? "").Trim().ToLower();
            if (purpose != "register" && purpose != "reset" && purpose != "login")
            {
                return Results.BadRequest(new { success = false, message = "Invalid verification purpose." });
            }

            bool exists = db.UserExists(email);
            if ((purpose == "register" && !exists) || ((purpose == "reset" || purpose == "login") && exists))
            {
                if (!db.CanSendOtp(email, purpose, out string resendErr))
                {
                    return Results.Json(new { success = false, message = resendErr }, statusCode: 429);
                }
                string code = SecurityHelper.GenerateOtpCode();
                db.SaveVerificationCode(email, code, purpose);
                string actionLabel = purpose == "register" ? "Account Registration" : (purpose == "reset" ? "Password Reset" : "Two-Factor Login");
                bool sent = emailSender.SendCode(email, "New Verification Code", code, actionLabel);
                if (!sent)
                {
                    return Results.Json(new { success = false, message = "Failed to send verification email. Please try again later." }, statusCode: 500);
                }
            }

            return Results.Ok(new { success = true, email = email, message = "Verification code sent if eligible." });
        }).RequireRateLimiting("auth");
    }
}
