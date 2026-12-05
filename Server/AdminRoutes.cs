namespace ShadowNet.Server;

// מחלקה לניהול נקודות הקצה של פאנל הניהול ובדיקת תקינות השרת
public static class AdminRoutes
{
    public static void Map(
        WebApplication app,
        DatabaseHelper db,
        AuthSessionManager sessionManager,
        TacticalTcpService tcpService)
    {
        bool IsAdminSession(HttpContext ctx)
        {
            SessionInfo? session = sessionManager.GetSession(ctx);
            return session != null && string.Equals(session.Role, "admin", StringComparison.OrdinalIgnoreCase);
        }

        // בדיקת תקינות השרת
        app.MapGet("/api/health", () =>
        {
            return Results.Ok(new { status = "online", project = "ShadowNet" });
        });

        // נקודת קצה לבדיקת מצב שרת הסוקטים החי
        app.MapGet("/api/socket/status", () => Results.Ok(new
        {
            port = 5057,
            activeClients = tcpService.ConnectedClients,
            relayedPackets = tcpService.RelayedPackets,
            protocol = "TCP + ECDH + AES-256-GCM + HKDF"
        }));

        // שליפת כל המשתמשים למנהל המערכת בלבד
        app.MapGet("/api/users", (HttpContext ctx) =>
        {
            if (!IsAdminSession(ctx))
            {
                return Results.Json(new { success = false, message = "Admin access required." }, statusCode: 403);
            }

            var usersList = db.GetAllUsers();
            return Results.Ok(usersList);
        });

        // מחיקת משתמש לפי מזהה למנהל המערכת בלבד
        app.MapDelete("/api/users/{id:int}", (int id, HttpContext ctx) =>
        {
            if (!IsAdminSession(ctx))
            {
                return Results.Json(new { success = false, message = "Admin access required." }, statusCode: 403);
            }

            SessionInfo? adminSession = sessionManager.GetSession(ctx);
            if (adminSession != null && adminSession.UserId == id)
            {
                return Results.BadRequest(new { success = false, message = "Cannot delete active admin account." });
            }

            string? deletedEmail = db.GetUserEmailById(id);
            db.DeleteUser(id);
            if (!string.IsNullOrWhiteSpace(deletedEmail))
            {
                sessionManager.RevokeByEmail(deletedEmail);
            }
            return Results.Ok(new { success = true, message = "User deleted successfully." });
        });

        // עדכון שם מלא וכינוי של משתמש למנהל המערכת בלבד
        app.MapPut("/api/users/{id:int}", (int id, UpdateUserNameRequest req, HttpContext ctx) =>
        {
            if (!IsAdminSession(ctx))
            {
                return Results.Json(new { success = false, message = "Admin access required." }, statusCode: 403);
            }

            string fullName = (req.FullName ?? "").Trim();
            string username = (req.Username ?? "").Trim();

            if (!SecurityHelper.IsValidDisplayName(fullName) || !SecurityHelper.IsValidDisplayName(username))
            {
                return Results.BadRequest(new { success = false, message = "Names must be 2 to 50 valid characters." });
            }

            bool updated = db.UpdateUserNames(id, fullName, username);
            if (!updated)
            {
                return Results.NotFound(new { success = false, message = "User not found." });
            }

            return Results.Ok(new { success = true, message = "User updated successfully." });
        });
    }
}
