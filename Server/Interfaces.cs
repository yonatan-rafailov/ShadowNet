namespace ShadowNet.Server;

// ממשק לשליחת התראות וקודי אימות למשתמשים
public interface INotificationService
{
    bool SendCode(string toEmail, string subject, string otpCode, string action);
}

// ממשק פולימורפי להצפנה ופענוח של חבילות תקשורת
public interface IPacketCipher
{
    byte[] Encrypt(byte[] plainBytes);
    byte[] Decrypt(byte[] packetBytes);
}

// ממשק לגישה מופשטת למאגר הנתונים
public interface IDataRepository
{
    void InitializeTables();
    bool UserExists(string email);
    bool UserIdExists(int userId);
    UserRecord? GetUserByEmail(string email);
    void SaveVerificationCode(string email, string codeHash, string purpose);
    (bool Success, int AttemptsLeft) ConsumeCodeWithAttempts(string email, string codeHash, string purpose);
}
