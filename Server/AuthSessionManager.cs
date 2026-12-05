using System.Collections.Concurrent;

namespace ShadowNet.Server;

// רשומת פרטי סשן של משתמש מחובר כולל תפקיד ומצב פתיחת הצאט
public record SessionInfo(int UserId, string Email, string Username, string FullName, string Role, DateTime ExpiresAt, bool ChatUnlocked);

// מחלקה לניהול סשנים נעילות והתחברות כפולה בצורה מונחית עצמים
public class AuthSessionManager
{
    private readonly ConcurrentDictionary<string, SessionInfo> _activeSessions = new();
    private readonly ConcurrentDictionary<string, string> _emailToActiveToken = new();
    private readonly ConcurrentDictionary<string, (int Failures, DateTime LockedUntil)> _failedAttempts = new();
    private readonly Thread _cleanupThread;
    private volatile bool _running = true;

    public AuthSessionManager()
    {
        // הפעלת תהליכון רקע ייעודי לניקוי סשנים שפג תוקפם
        _cleanupThread = new Thread(CleanupLoop)
        {
            IsBackground = true,
            Name = "ShadowNet-SessionCleanup"
        };
        _cleanupThread.Start();
    }

    // יצירת סשן חדש וביטול אוטומטי של התחברות כפולה מאותו חשבון
    public (string Token, SessionInfo Session) CreateSession(int userId, string email, string username, string fullName, string role = "user", bool chatUnlocked = false)
    {
        string normalized = email.Trim().ToLowerInvariant();

        // ביטול סשן קודם אם המשתמש היה מחובר ממכשיר או דפדפן אחר
        if (_emailToActiveToken.TryGetValue(normalized, out string? oldToken))
        {
            _activeSessions.TryRemove(oldToken, out _);
        }

        string newToken = SecurityHelper.GenerateSessionToken();
        var session = new SessionInfo(userId, email, username, fullName, role, DateTime.UtcNow.AddHours(12), chatUnlocked);
        _activeSessions[newToken] = session;
        _emailToActiveToken[normalized] = newToken;
        return (newToken, session);
    }

    // שליפת סשן תקף מתוך עוגיית הדפדפן
    public SessionInfo? GetSession(HttpContext ctx)
    {
        if (!ctx.Request.Cookies.TryGetValue("shadownet_session", out string? token) || string.IsNullOrEmpty(token))
        {
            return null;
        }

        if (_activeSessions.TryGetValue(token, out SessionInfo? session))
        {
            if (session.ExpiresAt > DateTime.UtcNow)
            {
                return session;
            }
            _activeSessions.TryRemove(token, out _);
        }
        return null;
    }

    // אישור פתיחת הצאט בסשן הפעיל לאחר אימות 6 הספרות
    public void UnlockChat(HttpContext ctx)
    {
        if (ctx.Request.Cookies.TryGetValue("shadownet_session", out string? token)
            && !string.IsNullOrEmpty(token)
            && _activeSessions.TryGetValue(token, out SessionInfo? session))
        {
            _activeSessions[token] = session with { ChatUnlocked = true };
        }
    }

    // התנתקות ומחיקת הסשן מהזיכרון
    public void RemoveFromContext(HttpContext ctx)
    {
        if (ctx.Request.Cookies.TryGetValue("shadownet_session", out string? token) && !string.IsNullOrEmpty(token))
        {
            if (_activeSessions.TryRemove(token, out SessionInfo? removed))
            {
                _emailToActiveToken.TryRemove(removed.Email.Trim().ToLowerInvariant(), out _);
            }
        }
    }

    // ביטול כל הסשנים של משתמש לפי כתובת אימייל
    public void RevokeByEmail(string email)
    {
        string normalized = email.Trim().ToLowerInvariant();
        if (_emailToActiveToken.TryRemove(normalized, out string? token))
        {
            _activeSessions.TryRemove(token, out _);
        }
    }

    // בדיקה האם למשתמש מסוים יש כרגע סשן פעיל במערכת
    public bool IsUserOnline(int userId)
    {
        DateTime now = DateTime.UtcNow;
        return _activeSessions.Values.Any(s => s.UserId == userId && s.ExpiresAt > now);
    }

    // החזרת אוסף המזהים של כל המשתמשים שמחוברים כרגע
    public HashSet<int> GetOnlineUserIds()
    {
        DateTime now = DateTime.UtcNow;
        var ids = new HashSet<int>();
        foreach (SessionInfo s in _activeSessions.Values)
        {
            if (s.ExpiresAt > now)
            {
                ids.Add(s.UserId);
            }
        }
        return ids;
    }

    private static string BuildAttemptKey(string email, string ip)
        => $"{email.Trim().ToLowerInvariant()}|{(string.IsNullOrWhiteSpace(ip) ? "unknown" : ip.Trim())}";

    // בדיקת נעילת חשבון זמנית לפי אימייל וכתובת IP אחרי ריבוי ניסיונות כושלים
    public bool IsLockedOut(string email, out int waitSeconds, string ip = "")
    {
        waitSeconds = 0;
        string key = BuildAttemptKey(email, ip);
        DateTime now = DateTime.UtcNow;
        if (_failedAttempts.TryGetValue(key, out var state) && state.LockedUntil > now)
        {
            waitSeconds = Math.Max(1, (int)(state.LockedUntil - now).TotalSeconds);
            return true;
        }
        return false;
    }

    // תיעוד כישלון התחברות ונעילה אחרי 5 ניסיונות בלי לאפס נעילה פעילה
    public void RecordFailure(string email, string ip = "")
    {
        string key = BuildAttemptKey(email, ip);
        DateTime now = DateTime.UtcNow;
        _failedAttempts.AddOrUpdate(key,
            _ => (1, DateTime.MinValue),
            (_, prev) =>
            {
                if (prev.LockedUntil > now)
                {
                    return prev;
                }
                int next = prev.Failures + 1;
                DateTime lockUntil = next >= 5 ? now.AddMinutes(5) : DateTime.MinValue;
                return (next >= 5 ? 0 : next, lockUntil);
            });
    }

    // ניקוי מונה הכישלונות לאחר התחברות תקינה
    public void ClearFailures(string email, string ip = "")
    {
        _failedAttempts.TryRemove(BuildAttemptKey(email, ip), out _);
    }

    // לולאת רקע שמנקה סשנים ונעילות שפגו כל דקה
    private void CleanupLoop()
    {
        while (_running)
        {
            try
            {
                Thread.Sleep(60000);
                DateTime now = DateTime.UtcNow;
                foreach (var kv in _activeSessions)
                {
                    if (kv.Value.ExpiresAt <= now)
                    {
                        _activeSessions.TryRemove(kv.Key, out _);
                    }
                }
                foreach (var kv in _failedAttempts)
                {
                    if (kv.Value.LockedUntil != DateTime.MinValue && kv.Value.LockedUntil <= now)
                    {
                        _failedAttempts.TryRemove(kv.Key, out _);
                    }
                }
            }
            catch
            {
                // התעלמות משגיאה רגעית בלולאת הניקוי
            }
        }
    }
}
