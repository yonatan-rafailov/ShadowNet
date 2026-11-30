using Npgsql; // ספריית החיבור הרשמית של .NET למסד נתונים PostgreSQL

namespace ShadowNet.Server;

// =============================================================================
// מחלקת עזר למסד הנתונים (DatabaseHelper)
// מחלקה זו מרכזת את כל הפקודות והשאילתות מול מסד הנתונים PostgreSQL
// =============================================================================
public class DatabaseHelper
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
        ";

        // הרצת השאילתה ב-PostgreSQL
        using var cmd = new NpgsqlCommand(sql, conn);
        cmd.ExecuteNonQuery();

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

        // שאילתה לשליפת פרטי המשתמש לפי האימייל שלו
        string sql = "SELECT id, email, password_hash, username, full_name FROM users WHERE email = @email";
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
                FullName = reader["full_name"]?.ToString() ?? ""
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
    // 7. שמירת קוד אימות חדש עם תוקף ל-5 דקות
    // =========================================================================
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
            // העברת קוד האימות בן שש הספרות
            insertCmd.Parameters.AddWithValue("@code", code);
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
                                  AND is_used = FALSE AND expires_at > CURRENT_TIMESTAMP AND attempts < 5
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
                               is_used = CASE WHEN attempts + 1 >= 5 THEN TRUE ELSE FALSE END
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
    // 9. בדיקה ופסילה אטומית של קוד אימות בפקודה אחת למניעת שימוש מקביל כפול
    // =========================================================================
    public bool ConsumeCode(string email, string code, string purpose)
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
                                    AND is_used = FALSE AND expires_at > CURRENT_TIMESTAMP AND attempts < 5
                                  ORDER BY id DESC LIMIT 1
                              ) AND code = @code AND is_used = FALSE";

        // יצירת פקודת הפסילה האטומית
        using (var cmd = new NpgsqlCommand(consumeSql, conn))
        {
            // העברת האימייל
            cmd.Parameters.AddWithValue("@email", email);
            // העברת המטרה
            cmd.Parameters.AddWithValue("@purpose", purpose);
            // העברת הקוד
            cmd.Parameters.AddWithValue("@code", code);

            // רק הבקשה הראשונה שמעדכנת שורה אחת תצליח
            if (cmd.ExecuteNonQuery() == 1)
            {
                // החזרת הצלחה
                return true;
            }
        }

        // אם הקוד שגוי מגדילים מונה ניסיונות בפקודה אחת אטומית ופוסלים בחמישי
        string failSql = @"UPDATE verification_codes
                           SET attempts = attempts + 1,
                               is_used = CASE WHEN attempts + 1 >= 5 THEN TRUE ELSE FALSE END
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
        // ביצוע העדכון
        failCmd.ExecuteNonQuery();
        // אם לא נמצא קוד תקין
        return false;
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
    public List<object> GetChatContacts(string currentEmail)
    {
        // יצירת רשימה ריקה לאנשי הקשר
        var list = new List<object>();
        // פתיחת חיבור למסד הנתונים
        using var conn = GetConnection();
        // פתיחת החיבור
        conn.Open();

        // שאילתה לשליפת שמות התצוגה בלבד בלי אימיילים פרטיים
        string sql = "SELECT id, username, full_name, is_verified FROM users WHERE email <> @email ORDER BY id ASC";
        // יצירת פקודת השאילתה
        using var cmd = new NpgsqlCommand(sql, conn);
        // העברת האימייל הנוכחי לסינון עצמי
        cmd.Parameters.AddWithValue("@email", currentEmail);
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
                // מפתח מזהה פנימי
                key = $"user_{id}",
                // שם תצוגה
                name = string.IsNullOrWhiteSpace(displayName) ? $"User {id}" : displayName,
                // האם המשתמש מאומת
                is_verified = reader["is_verified"] != DBNull.Value && Convert.ToBoolean(reader["is_verified"])
            });
        }

        // החזרת רשימת אנשי הקשר
        return list;
    }
}
