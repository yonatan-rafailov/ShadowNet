// ייבוא ספריית ההצפנה הרשמית של מיקרוסופט
using System.Security.Cryptography;
// ייבוא ספריית המרת הטקסט לבתים
using System.Text;
// ייבוא ספריית הביטויים הרגולריים לבדיקת קלט
using System.Text.RegularExpressions;

// הגדרת מרחב השמות של השרת
namespace ShadowNet.Server;

// מחלקה סטטית שמכילה פונקציות אבטחה הצפנה ואימות קלט
public static class SecurityHelper
{
    // כמות בתים למלח אקראי של סיסמה
    private const int SaltSize = 16;
    // כמות בתים לתוצאת הגיבוב של הסיסמה
    private const int HashSize = 32;
    // מספר סבבים תקני של האלגוריתם לפי המלצת האבטחה העדכנית
    private const int Iterations = 600000;

    // פונקציה שמייצרת קוד אימות חד פעמי בן 6 ספרות
    public static string GenerateOtpCode()
    {
        // הגרלת מספר אקראי מאובטח בין מאה אלף לתשע מאות תשעים ותשע אלף
        int code = RandomNumberGenerator.GetInt32(100000, 1000000);
        // החזרת המספר בתור מחרוזת טקסט
        return code.ToString();
    }

    // פונקציה שמייצרת מפתח סשן אקראי לחיבור המשתמש
    public static string GenerateSessionToken()
    {
        // יצירת מערך של 32 בתים אקראיים שקשה לנחש
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        // המרת הבתים למחרוזת הקסדצימלית והחזרתה
        return Convert.ToHexString(bytes);
    }

    // טעינת פלפל סודי ממשתנה סביבה לחיזוק גיבוב הסיסמאות
    private static string GetPepper()
    {
        return Environment.GetEnvironmentVariable("SHADOWNET_PEPPER") ?? "ShadowNet-Pepper-Secret-v2";
    }

    // גיבוב קוד אימות חד פעמי לפני שמירתו במסד הנתונים כך שלא יישמר גלוי
    public static string HashOtp(string otpCode)
    {
        string normalized = (otpCode ?? "").Trim();
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes("ShadowNet-OTP-" + normalized));
        return Convert.ToHexString(bytes);
    }

    // פונקציה שמגבבת סיסמה בצורה חזקה עם מלח אקראי פלפל ומספר חזרות תקני
    public static string HashPassword(string password)
    {
        // יצירת מלח אקראי חדש וייחודי לכל משתמש
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        // חישוב גיבוב הסיסמה עם פלפל סודי בעזרת אלגוריתם איטי ומאובטח
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password + GetPepper(), salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        // שמירת האלגוריתם מספר החזרות המלח והתוצאה במחרוזת אחת
        return $"PBKDF2P${Iterations}${Convert.ToHexString(salt)}${Convert.ToHexString(hash)}";
    }

    // פונקציה שמבצעת חישוב דמה להשוואת זמני תגובה כשהאימייל לא קיים
    public static void RunDummyHashCheck()
    {
        // מלח קבוע לבדיקת דמה בלבד
        byte[] dummySalt = new byte[SaltSize];
        // הרצת חישוב זהה בזמן למניעת חשיפת כתובות רשומות לפי מהירות התשובה
        Rfc2898DeriveBytes.Pbkdf2("dummy-timing-check", dummySalt, Iterations, HashAlgorithmName.SHA256, HashSize);
    }

    // פונקציה שבודקת האם הסיסמה שהוקלדה תואמת לשמורה במסד הנתונים
    public static bool VerifyPassword(string password, string storedHash, out bool needsUpgrade)
    {
        // ברירת מחדל שאין צורך לשדרג את הסיסמה
        needsUpgrade = false;
        // בדיקה שהקלט והגיבוב השמור אינם ריקים
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(storedHash))
        {
            // החזרת שקר אם חסר מידע
            return false;
        }

        // בדיקה האם הסיסמה שמורה בפורמט PBKDF2 עם פלפל סודי
        if (storedHash.StartsWith("PBKDF2P$", StringComparison.Ordinal))
        {
            string[] parts = storedHash.Split('$');
            if (parts.Length == 4 && int.TryParse(parts[1], out int storedIterations) && storedIterations > 0)
            {
                byte[] salt = Convert.FromHexString(parts[2]);
                byte[] expectedHash = Convert.FromHexString(parts[3]);
                byte[] actualHash = Rfc2898DeriveBytes.Pbkdf2(password + GetPepper(), salt, storedIterations, HashAlgorithmName.SHA256, expectedHash.Length);
                bool match = CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
                needsUpgrade = match && storedIterations < Iterations;
                return match;
            }
            return false;
        }

        // בדיקה האם הסיסמה שמורה בפורמט PBKDF2 קודם ושדרוג אוטומטי לפורמט עם פלפל
        if (storedHash.StartsWith("PBKDF2$", StringComparison.Ordinal))
        {
            // פיצול המחרוזת לחלקים לפי סימן הדולר
            string[] parts = storedHash.Split('$');
            // תמיכה בפורמט החדש הכולל מספר חזרות מפורש
            if (parts.Length == 4 && int.TryParse(parts[1], out int storedIterations) && storedIterations > 0)
            {
                // המרת המלח מהפורמט השמור למערך בתים
                byte[] salt = Convert.FromHexString(parts[2]);
                // המרת הגיבוב השמור למערך בתים
                byte[] expectedHash = Convert.FromHexString(parts[3]);
                // חישוב הגיבוב על הסיסמה שהוקלדה
                byte[] actualHash = Rfc2898DeriveBytes.Pbkdf2(password, salt, storedIterations, HashAlgorithmName.SHA256, expectedHash.Length);
                // השוואה בזמן קבוע שמונעת התקפות תזמון
                bool match = CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
                // שדרוג אוטומטי לפורמט הכולל פלפל סודי
                needsUpgrade = match;
                // החזרת תוצאת ההשוואה
                return match;
            }

            // תמיכה לאחור בפורמט הקודם בעל שלושה חלקים ומאה אלף חזרות
            if (parts.Length == 3)
            {
                // המרת המלח למערך בתים
                byte[] salt = Convert.FromHexString(parts[1]);
                // המרת הגיבוב הצפוי למערך בתים
                byte[] expectedHash = Convert.FromHexString(parts[2]);
                // חישוב הגיבוב עם מאה אלף חזרות
                byte[] actualHash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 100000, HashAlgorithmName.SHA256, expectedHash.Length);
                // השוואה בזמן קבוע
                bool match = CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
                // סימון לשדרוג אוטומטי לשש מאות אלף חזרות
                needsUpgrade = match;
                // החזרת תוצאת ההשוואה
                return match;
            }

            // מבנה לא תקין
            return false;
        }

        // דחיית כל גיבוב שאינו בפורמט PBKDF2 עם מלח
        return false;
    }

    // פונקציה שבודקת האם כתובת האימייל תקינה בצד השרת
    public static bool IsValidEmail(string email)
    {
        // בדיקה שהמחרוזת קיימת ולא ארוכה מדי
        if (string.IsNullOrWhiteSpace(email) || email.Length > 100)
        {
            // דחיית אימייל ריק או ארוך מדי
            return false;
        }

        // בדיקת תבנית אימייל תקינה ללא רווחים ועם סיומת תקינה
        return Regex.IsMatch(email.Trim(), @"^[a-zA-Z0-9._%+\-]+@[a-zA-Z0-9.\-]+\.[a-zA-Z]{2,10}$");
    }

    // פונקציה שבודקת שהסיסמה באנגלית בלבד ועומדת בכללי החוזק בצד השרת
    public static bool IsValidPassword(string password)
    {
        // בדיקת אורך מינימלי של שמונה תווים ומקסימלי של מאה עשרים ושמונה
        if (string.IsNullOrEmpty(password) || password.Length < 8 || password.Length > 128)
        {
            // דחיית סיסמה חלשה מדי או ארוכה מדי
            return false;
        }

        // חסימת תווים בעברית או רווחים ואישור תווי אנגלית תקניים בלבד
        if (!Regex.IsMatch(password, @"^[\x21-\x7E]+$"))
        {
            // דחיית סיסמה שמכילה עברית או תווים לא אנגליים
            return false;
        }

        // בדיקה שיש לפחות אות אחת באנגלית
        bool hasLetter = Regex.IsMatch(password, @"[a-zA-Z]");
        // בדיקה שיש חובה לפחות אות גדולה אחת באנגלית
        bool hasUpper = Regex.IsMatch(password, @"[A-Z]");
        // בדיקה שיש לפחות ספרה או תו מיוחד באנגלית
        bool hasDigitOrSymbol = Regex.IsMatch(password, @"[0-9]|[^a-zA-Z0-9]");
        // החזרת אמת רק אם כל התנאים מתקיימים
        return hasLetter && hasUpper && hasDigitOrSymbol;
    }

    // פונקציה שבודקת ששם המשתמש נקי מתווים מסוכנים
    public static bool IsValidDisplayName(string name)
    {
        // בדיקה שהשם קיים ובאורך סביר
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length < 2 || name.Trim().Length > 50)
        {
            // דחיית שם קצר מדי או ארוך מדי
            return false;
        }

        // בדיקה שהשם מכיל רק אותיות מספרים רווחים קו תחתון מקף או נקודה
        return Regex.IsMatch(name.Trim(), @"^[\p{L}0-9 _.\-]+$");
    }

    // פונקציה שמפיקה מפתח הצפנה בן 256 ביט להודעות ממשתני הסביבה בלבד
    private static byte[] GetMessageKey()
    {
        // קריאת סוד ההצפנה ממשתנה סביבה בלי לכתוב מפתח קבוע בקוד
        string? secret = Environment.GetEnvironmentVariable("SHADOWNET_MSG_KEY")
                      ?? Environment.GetEnvironmentVariable("SHADOWNET_DB_PASSWORD");
        // עצירה אם לא הוגדר שום סוד במערכת
        if (string.IsNullOrWhiteSpace(secret))
        {
            // זריקת שגיאה מפורשת
            throw new InvalidOperationException("Message encryption key is not configured.");
        }

        // הפקת מפתח באורך 32 בתים בצורה תקנית באמצעות HKDF
        byte[] ikm = Encoding.UTF8.GetBytes(secret);
        byte[] salt = Encoding.UTF8.GetBytes("ShadowNet-HKDF-Salt-v2");
        byte[] info = Encoding.UTF8.GetBytes("AES-256-GCM-MessageKey");
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 32, salt, info);
    }

    // פונקציה לגיבוי פענוח הודעות ישנות שהוצפנו לפני שדרוג HKDF
    private static byte[] GetLegacyMessageKey()
    {
        string? secret = Environment.GetEnvironmentVariable("SHADOWNET_MSG_KEY")
                      ?? Environment.GetEnvironmentVariable("SHADOWNET_DB_PASS");
        return SHA256.HashData(Encoding.UTF8.GetBytes("ShadowNet-MsgKey-" + (secret ?? "")));
    }

    // פונקציה שמצפינה הודעת צאט ב-AES-256-GCM לפני השמירה במסד הנתונים
    public static string EncryptChatMessage(string plainText)
    {
        // הפקת מפתח ההצפנה
        byte[] key = GetMessageKey();
        // המרת הטקסט הגלוי לבתים
        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        // הגרלת ערך חד פעמי בן 12 בתים לכל הודעה
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        // מערך לתג אימות בן 16 בתים המונע שינוי של התוכן
        byte[] tag = new byte[16];
        // מערך לתוכן המוצפן
        byte[] cipherBytes = new byte[plainBytes.Length];

        // יצירת מופע הצפנה מאובטח
        using var aes = new AesGcm(key, 16);
        // ביצוע ההצפנה וחישוב תג האימות
        aes.Encrypt(nonce, plainBytes, cipherBytes, tag);

        // איחוד הערך החד פעמי התג והתוכן המוצפן לחבילה אחת
        byte[] combined = new byte[nonce.Length + tag.Length + cipherBytes.Length];
        // העתקת הערך החד פעמי
        Buffer.BlockCopy(nonce, 0, combined, 0, nonce.Length);
        // העתקת תג האימות
        Buffer.BlockCopy(tag, 0, combined, nonce.Length, tag.Length);
        // העתקת התוכן המוצפן
        Buffer.BlockCopy(cipherBytes, 0, combined, nonce.Length + tag.Length, cipherBytes.Length);
        // החזרת התוצאה כמחרוזת Base64 לשמירה בטוחה במסד
        return Convert.ToBase64String(combined);
    }

    // פונקציה שמפענחת הודעת צאט מוצפנת מהמסד חזרה לטקסט קריא
    public static string DecryptChatMessage(string encryptedBase64)
    {
        // הפקת מפתח הפענוח
        byte[] key = GetMessageKey();
        // המרת מחרוזת ה-Base64 חזרה למערך בתים
        byte[] combined = Convert.FromBase64String(encryptedBase64);
        // בדיקה שהחבילה מכילה לפחות את הכותרות
        if (combined.Length < 28)
        {
            // החזרת הודעת שגיאה במקרה של מידע פגום
            return "[Encrypted message unavailable]";
        }

        // חילוץ הערך החד פעמי
        byte[] nonce = combined[..12];
        // חילוץ תג האימות
        byte[] tag = combined[12..28];
        // חילוץ הטקסט המוצפן
        byte[] cipherBytes = combined[28..];
        // מערך לקבלת הטקסט המפוענח
        byte[] plainBytes = new byte[cipherBytes.Length];

        // יצירת מופע פענוח עם מפתח HKDF ותמיכה לאחור בהודעות קודמות
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipherBytes, tag, plainBytes);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch (CryptographicException)
        {
            byte[] legacyKey = GetLegacyMessageKey();
            using var legacyAes = new AesGcm(legacyKey, 16);
            legacyAes.Decrypt(nonce, cipherBytes, tag, plainBytes);
            return Encoding.UTF8.GetString(plainBytes);
        }
    }
}
