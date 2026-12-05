# ShadowNet

מערכת מסרונים מאובטחת ברמת Client-Server מלאה הכוללת שרת אינטרנט ב-C# `.NET 8`, מסד נתונים PostgreSQL, שרת סוקטים טקטי ב-TCP, וממשק משתמש בעברית.

## דרישות מערכת
- `.NET 8.0 SDK`
- `PostgreSQL 16+` (פורט ברירת מחדל `5432`)
- משתני סביבה מומלצים לפני הרצה
  - `SHADOWNET_DB_PASSWORD` סיסמת מסד הנתונים
  - `SHADOWNET_PEPPER` מפתח פפר נוסף לגיבוב סיסמאות וקודי אימות
  - `SHADOWNET_MSG_KEY` מפתח להצפנת הודעות ב-`AES-256-GCM`
  - `SHADOWNET_ADMIN_EMAIL` כתובת האימייל שתקבל הרשאת `admin` במסד הנתונים
  - `GEMINI_API_KEY` מפתח לשירות הבינה המלאכותית של Gemini

## הוראות הרצה
1. בניית הפתרון
   ```powershell
   dotnet build ShadowNet.sln
   dotnet build TacticalSocketDemo\TacticalSocketDemo.csproj
   ```
2. הפעלת השרת עם תמיכה ב-HTTPS וב-HTTP
   ```powershell
   $env:ASPNETCORE_HTTPS_PORT = "7000"
   dotnet run --project Server\ShadowNet.Server.csproj --urls "https://localhost:7000;http://localhost:5000"
   ```
3. הרצת דמו הסוקטים הטקטי (ECDH + AES-256-GCM + Heartbeat)
   ```powershell
   dotnet run --project TacticalSocketDemo\TacticalSocketDemo.csproj
   ```
4. פתיחת המערכת בדפדפן
   - `https://localhost:7000`

## ארכיטקטורה ואבטחה
- **תכנות מונחה עצמים (OOP)** מחלקת בסיס `BaseEntity` עם יורשות (`UserRecord`, `MessageRecord`), ממשקים (`IDataRepository`, `INotificationService`, `IPacketCipher`), וחלוקה למחלקות תחומי אחריות (`AdminRoutes`, `AuthRoutes`, `ChatRoutes`, `AuthSessionManager`, `TacticalTcpService`).
- **תקשורת סוקטים מוצפנת** לחיצת יד `ECDH` (`nistP256`) לגזירת מפתח ייעודי לכל חיבור, הצפנת `AES-256-GCM`, מונה סידורי (`Seq`) למניעת שידור חוזר, `Heartbeat` כל 10 שניות והתחברות מחדש אוטומטית.
- **הגנת נתונים והזדהות** סיסמאות ב-`PBKDF2` עם 600,000 סבבים ומלח + `Pepper`, קודי `OTP` מגובבים במסד עם תפוגה של 5 דקות, עוגיות `HttpOnly` ו-`SameSite=Strict`, וביטול התחברות כפולה.
