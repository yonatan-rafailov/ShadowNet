using Npgsql; // ספריית החיבור הרשמית של .NET למסד נתונים PostgreSQL

namespace ShadowNet.Server;

// =============================================================================
// מחלקת עזר למסד הנתונים (DatabaseHelper)
// מחלקה זו מרכזת את כל הפקודות והשאילתות מול מסד הנתונים PostgreSQL
// =============================================================================
public class DatabaseHelper : IDataRepository
{
    // מחרוזת החיבור למסד הנתונים (כוללת שרת, משתמש, סיסמה ושם המסד)
    private readonly string _connectionString;

    // בנאי (Constructor) שמקבל את מחרוזת החיבור ושומר אותה
    public DatabaseHelper(string connectionString)
    {
        _connectionString = connectionString;
    }

    // פונקציה פנימית שמייצרת חיבור חדש למסד
    private NpgsqlConnection GetConnection() => new NpgsqlConnection(_connectionString);

    // =========================================================================
    // 1. אתחול הטבלאות במסד הנתונים בעליית השרת
    // =========================================================================
    public void InitializeTables()
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        conn.Open();

        // שאילתה ליצירת טבלת משתמשים וטבלת קודי אימות אם הן אינן קיימות
        string sql = @"
            CREATE TABLE IF NOT EXISTS users (
                id SERIAL PRIMARY KEY,
                email VARCHAR(100) UNIQUE NOT NULL,
                password_hash VARCHAR(256) NOT NULL,
                username VARCHAR(50),
                full_name VARCHAR(100),
                is_verified BOOLEAN DEFAULT TRUE,
                last_login TIMESTAMP,
                created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP
            );

            CREATE TABLE IF NOT EXISTS verification_codes (
                id SERIAL PRIMARY KEY,
                email VARCHAR(100) NOT NULL,
                code VARCHAR(10) NOT NULL,
                purpose VARCHAR(30) NOT NULL,
                payload TEXT,
                attempts INT DEFAULT 0,
                created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
                expires_at TIMESTAMP NOT NULL,
                is_used BOOLEAN DEFAULT FALSE
            );

            ALTER TABLE verification_codes ADD COLUMN IF NOT EXISTS attempts INT DEFAULT 0;

            CREATE TABLE IF NOT EXISTS messages (
                id SERIAL PRIMARY KEY,
                sender_id INT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                receiver_id INT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                encrypted_content TEXT NOT NULL,
                is_read BOOLEAN DEFAULT FALSE,
                burn_after_read BOOLEAN DEFAULT FALSE,
                expires_at TIMESTAMP NULL,
                created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP
            );

            CREATE TABLE IF NOT EXISTS user_favorites (
                user_id INT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                contact_id INT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                PRIMARY KEY (user_id, contact_id)
            );

            ALTER TABLE messages ADD COLUMN IF NOT EXISTS reply_preview TEXT DEFAULT '';

            CREATE TABLE IF NOT EXISTS message_reactions (
                message_id INT NOT NULL REFERENCES messages(id) ON DELETE CASCADE,
                user_id INT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                emoji VARCHAR(16) NOT NULL,
                PRIMARY KEY (message_id, user_id)
            );

            ALTER TABLE verification_codes ALTER COLUMN code TYPE VARCHAR(64);
            ALTER TABLE users ADD COLUMN IF NOT EXISTS role VARCHAR(20) NOT NULL DEFAULT 'user';
            DO $$ BEGIN
                CREATE UNIQUE INDEX IF NOT EXISTS idx_users_username_lower ON users (LOWER(username));
            EXCEPTION WHEN unique_violation THEN NULL;
            END $$;
        ";

        // הרצת השאילתה ב-PostgreSQL
        using var cmd = new NpgsqlCommand(sql, conn);
        cmd.ExecuteNonQuery();

        // קידום כתובת מנהל ממשתנה סביבה אם הוגדרה בלי לשמור אימייל קשיח בקוד
        string? adminEmailEnv = Environment.GetEnvironmentVariable("SHADOWNET_ADMIN_EMAIL");
        if (!string.IsNullOrWhiteSpace(adminEmailEnv))
        {
            using var adminCmd = new NpgsqlCommand("UPDATE users SET role = 'admin' WHERE LOWER(email) = LOWER(@email)", conn);
            adminCmd.Parameters.AddWithValue("@email", adminEmailEnv.Trim());
            adminCmd.ExecuteNonQuery();
        }

        Console.WriteLine("[ShadowNet Server] Database tables ready.");
    }

    // =========================================================================
    // 2. בדיקה האם כתובת אימייל כבר קיימת במסד הנתונים
    // =========================================================================
    public bool UserExists(string email)
    {
        using var conn = GetConnection();
        conn.Open();

        string sql = "SELECT id FROM users WHERE email = @email";
        using var cmd = new NpgsqlCommand(sql, conn);
        // שימוש בפרמטר מאובטח למניעת הזרקות SQL
        cmd.Parameters.AddWithValue("@email", email);

        using var reader = cmd.ExecuteReader();
        // אם הצליח לקרוא שורה, סימן שהמשתמש קיים
        return reader.Read();
    }

    // =========================================================================
    // 3. הוספת משתמש חדש לטבלה
    // =========================================================================
    public void CreateUser(string email, string passwordHash, string username, string fullName)
    {
        // פתיחת חיבור חדש ומאובטח למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור בפועל
        conn.Open();

        // שאילתה להוספת שורה חדשה עם פרמטרים מבודדים למניעת הזרקת קוד
        string sql = @"INSERT INTO users (email, password_hash, username, full_name, is_verified, last_login) 
                       VALUES (@email, @password_hash, @username, @full_name, TRUE, CURRENT_TIMESTAMP)";

        // יצירת פקודת ההרצה של השאילתה מול החיבור הפתוח
        using var cmd = new NpgsqlCommand(sql, conn);
        // העברת כתובת האימייל בצורה מאובטחת
        cmd.Parameters.AddWithValue("@email", email);
        // העברת הסיסמה המוצפנת
        cmd.Parameters.AddWithValue("@password_hash", passwordHash);
        // העברת שם המשתמש
        cmd.Parameters.AddWithValue("@username", username);
        // העברת השם המלא של המשתמש
        cmd.Parameters.AddWithValue("@full_name", fullName);

        // הרצת פקודת ההוספה במסד הנתונים
        cmd.ExecuteNonQuery();
    }

    // =========================================================================
    // 4. שליפת משתמש לפי אימייל עבור התחברות
    // =========================================================================
    public UserRecord? GetUserByEmail(string email)
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת ערוץ התקשורת
        conn.Open();

        // שאילתה לשליפת פרטי המשתמש כולל תפקיד לפי האימייל שלו
        string sql = "SELECT id, email, password_hash, username, full_name, COALESCE(role, 'user') AS role FROM users WHERE email = @email";
        // יצירת פקודת השאילתה
        using var cmd = new NpgsqlCommand(sql, conn);
        // העברת האימייל כפרמטר מאובטח
        cmd.Parameters.AddWithValue("@email", email);

        // הרצת השאילתה וקבלת קורא נתונים
        using var reader = cmd.ExecuteReader();
        // אם נמצאה שורה תואמת במסד הנתונים
        if (reader.Read())
        {
            // יצירת אובייקט משתמש עם הנתונים שנשלפו והחזרתו
            return new UserRecord
            {
                // המרת המספר המזהה
                Id = Convert.ToInt32(reader["id"]),
                // חילוץ האימייל
                Email = reader["email"].ToString()!,
                // חילוץ הסיסמה המוצפנת
                PasswordHash = reader["password_hash"].ToString()!,
                // חילוץ שם המשתמש או ברירת מחדל
                Username = reader["username"]?.ToString() ?? email.Split('@')[0],
                // חילוץ השם המלא
                FullName = reader["full_name"]?.ToString() ?? "",
                // חילוץ תפקיד המשתמש מתוך מסד הנתונים
                Role = reader["role"]?.ToString() ?? "user"
            };
        }

        // אם המשתמש לא נמצא כלל במסד הנתונים
        return null;
    }

    // =========================================================================
    // 5. עדכון זמן כניסה אחרון למערכת
    // =========================================================================
    public void UpdateLastLogin(int userId)
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // שאילתה לעדכון שעת ההתחברות לשעה הנוכחית לפי מספר המשתמש
        string sql = "UPDATE users SET last_login = CURRENT_TIMESTAMP WHERE id = @id";
        // יצירת אובייקט הפקודה
        using var cmd = new NpgsqlCommand(sql, conn);
        // העברת מספר הזיהוי של המשתמש כפרמטר מאובטח
        cmd.Parameters.AddWithValue("@id", userId);
        // הרצת העדכון במסד
        cmd.ExecuteNonQuery();
    }

    // =========================================================================
    // 6. עדכון סיסמה חדשה למשתמש בעת איפוס סיסמה
    // =========================================================================
    public void UpdatePassword(string email, string newHash)
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // שאילתה לעדכון הסיסמה המוצפנת החדשה
        string sql = "UPDATE users SET password_hash = @newHash WHERE email = @email";
        // יצירת הפקודה
        using var cmd = new NpgsqlCommand(sql, conn);
        // העברת כתובת האימייל
        cmd.Parameters.AddWithValue("@email", email);
        // העברת ההאש המוצפן של הסיסמה החדשה
        cmd.Parameters.AddWithValue("@newHash", newHash);
        // הרצת פקודת העדכון
        cmd.ExecuteNonQuery();
    }

    // =========================================================================
    // 7. שמירת קוד אימות חדש עם תוקף ל-5 דקות ובדיקת קירור של 60 שניות ומכסה שעתית
    // =========================================================================
    public bool CanSendOtp(string email, string purpose, out string errorMessage)
    {
        errorMessage = "";
        using var conn = GetConnection();
        conn.Open();

        string recentSql = @"SELECT COUNT(*) FROM verification_codes
                             WHERE email = @email AND purpose = @purpose
                               AND expires_at > CURRENT_TIMESTAMP + INTERVAL '4 minutes'";
        using (var recentCmd = new NpgsqlCommand(recentSql, conn))
        {
            recentCmd.Parameters.AddWithValue("@email", email);
            recentCmd.Parameters.AddWithValue("@purpose", purpose);
            if (Convert.ToInt32(recentCmd.ExecuteScalar()) > 0)
            {
                errorMessage = "Please wait 60 seconds before requesting another code.";
                return false;
            }
        }

        string hourlySql = @"SELECT COUNT(*) FROM verification_codes
                             WHERE email = @email
                               AND expires_at > CURRENT_TIMESTAMP - INTERVAL '55 minutes'";
        using (var hourlyCmd = new NpgsqlCommand(hourlySql, conn))
        {
            hourlyCmd.Parameters.AddWithValue("@email", email);
            if (Convert.ToInt32(hourlyCmd.ExecuteScalar()) >= 5)
            {
                errorMessage = "Hourly verification code limit reached. Please try again later.";
                return false;
            }
        }

        return true;
    }

    public void SaveVerificationCode(string email, string code, string purpose)
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת ערוץ התקשורת
        conn.Open();

        // ביטול ופסילת קודים ישנים שלא נוצלו עבור אותו אימייל כדי למנוע כפילויות
        string cancelSql = "UPDATE verification_codes SET is_used = TRUE WHERE email = @email AND purpose = @purpose AND is_used = FALSE";
        using (var cancelCmd = new NpgsqlCommand(cancelSql, conn))
        {
            // העברת האימייל כפרמטר
            cancelCmd.Parameters.AddWithValue("@email", email);
            // העברת מטרת הקוד כפרמטר
            cancelCmd.Parameters.AddWithValue("@purpose", purpose);
            // ביצוע הפסילה בפועל
            cancelCmd.ExecuteNonQuery();
        }

        // הכנסת הקוד החדש עם תוקף מדויק ל-5 דקות מהרגע הנוכחי
        string insertSql = @"INSERT INTO verification_codes (email, code, purpose, expires_at) 
                             VALUES (@email, @code, @purpose, CURRENT_TIMESTAMP + INTERVAL '5 minutes')";
        using (var insertCmd = new NpgsqlCommand(insertSql, conn))
        {
            // העברת האימייל
            insertCmd.Parameters.AddWithValue("@email", email);
            // שמירת גיבוב קוד האימות ב-SHA-256 במקום טקסט גלוי במסד
            insertCmd.Parameters.AddWithValue("@code", SecurityHelper.HashOtp(code));
            // העברת מטרת הקוד
            insertCmd.Parameters.AddWithValue("@purpose", purpose);
            // הרצת השאילתה ושמירת הקוד בטבלה
            insertCmd.ExecuteNonQuery();
        }
    }

    // =========================================================================
    // 8. בדיקה אטומית האם קוד אימות תקין ונמצא בתוקף עם הגנה מניחושים
    // =========================================================================
    public bool IsCodeValid(string email, string code, string purpose)
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // בדיקה אטומית מול המסד האם הרשומה הפעילה האחרונה תואמת לקוד
        string checkSql = @"SELECT 1 FROM verification_codes
                            WHERE id = (
                                SELECT id FROM verification_codes
                                WHERE email = @email AND purpose = @purpose
                                  AND is_used = FALSE AND expires_at > CURRENT_TIMESTAMP AND attempts < 3
                                ORDER BY id DESC LIMIT 1
                            ) AND code = @code";

        // יצירת פקודת הבדיקה
        using (var cmd = new NpgsqlCommand(checkSql, conn))
        {
            // העברת האימייל לבדיקה
            cmd.Parameters.AddWithValue("@email", email);
            // העברת מטרת הקוד לבדיקה
            cmd.Parameters.AddWithValue("@purpose", purpose);
            // העברת הקוד שהוקלד
            cmd.Parameters.AddWithValue("@code", code);
            // אם נמצאה התאמה מלאה מחזירים אמת
            if (cmd.ExecuteScalar() != null)
            {
                // הקוד תקין ופעיל
                return true;
            }
        }

        // אם הקוד שגוי מגדילים מונה ניסיונות בפקודה אחת אטומית ופוסלים בחמישי
        string failSql = @"UPDATE verification_codes
                           SET attempts = attempts + 1,
                               is_used = CASE WHEN attempts + 1 >= 3 THEN TRUE ELSE FALSE END
                           WHERE id = (
                               SELECT id FROM verification_codes
                               WHERE email = @email AND purpose = @purpose
                                 AND is_used = FALSE AND expires_at > CURRENT_TIMESTAMP
                               ORDER BY id DESC LIMIT 1
                           )";
        // יצירת פקודת העדכון
        using var failCmd = new NpgsqlCommand(failSql, conn);
        // העברת האימייל
        failCmd.Parameters.AddWithValue("@email", email);
        // העברת המטרה
        failCmd.Parameters.AddWithValue("@purpose", purpose);
        // הרצת העדכון במסד
        failCmd.ExecuteNonQuery();
        // החזרת שקר כי הקוד שגוי או פג
        return false;
    }

    // =========================================================================
    // 9. בדיקה ופסילה אטומית של קוד אימות כולל החזרת כמות ניסיונות שנותרו
    // =========================================================================
    public bool ConsumeCode(string email, string code, string purpose)
    {
        // הפעלת הפונקציה המורחבת והחזרת הצלחה או כישלון
        return ConsumeCodeWithAttempts(email, code, purpose).Success;
    }

    // פונקציה שמאמתת קוד אימות או מגדילה מונה ניסיונות ומחזירה כמה נשארו
    public (bool Success, int AttemptsLeft) ConsumeCodeWithAttempts(string email, string code, string purpose)
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // פקודה אטומית אחת שמוודאת שהקוד תקין ומסמנת אותו כמשומש בו זמנית
        string consumeSql = @"UPDATE verification_codes
                              SET is_used = TRUE
                              WHERE id = (
                                  SELECT id FROM verification_codes
                                  WHERE email = @email AND purpose = @purpose
                                    AND is_used = FALSE AND expires_at > CURRENT_TIMESTAMP AND COALESCE(attempts, 0) < 3
                                  ORDER BY id DESC LIMIT 1
                              ) AND code = @code AND is_used = FALSE";

        // יצירת פקודת הפסילה האטומית
        using (var cmd = new NpgsqlCommand(consumeSql, conn))
        {
            // העברת האימייל
            cmd.Parameters.AddWithValue("@email", email);
            // העברת המטרה
            cmd.Parameters.AddWithValue("@purpose", purpose);
            // העברת גיבוב הקוד להשוואה מאובטחת מול המסד
            cmd.Parameters.AddWithValue("@code", SecurityHelper.HashOtp(code));

            // רק הבקשה הראשונה שמעדכנת שורה אחת תצליח
            if (cmd.ExecuteNonQuery() == 1)
            {
                // החזרת הצלחה מלאה
                return (true, 3);
            }
        }

        // אם הקוד שגוי מגדילים מונה ניסיונות בפקודה אחת ופוסלים בניסיון השלישי
        string failSql = @"UPDATE verification_codes
                           SET attempts = COALESCE(attempts, 0) + 1,
                               is_used = CASE WHEN COALESCE(attempts, 0) + 1 >= 3 THEN TRUE ELSE FALSE END
                           WHERE id = (
                               SELECT id FROM verification_codes
                               WHERE email = @email AND purpose = @purpose
                                 AND is_used = FALSE AND expires_at > CURRENT_TIMESTAMP
                               ORDER BY id DESC LIMIT 1
                           )
                           RETURNING attempts";
        // יצירת פקודת העדכון
        using var failCmd = new NpgsqlCommand(failSql, conn);
        // העברת האימייל
        failCmd.Parameters.AddWithValue("@email", email);
        // העברת המטרה
        failCmd.Parameters.AddWithValue("@purpose", purpose);
        // קריאת מספר הניסיונות העדכני מתוך המסד
        object? res = failCmd.ExecuteScalar();
        // אם לא נמצא קוד פעיל מחזירים אפס ניסיונות
        if (res == null || res == DBNull.Value)
        {
            // הקוד נעול או פג תוקף
            return (false, 0);
        }

        // חישוב כמות הניסיונות שנותרו מתוך שלושה
        int attemptsUsed = Convert.ToInt32(res);
        // החזרת כישלון עם מספר הניסיונות שנשארו
        return (false, Math.Max(0, 3 - attemptsUsed));
    }

    // =========================================================================
    // 10. שליפת אימייל משתמש לפי מזהה לצורך ביטול סשנים במחיקה
    // =========================================================================
    public string? GetUserEmailById(int id)
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // שאילתה לשליפת האימייל של המשתמש לפי מזהה
        string sql = "SELECT email FROM users WHERE id = @id";
        // יצירת הפקודה
        using var cmd = new NpgsqlCommand(sql, conn);
        // העברת המזהה כפרמטר
        cmd.Parameters.AddWithValue("@id", id);
        // החזרת האימייל או ריק אם לא נמצא
        return cmd.ExecuteScalar()?.ToString();
    }

    // =========================================================================
    // 10ב. עדכון שם מלא ושם משתמש ממסך הניהול
    // =========================================================================
    public bool UpdateUserNames(int id, string fullName, string username)
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // שאילתה פרמטרית לעדכון השם המלא והכינוי לפי מזהה
        string sql = "UPDATE users SET full_name = @fullName, username = @username WHERE id = @id";
        // יצירת פקודת העדכון
        using var cmd = new NpgsqlCommand(sql, conn);
        // העברת השם המלא כפרמטר בטוח
        cmd.Parameters.AddWithValue("@fullName", fullName);
        // העברת שם המשתמש כפרמטר בטוח
        cmd.Parameters.AddWithValue("@username", username);
        // העברת מזהה המשתמש
        cmd.Parameters.AddWithValue("@id", id);
        // החזרת אמת אם עודכנה שורה אחת בדיוק
        return cmd.ExecuteNonQuery() == 1;
    }

    // =========================================================================
    // 10. מחיקת משתמש לפי מזהה עבור פאנל הניהול
    // =========================================================================
    public void DeleteUser(int id)
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // שאילתה למחיקת רשומת המשתמש מטבלת המשתמשים
        string sql = "DELETE FROM users WHERE id = @id";
        // יצירת פקודת המחיקה
        using var cmd = new NpgsqlCommand(sql, conn);
        // העברת מספר הזיהוי כפרמטר מאובטח
        cmd.Parameters.AddWithValue("@id", id);
        // הרצת פקודת המחיקה
        cmd.ExecuteNonQuery();
    }

    // =========================================================================
    // 11. שליפת כל המשתמשים לטבלת הניהול של האדמין ללא חשיפת סיסמאות
    // =========================================================================
    public List<object> GetAllUsers()
    {
        // יצירת רשימה ריקה שתחזיק את כל המשתמשים
        var list = new List<object>();
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // שאילתה לשליפת המשתמשים בלי עמודת הסיסמה המוצפנת
        string sql = "SELECT id, email, username, full_name, is_verified, last_login, created_at FROM users ORDER BY id ASC";
        // יצירת פקודת השליפה
        using var cmd = new NpgsqlCommand(sql, conn);
        // הרצת הקורא לקבלת כל השורות
        using var reader = cmd.ExecuteReader();

        // מעבר שורה אחר שורה על כל המשתמשים שנמצאו
        while (reader.Read())
        {
            // בדיקה וטיפול בערכי זמן ריקים
            var lastLoginVal = reader["last_login"] == DBNull.Value ? null : reader["last_login"].ToString();
            var createdAtVal = reader["created_at"] == DBNull.Value ? null : reader["created_at"].ToString();

            // הוספת אובייקט משתמש מעוצב לתוך הרשימה בלי לחשוף סיסמה
            list.Add(new
            {
                // מספר מזהה
                id = Convert.ToInt32(reader["id"]),
                // כתובת אימייל
                email = reader["email"]?.ToString() ?? "",
                // חיווי מוסתר במקום לחשוף את הגיבוב האמיתי
                password_hash = "Protected (PBKDF2)",
                passwordHash = "Protected (PBKDF2)",
                // שם משתמש
                username = reader["username"]?.ToString() ?? "",
                // שם מלא
                full_name = reader["full_name"]?.ToString() ?? "",
                // האם המשתמש מאומת
                is_verified = reader["is_verified"] != DBNull.Value && Convert.ToBoolean(reader["is_verified"]),
                // שעת התחברות אחרונה
                last_login = lastLoginVal,
                lastLogin = lastLoginVal,
                // שעת יצירת החשבון
                created_at = createdAtVal,
                createdAt = createdAtVal,
                // האם המשתמש מחובר
                is_online = lastLoginVal != null
            });
        }

        // החזרת רשימת כל המשתמשים
        return list;
    }

    // =========================================================================
    // 12. שליפת אנשי קשר לצאט למשתמשים מחוברים בלי לחשוף אימיילים וסיסמאות
    // =========================================================================
    public List<object> GetChatContacts(string currentEmail, int currentUserId = 0, HashSet<int>? onlineUserIds = null)
    {
        // יצירת רשימה ריקה לאנשי הקשר
        var list = new List<object>();
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // שאילתה לשליפת אנשי קשר עם מונה הודעות שלא נקראו וסטטוס מועדפים
        string sql = @"
            SELECT u.id, u.username, u.full_name, u.is_verified,
                   (SELECT COUNT(*) FROM messages m WHERE m.sender_id = u.id AND m.receiver_id = @uid AND m.is_read = FALSE) AS unread_count,
                   EXISTS(SELECT 1 FROM user_favorites f WHERE f.user_id = @uid AND f.contact_id = u.id) AS is_favorite
            FROM users u
            WHERE u.email <> @email
            ORDER BY u.id ASC";
        // יצירת פקודת השאילתה
        using var cmd = new NpgsqlCommand(sql, conn);
        // העברת האימייל והמזהה לפרמטרים מבודדים
        cmd.Parameters.AddWithValue("@email", currentEmail);
        cmd.Parameters.AddWithValue("@uid", currentUserId);
        // הרצת הקורא לקבלת הנתונים
        using var reader = cmd.ExecuteReader();

        // מעבר על כל אנשי הקשר
        while (reader.Read())
        {
            // קריאת מזהה איש הקשר
            int id = Convert.ToInt32(reader["id"]);
            // קריאת כינוי המשתמש
            string username = reader["username"]?.ToString() ?? "";
            // קריאת השם המלא
            string fullName = reader["full_name"]?.ToString() ?? "";
            // קביעת שם תצוגה נקי
            string displayName = string.IsNullOrWhiteSpace(username) ? fullName : username;

            // הוספת איש הקשר לרשימה בלי מידע רגיש
            list.Add(new
            {
                // מזהה איש הקשר לשליחת הודעות
                id = id,
                // מפתח מזהה פנימי
                key = $"user_{id}",
                // שם תצוגה
                name = string.IsNullOrWhiteSpace(displayName) ? $"User {id}" : displayName,
                // האם המשתמש מאומת
                is_verified = reader["is_verified"] != DBNull.Value && Convert.ToBoolean(reader["is_verified"]),
                // כמות הודעות שלא נקראו
                unreadCount = reader["unread_count"] != DBNull.Value ? Convert.ToInt32(reader["unread_count"]) : 0,
                // האם איש הקשר מסומן כמועדף
                isFavorite = reader["is_favorite"] != DBNull.Value && Convert.ToBoolean(reader["is_favorite"]),
                // האם איש הקשר מחובר כרגע במערכת לפי סשן פעיל
                isOnline = onlineUserIds != null && onlineUserIds.Contains(id)
            });
        }

        // החזרת רשימת אנשי הקשר
        return list;
    }

    // סימון או הסרה של איש קשר מרשימת המועדפים
    public bool ToggleFavorite(int userId, int contactId)
    {
        using var conn = GetConnection();
        conn.Open();

        string checkSql = "SELECT COUNT(*) FROM user_favorites WHERE user_id = @uid AND contact_id = @cid";
        using var checkCmd = new NpgsqlCommand(checkSql, conn);
        checkCmd.Parameters.AddWithValue("@uid", userId);
        checkCmd.Parameters.AddWithValue("@cid", contactId);
        bool exists = Convert.ToInt32(checkCmd.ExecuteScalar()) > 0;

        if (exists)
        {
            string delSql = "DELETE FROM user_favorites WHERE user_id = @uid AND contact_id = @cid";
            using var delCmd = new NpgsqlCommand(delSql, conn);
            delCmd.Parameters.AddWithValue("@uid", userId);
            delCmd.Parameters.AddWithValue("@cid", contactId);
            delCmd.ExecuteNonQuery();
            return false;
        }
        else
        {
            string insSql = "INSERT INTO user_favorites (user_id, contact_id) VALUES (@uid, @cid) ON CONFLICT DO NOTHING";
            using var insCmd = new NpgsqlCommand(insSql, conn);
            insCmd.Parameters.AddWithValue("@uid", userId);
            insCmd.Parameters.AddWithValue("@cid", contactId);
            insCmd.ExecuteNonQuery();
            return true;
        }
    }

    // =========================================================================
    // 13. בדיקה האם מזהה משתמש קיים במסד הנתונים
    // =========================================================================
    public bool UserIdExists(int userId)
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // שאילתה פשוטה לבדיקת קיום המשתמש
        string sql = "SELECT 1 FROM users WHERE id = @id";
        // יצירת הפקודה
        using var cmd = new NpgsqlCommand(sql, conn);
        // העברת מזהה המשתמש
        cmd.Parameters.AddWithValue("@id", userId);
        // החזרת אמת אם קיים
        return cmd.ExecuteScalar() != null;
    }

    // =========================================================================
    // 14. שמירת הודעה מוצפנת במסד הנתונים עם אפשרות השמדה עצמית
    // =========================================================================
    public int SaveMessage(int senderId, int receiverId, string encryptedContent, bool burnAfterRead, int expireSeconds, string encryptedReply = "")
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // הכנסת ההודעה המוצפנת כולל ציטוט וזמן תפוגה אם הוגדר
        string sql = @"INSERT INTO messages (sender_id, receiver_id, encrypted_content, burn_after_read, expires_at, reply_preview)
                       VALUES (@senderId, @receiverId, @content, @burn,
                               CASE WHEN @expireSec > 0 THEN CURRENT_TIMESTAMP + (@expireSec * INTERVAL '1 second') ELSE NULL END,
                               @reply)
                       RETURNING id";

        // יצירת פקודת השמירה
        using var cmd = new NpgsqlCommand(sql, conn);
        // העברת מזהה השולח
        cmd.Parameters.AddWithValue("@senderId", senderId);
        // העברת מזהה הנמען
        cmd.Parameters.AddWithValue("@receiverId", receiverId);
        // העברת התוכן המוצפן
        cmd.Parameters.AddWithValue("@content", encryptedContent);
        // העברת דגל מחיקה אחרי קריאה
        cmd.Parameters.AddWithValue("@burn", burnAfterRead);
        // העברת זמן תפוגה בשניות
        cmd.Parameters.AddWithValue("@expireSec", expireSeconds > 0 ? expireSeconds : 0);
        // העברת טקסט מצוטט מוצפן
        cmd.Parameters.AddWithValue("@reply", encryptedReply ?? "");
        // החזרת מזהה ההודעה שנוצרה
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    // =========================================================================
    // 15. שליפת שיחה בין שני משתמשים סימון קריאה ומחיקת הודעות שפגו
    // =========================================================================
    public List<MessageRecord> GetConversation(int userId, int contactId)
    {
        // יצירת רשימה ריקה להודעות השיחה
        var list = new List<MessageRecord>();
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // מחיקת הודעות שפג תוקפן לפני השליפה
        string cleanupSql = "DELETE FROM messages WHERE expires_at IS NOT NULL AND expires_at <= CURRENT_TIMESTAMP";
        using (var cleanupCmd = new NpgsqlCommand(cleanupSql, conn))
        {
            // הרצת הניקוי האוטומטי
            cleanupCmd.ExecuteNonQuery();
        }

        // שליפת כל ההודעות של השיחה לפי סדר כרונולוגי
        string sql = @"SELECT id, sender_id, receiver_id, encrypted_content, is_read, burn_after_read, expires_at, created_at, COALESCE(reply_preview, '') AS reply_preview
                       FROM messages
                       WHERE (sender_id = @userId AND receiver_id = @contactId)
                          OR (sender_id = @contactId AND receiver_id = @userId)
                       ORDER BY id ASC";

        // רשימת מזהים של הודעות חד פעמיות שנצפו עכשיו ויימחקו מיד
        var burnIds = new List<int>();

        // יצירת פקודת השליפה
        using (var cmd = new NpgsqlCommand(sql, conn))
        {
            // העברת מזהה המשתמש המחובר
            cmd.Parameters.AddWithValue("@userId", userId);
            // העברת מזהה איש הקשר
            cmd.Parameters.AddWithValue("@contactId", contactId);

            // קריאת השורות מהמסד
            using var reader = cmd.ExecuteReader();
            // מעבר על כל הודעה
            while (reader.Read())
            {
                // קריאת מזהה ההודעה
                int msgId = Convert.ToInt32(reader["id"]);
                // קריאת מזהה השולח
                int senderId = Convert.ToInt32(reader["sender_id"]);
                // קריאת דגל השמדה אחרי קריאה
                bool burn = Convert.ToBoolean(reader["burn_after_read"]);

                // הוספת הרשומה לרשימה
                list.Add(new MessageRecord
                {
                    Id = msgId,
                    SenderId = senderId,
                    ReceiverId = Convert.ToInt32(reader["receiver_id"]),
                    EncryptedContent = reader["encrypted_content"]?.ToString() ?? "",
                    IsRead = Convert.ToBoolean(reader["is_read"]),
                    BurnAfterRead = burn,
                    ExpiresAt = reader["expires_at"] == DBNull.Value ? null : Convert.ToDateTime(reader["expires_at"]),
                    CreatedAt = Convert.ToDateTime(reader["created_at"]),
                    ReplyToText = reader["reply_preview"]?.ToString() ?? ""
                });

                // אם זו הודעה נכנסת עם השמדה אחרי קריאה מוסיפים לרשימת המחיקה
                if (burn && senderId == contactId)
                {
                    // סימון למחיקה מיידית
                    burnIds.Add(msgId);
                }
            }
        }

        // סימון הודעות נכנסות כנקראו לצורך הצגת וי כפול כחול אצל השולח
        string readSql = "UPDATE messages SET is_read = TRUE WHERE sender_id = @contactId AND receiver_id = @userId AND is_read = FALSE";
        using (var readCmd = new NpgsqlCommand(readSql, conn))
        {
            // העברת מזהה השולח
            readCmd.Parameters.AddWithValue("@contactId", contactId);
            // העברת מזהה הקורא
            readCmd.Parameters.AddWithValue("@userId", userId);
            // ביצוע העדכון
            readCmd.ExecuteNonQuery();
        }

        // מחיקה מיידית של הודעות חד פעמיות שנצפו על ידי הנמען
        foreach (int burnId in burnIds)
        {
            // מחיקת ההודעה החד פעמית מהמסד
            string burnSql = "DELETE FROM messages WHERE id = @id";
            using var burnCmd = new NpgsqlCommand(burnSql, conn);
            // העברת מזהה ההודעה
            burnCmd.Parameters.AddWithValue("@id", burnId);
            // הרצת המחיקה
            burnCmd.ExecuteNonQuery();
        }

        // שליפת תגובות אימוגי עבור הודעות השיחה
        if (list.Count > 0)
        {
            string rxSql = @"SELECT r.message_id, r.emoji
                             FROM message_reactions r
                             JOIN messages m ON m.id = r.message_id
                             WHERE (m.sender_id = @userId AND m.receiver_id = @contactId)
                                OR (m.sender_id = @contactId AND m.receiver_id = @userId)";
            using var rxCmd = new NpgsqlCommand(rxSql, conn);
            rxCmd.Parameters.AddWithValue("@userId", userId);
            rxCmd.Parameters.AddWithValue("@contactId", contactId);
            using var rxReader = rxCmd.ExecuteReader();
            while (rxReader.Read())
            {
                int mId = Convert.ToInt32(rxReader["message_id"]);
                string emo = rxReader["emoji"]?.ToString() ?? "";
                var target = list.FirstOrDefault(x => x.Id == mId);
                if (target != null && !string.IsNullOrEmpty(emo))
                {
                    target.Reactions.Add(emo);
                }
            }
        }

        // החזרת רשימת ההודעות של השיחה
        return list;
    }

    // הוספה או הסרה של תגובת אימוגי על הודעה
    public void ToggleReaction(int messageId, int userId, string emoji)
    {
        using var conn = GetConnection();
        conn.Open();

        string checkSql = "SELECT emoji FROM message_reactions WHERE message_id = @mid AND user_id = @uid";
        using var checkCmd = new NpgsqlCommand(checkSql, conn);
        checkCmd.Parameters.AddWithValue("@mid", messageId);
        checkCmd.Parameters.AddWithValue("@uid", userId);
        object? existing = checkCmd.ExecuteScalar();

        if (existing != null && existing.ToString() == emoji)
        {
            string delSql = "DELETE FROM message_reactions WHERE message_id = @mid AND user_id = @uid";
            using var delCmd = new NpgsqlCommand(delSql, conn);
            delCmd.Parameters.AddWithValue("@mid", messageId);
            delCmd.Parameters.AddWithValue("@uid", userId);
            delCmd.ExecuteNonQuery();
        }
        else
        {
            string upSql = @"INSERT INTO message_reactions (message_id, user_id, emoji)
                             VALUES (@mid, @uid, @emo)
                             ON CONFLICT (message_id, user_id) DO UPDATE SET emoji = @emo";
            using var upCmd = new NpgsqlCommand(upSql, conn);
            upCmd.Parameters.AddWithValue("@mid", messageId);
            upCmd.Parameters.AddWithValue("@uid", userId);
            upCmd.Parameters.AddWithValue("@emo", emoji);
            upCmd.ExecuteNonQuery();
        }
    }

    // =========================================================================
    // 16. מחיקת כל היסטוריית השיחה בין שני משתמשים
    // =========================================================================
    public void DeleteConversation(int userId, int contactId)
    {
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // מחיקת כל ההודעות של השיחה מהמסד
        string sql = @"DELETE FROM messages
                       WHERE (sender_id = @userId AND receiver_id = @contactId)
                          OR (sender_id = @contactId AND receiver_id = @userId)";
        // יצירת פקודת המחיקה
        using var cmd = new NpgsqlCommand(sql, conn);
        // העברת מזהה המשתמש
        cmd.Parameters.AddWithValue("@userId", userId);
        // העברת מזהה איש הקשר
        cmd.Parameters.AddWithValue("@contactId", contactId);
        // הרצת המחיקה
        cmd.ExecuteNonQuery();
    }
}
