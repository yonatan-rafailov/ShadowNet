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

    // פונקציה שמגבבת סיסמה בצורה חזקה עם מלח אקראי ומספר חזרות תקני
    public static string HashPassword(string password)
    {
        // יצירת מלח אקראי חדש וייחודי לכל משתמש
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        // חישוב גיבוב הסיסמה בעזרת אלגוריתם איטי ומאובטח
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        // שמירת האלגוריתם מספר החזרות המלח והתוצאה במחרוזת אחת
        return $"PBKDF2${Iterations}${Convert.ToHexString(salt)}${Convert.ToHexString(hash)}";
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

        // בדיקה האם הסיסמה שמורה בפורמט PBKDF2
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
                // שדרוג אוטומטי אם מספר החזרות הישן נמוך מהתקן החדש
                needsUpgrade = match && storedIterations < Iterations;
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

        // תמיכה זמנית בחשבונות ישנים שנוצרו לפני השדרוג
        using var sha = SHA256.Create();
        // חישוב גיבוב ישן לסיסמה שהוקלדה
        byte[] legacyActual = sha.ComputeHash(Encoding.UTF8.GetBytes(password));
        // ניסיון להמיר את הגיבוב הישן מהמסד לבתים
        try
        {
            // המרת המחרוזת ההקסדצימלית למערך בתים
            byte[] legacyExpected = Convert.FromHexString(storedHash);
            // השוואה בזמן קבוע מול הגיבוב הישן
            bool ok = legacyActual.Length == legacyExpected.Length && CryptographicOperations.FixedTimeEquals(legacyActual, legacyExpected);
            // סימון לשדרג אוטומטית לפורמט החדש אם ההתחברות הצליחה
            needsUpgrade = ok;
            // החזרת תוצאת ההשוואה
            return ok;
        }
        catch
        {
            // החזרת שקר אם המבנה אינו תקין
            return false;
        }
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

    // פונקציה שבודקת שהסיסמה עומדת בכללי החוזק המחמירים בצד השרת
    public static bool IsValidPassword(string password)
    {
        // בדיקת אורך מינימלי של שמונה תווים ומקסימלי של מאה עשרים ושמונה
        if (string.IsNullOrEmpty(password) || password.Length < 8 || password.Length > 128)
        {
            // דחיית סיסמה חלשה מדי או ארוכה מדי
            return false;
        }

        // בדיקה שיש לפחות אות אחת באנגלית
        bool hasLetter = Regex.IsMatch(password, @"[a-zA-Z]");
        // בדיקה שיש לפחות ספרה או תו מיוחד
        bool hasDigitOrSymbol = Regex.IsMatch(password, @"[0-9]|[^a-zA-Z0-9]");
        // החזרת אמת רק אם שני התנאים מתקיימים
        return hasLetter && hasDigitOrSymbol;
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
}
