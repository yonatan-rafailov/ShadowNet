namespace ShadowNet.Server;

// 
// קובץ זה מגדיר את ה-DTOs (Data Transfer Objects).
// אלו מחלקות פשוטות שמחזיקות את הנתונים שעוברים בין הדפדפן לשרת שלנו.
// 

// מחלקת בסיס מופשטת לכל ישויות המערכת עם תכונות ומתודה וירטואלית
public abstract class BaseEntity
{
    // מזהה ייחודי של הרשומה
    public int Id { get; set; }

    // מתודה וירטואלית לתיאור תמציתי של הישות לצורך פולימורפיזם
    public virtual string GetSummary() => $"Entity #{Id}";
}

// מודל שמייצג משתמש שנשלף מטבלת users במסד הנתונים
public class UserRecord : BaseEntity
{
    // דריסה פולימורפית של תיאור המשתמש
    public override string GetSummary() => $"User #{Id} ({Username})";

    // כתובת האימייל של המשתמש
    public string Email { get; set; } = "";

    // הסיסמה המגובבת (בפורמט PBKDF2 עם מלח ו-Pepper)
    public string PasswordHash { get; set; } = "";

    // כינוי המשתמש במערכת
    public string Username { get; set; } = "";

    // השם המלא של המשתמש
    public string FullName { get; set; } = "";

    // תפקיד המשתמש במערכת מתוך מסד הנתונים
    public string Role { get; set; } = "user";
}

// מודל לקבלת אימייל וסיסמה בטופס התחברות (Login)
public class UserRequest
{
    // האימייל שהמשתמש הקליד
    public string Email { get; set; } = "";

    // הסיסמה הרגילה שהמשתמש הקליד
    public string Password { get; set; } = "";
}

// מודל לבדיקת קוד אימות שהמשתמש הזין בדף
public class OtpVerifyRequest
{
    // האימייל שעבורו נשלח הקוד
    public string Email { get; set; } = "";

    // קוד האימות בן 6 ספרות שהמשתמש הקליד
    public string Code { get; set; } = "";
}

// מודל לסיום תהליך ההרשמה (שלב 3 ברישום)
public class RegisterCompleteRequest
{
    // האימייל המאומת
    public string Email { get; set; } = "";

    // קוד האימות שאושר
    public string Code { get; set; } = "";

    // השם המלא שהמשתמש בחר
    public string FullName { get; set; } = "";

    // שם המשתמש שהמשתמש בחר
    public string Username { get; set; } = "";

    // הסיסמה החדשה שהמשתמש בחר
    public string Password { get; set; } = "";
}

// מודל לבקשת שליחת קוד אימות לאיפוס סיסמה או הרשמה
public class ResetSendCodeRequest
{
    // האימייל שאליו יש לשלוח את הקוד
    public string Email { get; set; } = "";
}

// מודל לאיפוס סיסמה בפועל (הזנת קוד וסיסמה חדשה)
public class ResetWithOtpRequest
{
    // האימייל של החשבון
    public string Email { get; set; } = "";

    // קוד האימות שהתקבל במייל
    public string Code { get; set; } = "";

    // הסיסמה החדשה שהמשתמש רוצה להגדיר
    public string NewPassword { get; set; } = "";
}

// מודל לבקשת שליחה חוזרת של קוד אימות
public class ResendRequest
{
    // האימייל לשליחה חוזרת
    public string Email { get; set; } = "";

    // מטרת הקוד: "register" או "reset"
    public string Purpose { get; set; } = "login";
}

// מודל לעדכון שם מלא וכינוי של משתמש מפאנל הניהול
public class UpdateUserNameRequest
{
    // השם המלא החדש שהמנהל הזין
    public string FullName { get; set; } = "";

    // שם המשתמש החדש שהמנהל הזין
    public string Username { get; set; } = "";
}

// מודל לקבלת הודעה חדשה מהדפדפן אל השרת
public class SendMessageRequest
{
    // מזהה איש הקשר שאליו נשלחת ההודעה
    public int ReceiverId { get; set; }

    // תוכן ההודעה הגלוי לפני ההצפנה בשרת
    public string Content { get; set; } = "";

    // השמדה עצמית מיד לאחר קריאה
    public bool BurnAfterRead { get; set; }

    // זמן תפוגה בשניות עבור הודעות נעלמות או אפס ללא הגבלה
    public int ExpireSeconds { get; set; }

    // טקסט מצוטט כשמשיבים להודעה קודמת
    public string ReplyToText { get; set; } = "";
}

// מודל לשליחת תגובת אימוגי על הודעה
public class ReactMessageRequest
{
    public string Emoji { get; set; } = "";
}

// מודל לשליפת הודעה מוצפנת ממסד הנתונים
public class MessageRecord : BaseEntity
{
    // דריסה פולימורפית של תיאור ההודעה
    public override string GetSummary() => $"Message #{Id} ({SenderId} -> {ReceiverId})";

    // מזהה השולח
    public int SenderId { get; set; }

    // מזהה הנמען
    public int ReceiverId { get; set; }

    // תוכן ההודעה המוצפן במסד
    public string EncryptedContent { get; set; } = "";

    // האם ההודעה נקראה על ידי הנמען
    public bool IsRead { get; set; }

    // האם למחוק את ההודעה אחרי הקריאה
    public bool BurnAfterRead { get; set; }

    // תאריך תפוגה אם הוגדר טיימר
    public DateTime? ExpiresAt { get; set; }

    // זמן יצירת ההודעה
    public DateTime CreatedAt { get; set; }

    // ציטוט הודעה קודמת
    public string ReplyToText { get; set; } = "";

    // רשימת תגובות אימוגי על ההודעה
    public List<string> Reactions { get; set; } = new();
}

// מודל לבקשת תרגום אוטומטי של הודעה נכנסת
public class TranslateRequest
{
    // הטקסט המקורי לתרגום
    public string Text { get; set; } = "";

    // שפת היעד לתרגום
    public string TargetLang { get; set; } = "he";
}

// מודל להודעה בודדת בהיסטוריית השיחה מול הבינה המלאכותית
public class AiHistoryTurn
{
    public string Role { get; set; } = "user";
    public string Text { get; set; } = "";
}

// מודל לשליחת הודעה לעוזר הבינה המלאכותית של ShadowNet
public class AiChatRequest
{
    // השאלה או הטקסט שהמשתמש שלח
    public string Prompt { get; set; } = "";

    // היסטוריית שיחה קודמת לרצף שיחה טבעי
    public List<AiHistoryTurn>? History { get; set; }
}
